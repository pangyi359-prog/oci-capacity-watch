"""Two isolated processes, one Windows profile fixture, two synthetic home regions.

No real profiles, sockets, commands or external workers. The only children allowed
are isolated copies of this exact check, using the test interpreter.
"""
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
from unittest.mock import patch

cases = {"ap-tokyo-1": 6, "ap-singapore-1": 2}
script = Path(__file__).resolve()
allowed = []
events = []


def guard(event, args):
    if event == "subprocess.Popen" and allowed and args[0] == sys.executable and args[1] == allowed[0]:
        allowed.pop(0)
        return
    if (event.startswith("socket.") or event in {"os.system","subprocess.Popen"} or
            event == "open" and "/.oci/" in str(args[0]).replace("\\", "/").lower()):
        events.append(event)
        raise RuntimeError("offline")


sys.addaudithook(guard)


def child(directory, name, region, scenario):
    if (not re.fullmatch("ocw-race-[a-z0-9_]{8,16}", name) or
            directory != Path(tempfile.gettempdir()).resolve()/name or
            region not in cases or scenario not in {"normal", "lost"}):
        raise ValueError("unexpected test case")
    sys.path.insert(0, str(script.parent))
    import HomeRegion as lab
    fixture = lab.HomeRegion()
    fixture.setUp()
    try:
        transport = fixture.account(region, cases[region])
        transport.lost = scenario == "lost"
        def authorize(*args):
            fixture.f.approve(*args)
            if fixture.f.checks == 1:
                with (directory/region).open("xb"):
                    pass
                deadline = time.monotonic()+60
                while not all((directory/r).is_file() for r in cases):
                    if time.monotonic() >= deadline:
                        raise TimeoutError("no concurrent worker")
                    time.sleep(.02)
            return True
        with patch.dict(os.environ, {"LOCALAPPDATA":str(directory)}):
            try:
                outcome = fixture.call(authorize=authorize)["state"]
            except lab.grant.Hold as exc:
                if str(exc) != "held":
                    raise
                outcome = "held"
        print(json.dumps([region,outcome,len(transport.launch),fixture.f.checks,events+lab.fx.attempts]))
    finally:
        fixture.doCleanups()


def exercise(scenario):
    with tempfile.TemporaryDirectory(prefix="ocw-race-") as tmp:
        target = Path(tmp).resolve()
        workers = []
        env = {k:v for k,v in os.environ.items() if k.upper() in {
            "SYSTEMROOT","WINDIR","TEMP","TMP","PROGRAMFILES","PROGRAMDATA"}}
        for k in ("HOME","USERPROFILE","APPDATA","LOCALAPPDATA"):
            env[k] = str(target)
        for region in cases:
            cmd = [sys.executable,"-I","-B","-X","utf8",str(script),target.name,region,scenario]
            allowed.append(subprocess.list2cmdline(cmd) if os.name=="nt" else cmd)
            workers.append(subprocess.Popen(cmd, executable=sys.executable, env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                            creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0)))
        evidence = {}
        for proc in workers:
            raw, err = proc.communicate(timeout=120)
            if proc.returncode or err:
                raise RuntimeError("race worker failed: "+err.decode("utf8","replace")[-1200:])
            region, state, calls, handshakes, denied = json.loads(raw)
            if denied or region in evidence or region not in cases:
                raise RuntimeError("unexpected race evidence")
            evidence[region] = (state, calls, handshakes)
        slot = target/"OCI Capacity Watch"/"once"
        marker = json.loads((slot/"intent.json").read_bytes())
        receipt = slot/"receipt.json"
        winner = marker["home"]
        required = ("accepted" if scenario=="normal" else "unknown",1,2)
        if (events or allowed or len(evidence)!=2 or evidence[winner]!=required or
                ("held",0,1) not in evidence.values() or marker["ram"]!=cases[winner] or
                receipt.exists() != (scenario=="normal")):
            raise RuntimeError("expected exactly one submission and a terminal slot")
        print("RACE",scenario,json.dumps(evidence,sort_keys=True),"guard",events)
        print("PASS  concurrent home reservations issue one synthetic POST "+scenario)


if __name__ == "__main__":
    if len(sys.argv)==4:
        child(Path(tempfile.gettempdir()).resolve()/sys.argv[1], *sys.argv[1:])
    elif len(sys.argv)==1:
        exercise("normal")
        exercise("lost")
    else:
        raise SystemExit(2)
