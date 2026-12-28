"""Run with Python 3.12 -I -B. No user configuration, sockets or IAM access."""
from pathlib import Path
import importlib.util
import sys
import datetime as dt
import contextlib
import io
import json
import unittest
from types import SimpleNamespace as NS

provider = Path(__file__).resolve().parents[1] / 'bridge' / 'probe.py'
spec = importlib.util.spec_from_file_location("isolated_probe", provider)
probe = importlib.util.module_from_spec(spec)
spec.loader.exec_module(probe)
attempts = []


def offline(event, args):
    if event.startswith("socket.") or event in {"subprocess.Popen", "os.system"}:
        attempts.append(event)
        raise RuntimeError("offline only")
    if event == "open" and isinstance(args[0], str) and "/.oci/" in args[0].replace("\\", "/").lower():
        attempts.append("profile access")
        raise RuntimeError("no user profiles")


sys.addaudithook(offline)
if "--sdk" in sys.argv:
    sys.argv.remove("--sdk")
    # Predeclare this capability before importing urllib3. The suite does not probe local sockets.
    import socket
    socket.has_ipv6 = False
    socket.gethostname = lambda: "offline-fixture"
    if sys.platform == "win32":
        # CPython may normally invoke cmd /c ver. Use the OS-reported version in this
        # isolated test process instead. The subprocess audit hook remains enabled.
        import platform
        winver = ".".join(map(str, sys.getwindowsversion().platform_version))
        platform._syscmd_ver = lambda *a, **kw: ("Windows", "", winver)
    import oci
    import oci.core
    import oci.regions
    import oci.retry
    import oci.config
else:
    oci = None


def request():
    return dict(version=1, nonce="a"*32, domain="TEST:AP-OSAKA-1-AD-1", region="ap-osaka-1", fd="", profile="DEFAULT",
                targets=[dict(Shape="VM.Standard.A1.Flex", Cpu=1, Ram=n) for n in (6, 2)])


def result():
    return NS(headers={"opc-request-id": "mock-request"},data=NS(compartment_id="mock-root",
              availability_domain="TEST:AP-OSAKA-1-AD-1",time_created=dt.datetime.now(dt.timezone.utc),
              shape_availabilities=[NS(instance_shape="VM.Standard.A1.Flex",
                 instance_shape_config=NS(ocpus=1,memory_in_gbs=m), availability_status=state,available_count=n,
                 fault_domain=None) for m,state,n in [(6,"OUT_OF_HOST_CAPACITY",None),(2,"AVAILABLE",2)]]))


class Adapter(unittest.TestCase):
    def setUp(self):
        self.q = request()
        self.cfg = dict(tenancy="mock-root",region="ap-osaka-1")
        self.r = result()

    def projection(self):
        return probe.project(self.q, self.cfg, self.r)

    def test_normalized_output(self):
        probe.validate(self.q)
        projected = self.projection()
        self.assertNotIn("mock-root", json.dumps(projected))
        self.assertEqual(projected["capacity"]["rows"]["TEMP"][0]["available_count"], 2)

    def test_reordered_rows(self):
        self.r.data.shape_availabilities.reverse()
        self.assertEqual(self.projection()["capacity"]["rows"]["FORMAL"][0]["status"], "OUT_OF_HOST_CAPACITY")

    def test_partial_preserved(self):
        self.r.data.shape_availabilities.pop()
        self.assertEqual(self.projection()["capacity"]["rows"]["TEMP"], [])

    def test_duplicate_rows(self):
        self.r.data.shape_availabilities[1]=self.r.data.shape_availabilities[0]
        with self.assertRaises(probe.Reject): self.projection()

    def test_other_ad(self):
        self.r.data.availability_domain="TEST:AP-OSAKA-1-AD-2"
        with self.assertRaises(probe.Reject): self.projection()

    def test_non_root(self):
        self.r.data.compartment_id="mock-child"
        with self.assertRaises(probe.Reject): self.projection()

    def test_fd_mismatch(self):
        self.q['fd']="FAULT-DOMAIN-2"
        with self.assertRaises(probe.Reject): self.projection()

    def test_mixed_shape(self):
        self.r.data.shape_availabilities[0].instance_shape="VM.Standard.E4.Flex"
        with self.assertRaises(probe.Reject): self.projection()

    def test_missing_id(self):
        self.r.headers.clear()
        with self.assertRaises(probe.Reject): self.projection()

    def test_naive_time(self):
        self.r.data.time_created=dt.datetime(2026,6,1)
        with self.assertRaises(probe.Reject): self.projection()

    def test_non_integer_count(self):
        self.r.data.shape_availabilities[1].available_count=True
        with self.assertRaises(probe.Reject): self.projection()

    def test_unknown_status(self):
        self.r.data.shape_availabilities[0].availability_status="PENDING_CHECK"
        self.assertEqual(self.projection()["capacity"]["rows"]["FORMAL"][0]["status"],"UNKNOWN")

    def test_backoff(self):
        self.assertEqual(probe.service_error(NS(status=429,headers={"retry-after":"901"})),{"error":"throttle","retry_after":901})

    def test_auth_permissions(self):
        self.assertEqual(probe.service_error(NS(status=401))["error"],"auth")
        self.assertEqual(probe.service_error(NS(status=403))["error"],"forbidden")

    def test_invalid_config(self):
        for key,value in (("region","OSAKA"),("domain","short"),("fd","FAULT-DOMAIN-4"),("profile","bad name")):
            with self.subTest(key=key),self.assertRaises(probe.Reject):probe.validate(dict(self.q,**{key:value}))

    def test_duplicate_targets(self):
        self.q["targets"][1]=self.q["targets"][0]
        with self.assertRaises(probe.Reject):probe.validate(self.q)

    def test_bad_input_no_echo(self):
        old=sys.stdin
        try:
            sys.stdin=NS(buffer=io.BytesIO(b'{"bad":"DO-NOT-ECHO"}'))
            with contextlib.redirect_stdout(io.StringIO()) as capture:probe.main()
            self.assertNotIn("DO-NOT-ECHO",capture.getvalue())
            self.assertEqual(json.loads(capture.getvalue())["error"],"invalid")
        finally:sys.stdin=old

    def test_profile_rejects_other_region_before_using_key(self):
        from unittest.mock import patch
        synthetic="[DEFAULT]\nregion=ap-tokyo-1\nuser=fake\ntenancy=demo\nfingerprint=none\nkey_file=unused"
        with patch.object(Path,"open",return_value=io.StringIO(synthetic)), self.assertRaisesRegex(probe.Reject,"scope"):
            probe.load_profile(self.q,Path("fixture"))

    def test_credential_data_rejected(self):
        from unittest.mock import patch
        for k in ("pass_phrase","key_content","security_token_file","auth","endpoint"):
            with self.subTest(field=k),patch.object(Path,"open",return_value=io.StringIO("[DEFAULT]\n"+k+"=not-accepted")),self.assertRaisesRegex(probe.Reject,"configuration"):
                probe.load_profile(self.q,Path("fixture"))

    def test_request_kind_only(self):
        import ast
        calls=[x.func.attr for x in ast.walk(ast.parse(provider.read_text(encoding="utf-8")))
               if isinstance(x,ast.Call) and isinstance(x.func,ast.Attribute) and isinstance(x.func.value,ast.Name)
               and x.func.value.id=="client"]
        self.assertEqual(calls,["create_compute_capacity_report"])


