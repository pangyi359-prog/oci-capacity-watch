"""Offline fixtures for the real SDK. Only imported by tests after installing the network guard."""
import datetime as dt
import json
import uuid
from contextlib import ExitStack
from unittest.mock import patch
from urllib.parse import urlsplit, parse_qs
import oci, oci.base_client, oci.core, oci.signer, oci.identity, oci.work_requests
import oci.limits, oci.usage_api, oci.tenant_manager_control_plane


class FakeSigner(oci.signer.AbstractBaseSigner):
    def __call__(self, request):
        return request


def under_test(klass):
    original = klass.__init__

    def init(self, config, **kw):
        original(self, config, signer=FakeSigner(), **kw)
    return init


class LocalResponses:
    """All clients keep the SDK's validation, serialization and model deserialization."""
    def __init__(self, spec, note=None, ram=6):
        self.spec = spec
        self.log = []
        self.launch = []
        self.ram = ram
        self.note = note or (lambda value: None)
        self.v2 = self.lost = False

    def install(self, stack: ExitStack):
        classes = (oci.core.ComputeClient, oci.core.BlockstorageClient, oci.core.VirtualNetworkClient,
                   oci.work_requests.WorkRequestClient, oci.identity.IdentityClient, oci.limits.LimitsClient,
                   oci.usage_api.UsageapiClient, oci.tenant_manager_control_plane.SubscriptionClient)
        for cls in classes:
            stack.enter_context(patch.object(cls, "__init__", under_test(cls)))
        stack.enter_context(patch.object(oci.base_client.requests.Session, "send",
                                         lambda session, req, **kw:self.handle(req, **kw)))

    def handle(self, req, **kw):
        parts = urlsplit(req.url)
        if parts.scheme != "https" or not parts.hostname.endswith(".oraclecloud.com"):
            raise AssertionError("Unexpected endpoint")
        path, method = parts.path, req.method
        op = path.rsplit("/", 1)[1]
        if op.startswith("ocid1."):
            op = path.split("/")[-2]
        self.log.append((method, op))
        self.note("LOCAL " + method + " " + op)
        body = json.loads(req.body) if req.body else {}
        plan = self.spec
        domain, root = plan["domain"], plan["tenancy"]
        now = dt.datetime.now(dt.timezone.utc)
        data = None
        if method == "GET":
            if op == "tenancies":
                data = dict(id=root,homeRegionKey="KIX")
            elif op == "regionSubscriptions":
                data = [dict(isHomeRegion=True, regionName=plan["region"], regionKey="KIX", status="READY")]
            elif op == "availabilityDomains":
                data = [dict(name=domain,compartmentId=root)]
            elif op == "subnets":
                data = dict(id=plan["subnet"],compartmentId=root,lifecycleState="AVAILABLE",availabilityDomain=domain,
                            vcnId="ocid1.vcn.oc1."+plan["region"]+"."+"v"*32, prohibitPublicIpOnVnic=not plan["public_ip"])
            elif op == "networkSecurityGroups" and plan["nsg"]:
                data = dict(id=plan["nsg"],compartmentId=root,lifecycleState="AVAILABLE",
                            vcnId="ocid1.vcn.oc1."+plan["region"]+"."+"v"*32)
            elif op == "images":
                data = dict(id=plan["image"],compartmentId=None,lifecycleState="AVAILABLE",listingType="NONE",
                            displayName="Ubuntu-synthetic-aarch64",operatingSystem="Canonical Ubuntu")
            elif op == "shapes":
                if parse_qs(parts.query)["imageId"] != [plan["image"]]:
                    raise AssertionError("wrong image")
                data = [dict(shape="VM.Standard.A1.Flex")]
            elif op == "resourceAvailability":
                data = dict(used=0,available=12)
            elif op in {"compartments","instances","bootVolumes","volumes","workRequests"}:
                data = []
            elif op in {"subscriptions","assignedSubscriptions"}:
                item = dict(entityVersion="V2" if self.v2 else "V1",id="review-"+op,compartmentId=root,
                            serviceName="CLOUDCM",isClassicSubscription=True,lifecycleState="ACTIVE",
                            classicSubscriptionId="example",startDate="2020-01-01T00:00:00.000Z",
                            endDate="2099-12-31T00:00:00.000Z")
                if op == "subscriptions":
                    item["paymentModel"] = "FREE_TRIAL"
                data = {"items":[item]}
        elif method == "POST" and op == "usage":
            if body.get("tenantId") != root or body.get("queryType") not in ("USAGE_ONLY", "COST"):
                raise AssertionError("scope")
            data = {"items":[]}
        elif method == "POST" and op == "computeCapacityReports":
            if body["availabilityDomain"] != domain or len(body["shapeAvailabilities"]) != 2:
                raise AssertionError("unexpected query")
            rows = []
            for item in body["shapeAvailabilities"]:
                is_free = item["instanceShapeConfig"]["memoryInGBs"] == self.ram
                rows.append(dict(item,availabilityStatus="AVAILABLE" if is_free else "OUT_OF_HOST_CAPACITY",
                                 availableCount=2 if is_free else 0))
            # Serialize the synthetic response at whole-second precision. Windows
            # datetime and time.time() can round the very same tick oppositely.
            data = dict(compartmentId=root, availabilityDomain=domain,
                        timeCreated=now.isoformat(timespec="seconds").replace("+00:00","Z"), shapeAvailabilities=rows)
        elif method == "POST" and op == "instances":
            self.launch.append(body)
            if kw.get("allow_redirects") is not False or len(self.launch)!=1 or self.lost:
                raise TimeoutError("synthetic transport")
            data = {k:body[k] for k in ("availabilityDomain","compartmentId","displayName","shape","shapeConfig","freeformTags")}
            data["id"] = "ocid1.instance.oc1.ap-osaka-1."+"z"*32
            data["faultDomain"] = body.get("faultDomain") or "FAULT-DOMAIN-1"
            data["imageId"] = body["sourceDetails"]["imageId"]
            data["lifecycleState"] = "PROVISIONING"
        if data is None:
            raise AssertionError("unknown SDK method " + method + " " + op)
        ans = oci.base_client.requests.Response()
        ans.status_code = 200
        ans.request, ans.url = req, req.url
        ans.headers.update({"content-type":"application/json","opc-request-id":"fixture-"+uuid.uuid4().hex})
        ans._content = json.dumps(data).encode("ascii")
        return ans
