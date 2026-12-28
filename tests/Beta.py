"""Offline beta transport tests. Real SDK models, local signer, no sockets, user profiles or cloud."""
import sys
from contextlib import ExitStack
from pathlib import Path
import socket
import platform
import unittest
from types import SimpleNamespace as NS
from urllib.parse import urlsplit
from unittest.mock import patch

attempts = []


def offline(event, args):
    if event.startswith("socket.") or event in ("subprocess.Popen", "os.system") or (
            event == "open" and "/.oci/" in str(args[0]).replace("\\", "/").lower()):
        attempts.append(event)
        raise RuntimeError("offline only")


sys.addaudithook(offline)
socket.has_ipv6 = False
socket.gethostname = lambda: "fixture"
platform.node = lambda: "fixture"
if sys.platform == "win32":
    version = ".".join(map(str, sys.getwindowsversion().platform_version))
    platform._syscmd_ver = lambda *a, **kw: ("Windows", "", version)
root = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(root / "tests"), str(root / "bridge")]
import probe
import grant
import readiness
import Loopback
import oci, oci.core, oci.regions, oci.retry, oci.config


class MultiRegion(unittest.TestCase):
    def sample(self, region):
        tenant = "ocid1.tenancy.oc1.."+"x"*32
        config = dict(region=region, tenancy=tenant, user="ocid1.user.oc1.."+"x"*32,
                      key_file=str(Path(__file__)), fingerprint=":".join(["00"]*16))
        query = dict(version=1, region=region, nonce="1"*32, domain="LAB:"+region.upper()+"-AD-1",
                     profile="LAB", fd="", targets=grant.TARGETS)
        return config, query

    def region_report(self, region):
        cfg, q = self.sample(region)
        result = Loopback.LocalResponses(dict(cfg,domain=q["domain"]), ram=2)
        with ExitStack() as stack:
            result.install(stack)
            with patch.object(result, "handle", wraps=result.handle) as seen:
                probe.validate(q)
                report = probe.report(q,cfg,oci)
                seen.assert_called_once()
                req, opts = seen.call_args.args[0], seen.call_args.kwargs
                self.assertEqual(urlsplit(req.url).netloc, "iaas."+region+".oraclecloud.com")
                self.assertEqual(urlsplit(req.url).path, "/20160918/computeCapacityReports")
                self.assertIs(opts["allow_redirects"],False)
                self.assertIs(opts["verify"],True)
                self.assertFalse(opts.get("proxies"))
        self.assertEqual(report["region"],region)
        self.assertEqual(report["domain"],q["domain"])
        self.assertEqual(report["capacity"]["rows"]["FORMAL"][0]["status"],"OUT_OF_HOST_CAPACITY")
        self.assertEqual(report["capacity"]["rows"]["TEMP"][0]["status"],"AVAILABLE")
        self.assertEqual(result.log,[("POST","computeCapacityReports")])
        self.assertEqual(result.launch,[])
        if region != "ap-osaka-1":
            # A real Osaka tenancy cannot acquire write rights by changing just the configured region.
            with ExitStack() as stack:
                result.install(stack)
                cloud = readiness.Cloud(oci,cfg)
                with self.assertRaisesRegex(grant.Hold,"scope"):
                    readiness.require_home(cloud.identity,dict(q,tenancy=cfg["tenancy"]),oci)
                self.assertEqual(result.launch,[])
                self.assertEqual(result.log[1:],[("GET","tenancies"),("GET","regionSubscriptions")])
            with self.assertRaisesRegex(grant.Hold,"network"):
                grant.check_spec(dict(profile=q["profile"],region=region,domain=q["domain"],fd="",
                    tenancy=cfg["tenancy"],user=cfg["user"],image="",subnet="",nsg="",
                    public_ip=False,name="fixture",ssh_public_key=""))

    def test_tokyo(self): self.region_report("ap-tokyo-1")
    def test_singapore(self): self.region_report("ap-singapore-1")
    def test_seoul(self): self.region_report("ap-seoul-1")
    def test_osaka_monitor_only(self): self.region_report("ap-osaka-1")

    def test_region_changes_without_matching_profile(self):
        a,q = self.sample("ap-tokyo-1")
        b,other = self.sample("ap-singapore-1")
        with patch.object(oci.core,"ComputeClient") as client:
            with self.assertRaisesRegex(probe.Reject,"scope"):probe.report(q,b,oci)
            with self.assertRaisesRegex(probe.Reject,"scope"):probe.validate(dict(q,domain=other["domain"]))
            client.assert_not_called()

    def test_region_report_does_not_follow_redirect(self):
        cfg,q = self.sample("ap-tokyo-1")
        result = Loopback.LocalResponses(dict(cfg,domain=q["domain"]))
        with ExitStack() as stack:
            result.install(stack)
            with patch.object(result,"handle",return_value=NS(status_code=307)) as handler:
                with self.assertRaisesRegex(probe.Reject,"scope"):probe.report(q,cfg,oci)
                handler.assert_called_once()
                self.assertIs(handler.call_args.kwargs["allow_redirects"],False)

    def test_all_preflight_clients_are_direct(self):
        cfg,q = self.sample("ap-osaka-1")
        result = Loopback.LocalResponses(dict(cfg,domain=q["domain"]))
        with ExitStack() as stack:
            result.install(stack)
            cloud = readiness.Cloud(oci,cfg)
            services = ("compute","network","block","identity","usage","limits","work","subscriptions")
            for name in services:
                c = getattr(cloud,name)
                sess = c.base_client.session
                self.assertIs(sess.trust_env,False)
                self.assertFalse(sess.proxies)
                self.assertIs(sess.verify,True)
                with self.assertRaisesRegex(probe.Reject,"scope"):
                    sess.send(NS(url="https://iaas.ap-osaka-1.oraclecloud.com/20160918/instances",
                                 method="POST",body=b"{}"))
            self.assertEqual(result.log,[])
            self.assertEqual(result.launch,[])

    def test_read_client_enforces_origin_and_tls(self):
        seen=[]
        ses=NS(send=lambda req,**kw:seen.append((req,kw)) or NS(status_code=200,content=b"[]"))
        host="test.invalid"
        probe.direct(NS(base_client=NS(session=ses)),host)
        valid=NS(url="https://test.invalid/20160918/availabilityDomains",method="GET",body=None)
        for u,m,body,kw in [("http://test.invalid/report","GET",None,{}),
                            ("https://second.invalid/report","GET",None,{}),
                            (valid.url,"POST",None,{}),(valid.url,"GET",b"data",{}),
                            (valid.url,"GET",None,dict(verify=False)),
                            (valid.url,"GET",None,dict(proxies={"https":"example.invalid"}))]:
            with self.assertRaisesRegex(probe.Reject,"scope"):
                ses.send(NS(url=u,method=m,body=body),**kw)
        self.assertFalse(seen)
        ses.send(valid,allow_redirects=True)
        self.assertEqual(len(seen),1)
        self.assertIs(seen[0][1]["allow_redirects"],False)

    def test_write_session_does_not_share_read_session(self):
        cfg,q = self.sample("ap-osaka-1")
        result = Loopback.LocalResponses(dict(cfg,domain=q["domain"]))
        with ExitStack() as stack:
            result.install(stack)
            cloud = readiness.Cloud(oci,cfg)
            write = cloud.launch_client()
            self.assertIsNot(write.base_client.session,cloud.compute.base_client.session)
            self.assertFalse(write.base_client.session.trust_env)
            with self.assertRaisesRegex(probe.Reject,"scope"):
                write.base_client.session.send(NS(url="https://iaas.ap-osaka-1.oraclecloud.com/20160918/instances",
                                                   method="POST",body=None),verify=False)
            self.assertEqual(result.log,[])
            self.assertEqual(result.launch,[])


if __name__=="__main__":
    suite=unittest.defaultTestLoader.loadTestsFromModule(sys.modules[__name__])
    result=unittest.TextTestRunner(verbosity=2).run(suite)
    print("BETA_SDK",result.testsRun,"skips",len(result.skipped),"guard",attempts)
    sys.exit(0 if result.wasSuccessful() and not attempts and not result.skipped and result.testsRun==9 else 1)
