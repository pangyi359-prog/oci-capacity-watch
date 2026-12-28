"""Optional one-shot operation. Only the separately armed direct session uses this process."""
import contextlib
import datetime as dt
import json
import os
from pathlib import Path
import re
import sys
import time
import uuid

# Siblings are held open and matched to the hashes embedded in the desktop executable.
if __name__ == "__main__":
    from types import ModuleType
    for _name in ("probe", "grant", "readiness"):
        _file = Path(__file__).resolve().with_name(_name + ".py")
        _mod = ModuleType(_name)
        _mod.__file__ = str(_file)
        sys.modules[_name] = _mod
        exec(compile(_file.read_bytes(), str(_file), "exec"), _mod.__dict__)
import probe
import grant
import readiness
from grant import Hold, require, digest, canonical


class Slot:
    """All profiles of this Windows user share one exclusive, non-expiring dispatch slot."""
    def __init__(self, directory):
        self.directory = Path(directory)
        self.marker = self.directory / "intent.json"
        self.receipt = self.directory / "receipt.json"

    def check(self):
        require(self.directory.is_absolute() and not str(self.directory).startswith(("\\\\", "//")), "storage")
        require(not any(d.is_symlink() or d.is_junction() for d in [self.directory, *self.directory.parents]), "storage")
        if self.directory.exists():
            require(not any(self.directory.iterdir()), "held")

    @staticmethod
    def once(path, record):
        data = canonical(record)
        try:
            with path.open("xb", buffering=0) as stream:
                require(stream.write(data) == len(data), "storage")
                os.fsync(stream.fileno())
            require(path.read_bytes() == data, "storage")
        except FileExistsError:
            raise Hold("held") from None
        except OSError:
            raise Hold("storage") from None

    def reserve(self, record):
        self.directory.mkdir(parents=True, exist_ok=True)
        self.check()
        self.once(self.marker, record)

    def acknowledge(self, record):
        self.once(self.receipt, record)


def select(report, spec):
    require(report["region"] == grant.REGION and report["domain"] == spec["domain"] and report["fd"] == spec["fd"]
            and (report["primary"], report["secondary"]) == tuple(map(probe.target_key, grant.TARGETS)), "scope")
    cap = report["capacity"]
    require(probe.request_id(cap.get("request_id")), "incomplete")
    states = []
    for role in ("FORMAL", "TEMP"):
        rows = cap["rows"].get(role)
        require(type(rows) is list and len(rows) == 1, "incomplete")
        row = rows[0]
        require("fault_domain" in row and row["fault_domain"] == (spec["fd"] or None), "scope")
        count = row.get("available_count")
        if row.get("status") == "AVAILABLE" and type(count) is int and 0 < count <= 2147483647:
            states.append(True)
        elif row.get("status") == "OUT_OF_HOST_CAPACITY" and (count is None or type(count) is int and count == 0):
            states.append(False)
        else:
            raise Hold("incomplete")
    return 6 if states[0] else 2 if states[1] else 0


def payload(models, spec, ram, ticket_id):
    require(type(ram) is int and ram in (6, 2), "scope")
    return models.LaunchInstanceDetails(
        availability_domain=spec["domain"], compartment_id=spec["tenancy"], display_name=spec["name"],
        shape=grant.SHAPE, fault_domain=spec["fd"] or None, capacity_reservation_id="",
        shape_config=models.LaunchInstanceShapeConfigDetails(ocpus=1, memory_in_gbs=ram),
        source_details=models.InstanceSourceViaImageDetails(image_id=spec["image"], boot_volume_size_in_gbs=50,
                                                            boot_volume_vpus_per_gb=10),
        create_vnic_details=models.CreateVnicDetails(subnet_id=spec["subnet"], assign_public_ip=spec["public_ip"],
                                                     nsg_ids=[spec["nsg"]] if spec["nsg"] else None),
        metadata={"ssh_authorized_keys":spec["ssh_public_key"]},
        instance_options=models.InstanceOptions(are_legacy_imds_endpoints_disabled=True),
        freeform_tags={"ocw-order":ticket_id})


