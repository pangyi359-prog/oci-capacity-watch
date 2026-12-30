"""One report, one SDK operation. No logs, credential material or raw responses on stdout."""
import configparser
import contextlib
import datetime as dt
from decimal import Decimal, InvalidOperation
import json
import math
import os
from pathlib import Path
import re
import socket
import sys
from urllib.parse import urlsplit

SDK_VERSION = "2.195.1"
socket.has_ipv6 = False  # Do not probe a loopback listener on SDK import.
os.environ["OCI_PYTHON_SDK_NO_SERVICE_IMPORTS"] = "1"
os.environ["OCI_HEADER_PARSING_ERROR_MAX_RETRIES"] = "0"


class Reject(Exception):
    """A short, fixed UI error code, never an exception message from the SDK."""


def require(value, code="invalid"):
    if not value:
        raise Reject(code)


def request_id(value):
    """One opaque HTTP identifier, never blank, repeated or folded header values."""
    return type(value) is str and re.fullmatch(r"[!-~]{1,300}", value) is not None and "," not in value


def report_family(value):
    """A conservative local replay key. Never use it to infer provider success."""
    if not request_id(value) or not re.fullmatch(r"[A-Za-z0-9_.:-]+(?:/[A-Za-z0-9_.:-]+)*", value):
        return None
    return value.split("/", 1)[0].lower()


def domain_matches(region, name, sdk=None):
    if type(name) is not str or len(name) > 84:
        return False
    match = re.fullmatch(r"[A-Za-z0-9]+:([A-Z0-9-]+)-AD-[1-9][0-9]?", name)
    if not match:
        return False
    if match[1] == region.upper() or region == "us-ashburn-1" and match[1] == "US-ASHBURN":
        return True
    # Legacy short AD names are still compared verbatim with OCI, not expanded into guessed IDs.
    return bool(re.fullmatch("[A-Z]{3}", match[1]) and
                (sdk is None or sdk.regions.REGIONS_SHORT_NAMES.get(match[1].lower()) == region))


def validate(q):
    require(type(q) is dict and q.get("version") == 1)
    require(re.fullmatch("[0-9a-f]{32}", q["nonce"]))
    require(re.fullmatch("[A-Za-z0-9_.-]{1,64}", q["profile"]), "configuration")
    region = q["region"]
    require(re.fullmatch("[a-z]{2}-[a-z0-9-]{2,30}-[1-9][0-9]?", region), "configuration")
    require(domain_matches(region, q["domain"]), "scope")
    require(q["fd"] in ("", "FAULT-DOMAIN-1", "FAULT-DOMAIN-2", "FAULT-DOMAIN-3"))
    targets = q["targets"]
    require(isinstance(targets, list) and len(targets) == 2)
    for t in targets:
        require(type(t) is dict and set(t) == {"Shape", "Cpu", "Ram"})
        require(len(t["Shape"]) <= 55 and re.fullmatch(r"VM\.Standard[0-9]*\.(?:[A-Za-z0-9-]+\.)?Flex", t["Shape"]))
        require(type(t["Cpu"]) is int and 1 <= t["Cpu"] <= 128)
        require(type(t["Ram"]) is int and 1 <= t["Ram"] <= 2048)
    require(targets[0] != targets[1])


def load_profile(q, home):
    # Only API key profiles in the user's standard local OCI configuration.
    f = home / ".oci" / "config"
    parser = configparser.ConfigParser(interpolation=None)
    with f.open(encoding="utf-8-sig") as stream:
        parser.read_file(stream)
    items = parser[q["profile"]]
    require(not any(items.get(k) for k in ("security_token_file", "pass_phrase", "key_content", "auth", "endpoint")), "configuration")
    cfg = {k: items[k] for k in ("region", "user", "tenancy", "fingerprint", "key_file")}
    require(cfg["region"] == q["region"], "scope")
    key = Path(cfg["key_file"]).expanduser()
    require(key.is_absolute() and not str(key).startswith(("\\\\", "//")), "configuration")
    cfg["key_file"] = str(key)
    return cfg


