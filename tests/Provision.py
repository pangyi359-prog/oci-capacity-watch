"""Offline one-shot tests. Install audit hooks before loading the bridge or SDK."""
import sys
from contextlib import ExitStack
import os
import time
import socket
import platform
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace as NS
import datetime as dt
import copy
import json
from unittest.mock import patch

attempts = []


def offline(event, args):
    if event.startswith("socket.") or event in {"subprocess.Popen", "os.system"}:
        attempts.append(event)
        raise RuntimeError("offline guard")
    if event == "open" and isinstance(args[0], str) and "/.oci/" in args[0].replace("\\", "/").lower():
        attempts.append("profile")
        raise RuntimeError("no profiles")


sys.addaudithook(offline)
socket.has_ipv6 = False
socket.gethostname = lambda: "offline-fixture"
if sys.platform == "win32":
    ver = ".".join(map(str,sys.getwindowsversion().platform_version))
    platform._syscmd_ver = lambda *a, **kw: ("Windows", "", ver)
    platform.node = lambda: "offline"

root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root / "tests"))
sys.path.insert(0, str(root / "bridge"))
import grant as g
import review
import one_shot as action
import readiness as r
import probe
import oci, oci.core, oci.retry, oci.base_client, oci.usage_api, oci.regions, oci.signer
from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey
from cryptography.hazmat.primitives import serialization as ser


def example(kind, region=True):
    return "ocid1." + kind + ".oc1." + ("ap-osaka-1" if region else "") + "." + "x"*32


def response(data, marker=None):
    hdr = {"opc-request-id":"mock-call"}
    if marker is not None:
        hdr["opc-next-page"] = marker
    return NS(data=data, status=200, headers=hdr)


def cap(a="OUT_OF_HOST_CAPACITY", b="AVAILABLE", a_count=None, b_count=2):
    return dict(region="ap-osaka-1",domain="EXAMPLE:AP-OSAKA-1-AD-1",fd="",primary=probe.target_key(g.TARGETS[0]),
                secondary=probe.target_key(g.TARGETS[1]),capacity=dict(
                    generated_at=dt.datetime.now(g.UTC).isoformat(timespec="seconds"),request_id="fresh",
                    rows=dict(FORMAL=[dict(status=a,available_count=a_count,fault_domain=None)],
                              TEMP=[dict(status=b,available_count=b_count,fault_domain=None)])))


def fake(spec):
    base = dict(entity_version="V1", is_classic_subscription=True, service_name="CLOUDCM", classic_subscription_id="test-only", compartment_id=spec["tenancy"],
        lifecycle_state="ACTIVE", start_date=dt.datetime.now(g.UTC)-dt.timedelta(days=1),
        end_date=dt.datetime.now(g.UTC)+dt.timedelta(days=1))
    account = NS(**base,id="a",payment_model="FREE_TRIAL")
    assigned = NS(**base,id="b")
    idc = NS(get_tenancy=lambda k:response(NS(id=k,home_region_key="KIX")),
             list_region_subscriptions=lambda k:response([NS(is_home_region=True,region_name="ap-osaka-1",region_key="KIX",status="READY")]),
             list_availability_domains=lambda k:response([NS(name=spec["domain"],compartment_id=k)]),
             list_compartments=lambda *a,**kw:response([]))
    cs = NS(list_instances=lambda *a,**kw:response([]),list_shapes=lambda *a,**kw:response([NS(shape=g.SHAPE)]),
            get_image=lambda i:response(NS(id=i,compartment_id=None,lifecycle_state="AVAILABLE",listing_type="NONE",
                                            operating_system="Canonical Ubuntu",display_name="mock-aarch64")))
    return NS(identity=idc, compute=cs, account=account, assigned=assigned,
         block=NS(list_boot_volumes=lambda **kw:response([]),list_volumes=lambda **kw:response([])),
         network=NS(get_subnet=lambda i:response(NS(id=i,compartment_id=spec["tenancy"],lifecycle_state="AVAILABLE",
                                                    availability_domain=None, vcn_id=example("vcn"),prohibit_public_ip_on_vnic=True))),
         subscriptions=NS(list_subscriptions=lambda **kw:response(NS(items=[account])),
                          list_assigned_subscriptions=lambda **kw:response(NS(items=[assigned]))),
         usage=NS(request_summarized_usages=lambda *a:response(NS(items=[]))),
         limits=NS(get_resource_availability=lambda *a:response(NS(used=0,available=12))),
         work=NS(list_work_requests=lambda *a:response([])))