def guarded_send(client, sdk, body, token, final_check):
    """Check the actual prepared HTTP request. Prevent redirects, SDK replays and adapter retries."""
    session = client.base_client.session
    expected = client.base_client.sanitize_for_serialization(body)
    original = session.send
    session.trust_env = False
    for adapter in session.adapters.values():
        adapter.max_retries = adapter.max_retries.new(total=0, connect=0, read=0, redirect=0, status=0)
    sent = False

    def send(request, **kwargs):
        nonlocal sent
        require(not sent, "held")
        require(request.method == "POST" and request.url == "https://iaas.ap-osaka-1.oraclecloud.com/20160918/instances"
                and request.headers.get("opc-retry-token") == token and not kwargs.get("proxies")
                and kwargs.get("verify", True) is True, "scope")
        actual = json.loads(request.body, object_pairs_hook=grant.unique)
        require(canonical(actual) == canonical(expected) and actual.get("capacityReservationId") == "", "scope")
        kwargs["allow_redirects"] = False
        sent = True
        final_check()
        return original(request, **kwargs)
    session.send = send
    response = client.launch_instance(body, opc_retry_token=token, retry_strategy=sdk.retry.NoneRetryStrategy())
    require(sent, "unknown")
    return response


def verified_receipt(receipt, spec, claim, ram, trigger, observed):
    """A reserved slot is terminal. Only a correlated response can add the accepted receipt."""
    rid = receipt.headers.get("opc-request-id")
    require(receipt.status in (200, 201, 202) and probe.request_id(rid), "unknown")
    require(digest(("report|" + rid).encode()) not in (trigger, observed), "unknown")
    obj = receipt.data
    require(grant.ocid(obj.id, "instance") and obj.compartment_id == spec["tenancy"]
            and obj.availability_domain == spec["domain"] and obj.shape == grant.SHAPE
            and obj.display_name == spec["name"] and (not spec["fd"] or obj.fault_domain == spec["fd"])
            and obj.lifecycle_state in ("PROVISIONING", "STARTING", "RUNNING")
            and type(obj.shape_config.ocpus) in (int, float) and obj.shape_config.ocpus == 1
            and type(obj.shape_config.memory_in_gbs) in (int, float) and obj.shape_config.memory_in_gbs == ram
            and obj.freeform_tags.get("ocw-order") == claim["id"], "unknown")
    # Image can be returned directly, under sourceDetails, or both. All supplied references must agree.
    source = getattr(obj, "source_details", None)
    image = getattr(obj, "image_id", None)
    if source is not None:
        require(source.source_type == "image" and source.image_id == spec["image"], "unknown")
    require((image is None and source is not None) or image == spec["image"], "unknown")
    return digest(obj.id.encode()), digest(rid.encode())


def binding(q, cfg, spec):
    require(cfg["region"] == grant.REGION == q["region"] and cfg["tenancy"] == spec["tenancy"]
            and cfg["user"] == spec["user"], "scope")


