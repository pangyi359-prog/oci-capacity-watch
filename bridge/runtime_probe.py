"""Local packaging check. Do not look up an account or open a connection."""
import sys
import os

events = []


def offline(name, args):
    if name.startswith("socket.") or name in ("subprocess.Popen", "os.system") or (
        name == "open" and "/.oci/" in str(args[0]).replace("\\", "/").lower()
    ):
        events.append(name)
        raise RuntimeError("unexpected I/O")


sys.addaudithook(offline)
import platform
import socket

socket.has_ipv6 = False
socket.gethostname = lambda: "offline"
platform.node = lambda: "offline"
ver = ".".join(map(str, sys.getwindowsversion().platform_version))
platform._syscmd_ver = lambda *args, **kwargs: ("Windows", "", ver)
os.environ["OCI_PYTHON_SDK_NO_SERVICE_IMPORTS"] = "1"

import certifi
import cryptography
import oci
import oci.core
import oci.identity
import oci.retry
import oci.config
import ssl

base = os.path.dirname(sys.executable)
if (sys.version_info[:3] != (3, 12, 16) or sys.maxsize < 2**32
        or not sys.flags.isolated or not sys.flags.no_site or not sys.flags.dont_write_bytecode
        or any(os.path.commonpath((base, path)) != base for path in sys.path)
        or oci.__version__ != "2.195.1" or cryptography.__version__ != "50.0.2"
        or not oci.core.ComputeClient or not oci.identity.IdentityClient
        or not os.path.isfile(certifi.where())
        or not ssl.create_default_context(cafile=certifi.where()).get_ca_certs()
        or events):
    sys.exit(12)
print("OCW_LOCAL_OK")