class OneShot(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix="ocw-action-")
        self.addCleanup(self.tmp.cleanup)
        self.base = Path(self.tmp.name)
        self.ticket = self.base/"test.ocw"
        self.slot = action.Slot(self.base/"test-slot")
        self.spec = json.loads((root/"examples"/"plan.example.json").read_text())
        ssh = Ed25519PrivateKey.generate().public_key().public_bytes(ser.Encoding.OpenSSH,ser.PublicFormat.OpenSSH)
        self.spec.update(tenancy=example("tenancy",False), user=example("user",False), subnet=example("subnet"),
                         image=example("image"),ssh_public_key=ssh.decode())
        self.cfg = {k:self.spec[k] for k in ("tenancy","user","region")}
        self.key = Ed25519PrivateKey.generate()
        now = int(time.time())
        self.raw = review.sign(self.key,self.spec,{k:g.digest(k.encode()) for k in g.EVIDENCE},now,now+600)
        self.ticket.write_bytes(self.raw)
        self.pin = g.digest(review.public(self.key))
        self.order = json.loads(self.raw)["statement"]["id"]
        self.q = dict(version=1,nonce="a"*32,targets=copy.deepcopy(g.TARGETS),operation="attempt",ram=2,
                      confirmed=g.digest(self.raw),trigger=g.digest(b"report|trigger"),pin=self.pin,permit=str(self.ticket))
        self.q.update({k:self.spec[k] for k in ("profile","domain","region","fd")})
        self.env = fake(self.spec)
        self.calls = []
        self.checks = 0
        self.fresh = cap()

    def approve(self, *args):
        self.checks += 1
        return self.checks <= 2

    def send(self, client, sdk, body, token, guard):
        guard()
        self.calls.append((body,token))
        self.assertTrue(self.slot.marker.is_file())
        return response(NS(id=example("instance"),compartment_id=body.compartment_id,availability_domain=body.availability_domain,
                           display_name=body.display_name, fault_domain=body.fault_domain,
                           lifecycle_state="PROVISIONING",image_id=body.source_details.image_id,
                           shape=body.shape,shape_config=body.shape_config,freeform_tags=body.freeform_tags))

    def execute(self,send=None,approve=None):
        with patch.object(probe,"report",return_value=self.fresh):
            return action.dispatch(self.q,oci,self.cfg,self.slot,approve or self.approve,
                                   client_factory=lambda *a:self.env,send=send or self.send)

    def stop(self, reason):
        with self.assertRaises(g.Hold) as err:
            self.execute()
        self.assertEqual(str(err.exception),reason)
        self.assertEqual(len(self.calls),0)

    def test_preflight_has_zero_launch_calls(self):
        self.q.update(operation="preflight",confirmed="",ram=0,trigger="")
        p=self.execute()
        self.assertEqual(p["state"],"ready")
        self.assertEqual(p["checksum"],g.digest(self.raw))
        self.assertEqual(p["plan"],g.digest(g.canonical(self.spec)))
        self.assertEqual(p["login"],g.digest(self.spec["ssh_public_key"].encode())[:12])
        self.assertEqual(p["nsg"],"")
        self.assertEqual(self.calls,[])
        self.assertFalse(self.slot.directory.exists())

    def test_primary_preferred(self):
        self.q["ram"]=6
        self.fresh=cap("AVAILABLE","AVAILABLE",1,3)
        self.assertEqual(self.execute()["state"],"accepted")
        self.assertEqual(len(self.calls),1)
        body=self.calls[0][0]
        self.assertEqual(body.shape_config.memory_in_gbs,6)
        self.assertEqual(body.shape_config.ocpus,1)
        self.assertFalse(body.create_vnic_details.assign_public_ip)
        self.assertEqual(body.source_details.boot_volume_size_in_gbs,50)
        self.assertEqual(body.source_details.boot_volume_vpus_per_gb,10)
        self.assertTrue(body.instance_options.are_legacy_imds_endpoints_disabled)
        self.assertEqual(list(body.metadata),["ssh_authorized_keys"])
        self.assertNotIn(self.spec["tenancy"],self.slot.marker.read_text())

    def test_fallback_after_explicit_negative(self):
        self.assertEqual(self.execute()["ram"],2)
        self.assertEqual(self.checks,2)
        self.assertTrue(self.slot.receipt.is_file())

    def test_unsupported_primary(self):
        self.fresh=cap("HARDWARE_NOT_SUPPORTED")
        self.stop("incomplete")

    def test_unknown_count_no_fallback(self):
        self.fresh=cap("AVAILABLE")
        self.stop("incomplete")

    def test_bad_negative(self):
        self.fresh=cap(a_count=1)
        self.stop("incomplete")

    def test_new_preference_wait(self):
        self.fresh=cap("AVAILABLE","AVAILABLE",2)
        self.assertEqual(self.execute()["state"],"changed")
        self.assertEqual(self.calls,[])

    def test_gone_before_submit(self):
        self.fresh=cap("OUT_OF_HOST_CAPACITY","OUT_OF_HOST_CAPACITY",0,0)
        self.assertEqual(self.execute()["state"],"changed")
        self.assertEqual(self.calls,[])

    def test_duplicate_row(self):
        self.fresh["capacity"]["rows"]["TEMP"]*=2
        self.stop("incomplete")

    def test_new_request_required(self):
        self.q["trigger"]=g.digest(b"report|fresh")
        self.stop("stale")

    def test_old_report(self):
        self.fresh["capacity"]["generated_at"]=(dt.datetime.now(g.UTC)-dt.timedelta(minutes=2)).isoformat()
        self.stop("stale")

    def test_future_report(self):
        self.fresh["capacity"]["generated_at"]=(dt.datetime.now(g.UTC)+dt.timedelta(minutes=1)).isoformat()
        self.stop("stale")

    def test_cannot_use_unsigned(self):
        self.ticket.write_bytes(b"{}")
        self.stop("invalid")

    def test_issuer_change(self):
        self.q["pin"]="4"*64
        self.stop("reviewer")

    def test_changed_review(self):
        self.ticket.write_bytes(self.raw.replace(b"watch-a1",b"watch-a2"))
        self.stop("signature")

    def test_ticket_swap(self):
        self.q["confirmed"]="6"*64
        self.stop("scope")

    def test_time_bounded(self):
        for instant in (int(time.time())-20,int(time.time())+86401):
            with self.assertRaisesRegex(g.Hold,"expired"):
                g.verify(self.raw,self.pin,instant)

    def test_nonzero_price_rejected(self):
        d=json.loads(self.raw)["statement"]
        d["policy"]["monthly6"]=1
        with self.assertRaisesRegex(g.Hold,"cost"):g.check_statement(d,time.time())

    def test_no_evidence_reuse(self):
        d=json.loads(self.raw)["statement"]
        d["evidence"]["primary"]=d["evidence"]["fallback"]
        with self.assertRaisesRegex(g.Hold,"cost"):g.check_statement(d,time.time())

    def test_duplicate_json(self):
        with self.assertRaises(g.Hold):g.parse(b'{"foo":1,"foo":2}')

    def test_public_key_restriction(self):
        for extra in ["\nmore", " trailing", " other\n"]:
            with self.assertRaises(g.Hold):g.check_spec(dict(self.spec,ssh_public_key=self.spec["ssh_public_key"]+extra))

    def test_instance_exists(self):
        self.env.compute.list_instances=lambda *a:response([NS(compartment_id=self.spec["tenancy"],lifecycle_state="STOPPED")])
        self.stop("existing")

    def test_hidden_boot_volume_later_page(self):
        self.env.block.list_boot_volumes=lambda **k:response([NS(compartment_id=self.spec["tenancy"],lifecycle_state="AVAILABLE")]) if "page" in k else response([],"second")
        self.stop("existing")

    def test_page_loop(self):
        self.env.block.list_volumes=lambda **k:response([],"cycle")
        self.stop("incomplete")

    def test_unresolved_work(self):
        self.env.work.list_work_requests=lambda *a:response([NS(compartment_id=self.spec["tenancy"],status="ACCEPTED")])
        self.stop("pending")

    def test_old_launch_still_visible(self):
        self.env.work.list_work_requests=lambda *a:response([NS(compartment_id=self.spec["tenancy"],status="FAILED",operation_type="LAUNCH_INSTANCE")])
        self.stop("pending")

    def test_price_plan_upgrade(self):
        self.env.account.payment_model="PAY_AS_YOU_GO"
        self.stop("billing")

    def test_expired_promotion(self):
        self.env.account.end_date=dt.datetime.now(g.UTC)-dt.timedelta(days=1)
        self.stop("billing")

    def test_unconfirmed_assignment(self):
        self.env.assigned.classic_subscription_id="unrelated"
        self.stop("billing")

    def test_hour_meter(self):
        row=NS(sku_name="Ampere A1 OCPU",sku_part_number="B93297",computed_quantity=10)
        self.env.usage.request_summarized_usages=lambda *a:response(NS(items=[row]))
        self.stop("meter")

    def test_quota_exhaustion(self):
        self.env.limits.get_resource_availability=lambda *a:response(NS(used=0,available=0))
        self.stop("quota")

    def test_unknown_subscription(self):
        self.env.subscriptions.list_subscriptions=lambda **kw:response(NS(items=[]))
        self.stop("billing")

    def test_ad_change(self):
        self.q["domain"]="OTHER:AP-OSAKA-1-AD-1"
        self.stop("scope")

    def test_identity_change(self):
        self.cfg["user"]="different"
        self.stop("scope")

    def test_root_region_change(self):
        self.env.identity.get_tenancy=lambda k:response(NS(id=k,home_region_key="other"))
        self.stop("scope")

    def test_image_unverified(self):
        self.env.compute.list_shapes=lambda *a,**kw:response([])
        self.stop("image")

    def test_network_drift(self):
        self.env.network.get_subnet=lambda i:response(NS(id=i,compartment_id="other"))
        self.stop("network")

    def test_stop_before_slot(self):
        self.stop_called=False
        with self.assertRaisesRegex(g.Hold,"cancelled"):self.execute(approve=lambda *a:False)
        self.assertEqual(self.calls,[])
        self.assertFalse(self.slot.directory.exists())

    def test_late_stop_never_replays(self):
        count=iter([True,False])
        self.assertEqual(self.execute(approve=lambda *a:next(count))["state"],"unknown")
        self.assertEqual(self.calls,[])
        self.stop("held")

    def test_lost_ack(self):
        def timeout(client,sdk,body,token,guard):
            guard()
            self.calls.append((body,token))
            raise TimeoutError()
        self.assertEqual(self.execute(send=timeout)["state"],"unknown")
        self.assertEqual(len(self.calls),1)
        self.calls.clear()
        self.slot=action.Slot(self.base/"test-slot")
        self.stop("held")

    def test_reopen_after_accept(self):
        self.execute()
        self.calls.clear()
        self.slot=action.Slot(self.base/"test-slot")
        self.stop("held")

    def test_fsync_failure(self):
        with patch.object(os,"fsync",side_effect=OSError()):
            self.stop("storage")
        self.stop("held")

    def test_empty_marker(self):
        self.slot.directory.mkdir()
        self.slot.marker.write_bytes(b"")
        self.stop("held")

    def test_offline_official_sdk_transport(self):
        # The generated SDK serializes the entire request. The session is replaced before network I/O.
        class Dummy(oci.signer.AbstractBaseSigner):
            def __call__(self, request):return request
        placeholder = self.base / "placeholder.txt"
        placeholder.write_text("No credentials. The signer is a stub.")
        mock_config = dict(self.cfg, key_file=str(placeholder), fingerprint=":".join(["00"]*16))
        client=oci.core.ComputeClient(mock_config, signer=Dummy(), retry_strategy=oci.retry.NoneRetryStrategy())
        submitted=[]
        def accept(req,**kw):
            self.assertFalse(kw["allow_redirects"])
            submitted.append(json.loads(req.body))
            ans=oci.base_client.requests.Response()
            ans.status_code=200
            ans.request=req
            ans.url=req.url
            ans.headers.update({"content-type":"application/json","opc-request-id":"synthetic-response"})
            ans._content=b'{}'
            return ans
        client.base_client.session.send=accept
        body=action.payload(oci.core.models,self.spec,6,self.order)
        result=action.guarded_send(client,oci,body,"a"*64,lambda:None,self.spec["region"])
        self.assertEqual(result.status,200)
        self.assertEqual(len(submitted),1)
        self.assertEqual(submitted[0]["shapeConfig"]["memoryInGBs"],6)
        self.assertEqual(submitted[0]["sourceDetails"]["sourceType"],"image")
        self.assertEqual(submitted[0]["capacityReservationId"],"")
        with self.assertRaises(g.Hold):
            client.launch_instance(body,opc_retry_token="a"*64,retry_strategy=oci.retry.NoneRetryStrategy())
        self.assertEqual(len(submitted),1)


    def test_real_sdk_preflight_and_primary(self):
        with ExitStack() as stack:
            local = self.official(stack,6)
            q = dict(self.q,operation="preflight",confirmed="",trigger="",ram=0)
            verified = action.run(q,self.approve)
            self.assertEqual(verified["state"],"ready")
            self.assertEqual(local.launch,[])
            self.assertEqual(self.q["profile_binding"],verified["profile_binding"])
            self.q.update(confirmed=verified["checksum"],ram=6,profile_binding=verified["profile_binding"])
            self.assertEqual(action.run(self.q,self.approve)["state"],"accepted")
            self.assertEqual(len(local.launch),1)
            self.assertEqual(local.launch[0]["shapeConfig"],dict(ocpus=1,memoryInGBs=6))
            self.assertEqual(local.log[-2:],[("POST","computeCapacityReports"),("POST","instances")])
            self.assertEqual(self.checks,2)
            with self.assertRaisesRegex(g.Hold,"held"):
                action.run(self.q,self.approve)
            self.assertEqual(len(local.launch),1)

    def test_real_sdk_unspecified_v2(self):
        with ExitStack() as stack:
            local = self.official(stack,2)
            local.v2 = True
            with self.assertRaisesRegex(g.Hold,"billing"):
                action.run(self.q,self.approve)
            self.assertEqual(local.launch,[])

    def test_real_sdk_lost_reply(self):
        with ExitStack() as stack:
            local = self.official(stack,2)
            local.lost = True
            self.assertEqual(action.run(self.q,self.approve)["state"],"unknown")
            self.assertEqual(len(local.launch),1)
            with self.assertRaisesRegex(g.Hold,"held"):
                action.run(self.q,self.approve)
            self.assertEqual(len(local.launch),1)

    def official(self, stack, ram):
        import Loopback
        local = Loopback.LocalResponses(self.spec,ram=ram)
        local.install(stack)
        placeholder = self.base / "no-login.txt"
        placeholder.write_text("No credentials. The signer is a stub.")
        cfg = dict(self.cfg,key_file=str(placeholder),fingerprint=":".join(["00"]*16))
        self.q["profile_binding"] = action.profile_binding(cfg, self.q["confirmed"])
        stack.enter_context(patch.object(probe,"load_profile",return_value=cfg))
        stack.enter_context(patch.dict(os.environ,{"LOCALAPPDATA":str(self.base)}))
        return local

    def test_child_protocol_fallback(self):
        import io
        with ExitStack() as stack:
            local = self.official(stack,2)
            command=g.canonical(self.q)+b"\n"
            for i in (1,2):
                command+=("CONTINUE "+self.q["nonce"]+":"+str(i)+":"+self.q["confirmed"]+":2\n").encode("ascii")
            output = io.StringIO()
            stack.enter_context(patch.object(sys,"stdin",NS(buffer=io.BytesIO(command))))
            stack.enter_context(patch.object(sys,"stdout",output))
            action.main()
            wire=output.getvalue()
            lines=wire.splitlines()
            self.assertEqual(len(lines),3,wire)
            self.assertTrue(lines[0].startswith("READY "+self.q["nonce"]+":1:"))
            self.assertTrue(lines[1].startswith("READY "+self.q["nonce"]+":2:"))
            received=json.loads(lines[-1])
            self.assertEqual(received["state"],"accepted")
            self.assertEqual(received["ram"],2)
            self.assertEqual(len(local.launch),1)
            self.assertNotIn("ocid1.",wire)
            self.assertNotIn("ssh-",wire)
            self.assertNotIn(str(self.base),wire)
            self.assertNotIn(self.pin,wire)

    def test_broken_parent_pipe(self):
        import io
        with ExitStack() as stack:
            local = self.official(stack,2)
            output = io.StringIO()
            stack.enter_context(patch.object(sys,"stdin",NS(buffer=io.BytesIO(g.canonical(self.q)+b"\n"))))
            stack.enter_context(patch.object(sys,"stdout",output))
            action.main()
            self.assertEqual(json.loads(output.getvalue().splitlines()[-1])["state"],"cancelled")
            self.assertEqual(local.launch,[])

    def test_clock_jump_during_parent_response(self):
        current=time.time()
        def confirm(*args):
            nonlocal current
            current+=90
            return True
        with patch.object(time,"time",side_effect=lambda:current):
            with self.assertRaisesRegex(g.Hold,"stale"):
                self.execute(approve=confirm)
        self.assertEqual(self.calls,[])
        self.assertFalse(self.slot.marker.exists())

    def test_billing_period_disagreement(self):
        self.env.assigned.end_date+=dt.timedelta(seconds=1)
        self.stop("billing")

    def test_missing_classic_flag(self):
        self.env.account.is_classic_subscription=None
        self.stop("billing")

    def test_concurrent_reservation(self):
        from concurrent.futures import ThreadPoolExecutor
        import threading
        fence = threading.Barrier(5)
        def claim(i):
            local = action.Slot(self.slot.directory)
            fence.wait(timeout=10)
            try:
                local.reserve(dict(id=i))
                return i
            except g.Hold as reason:
                if str(reason)!="held":
                    raise
                return -1
        with ThreadPoolExecutor(max_workers=5) as pool:
            winners = [n for n in pool.map(claim,range(5)) if n>=0]
        self.assertEqual(winners,[json.loads(self.slot.marker.read_bytes())["id"]])

    def test_accepted_but_receipt_disk_error(self):
        with patch.object(self.slot,"acknowledge",side_effect=OSError()):
            self.assertEqual(self.execute()["state"],"unknown")
        self.assertEqual(len(self.calls),1)
        self.calls.clear()
        self.stop("held")


    def reject_receipt(self, change):
        def wrapper(*args):
            receipt = self.send(*args)
            change(receipt)
            return receipt
        self.assertEqual(self.execute(send=wrapper),{"state":"unknown"})
        self.assertTrue(self.slot.marker.is_file())
        self.assertFalse(self.slot.receipt.exists())
        self.assertEqual(len(self.calls),1)
        self.calls.clear()
        self.slot = action.Slot(self.base/"test-slot")
        self.stop("held")

    def test_no_request_evidence_for_blank_id(self):
        self.reject_receipt(lambda res:res.headers.update({"opc-request-id":"  "}))

    def test_no_request_evidence_for_missing_id(self):
        self.reject_receipt(lambda res:res.headers.clear())

    def test_no_request_evidence_for_non_string_id(self):
        self.reject_receipt(lambda res:res.headers.update({"opc-request-id":123}))

    def test_no_request_evidence_for_oversize_id(self):
        self.reject_receipt(lambda res:res.headers.update({"opc-request-id":"A"*301}))

    def test_no_request_evidence_for_control_character(self):
        self.reject_receipt(lambda res:res.headers.update({"opc-request-id":"id\nend"}))

    def test_no_request_evidence_for_reused_capacity_id(self):
        self.reject_receipt(lambda res:res.headers.update({"opc-request-id":self.fresh["capacity"]["request_id"]}))

    def test_unexpected_launch_shape_type(self):
        self.reject_receipt(lambda res:setattr(res.data.shape_config,"_ocpus",True))

    def test_unexpected_image_returned(self):
        self.reject_receipt(lambda res:setattr(res.data,"image_id","another"))

    def test_terminal_returned_in_launch_result(self):
        self.reject_receipt(lambda res:setattr(res.data,"lifecycle_state","TERMINATED"))

    def test_subscription_version_missing(self):
        self.env.assigned.entity_version = None
        self.stop("billing")

    def test_subscription_version_disagrees_with_data(self):
        self.env.account.entity_version = "V2"
        self.stop("billing")

    def test_subscription_identifiers_blank(self):
        self.env.account.classic_subscription_id = self.env.assigned.classic_subscription_id = "  "
        self.stop("billing")

    def test_bad_request_evidence_during_preflight(self):
        self.env.compute.list_instances = lambda *a:NS(data=[],headers={"opc-request-id":7},status=200)
        self.stop("incomplete")

    def test_bad_request_evidence_during_refresh(self):
        self.fresh["capacity"]["request_id"]="issue\tboundary"
        self.stop("incomplete")

    def test_sdk_does_not_accept_blank_request_identity(self):
        with ExitStack() as stack:
            local=self.official(stack,2)
            actual=local.handle
            def receive(req,**kw):
                raw=actual(req,**kw)
                if req.method=="POST" and req.url.endswith("/instances"):
                    raw.headers["opc-request-id"]="  "
                return raw
            local.handle=receive
            self.assertEqual(action.run(self.q,self.approve)["state"],"unknown")
            self.assertEqual(len(local.launch),1)
            self.assertFalse((self.base/"OCI Capacity Watch"/"once"/"receipt.json").exists())
            with self.assertRaisesRegex(g.Hold,"held"):
                action.run(self.q,self.approve)
            self.assertEqual(len(local.launch),1)


    def test_receipt_image_available_only_in_source(self):
        def alternate(*args):
            resp = self.send(*args)
            resp.data.image_id=None
            resp.data.source_details=NS(source_type="image",image_id=self.spec["image"])
            return resp
        self.assertEqual(self.execute(send=alternate)["state"],"accepted")
        self.assertEqual(len(self.calls),1)

    def test_contradictory_source_details(self):
        self.reject_receipt(lambda res:setattr(res.data,"source_details",NS(source_type="image",image_id="other")))

    def test_missing_both_image_references(self):
        self.reject_receipt(lambda res:setattr(res.data,"image_id",None))

    def test_combined_header_values(self):
        self.reject_receipt(lambda res:res.headers.update({"opc-request-id":"abc,def"}))

    def test_reused_trigger_request_identity(self):
        self.reject_receipt(lambda res:res.headers.update({"opc-request-id":"trigger"}))

    def test_realistic_segmented_identity(self):
        def send(*args):
            resp=self.send(*args)
            resp.headers["opc-request-id"]="EXAMPLE."+("1"*32)+"/"+("A"*32)+"/"+("B"*32)
            return resp
        self.assertEqual(self.execute(send=send)["state"],"accepted")
        self.assertEqual(len(self.calls),1)

if __name__ == "__main__":
    suite=unittest.defaultTestLoader.loadTestsFromModule(sys.modules[__name__])
    result=unittest.TextTestRunner(verbosity=2).run(suite)
    print("PROVISION",result.testsRun,"SKIP",len(result.skipped),"PROHIBITED",attempts)
    sys.exit(0 if result.wasSuccessful() and not attempts and not result.skipped and result.testsRun==75 else 1)
