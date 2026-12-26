"""Run from test.cmd in two separate processes. No user profile, SDK, cloud or desktop calls."""
import os
from pathlib import Path
import re
import sys
import tempfile


def guard(event, args):
    if event.startswith("socket.") or event in {"subprocess.Popen", "os.system"}:
        os._exit(81)
    if event == "open" and type(args[0]) is str and "/.oci/" in args[0].lower().replace("\\", "/"):
        os._exit(82)


sys.addaudithook(guard)
sys.path.insert(0, str(Path(__file__).resolve().parents[1]/"bridge"))
from one_shot import Slot
from grant import Hold, canonical


def main():
    case, action = sys.argv[1:]
    if not re.fullmatch("ocw-reopen-[0-9a-f]{32}", case):
        raise RuntimeError("invalid case")
    base = Path(tempfile.gettempdir()).resolve() / (case + "-slot")
    record = {"state":"unknown", "id":case, "fixture":True}
    slot = Slot(base / "once")
    if action == "crash":
        base.mkdir()
        slot.reserve(record)
        if slot.marker.read_bytes() != canonical(record):
            raise RuntimeError("no durable intent")
        print("PASS  dispatch intent precedes abrupt process exit", flush=True)
        os._exit(23)
    if action != "reopen":
        raise RuntimeError("invalid phase")
    if base.is_symlink() or base.is_junction() or slot.directory.is_symlink() or slot.directory.is_junction():
        raise RuntimeError("unexpected path")
    if slot.marker.read_bytes() != canonical(record) or slot.receipt.exists():
        raise RuntimeError("invalid fixture")
    print("PASS  unknown dispatch recovered without receipt")
    try:
        slot.reserve({"id":"second"})
    except Hold as exc:
        if str(exc) != "held" or slot.marker.read_bytes() != canonical(record):
            raise
        print("PASS  new process denied second dispatch")
    else:
        raise RuntimeError("duplicate reservation")
    # Only remove this synthetic, byte-verified fixture under the test temporary directory.
    slot.marker.unlink()
    slot.directory.rmdir()
    base.rmdir()


if __name__ == "__main__":
    main()