def dispatch(q, sdk, cfg, slot, authorize, *, client_factory=None, send=None):
    """The caller supplies the restricted SDK and the parent-process handshake, never user code."""
    probe.validate(q)
    require(q["operation"] in ("preflight", "attempt"), "invalid")
    claim, checksum = grant.load_ticket(q["permit"], q["pin"], q)
    spec = claim["spec"]
    binding(q, cfg, spec)
    attempt = q["operation"] == "attempt"
    if attempt:
        require(q["confirmed"] == checksum and grant.sha_text(q["trigger"]) and
                type(q["ram"]) is int and q["ram"] in (6, 2), "scope")
    else:
        require(q["confirmed"] == "" and q["trigger"] == "" and q["ram"] == 0, "invalid")
    slot.check()
    entry = time.time()
    elapsed = time.monotonic()
    clients = (client_factory or readiness.Cloud)(sdk, cfg)
    readiness.readiness(clients, spec, claim["expires"], sdk, q["ram"] or 2)
    grant.check_statement(claim, time.time())
    slot.check()
    if not attempt:
        return dict(state="ready", checksum=checksum, expires=claim["expires"], name=spec["name"],
                    public=spec["public_ip"], tenancy=digest(spec["tenancy"].encode())[:12],
                    plan=digest(canonical(spec)), login=digest(spec["ssh_public_key"].encode())[:12],
                    nsg=digest(spec["nsg"].encode())[:12] if spec["nsg"] else "",
                    subnet=digest(spec["subnet"].encode())[:12], image=digest(spec["image"].encode())[:12])

    # A positive row in the monitor is only a trigger. Make a new, separate live call after preflight.
    before = time.time()
    fresh = probe.report(dict(q, nonce=uuid.uuid4().hex), cfg, sdk)
    ram = select(fresh, spec)
    if ram == 0 or ram != q["ram"]:
        return dict(state="changed")
    cap = fresh["capacity"]
    req_hash = digest(("report|" + cap["request_id"]).encode())
    require(req_hash != q["trigger"], "stale")
    stamp = dt.datetime.fromisoformat(cap["generated_at"])
    require(stamp.tzinfo is not None, "stale")
    reported = stamp.timestamp()

    def freshness():
        now = time.time()
        require(0 <= now-entry <= 120 and abs((now-entry) - (time.monotonic()-elapsed)) <= 2
                and before-2 <= reported <= now and 0 <= now-reported <= 45, "stale")
        grant.check_statement(claim, now)
        return now

    def final_check():
        _, current = grant.load_ticket(q["permit"], q["pin"], q, freshness())
        require(current == checksum, "signature")
        require(authorize("confirm", q["nonce"], checksum, ram), "cancelled")
        # A paused parent or a clock change during either round-trip invalidates this observation.
        freshness()

    body = payload(sdk.core.models, spec, ram, claim["id"])
    # Retry token is deterministic per signed order, never stored or logged in plaintext.
    token = digest(("ocw-a1-v1/" + claim["id"] + "/" + spec["tenancy"]).encode())
    marker = dict(version=1, order=claim["id"], checksum=checksum, observed=req_hash,
                  at=int(time.time()), ram=ram, state="unknown")
    final_check()
    slot.reserve(marker)
    try:
        if send is None:
            receipt = guarded_send(clients.launch_client(), sdk, body, token, final_check)
        else:
            receipt = send(clients.compute, sdk, body, token, final_check)
        identity, request = verified_receipt(receipt, spec, claim, ram, q["trigger"], req_hash)
        slot.acknowledge(dict(version=1, marker=digest(canonical(marker)), state="accepted", at=int(time.time()),
                              instance=identity, request=request))
        return dict(state="accepted", ram=ram, resource=identity[:12])
    except Exception:
        return dict(state="unknown")


def run(q, authorize):
    # Reject unsigned or unrelated input before loading a real account or constructing any OCI client.
    require(sys.version_info[:2] == (3,12), "dependency")
    probe.validate(q)
    require(q["operation"] in ("preflight", "attempt"), "invalid")
    claim, checksum = grant.load_ticket(q["permit"], q["pin"], q)
    require(q["operation"] == "preflight" or q.get("confirmed") == checksum, "scope")
    store = Slot(Path(os.environ["LOCALAPPDATA"]) / "OCI Capacity Watch" / "once")
    store.check()
    import oci
    import oci.retry, oci.regions, oci.config, oci.core, oci.work_requests, oci.identity
    import oci.usage_api, oci.limits, oci.tenant_manager_control_plane
    require(oci.__version__ == probe.SDK_VERSION and oci.regions.REGION_REALMS.get(q["region"]) == "oc1", "dependency")
    try:
        cfg = probe.load_profile(q,Path.home())
        oci.config.validate_config(cfg)
    except Exception:
        raise Hold("configuration") from None
    binding(q, cfg, claim["spec"])
    try:
        return dispatch(q, oci, cfg, store, authorize)
    except oci.exceptions.ServiceError as exc:
        kind = {401:"auth", 403:"forbidden", 404:"scope", 429:"throttle"}.get(exc.status, "unverified")
        raise Hold(kind) from None


def main():
    pipe = sys.stdout
    nonce = ""
    step = 0

    def channel(stage, n, ticket, ram):
        nonlocal step
        step += 1
        if stage != "confirm" or step > 2:
            return False
        challenge = f"{n}:{step}:{ticket}:{ram}"
        print("READY " + challenge, file=pipe, flush=True)
        return sys.stdin.buffer.readline(200) == ("CONTINUE " + challenge + "\n").encode("ascii")
    try:
        with open(os.devnull, "w") as sink, contextlib.redirect_stdout(sink), contextlib.redirect_stderr(sink):
            q = grant.parse(sys.stdin.buffer.readline(8193))
            require(len(canonical(q)) <= 8192 and re.fullmatch("[a-f0-9]{32}",q["nonce"]), "invalid")
            nonce = q["nonce"]
            result = run(q, channel)
    except Hold as exc:
        result = dict(state=str(exc))
    except ImportError:
        result = dict(state="dependency")
    except Exception:
        result = dict(state="unverified")
    print(json.dumps(dict(result, version=1, nonce=nonce), ensure_ascii=True, allow_nan=False), flush=True)


if __name__ == "__main__":
    main()
