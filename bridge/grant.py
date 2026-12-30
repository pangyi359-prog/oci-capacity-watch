"""Offline, bounded A1 review statements. No user profile, signer or transport is opened here."""
import base64
import datetime as dt
import hashlib
import json
from pathlib import Path
import re
import time

UTC = dt.timezone.utc
SHAPE = "VM.Standard.A1.Flex"
TARGETS = [{"Shape": SHAPE, "Cpu": 1, "Ram": m} for m in (6, 2)]
CATALOG = "fd2a12b5d02d62819edb1775a09b32abbfdaba18488dfd8cb6d34b228589743e"
POLICY = {"product": "OCI Capacity Watch", "version": 2, "catalog": CATALOG, "targets": TARGETS,
          "count": 1, "capacity": "ON_DEMAND", "bootGB": 50, "vpuPerGB": 10, "newNetwork": False,
          "compartment": "ROOT", "currency": "USD", "monthly6": 0, "monthly2": 0,
          "plan": "Free Tier", "usesTrialCredits": False, "paidOveragePossible": False,
          "otherCreators": False, "pendingRequest": False, "alwaysFreeImage": True,
          "homeOnly": True, "verifiedNoPaidPlan": True, "zeroWithoutCredits": True,
          "costs": {k: 0 for k in ("compute", "image", "volume", "performance", "backup",
                                    "address", "network", "traffic", "recurring", "oneTime")},
          "monthlyOcpuHours": 1500, "monthlyGBHours": 9000, "combinedVolumeGB": 200}
EVIDENCE = ("account", "primary", "fallback", "history")
VERSION = b"OCI Capacity Watch / single home A1 / review v2\n"
MAX_AGE = 86400


class Hold(Exception):
    """All reasons are public codes. Never attach SDK exceptions or raw files."""


def require(value, reason="invalid"):
    if not value:
        raise Hold(reason)


def digest(value):
    return hashlib.sha256(value).hexdigest()


def canonical(obj):
    return json.dumps(obj, ensure_ascii=True, allow_nan=False, sort_keys=True, separators=(",", ":")).encode("ascii")


def unique(pairs):
    result = {}
    for k, v in pairs:
        require(k not in result)
        result[k] = v
    return result


def parse(raw):
    require(type(raw) is bytes and 0 < len(raw) <= 32768)
    return json.loads(raw.decode("utf-8-sig"), object_pairs_hook=unique)


def exact(obj, fields):
    require(type(obj) is dict and set(obj) == set(fields.split()))


def sha_text(s):
    return type(s) is str and re.fullmatch("[a-f0-9]{64}", s) is not None


def catalog():
    # Offline review and the desktop use the same fixed snapshot, never an OCI profile override.
    table = Path(__file__).resolve().with_name("home_regions.tsv").read_bytes()
    require(digest(table) == CATALOG, "dependency")
    return {r: (key, int(count), mode) for r, key, count, mode in
            (line.split("\t") for line in table.decode("ascii").splitlines())}


REGIONS = catalog()


def region_entry(region):
    require(type(region) is str and region in REGIONS, "scope")
    key, count, mode = REGIONS[region]
    require(mode == "review" and region != "ap-chuncheon-1", "scope")
    return key, count


def ad_identity(region, name):
    key, count = region_entry(region)
    require(type(name) is str and len(name) <= 84, "scope")
    match = re.fullmatch(r"([A-Za-z0-9]+):([A-Z0-9-]+)-AD-([1-9][0-9]?)", name)
    allowed = {region.upper(), key}
    if region == "us-ashburn-1":
        allowed.add("US-ASHBURN")
    require(match and match[2] in allowed and int(match[3]) <= count, "scope")
    return (match[1], match[2]), int(match[3])


def policy(spec):
    key, count = region_entry(spec["region"])
    return dict(POLICY, region=spec["region"], homeKey=key, domainCount=count)


