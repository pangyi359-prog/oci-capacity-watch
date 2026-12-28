"""One report, one SDK operation. No logs, credential material or raw responses on stdout."""
import configparser
import contextlib
import datetime as dt
import json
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


def validate(q):
    require(type(q) is dict and q.get("version") == 1)
    require(re.fullmatch("[0-9a-f]{32}", q["nonce"]))
    require(re.fullmatch("[A-Za-z0-9_.-]{1,64}", q["profile"]), "configuration")
    region = q["region"]
    require(re.fullmatch("[a-z]{2}-[a-z0-9-]{2,30}-[1-9][0-9]?", region), "configuration")
    require(re.fullmatch("[A-Za-z0-9]+:" + re.escape(region.upper()) + "-AD-[1-9][0-9]?", q["domain"]), "scope")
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
    require(request_id(ident))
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
        return response

    session.send = send
    return client


def report(q, cfg, sdk):
    require(sdk.regions.REGION_REALMS.get(q["region"]) == "oc1", "configuration")
    require(cfg.get("region") == q["region"], "scope")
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
    headers = getattr(exc, "headers", None) or {}
    wait = str(headers.get("retry-after", headers.get("Retry-After", "")))
    if re.fullmatch(r"[0-9]{1,9}", wait):
        seconds = int(wait)
    else:
        try:
            from email.utils import parsedate_to_datetime
            seconds = max(0, int((parsedate_to_datetime(wait) - dt.datetime.now(dt.timezone.utc)).total_seconds()) + 1)
        except (ValueError, TypeError, OverflowError):
            seconds = 0
    return dict(error=code, retry_after=min(2147483647, seconds))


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
