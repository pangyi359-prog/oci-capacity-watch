"""Interactive discovery only. No capacity, billing write, order or local storage API."""
import contextlib
import datetime as dt
import json
import os
from pathlib import Path
import re
import socket
import sys
import time
from urllib.parse import urlsplit

# Avoid urllib3's optional loopback capability probe. This worker needs no listeners.
socket.has_ipv6 = False
os.environ["OCI_PYTHON_SDK_NO_SERVICE_IMPORTS"] = "1"
os.environ["OCI_HEADER_PARSING_ERROR_MAX_RETRIES"] = "0"

if __name__ == "__main__":
    from types import ModuleType
    for _name in ("probe", "grant", "readiness"):
        _path = Path(__file__).resolve().with_name(_name + ".py")
        _module = ModuleType(_name)
        _module.__file__ = str(_path)
        sys.modules[_name] = _module
        exec(compile(_path.read_bytes(), str(_path), "exec"), _module.__dict__)

import probe
import grant
import readiness

ERRORS = {"configuration", "dependency", "auth", "scope", "forbidden", "timeout", "throttle",
          "connection", "incomplete", "service", "invalid"}


def require(valid, code="incomplete"):
    if not valid:
        raise probe.Reject(code)


def validate(q):
    require(type(q) is dict and set(q) == {"version", "nonce", "region", "profile", "kind"}, "invalid")
    require(type(q["version"]) is int and q["version"] == 1 and q["kind"] in ("domains", "home"), "invalid")
    require(type(q["nonce"]) is str and re.fullmatch("[a-f0-9]{32}", q["nonce"]), "invalid")
    require(type(q["profile"]) is str and re.fullmatch("[a-zA-Z0-9_.-]{1,64}", q["profile"]), "configuration")
    require(type(q["region"]) is str and re.fullmatch("[a-z]{2}-[a-z0-9-]{2,30}-[1-9][0-9]?", q["region"]),
            "configuration")


def guarded(client, host, paths):
    """One client per origin. Check the prepared HTTP request too. Never follow redirects."""
    session = client.base_client.session
    session.trust_env = False
    send = session.send

    def only_get(request, **kw):
        url = urlsplit(request.url)
        require(request.method == "GET" and not request.body and url.scheme == "https"
                and url.netloc == host and url.path in paths and not url.fragment
                and kw.get("verify", True) is True and not kw.get("proxies") and not session.trust_env, "scope")
        kw["allow_redirects"] = False
        result = send(request, **kw)
        require(not 300 <= result.status_code < 400, "scope")
        probe.check_wire(result, request.method, url.path)
        return result

    session.send = only_get
    return client


def error(exc):
    if isinstance(exc, probe.Reject) and str(exc) in ERRORS:
        return str(exc)
    if isinstance(exc, grant.Hold):
        return "incomplete"
    status = getattr(exc, "status", None)
    if type(status) is int:
        return {401: "auth", 403: "forbidden", 404: "scope", 408: "timeout", 429: "throttle",
                504: "timeout"}.get(status, "service")
    if isinstance(exc, TimeoutError) or "timeout" in type(exc).__name__.lower():
        return "timeout"
    return "connection" if isinstance(exc, OSError) else "incomplete"


def subscription(client, tenant):
    owned = readiness.pages(client.list_subscriptions, compartment_id=tenant)
    assigned = readiness.pages(client.list_assigned_subscriptions, compartment_id=tenant)
    if len(owned) != 1 or len(assigned) != 1:
        return "count"
    owner, assignment = owned[0], assigned[0]
    pair = (owner, assignment)
    if any(getattr(s, "entity_version", None) != "V1" or getattr(s, "lifecycle_state", None) != "ACTIVE"
           or getattr(s, "service_name", None) != "CLOUDCM" for s in pair):
        return "unsupported"
    if getattr(owner, "payment_model", None) != "FREE_TRIAL":
        return "payment"
    if any(getattr(s, "compartment_id", None) != tenant or
           not all(type(getattr(s, k, None)) is str and getattr(s, k).strip()
                   for k in ("id", "classic_subscription_id")) for s in pair) or (
            owner.classic_subscription_id != assignment.classic_subscription_id):
        return "mismatch"
    classic = all(getattr(s, "is_classic_subscription", None) is True for s in pair)
    now = dt.datetime.now(dt.timezone.utc)
    dates = all(isinstance(getattr(s, name, None), dt.datetime) and getattr(s, name).utcoffset() is not None
                for s in pair for name in ("start_date", "end_date"))
    period = dates and owner.start_date == assignment.start_date and owner.end_date == assignment.end_date \
        and owner.start_date <= now < owner.end_date
    if not classic:
        return "classic" if period else "classic_term"
    if not period:
        return "term"
    # No order deadline exists here. A real review must cover the grant's full lifetime.
    for record in pair:
        readiness.ordered_subscription(record, time.time(), time.time() + 1)
    return "fields"


