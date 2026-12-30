"""No credentials, socket creation, cloud accounts or subprocesses. SDK 2.195.1 required."""
import sys
import json
from pathlib import Path
from types import SimpleNamespace as NS
from contextlib import ExitStack
from unittest.mock import patch
import platform
import socket
import unittest
from urllib.parse import urlsplit

attempts = []
root = Path(__file__).resolve().parents[1]


def offline(event, args):
    if event.startswith("socket.") or event in {"subprocess.Popen", "os.system"}:
        attempts.append(event)
        raise RuntimeError("offline")
    if event == "open" and "/.oci/" in str(args[0]).replace("\\", "/").lower():
        attempts.append("profile")
        raise RuntimeError("unexpected profile access")


sys.addaudithook(offline)
socket.has_ipv6 = False
socket.gethostname = lambda: "offline"
if sys.platform == "win32":
    release = ".".join(map(str, sys.getwindowsversion().platform_version))
    platform._syscmd_ver = lambda *a, **kw: ("Windows", "", release)
    platform.node = lambda: "offline"

sys.path[:0] = [str(root / "bridge"), str(root / "tests")]
import diagnose as d
import Loopback
import oci, oci.regions, oci.retry


def ocid(name):
    return "ocid1." + name + ".oc1.." + "x" * 32


class Answers(Loopback.LocalResponses):
    def __init__(self, spec):
        super().__init__(spec)
        self.urls = []
        self.change = lambda op, obj, resp: obj

    def handle(self, req, **kw):
        if (req.method != "GET" or req.body or kw.get("allow_redirects") is not False
                or not kw.get("verify", True) or kw.get("proxies")):
            raise AssertionError("transport contract")
        self.urls.append(req.url)
        r = super().handle(req, **kw)
        value = self.change(self.log[-1][1], json.loads(r.content), r)
        r._content = json.dumps(value).encode("ascii")
        return r