def ocid(value, kind, region=None):
    if region is None:
        require(kind in ("tenancy", "user", "compartment"), "scope")
        area = ""
    else:
        key, _ = region_entry(region)
        area = "(?:" + re.escape(key.lower()) + "|" + re.escape(region) + ")"
    return (type(value) is str and len(value) < 255 and
            re.fullmatch(r"ocid1\." + kind + r"\.oc1\." + area + r"\.[a-z0-9]{16,}", value) is not None)


def check_spec(p):
    exact(p, "profile region domain fd tenancy user image subnet nsg public_ip name ssh_public_key")
    region = p["region"]
    ad_identity(region, p["domain"])
    require(re.fullmatch(r"[A-Za-z0-9_.-]{1,64}", p["profile"]), "scope")
    require(p["fd"] in ("", "FAULT-DOMAIN-1", "FAULT-DOMAIN-2", "FAULT-DOMAIN-3"), "scope")
    require(ocid(p["tenancy"], "tenancy") and ocid(p["user"], "user"), "scope")
    require(ocid(p["image"], "image", region) and ocid(p["subnet"], "subnet", region), "network")
    require(p["nsg"] == "" or ocid(p["nsg"], "networksecuritygroup", region), "network")
    require(type(p["public_ip"]) is bool and re.fullmatch("[a-zA-Z][a-zA-Z0-9-]{0,39}", p["name"]), "network")
    # No scripts, comments, SSH options or private credentials in instance metadata.
    key = p["ssh_public_key"]
    require(type(key) is str and re.fullmatch("ssh-ed25519 [A-Za-z0-9+/]{68}", key), "publickey")
    from cryptography.hazmat.primitives import serialization as ser
    from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PublicKey
    try:
        parsed = ser.load_ssh_public_key(key.encode("ascii"))
        require(isinstance(parsed, Ed25519PublicKey) and
                parsed.public_bytes(ser.Encoding.OpenSSH, ser.PublicFormat.OpenSSH) == key.encode("ascii"), "publickey")
    except (ValueError, TypeError):
        raise Hold("publickey") from None


def check_statement(d, now):
    exact(d, "id reviewed expires spec evidence policy")
    require(type(d["id"]) is str and re.fullmatch("[0-9a-f]{32}", d["id"]))
    start, end = d["reviewed"], d["expires"]
    require(type(start) is int and type(end) is int and start <= now < end and 0 < end-start <= MAX_AGE, "expired")
    require(dt.datetime.fromtimestamp(now, UTC).strftime("%Y-%m") ==
            dt.datetime.fromtimestamp(start, UTC).strftime("%Y-%m"), "expired")
    check_spec(d["spec"])
    require(canonical(d["policy"]) == canonical(policy(d["spec"])), "cost")
    e = d["evidence"]
    require(type(e) is dict and set(e) == set(EVIDENCE) and all(sha_text(v) for v in e.values())
            and len(set(e.values())) == 4, "cost")


def verify(raw, pinned, now=None):
    """The pin is entered separately. File contents alone can never enroll the issuer."""
    from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PublicKey
    try:
        item = parse(raw)
        exact(item, "statement signature issuer")
        key = base64.b64decode(item["issuer"], validate=True)
        require(sha_text(pinned) and len(key) == 32 and digest(key) == pinned, "reviewer")
        claim = item["statement"]
        Ed25519PublicKey.from_public_bytes(key).verify(
            base64.b64decode(item["signature"], validate=True), VERSION + canonical(claim))
        check_statement(claim, time.time() if now is None else now)
        return claim
    except Hold:
        raise
    except Exception:
        raise Hold("signature") from None


def load_ticket(path, pin, query, now=None):
    p = Path(path)
    require(p.is_absolute() and p.suffix.lower() == ".ocw" and not str(p).startswith(("\\\\", "//")), "file")
    require(not any(d.is_symlink() or d.is_junction() for d in [p, *p.parents]), "file")
    try:
        with p.open("rb") as stream:
            raw = stream.read(32769)
    except OSError:
        raise Hold("file") from None
    claim = verify(raw, pin, now)
    spec = claim["spec"]
    require(all(query[k] == spec[k] for k in ("profile", "region", "domain", "fd")) and
            canonical(query["targets"]) == canonical(TARGETS), "scope")
    return claim, digest(raw)