def check(q, cfg, sdk):
    validate(q)
    region = q["region"]
    tenant = cfg["tenancy"]
    require(region == cfg["region"] and sdk.regions.REGION_REALMS.get(region) == "oc1", "scope")
    require(type(tenant) is str and re.fullmatch(r"ocid1\.tenancy\.oc1\.\.[A-Za-z0-9]{10,160}", tenant), "scope")
    paths = {
        "identity": {"/20160918/availabilityDomains"},
        "organizations": {"/20230401/subscriptions", "/20230401/assignedSubscriptions"},
        "limits": {f"/20190729/services/compute/limits/standard-a1-{key}-regional-count/resourceAvailability"
                   for key in ("memory", "core")}
    }
    if q["kind"] == "home":
        path = "/20160918/tenancies/" + tenant
        paths["identity"].update((path, path + "/regionSubscriptions"))

    def make(service, constructor):
        host = service + "." + region + ".oci.oraclecloud.com"
        client = constructor(cfg, service_endpoint="https://" + host, timeout=(5, 10),
                             retry_strategy=sdk.retry.NoneRetryStrategy())
        return guarded(client, host, paths[service])

    identity = make("identity", sdk.identity.IdentityClient)
    ads = readiness.pages(identity.list_availability_domains, tenant)
    names = [getattr(row, "name", None) for row in ads]
    require(1 <= len(names) <= 16 and all(probe.domain_matches(region, x, sdk) for x in names)
            and len(set(x.upper() for x in names)) == len(names))
    require(all(getattr(row, "compartment_id", None) in (None, tenant) for row in ads), "scope")
    data = dict(domains=sorted(names), home="skip", subscription="skip", quota="skip", cores=-1, memory=-1)
    if q["kind"] == "domains":
        return data
    data.update(home_region="", subscribed=[])
    step = "home"
    try:
        home, ready = readiness.home_record(identity, tenant, sdk)
        require(region in ready, "scope")
        if home != region:
            data.update(home_region=home, subscribed=ready)
            data[step] = "outside"
            return data
        if home not in grant.REGIONS or grant.REGIONS[home][2] != "review":
            data.update(home_region=home, subscribed=ready)
            data[step] = "monitor"
            return data
        readiness.sdk_region(sdk, region)
        readiness.all_domains(ads, tenant, region)
        data.update(home_region=home, subscribed=ready)
        data[step] = "match"
        step = "subscription"
        try:
            subs = make("organizations", sdk.tenant_manager_control_plane.SubscriptionClient)
            data[step] = subscription(subs, tenant)
        except Exception as exc:
            data[step] = error(exc)
            if data[step] != "forbidden":
                return data
        step = "quota"
        limits = make("limits", sdk.limits.LimitsClient)
        rows = [readiness.checked(limits.get_resource_availability(
            "compute", "standard-a1-" + key + "-regional-count", tenant)) for key in ("core", "memory")]
        for row in rows:
            readiness.verify_limits(row)
        data.update(cores=rows[0].available, memory=rows[1].available,
                    quota="used" if any(row.used for row in rows) else "measured")
    except Exception as exc:
        data[step] = "scope" if isinstance(exc, grant.Hold) and str(exc) == "scope" else error(exc)
    return data


def execute(q):
    validate(q)
    require(sys.version_info[:2] == (3, 12) and sys.maxsize > 2**32, "dependency")
    try:
        import oci, oci.config, oci.identity, oci.regions, oci.retry
        if q["kind"] == "home":
            import oci.tenant_manager_control_plane, oci.limits
        require(oci.__version__ == probe.SDK_VERSION, "dependency")
    except ImportError:
        raise probe.Reject("dependency") from None
    try:
        cfg = probe.load_profile(q, Path.home())
        oci.config.validate_config(cfg)
    except probe.Reject:
        raise
    except Exception:
        raise probe.Reject("configuration") from None
    return check(q, cfg, oci)


def response(q, run=execute):
    result = {"version": 1}
    try:
        validate(q)
        for field in ("nonce", "region", "kind"):
            result[field] = q[field]
        result.update(run(q))
        result["status"] = "read"
    except Exception as exc:
        result["status"] = error(exc)
    return result


def main():
    with open(os.devnull, "w") as sink, contextlib.redirect_stdout(sink), contextlib.redirect_stderr(sink):
        try:
            raw = sys.stdin.buffer.read(4097)
            if len(raw) > 4096:
                return 2
            q = json.loads(raw.decode("utf-8"), object_pairs_hook=grant.unique)
            result = response(q)
        except Exception:
            return 2
    sys.stdout.write(json.dumps(result, ensure_ascii=True, separators=(",", ":")) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
