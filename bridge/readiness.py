"""Live read gates for one Osaka A1. SDK clients are never constructed by the monitor-only path."""
import datetime as dt
import math
import re
import time

from grant import Hold, require, REGION, SHAPE, UTC
from probe import direct, request_id


def checked(response):
    require(request_id(response.headers.get("opc-request-id")), "incomplete")
    require(response.status == 200 and response.data is not None, "incomplete")
    return response.data


def pages(method, *args, **params):
    """No early empty-page termination. Unfamiliar containers and partial results are never success."""
    items, tokens = [], set()
    page = None
    for _ in range(100):
        extra = dict(params)
        if page:
            extra["page"] = page
        result = method(*args, **extra)
        data = checked(result)
        rows = data if type(data) is list else getattr(data, "items", None)
        require(type(rows) is list and all(x is not None for x in rows), "incomplete")
        items.extend(rows)
        page = result.headers.get("opc-next-page")
        if page is None and not getattr(result, "has_next_page", False):
            return items
        require(type(page) is str and page.strip() and page not in tokens, "incomplete")
        tokens.add(page)
    raise Hold("incomplete")


def ordered_subscription(s, now, expires):
    # Paid plans, opaque SKUs, expired promotions and contradictory responses cannot authorize a purchase.
    start, end = getattr(s, "start_date", None), getattr(s, "end_date", None)
    require(getattr(s, "entity_version", None) == "V1" and getattr(s, "is_classic_subscription", None) is True
            and s.lifecycle_state == "ACTIVE" and s.service_name == "CLOUDCM", "billing")
    require(isinstance(start, dt.datetime) and isinstance(end, dt.datetime)
            and start.utcoffset() is not None and end.utcoffset() is not None
            and start.timestamp() <= now < expires <= end.timestamp(), "billing")


def check_account(client, tenant, expires):
    owned = pages(client.list_subscriptions, compartment_id=tenant)
    assigned = pages(client.list_assigned_subscriptions, compartment_id=tenant)
    require(len(owned) == len(assigned) == 1, "billing")
    owner, assignment = owned[0], assigned[0]
    for s in (owner, assignment):
        ordered_subscription(s, time.time(), expires)
        require(s.compartment_id == tenant and type(s.id) is str and s.id.strip()
                and type(s.classic_subscription_id) is str and s.classic_subscription_id.strip(), "billing")
    require(owner.payment_model == "FREE_TRIAL"
            and owner.classic_subscription_id == assignment.classic_subscription_id
            and owner.start_date == assignment.start_date and owner.end_date == assignment.end_date, "billing")
    # A zero credit balance, quota, or FREE_TRIAL marker alone is not proof.
    # The signed offline decision also requires non-upgraded status and NO trial-credit use.


def require_home(identity, tenant, ad):
    current = checked(identity.get_tenancy(tenant))
    require(current.id == tenant and current.home_region_key == "KIX", "scope")
    home = [r for r in pages(identity.list_region_subscriptions, tenant) if r.is_home_region is True]
    require(len(home) == 1 and home[0].region_name == REGION and home[0].status == "READY", "scope")
    ads = pages(identity.list_availability_domains, tenant)
    require(len(ads) == 1 and ads[0].name == ad, "scope")


def scopes(identity, tenant):
    subs = pages(identity.list_compartments, tenant, compartment_id_in_subtree=True, access_level="ANY")
    ids = {tenant}
    for comp in subs:
        if comp.lifecycle_state == "DELETED":
            continue
        require(comp.lifecycle_state == "ACTIVE" and comp.id and comp.id not in ids, "incomplete")
        ids.add(comp.id)
    return sorted(ids)


def require_empty(clients, spec):
    # Scope intentionally conservative. Any existing compute, volume or unresolved work stops this feature.
    for scope in scopes(clients.identity, spec["tenancy"]):
        for row in pages(clients.compute.list_instances, scope):
            require(row.compartment_id == scope and row.lifecycle_state == "TERMINATED", "existing")
        for listing in (clients.block.list_boot_volumes, clients.block.list_volumes):
            for row in pages(listing, compartment_id=scope, availability_domain=spec["domain"]):
                require(row.compartment_id == scope and row.lifecycle_state == "TERMINATED", "existing")
        for work in pages(clients.work.list_work_requests, scope):
            require(work.compartment_id == scope and work.status in {"FAILED", "CANCELED", "SUCCEEDED"}, "pending")
            kind = re.sub("[^a-z]", "", (work.operation_type or "").lower())
            require(kind and kind not in {"launchinstance", "createinstance"}, "pending")