if oci:
    class OfficialModels(unittest.TestCase):
        def test_sdk_version(self):
            self.assertEqual(oci.__version__,probe.SDK_VERSION)

        def test_model_and_sdk_call(self):
            q=request()
            calls=[]
            class Boundary:
                def __init__(self,cfg,**kw):
                    self.base_client = NS(session=NS(send=None))
                    calls.append(("client",kw))
                def create_compute_capacity_report(self,body,**kw):
                    if self.base_client.session.trust_env is not False:
                        raise AssertionError("capacity report must not inherit a system proxy")
                    calls.append(("report",body,kw))
                    return result()
            sdk=NS(regions=oci.regions,core=NS(models=oci.core.models,ComputeClient=Boundary),retry=oci.retry)
            output=probe.report(q,dict(tenancy="mock-root",region=q["region"]),sdk)
            self.assertEqual(len(calls),2)
            self.assertEqual(calls[0][1]["timeout"],(5,15))
            self.assertEqual(calls[0][1]["service_endpoint"],"https://iaas.ap-osaka-1.oraclecloud.com")
            self.assertEqual(calls[1][1].compartment_id,"mock-root")
            self.assertIsInstance(calls[1][1],oci.core.models.CreateComputeCapacityReportDetails)
            self.assertIsInstance(calls[1][2]["retry_strategy"],oci.retry.NoneRetryStrategy)
            self.assertEqual(calls[1][2]["opc_request_id"],q['nonce'])
            self.assertEqual([r.instance_shape_config.memory_in_gbs for r in calls[1][1].shape_availabilities],[6,2])
            self.assertEqual(output["primary"],"VM.Standard.A1.Flex|1|6")

        def test_registered_realm_only(self):
            q=request()
            q['region']="xx-example-1"
            with self.assertRaises(probe.Reject):probe.report(q,{},oci)

        def test_offline_dispatch(self):
            from unittest.mock import patch
            q=request()
            fake=dict(tenancy="mock-root",region=q["region"])
            with patch.object(probe,"load_profile",return_value=fake), patch.object(oci.config,"validate_config"), patch.object(oci.core,"ComputeClient") as client:
                client.return_value.create_compute_capacity_report.return_value=result()
                reply=probe.execute(q)
                self.assertEqual(reply["primary"],"VM.Standard.A1.Flex|1|6")
                self.assertEqual([c[0] for c in client.return_value.method_calls],["create_compute_capacity_report"])
                client.return_value.create_compute_capacity_report.side_effect=oci.exceptions.ConnectTimeout("offline")
                self.assertEqual(probe.execute(q),{"error":"timeout"})

        def test_service_boundary(self):
            # Real generated SDK method; replace base transport before constructing any client or signer.
            class Transport:
                def get_preferred_retry_strategy(self,**kwargs):return kwargs['operation_retry_strategy']
                def call_api(self,**kwargs):
                    self.kw=kwargs
                    return result()
            raw=object.__new__(oci.core.ComputeClient)
            raw.base_client=Transport()
            raw.retry_strategy=oci.retry.NoneRetryStrategy()
            raw.circuit_breaker_callback=None
            raw.create_compute_capacity_report(oci.core.models.CreateComputeCapacityReportDetails(),retry_strategy=raw.retry_strategy)
            self.assertEqual(raw.base_client.kw["resource_path"],"/computeCapacityReports")
            self.assertEqual(raw.base_client.kw["method"],"POST")


if __name__=="__main__":
    suite=unittest.defaultTestLoader.loadTestsFromModule(sys.modules[__name__])
    r=unittest.TextTestRunner(verbosity=2).run(suite)
    print("SDK_MODE",bool(oci),"TESTS",r.testsRun,"SKIPS",len(r.skipped),"PROHIBITED_EVENTS",attempts)
    sys.exit(0 if r.wasSuccessful() and not attempts and not r.skipped and r.testsRun==(25 if oci else 20) else 1)
