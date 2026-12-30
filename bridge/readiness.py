"""Live authorization for one reviewed home-region A1. Monitoring has no write capability."""
import datetime as dt
import math
import re
import time

from grant import Hold, require, SHAPE, UTC, ad_identity, region_entry, ocid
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
        require(type(page) is str and re.fullmatch(r"[!-~]{1,4096}", page) and "," not in page and
                page not in tokens, "incomplete")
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


def sdk_region(sdk, region):
    key, count = region_entry(region)
    require(sdk.regions.REGION_REALMS.get(region) == "oc1" and
            sdk.regions.REGIONS_SHORT_NAMES.get(key.lower()) == region, "scope")
    return key, count


def home_record(identity, tenant, sdk):
    """Only the tenancy record and a complete, consistent subscription list can identify home."""
    current = checked(identity.get_tenancy(tenant))
    require(current.id == tenant and type(current.home_region_key) is str, "scope")
    names, keys, ready, homes = set(), set(), [], []
    for row in pages(identity.list_region_subscriptions, tenant):
        name, key = row.region_name, row.region_key
        require(type(row.is_home_region) is bool and type(name) is str and type(key) is str
                and re.fullmatch("[A-Z]{3}", key) and key not in keys and name not in names
                and sdk.regions.REGIONS_SHORT_NAMES.get(key.lower()) == name
                and sdk.regions.REGION_REALMS.get(name) == "oc1" and row.status == "READY", "scope")
        names.add(name)
        keys.add(key)
        ready.append(name)
        if row.is_home_region:
            require(key == current.home_region_key, "scope")
            homes.append(name)
    require(len(homes) == 1, "scope")
    return homes[0], sorted(ready)


def all_domains(ads, tenant, region):
    _, count = region_entry(region)
    require(len(ads) == count, "incomplete")
    numbers, prefixes = set(), set()
    for ad in ads:
        require(getattr(ad, "compartment_id", None) == tenant, "scope")
        prefix, number = ad_identity(region, ad.name)
        numbers.add(number)
        prefixes.add(prefix)
    require(len(prefixes) == 1 and numbers == set(range(1, count+1)), "incomplete")
    return tuple(sorted(ad.name for ad in ads))


def require_home(identity, spec, sdk):
    tenant, region = spec["tenancy"], spec["region"]
    sdk_region(sdk, region)
    home, _ = home_record(identity, tenant, sdk)
    require(region == home, "scope")
    names = all_domains(pages(identity.list_availability_domains, tenant), tenant, home)
    require(spec["domain"] in names, "scope")
    return names


def scopes(identity, tenant):
    subs = pages(identity.list_compartments, tenant, compartment_id_in_subtree=True, access_level="ANY")
    ids = {tenant}
    for comp in subs:
        if comp.lifecycle_state == "DELETED":
            continue
        require(comp.lifecycle_state == "ACTIVE" and ocid(comp.id, "compartment") and comp.id not in ids, "incomplete")
        ids.add(comp.id)
    return sorted(ids)


def require_empty(clients, spec, domains):
    # Scope intentionally conservative. Any existing compute, volume or unresolved work stops this feature.
    for scope in scopes(clients.identity, spec["tenancy"]):
        for row in pages(clients.compute.list_instances, scope):
            require(row.compartment_id == scope and row.lifecycle_state == "TERMINATED", "existing")
        # Compute and work requests are regional. Storage must cover every AD, even off-target.
        for ad in domains:
            for listing in (clients.block.list_boot_volumes, clients.block.list_volumes):
                for row in pages(listing, compartment_id=scope, availability_domain=ad):
                    require(row.compartment_id == scope and row.lifecycle_state == "TERMINATED", "existing")
                    require(row.availability_domain == ad, "scope")
        for work in pages(clients.work.list_work_requests, scope):
            require(work.compartment_id == scope and work.status in {"FAILED", "CANCELED", "SUCCEEDED"}, "pending")
            kind = re.sub("[^a-z]", "", (work.operation_type or "").lower())
            require(kind and kind not in {"launchinstance", "createinstance"}, "pending")