def target_key(target):
    return "{Shape}|{Cpu}|{Ram}".format(**target)


def project(q, cfg, response):
    data = response.data
    require(data.compartment_id == cfg["tenancy"] and data.availability_domain == q["domain"], "scope")
    report_time = data.time_created
    require(isinstance(report_time, dt.datetime) and report_time.utcoffset() is not None)
    ident = response.headers.get("opc-request-id")
    require(report_family(ident) is not None)
    require(isinstance(data.shape_availabilities, list) and len(data.shape_availabilities) <= 2)
    table = {"FORMAL": [], "TEMP": []}
    for row in data.shape_availabilities:
        c = row.instance_shape_config
        require(c is not None and type(c.ocpus) in (int, float) and type(c.memory_in_gbs) in (int, float))
        matches = [
            label for label, t in zip(table, q["targets"])
            if row.instance_shape == t["Shape"] and c.ocpus == t["Cpu"] and c.memory_in_gbs == t["Ram"]
        ]
        require(len(matches) == 1 and row.fault_domain == (q["fd"] or None), "scope")
        label = matches[0]
        require(not table[label])
        require(row.available_count is None or (type(row.available_count) is int and 0 <= row.available_count <= 2147483647))
        status = row.availability_status
        if status not in ("AVAILABLE", "OUT_OF_HOST_CAPACITY", "HARDWARE_NOT_SUPPORTED"):
            status = "UNKNOWN"
        table[label].append(dict(status=status, available_count=row.available_count, fault_domain=row.fault_domain))
    return dict(region=q["region"], domain=q["domain"], fd=q["fd"],
                primary=target_key(q["targets"][0]), secondary=target_key(q["targets"][1]),
                capacity=dict(generated_at=report_time.isoformat(), request_id=ident, rows=table))


def _unique(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, "incomplete")
        result[key] = value
    return result


def _wire_number(text):
    # Reject underflow, overflow and extra digits that disappear on the
    # round trip to the SDK's float (including a nonzero charge becoming 0).
    n = float(text)
    require(math.isfinite(n) and Decimal(str(n)) == Decimal(text), "incomplete")
    return n


def _fields(row, *, strings="", flags="", integers="", numbers=""):
    require(type(row) is dict, "incomplete")
    types = {key:allowed for names, allowed in (
        (strings, (str,)), (flags, (bool,)), (integers, (int,)), (numbers, (int, float))
    ) for key in names.split()}
    def normalized(key):
        return re.sub("[^a-z0-9]", "", key.lower())
    names = {normalized(key) for key in types}
    for key, value in row.items():
        if normalized(key) in names:
            require(key in types and (value is None or type(value) in types[key]), "incomplete")
            if value is not None and key in ("startDate", "endDate", "timeCreated"):
                require(re.fullmatch(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}"
                                     r"(?:\.[0-9]{1,6})?(?:Z|[+-][0-9]{2}:[0-9]{2})", value), "incomplete")
                dt.datetime.fromisoformat(value)


def _rows(items):
    # The SDK iterates arbitrary containers for list responses. Even {} can
    # otherwise be mistaken for proof that an inventory is empty.
    require(type(items) is list and all(type(x) is dict for x in items), "incomplete")
    return items