def require_plan_resources(clients, spec):
    net, compute = clients.network, clients.compute
    subnet = checked(net.get_subnet(spec["subnet"]))
    require(subnet.id == spec["subnet"] and subnet.compartment_id == spec["tenancy"]
            and subnet.lifecycle_state == "AVAILABLE" and subnet.availability_domain in (None, spec["domain"])
            and subnet.vcn_id and (not spec["public_ip"] or subnet.prohibit_public_ip_on_vnic is False), "network")
    if spec["nsg"]:
        nsg = checked(net.get_network_security_group(spec["nsg"]))
        require(nsg.id == spec["nsg"] and nsg.compartment_id == spec["tenancy"]
                and nsg.lifecycle_state == "AVAILABLE" and nsg.vcn_id == subnet.vcn_id, "network")
    image = checked(compute.get_image(spec["image"]))
    require(image.id == spec["image"] and image.compartment_id is None and image.lifecycle_state == "AVAILABLE"
            and image.listing_type in ("NONE", None) and image.operating_system in ("Canonical Ubuntu", "Oracle Linux")
            and "aarch64" in (image.display_name or "").lower(), "image")
    shapes = pages(compute.list_shapes, spec["tenancy"], availability_domain=spec["domain"], image_id=spec["image"])
    require(sum(x.shape == SHAPE for x in shapes) == 1, "image")


def require_unused(limits, usage, tenant, sdk, need_ram):
    for resource, need in (("core", 1), ("memory", need_ram)):
        data = checked(limits.get_resource_availability("compute", f"standard-a1-{resource}-regional-count", tenant))
        require(type(data.used) is int and data.used == 0 and type(data.available) is int
                and data.available >= need, "quota")
    now = dt.datetime.now(UTC)
    day = now.replace(hour=0, minute=0, second=0, microsecond=0)
    query = sdk.usage_api.models.RequestSummarizedUsagesDetails(
        tenant_id=tenant, time_usage_started=day.replace(day=1), time_usage_ended=day + dt.timedelta(days=1),
        granularity="DAILY", query_type="USAGE_ONLY", is_aggregate_by_time=True,
        group_by=["skuName", "skuPartNumber", "unit"])
    for row in pages(usage.request_summarized_usages, query):
        sku = row.sku_part_number
        name = (row.sku_name or "").lower()
        require(type(sku) is str and sku.strip() and name.strip(), "meter")
        if sku in ("B93297", "B93298") or "ampere" in name or re.search(r"\ba1\b", name):
            value = row.computed_quantity
            require(type(value) in (int, float) and math.isfinite(value) and value == 0, "meter")


def readiness(clients, spec, expires, sdk, need_ram):
    require_home(clients.identity, spec["tenancy"], spec["domain"])
    require_plan_resources(clients, spec)
    require_unused(clients.limits, clients.usage, spec["tenancy"], sdk, need_ram)
    require_empty(clients, spec)
    check_account(clients.subscriptions, spec["tenancy"], expires)


class Cloud:
    def __init__(self, sdk, cfg):
        require(cfg["region"] == REGION, "scope")
        options = dict(timeout=(5, 12), retry_strategy=sdk.retry.NoneRetryStrategy())

        def client(constructor, service="iaas", post_path=None):
            suffix = ".oraclecloud.com" if service == "iaas" else ".oci.oraclecloud.com"
            host = service + "." + REGION + suffix
            instance = constructor(cfg, service_endpoint="https://"+host, **options)
            return direct(instance, host, post_path=post_path)

        self.compute = client(sdk.core.ComputeClient)
        self.network = client(sdk.core.VirtualNetworkClient)
        self.block = client(sdk.core.BlockstorageClient)
        self.identity = client(sdk.identity.IdentityClient, "identity")
        self.usage = client(sdk.usage_api.UsageapiClient, "usageapi", "/20200107/usage")
        self.limits = client(sdk.limits.LimitsClient, "limits")
        self.work = client(sdk.work_requests.WorkRequestClient)
        self.subscriptions = client(sdk.tenant_manager_control_plane.SubscriptionClient, "organizations")
        # Only construct a write session after the durable one-shot reservation.
        self.launch_client = lambda: client(sdk.core.ComputeClient, post_path="/20160918/instances")