def require_plan_resources(clients, spec):
    net, compute = clients.network, clients.compute
    subnet = checked(net.get_subnet(spec["subnet"]))
    require(subnet.id == spec["subnet"] and subnet.compartment_id == spec["tenancy"]
            and subnet.lifecycle_state == "AVAILABLE" and subnet.availability_domain in (None, spec["domain"])
            and ocid(subnet.vcn_id, "vcn", spec["region"])
            and (not spec["public_ip"] or subnet.prohibit_public_ip_on_vnic is False), "network")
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


def zero(value):
    # Booleans are equal to integers in Python. Do not treat False as a numeric zero.
    return type(value) in (int, float) and math.isfinite(value) and value == 0


def require_zero_row(row, field, tenant):
    require(all(type(getattr(row, k, None)) is str and getattr(row, k).strip()
                for k in ("sku_name", "sku_part_number")), "meter")
    require(zero(getattr(row, field, None)), "meter")
    # Both queries can carry both dimensions. Do not let a zero total mask
    # nonzero usage, discounts or a second, conflicting amount on the same row.
    for key in ("computed_quantity", "computed_amount", "discount", "unit_price", "list_rate"):
        value = getattr(row, key, None)
        require(value is None or zero(value), "meter")
    # SDK 2.195.1 models the attributed/overage values as strings.
    for key in ("attributed_cost", "attributed_usage", "overage"):
        value = getattr(row, key, None)
        require(value is None or (type(value) is str and re.fullmatch(r"0(?:\.0+)?", value)), "meter")
    require(getattr(row, "is_forecast", None) is None or row.is_forecast is False, "meter")
    require(getattr(row, "overages_flag", None) in (None, "N") and
            getattr(row, "tenant_id", None) in (None, tenant), "meter")


def verify_limits(data):
    # Limits returns rounded counts. A simultaneous fractional reading must
    # corroborate the integer values, never expand the room for a launch.
    used, available = data.used, data.available
    require(all(type(n) is int and 0 <= n <= 2147483647 for n in (used, available)), "quota")
    for field, rounds, expected in (("fractional_usage", math.ceil, used),
                                    ("fractional_availability", math.floor, available)):
        value = getattr(data, field, None)
        if value is not None:
            require(type(value) in (int, float) and math.isfinite(value) and
                    value >= 0 and rounds(value) == expected, "quota")
    ceiling = getattr(data, "effective_quota_value", None)
    if ceiling is not None:
        precise = getattr(data, "fractional_availability", None)
        require(type(ceiling) in (int, float) and math.isfinite(ceiling) and
                ceiling >= (available if precise is None else precise), "quota")


def require_unused(limits, usage, tenant, sdk, need_ram):
    for resource, need in (("core", 1), ("memory", need_ram)):
        data = checked(limits.get_resource_availability("compute", f"standard-a1-{resource}-regional-count", tenant))
        verify_limits(data)
        require(data.used == 0 and data.available >= need, "quota")
    now = dt.datetime.now(UTC)
    day = now.replace(hour=0, minute=0, second=0, microsecond=0)
    # Historical totals can veto a grant but never replace the signed account and pricing evidence.
    for kind, field in (("USAGE_ONLY", "computed_quantity"), ("COST", "computed_amount")):
        query = sdk.usage_api.models.RequestSummarizedUsagesDetails(
            tenant_id=tenant, time_usage_started=day.replace(day=1), time_usage_ended=day + dt.timedelta(days=1),
            granularity="DAILY", query_type=kind, is_aggregate_by_time=False,
            group_by=["skuName", "skuPartNumber", "unit"])
        for row in pages(usage.request_summarized_usages, query):
            require_zero_row(row, field, tenant)


def readiness(clients, spec, expires, sdk, need_ram):
    domains = require_home(clients.identity, spec, sdk)
    require_plan_resources(clients, spec)
    require_unused(clients.limits, clients.usage, spec["tenancy"], sdk, need_ram)
    require_empty(clients, spec, domains)
    check_account(clients.subscriptions, spec["tenancy"], expires)
    return domains


class Cloud:
    def __init__(self, sdk, cfg):
        region = cfg["region"]
        sdk_region(sdk, region)
        options = dict(timeout=(5, 12), retry_strategy=sdk.retry.NoneRetryStrategy())

        def client(constructor, service="iaas", post_path=None):
            suffix = ".oraclecloud.com" if service == "iaas" else ".oci.oraclecloud.com"
            require(cfg["region"] == region, "scope")
            host = service + "." + region + suffix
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