def check_wire(response, method, path):
    """Validate actual JSON before the pinned SDK can coerce scalar or list types.

    Only examine fields used for a decision, never metadata or arbitrary tag names.
    The model-level checks still enforce mandatory values and correlate the records.
    """
    if not 200 <= response.status_code < 300:
        return  # keep normal OCI service-error mapping
    try:
        payload = response.content
        require(type(payload) is bytes, "incomplete")
        data = json.loads(payload.decode("utf-8"), object_pairs_hook=_unique,
                          parse_float=_wire_number, parse_constant=_wire_number)
    except (ValueError, OverflowError, InvalidOperation, RecursionError):
        raise Reject("incomplete") from None
    parts = path.split("/")
    op = parts[-2] if parts[-1].startswith("ocid1.") else parts[-1]
    common = "id compartmentId availabilityDomain lifecycleState "
    if method == "GET" and op in ("availabilityDomains", "regionSubscriptions", "shapes",
                                  "compartments", "instances", "bootVolumes", "volumes", "workRequests"):
        for row in _rows(data):
            _fields(row, strings=common+"name shape regionName regionKey status operationType",
                    flags="isHomeRegion")
        return
    require(type(data) is dict, "incomplete")
    if op in ("subscriptions", "assignedSubscriptions"):
        for row in _rows(data.get("items")):
            _fields(row, strings=common+"entityVersion serviceName classicSubscriptionId startDate endDate paymentModel",
                    flags="isClassicSubscription")
    elif op == "usage":
        for row in _rows(data.get("items")):
            _fields(row, strings="skuName skuPartNumber attributedCost attributedUsage overage overagesFlag tenantId",
                    flags="isForecast", numbers="computedAmount computedQuantity unitPrice listRate discount")
    elif op == "resourceAvailability":
        _fields(data, integers="used available", numbers="fractionalUsage fractionalAvailability effectiveQuotaValue")
    elif op == "computeCapacityReports":
        _fields(data, strings=common+"timeCreated")
        for row in _rows(data.get("shapeAvailabilities")):
            _fields(row, strings="instanceShape faultDomain availabilityStatus", integers="availableCount")
            _fields(row.get("instanceShapeConfig"), numbers="ocpus memoryInGBs")
    elif op == "instances" and method == "POST":
        _fields(data, strings=common+"shape displayName faultDomain imageId")
        _fields(data.get("shapeConfig"), numbers="ocpus memoryInGBs")
        _fields(data.get("freeformTags"), strings="ocw-order")
        if data.get("sourceDetails") is not None:
            _fields(data["sourceDetails"], strings="sourceType imageId",
                    integers="bootVolumeSizeInGBs bootVolumeVpusPerGB")
    else:
        require(op in ("tenancies", "subnets", "networkSecurityGroups", "images"), "incomplete")
        _fields(data, strings=common+"homeRegionKey vcnId displayName operatingSystem listingType",
                flags="prohibitPublicIpOnVnic")


def direct(client, host, *, post_path=None):
    """One regional HTTPS origin. GET only unless one specific POST path is selected."""
    session = client.base_client.session
    session.trust_env = False
    session.proxies = {}
    session.verify = True
    transport = session.send

    def send(request, **options):
        uri = urlsplit(request.url)
        require(uri.scheme == "https" and uri.netloc == host and not uri.fragment
                and session.trust_env is False and not session.proxies and not options.get("proxies")
                and session.verify is True and options.get("verify", True) is True, "scope")
        if post_path is None:
            require(request.method == "GET" and not request.body, "scope")
        else:
            require(request.method == "POST" and uri.path == post_path, "scope")
        options["allow_redirects"] = False
        response = transport(request, **options)
        require(not 300 <= response.status_code < 400, "scope")
        check_wire(response, request.method, uri.path)
        return response

    session.send = send
    return client