class Discovery(unittest.TestCase):
    def setUp(self):
        self.q = dict(kind="home", version=1, region="ap-osaka-1", nonce="c" * 32, profile="SAFE_PROFILE")
        self.cfg = dict(region=self.q["region"], user=ocid("user"), tenancy=ocid("tenancy"),
                        key_file=str(Path(__file__)), fingerprint=":".join(["00"] * 16))
        self.domain = "TEST:AP-OSAKA-1-AD-1"
        self.local = Answers(dict(self.cfg, domain=self.domain))
        self.stack = ExitStack()
        self.addCleanup(self.stack.close)
        self.local.install(self.stack)

    def read(self, **extra):
        q = dict(self.q, **extra)
        data = d.response(q, lambda req: d.check(req, self.cfg, oci))
        text = json.dumps(data)
        for marker in ("ocid1.", "SAFE_PROFILE", "PRIVATE_DATA", "example", "fixture-", str(Path(__file__).name)):
            self.assertNotIn(marker, text)
        return data

    def tearDown(self):
        self.assertEqual(attempts, [])
        self.assertFalse(self.local.launch)
        self.assertTrue(all(method == "GET" for method, _ in self.local.log))

    def edit_sub(self, **fields):
        def change(op, obj, response):
            if op == "subscriptions":
                obj["items"][0].update(fields)
            return obj
        self.local.change = change

    def test_sdk_exact_read_set(self):
        self.assertEqual(oci.__version__, d.probe.SDK_VERSION)
        v = self.read()
        self.assertEqual([v.get(k) for k in ("status","domains","home","subscription","quota","cores","memory")],
                         ["read",[self.domain],"match","fields","measured",12,12])
        self.assertEqual([op for _,op in self.local.log], ["availabilityDomains","tenancies","regionSubscriptions",
                         "subscriptions","assignedSubscriptions","resourceAvailability","resourceAvailability"])
        self.assertEqual([urlsplit(x).hostname.split(".")[0] for x in self.local.urls],
                         ["identity"]*3+["organizations"]*2+["limits"]*2)

    def test_discovery_has_no_secondary_permissions(self):
        v = self.read(kind="domains")
        self.assertEqual(v["domains"], [self.domain])
        self.assertEqual((v["quota"],v["subscription"],v["home"]), ("skip",)*3)
        self.assertEqual(self.local.log, [("GET", "availabilityDomains")])

    def test_validation_rejects_other_kinds_and_extra_parameters(self):
        for q in (dict(kind="attempt"),dict(kind="preflight"),dict(extra=1),dict(profile="../file"),
                  dict(version=True),dict(nonce="q"*32),dict(region="us-ashburn-1")):
            self.assertNotEqual(self.read(**q)["status"], "read")
        self.assertFalse(self.local.log)

    def test_wrong_profile_region(self):
        self.cfg["region"] = "us-ashburn-1"
        self.assertEqual(self.read()["status"], "scope")
        self.assertEqual(self.local.log, [])

    def test_no_custom_endpoint(self):
        self.cfg["region"] = "xx-bad-1"
        self.assertEqual(self.read(kind="domains",region=self.cfg["region"])["status"], "scope")
        self.assertFalse(self.local.urls)

    def test_tenant_not_a_path(self):
        self.cfg["tenancy"] += "/extra"
        self.assertEqual(self.read()["status"], "scope")
        self.assertFalse(self.local.urls)

    def test_get_bound_to_exact_origin_and_resource(self):
        requests = []
        ses = NS(send=lambda req, **kw:requests.append((req.url,kw)) or NS(status_code=200,content=b"[]"))
        d.guarded(NS(base_client=NS(session=ses)), "read.example", {"/one","/20160918/availabilityDomains"})
        for url, method, body, opts in (("https://read.example/one","POST",None,{}),
                ("https://read.example/one","GET",b"x",{}),("https://read.example/one","GET",None,{"verify":False}),
                ("https://read.example/one","GET",None,{"proxies":{"https":"x"}}),
                ("https://elsewhere.example/one","GET",None,{}),("https://read.example/two","GET",None,{}),
                ("http://read.example/one","GET",None,{})):
            with self.assertRaises(d.probe.Reject):
                ses.send(NS(url=url,method=method,body=body),**opts)
        self.assertFalse(requests)
        ses.send(NS(url="https://read.example/20160918/availabilityDomains",method="GET",body=None),allow_redirects=True)
        self.assertEqual(requests[0][1]["allow_redirects"],False)

    def test_get_multiple_pages(self):
        # The pinned SDK only supports 'page' on the subscription collections.
        def change(op, obj, r):
            if op=="subscriptions" and len(self.local.log) == 4:
                r.headers["opc-next-page"] = "PRIVATE_DATA"
                return {"items":[]}
            return obj
        self.local.change = change
        v = self.read()
        self.assertEqual(v["domains"],[self.domain])
        self.assertEqual(v["subscription"],"fields")
        self.assertEqual(self.local.log.count(("GET","subscriptions")), 2)
        self.assertIn("page=PRIVATE_DATA",self.local.urls[4])

    def test_unexpected_domain_cursor_is_incomplete(self):
        def change(op,x,r):
            r.headers["opc-next-page"]="PRIVATE_DATA"
            return x
        self.local.change = change
        self.assertEqual(self.read(kind="domains")["status"],"incomplete")
        self.assertEqual(self.local.log,[("GET","availabilityDomains")])

    def test_unexpected_region_cursor_is_incomplete(self):
        def change(op,x,r):
            if op=="regionSubscriptions":
                r.headers["opc-next-page"]="PRIVATE_DATA"
            return x
        self.local.change = change
        v = self.read()
        self.assertEqual((v["home"],v["subscription"],v["quota"]),("incomplete","skip","skip"))
        self.assertEqual(self.local.log[-1],("GET","regionSubscriptions"))

    def test_duplicate_domain(self):
        self.local.change = lambda op,x,r:x+x if op=="availabilityDomains" else x
        self.assertEqual(self.read()["status"], "incomplete")

    def test_empty_domain_not_no_stock(self):
        self.local.change = lambda op,x,r:[] if op=="availabilityDomains" else x
        self.assertEqual(self.read()["status"], "incomplete")

    def test_unexpected_domain(self):
        self.local.change = lambda op,x,r:[dict(name="PRIVATE_DATA:US-ASHBURN-1-AD-1")]
        self.assertEqual(self.read()["status"], "incomplete")

    def test_different_domain_tenant(self):
        self.local.change = lambda op,x,r:[dict(name=self.domain,compartmentId="PRIVATE_DATA")]
        self.assertEqual(self.read()["status"], "scope")

    def test_duplicate_page_cursor(self):
        def change(op,x,r):
            if op=="subscriptions":
                r.headers["opc-next-page"] = "PRIVATE_DATA"
            return x
        self.local.change = change
        v = self.read()
        self.assertEqual(v["subscription"], "incomplete")
        self.assertEqual(self.local.log.count(("GET","subscriptions")), 2)
        self.assertEqual(v["quota"],"skip")

    def test_missing_http_identifier(self):
        def change(op,x,r):
            del r.headers["opc-request-id"]
            return x
        self.local.change = change
        self.assertEqual(self.read()["status"], "incomplete")

    def test_nonhome(self):
        def change(op,x,r):
            if op == "tenancies":
                x["homeRegionKey"] = "NRT"
            if op == "regionSubscriptions":
                x[0]["regionName"] = "ap-tokyo-1"
                x[0]["regionKey"] = "NRT"
                x.append(dict(regionName="ap-osaka-1",regionKey="KIX",isHomeRegion=False,status="READY"))
            return x
        self.local.change = change
        v = self.read()
        self.assertEqual((v["home"],v["subscription"],v["quota"]),("outside","skip","skip"))
        self.assertEqual(len(self.local.log),3)

    def test_contradictory_home(self):
        self.local.change = lambda op,x,r:dict(x,homeRegionKey="NRT") if op=="tenancies" else x
        self.assertEqual(self.read()["home"],"scope")
        self.assertEqual(len(self.local.log),3)

    def test_subscription_type_missing_and_expired(self):
        self.edit_sub(isClassicSubscription=None,endDate="2004-01-01T00:00:00.000Z")
        v = self.read()
        self.assertEqual((v["subscription"],v["quota"]),("classic_term","measured"))

    def test_subscription_shape_unverified(self):
        self.edit_sub(isClassicSubscription=False)
        self.assertEqual(self.read()["subscription"],"classic")

    def test_subscription_end_unknown(self):
        self.edit_sub(endDate=None)
        self.assertEqual(self.read()["subscription"],"term")

    def test_subscription_version_change(self):
        self.local.v2 = True
        self.assertEqual(self.read()["subscription"],"unsupported")

    def test_subscription_fee_marker(self):
        self.edit_sub(paymentModel="PAY_AS_YOU_GO")
        self.assertEqual(self.read()["subscription"],"payment")

    def test_subscription_pair_mismatch(self):
        self.edit_sub(classicSubscriptionId="PRIVATE_DATA")
        self.assertEqual(self.read()["subscription"],"mismatch")

    def test_subscription_empty(self):
        self.local.change = lambda op,x,r:{"items":[]} if op=="subscriptions" else x
        self.assertEqual(self.read()["subscription"],"count")

    def test_subscription_forbidden_does_not_disable_domain(self):
        def change(op,x,r):
            if op=="subscriptions":
                exc = RuntimeError("PRIVATE_DATA")
                exc.status = 403
                raise exc
            return x
        self.local.change = change
        v = self.read()
        self.assertEqual((v["domains"],v["subscription"],v["quota"]),([self.domain],"forbidden","measured"))

    def test_throttled_no_further_requests(self):
        def change(op,x,r):
            if op=="subscriptions":
                exc = RuntimeError("PRIVATE_DATA")
                exc.status = 429
                raise exc
            return x
        self.local.change = change
        v = self.read()
        self.assertEqual((v["subscription"],v["quota"]),("throttle","skip"))
        self.assertEqual(len(self.local.log),4)

    def test_assigned_page_interrupted(self):
        def change(op,x,r):
            if op=="assignedSubscriptions":
                if len(self.local.log)>5:
                    raise TimeoutError("PRIVATE_DATA")
                r.headers["opc-next-page"]="PRIVATE_DATA"
            return x
        self.local.change = change
        v = self.read()
        self.assertEqual((v["subscription"],v["quota"]),("timeout","skip"))
        self.assertEqual(len(self.local.log),6)

    def test_false_string_cannot_indicate_classic(self):
        self.edit_sub(isClassicSubscription="false")
        v = self.read()
        self.assertEqual((v["subscription"], v["quota"]), ("incomplete","skip"))

    def test_fractional_quota_conflicts_with_zero(self):
        self.local.change = lambda op,x,r:dict(x,fractionalUsage=0.125) if op=="resourceAvailability" else x
        v = self.read()
        self.assertEqual((v["quota"],v["cores"],v["memory"]),("incomplete",-1,-1))

    def test_nonzero_use(self):
        self.local.change = lambda op,x,r:dict(x,used=1) if op=="resourceAvailability" else x
        self.assertEqual(self.read()["quota"],"used")

    def test_incomplete_quota_unknown(self):
        self.local.change = lambda op,x,r:dict(used=0) if op=="resourceAvailability" else x
        v=self.read()
        self.assertEqual((v["quota"],v["cores"],v["memory"]),("incomplete",-1,-1))

    def test_failure_text_does_not_escape(self):
        def unreadable(req):
            raise RuntimeError("PRIVATE_DATA")
        v=d.response(self.q,unreadable)
        self.assertNotIn("PRIVATE_DATA",json.dumps(v))
        self.assertEqual(v["status"],"incomplete")

    def test_local_config_missing_no_network(self):
        with patch.object(d.probe,"load_profile",side_effect=FileNotFoundError("PRIVATE_DATA")):
            self.assertEqual(d.response(self.q)["status"],"configuration")
        self.assertFalse(self.local.log)

    def test_bad_sdk_version_no_network(self):
        with patch.object(oci,"__version__","unexpected"):
            self.assertEqual(d.response(self.q)["status"],"dependency")
        self.assertFalse(self.local.log)


if __name__ == "__main__":
    suite = unittest.defaultTestLoader.loadTestsFromTestCase(Discovery)
    if suite.countTestCases() != 35:
        raise SystemExit("incomplete diagnostics test set")
    result = unittest.TextTestRunner(verbosity=2).run(suite)
    print("DIAGNOSTICS", result.testsRun, "skips",len(result.skipped), "guard", attempts)
    if not result.wasSuccessful() or result.skipped or attempts:
        raise SystemExit(1)