def report(q, cfg, sdk):
    require(sdk.regions.REGION_REALMS.get(q["region"]) == "oc1", "configuration")
    require(cfg.get("region") == q["region"] and domain_matches(q["region"], q["domain"], sdk), "scope")
    no_retry = sdk.retry.NoneRetryStrategy()
    # Endpoint selection is tied to a registered commercial region, never a URL from user data.
    host = "iaas." + q["region"] + ".oraclecloud.com"
    client = sdk.core.ComputeClient(cfg, timeout=(5, 15), retry_strategy=no_retry, service_endpoint="https://"+host)
    direct(client, host, post_path="/20160918/computeCapacityReports")
    m = sdk.core.models
    shapes = [
        m.CreateCapacityReportShapeAvailabilityDetails(
            instance_shape=t["Shape"], fault_domain=q["fd"] or None,
            instance_shape_config=m.CapacityReportInstanceShapeConfig(ocpus=t["Cpu"], memory_in_gbs=t["Ram"]))
        for t in q["targets"]
    ]
    body = m.CreateComputeCapacityReportDetails(compartment_id=cfg["tenancy"],
                                                availability_domain=q["domain"], shape_availabilities=shapes)
    response = client.create_compute_capacity_report(body, retry_strategy=no_retry, opc_request_id=q["nonce"])
    return project(q, cfg, response)


def service_error(exc):
    code = {401: "auth", 403: "forbidden", 404: "scope", 408: "timeout",
            429: "throttle", 504: "timeout", 400: "configuration"}.get(exc.status, "service")
    if exc.status in (401, 403, 404, 400):
        return dict(error=code, retry_after=0)
    # Missing guidance leaves the regular backoff in charge. An explicit but
    # ambiguous wait suspends this direct session instead of shortening the wait.
    try:
        raw = getattr(exc, "headers", None)
        found = [] if raw is None else [v for k,v in raw.items() if k.lower()=="retry-after"]
        if not found:
            return dict(error=code, retry_after=0)
        if len(found)!=1 or type(found[0]) is not str or len(found[0])>96:
            return dict(error="invalid")
        wait=found[0].strip(" \t")
        if re.fullmatch(r"[0-9]{1,10}",wait):
            seconds=int(wait)
        else:
            from email.utils import parsedate_to_datetime, format_datetime
            target=parsedate_to_datetime(wait)
            if target.tzinfo is None or format_datetime(target,usegmt=True)!=wait:
                return dict(error="invalid")
            seconds=max(0,math.ceil((target-dt.datetime.now(dt.timezone.utc)).total_seconds()))
        if seconds>2147483647:
            return dict(error="invalid")
        return dict(error=code, retry_after=seconds)
    except (ValueError, TypeError, AttributeError, IndexError, OverflowError, OSError):
        return dict(error="invalid")


def execute(q):
    validate(q)
    require(sys.version_info[:2] == (3, 12), "dependency")
    try:
        import oci
        import oci.core
        import oci.regions
        import oci.retry
        import oci.config
        require(oci.__version__ == SDK_VERSION, "dependency")
    except ImportError:
        raise Reject("dependency") from None
    try:
        cfg = load_profile(q, Path.home())
        oci.config.validate_config(cfg)
    except Reject:
        raise
    except Exception:
        raise Reject("configuration") from None
    try:
        return report(q, cfg, oci)
    except oci.exceptions.ServiceError as exc:
        return service_error(exc)
    except oci.exceptions.ConnectTimeout:
        return dict(error="timeout")
    except oci.exceptions.RequestException as exc:
        causes = [exc, exc.__cause__, exc.__context__, *exc.args]
        return dict(error="timeout" if any("timeout" in type(x).__name__.lower() for x in causes) else "connection")
    except (OSError, ValueError, oci.exceptions.InvalidKeyFilePath, oci.exceptions.InvalidPrivateKey):
        return dict(error="configuration")


def main():
    nonce = ""
    try:
        with open(os.devnull, "w") as sink, contextlib.redirect_stdout(sink), contextlib.redirect_stderr(sink):
            query = json.loads(sys.stdin.buffer.read(8193).decode("utf-8"))
            if type(query) is dict and re.fullmatch("[0-9a-f]{32}", str(query.get("nonce", ""))):
                nonce = query["nonce"]
            result = execute(query)
    except Reject as exc:
        result = dict(error=exc.args[0])
    except Exception:
        result = dict(error="invalid")
    print(json.dumps(dict(result, version=1, nonce=nonce), ensure_ascii=True, allow_nan=False))


if __name__ == "__main__":
    main()
