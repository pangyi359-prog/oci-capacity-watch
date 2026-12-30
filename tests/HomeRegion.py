"""Home-region policy and one-shot protocol. Real SDK, only in-memory synthetic transports."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import Provision as fx  # establishes the process guard before the SDK
import base64
import datetime as dt
import json
import math
import os
import time
import unittest
from contextlib import ExitStack
from unittest.mock import patch
from urllib.parse import parse_qs, urlsplit

import Loopback
import grant
import one_shot
import probe
import readiness
import review


def regional(kind, region):
    return "ocid1." + kind + ".oc1." + region + "." + "z"*32


class Tenant(Loopback.LocalResponses):
    def __init__(self, f, region, ram):
        super().__init__(f.spec, ram=ram)
        self.region = region
        self.key, count = grant.region_entry(region)
        self.names = [self.spec["domain"][:-1]+str(i) for i in range(1, count+1)]
        self.tweak = lambda op, data, args, response: None
        self.visited = []
        self.endpoints = []
        self.usage_types = []

    def handle(self, req, **kw):
        parts = urlsplit(req.url)
        self.endpoints.append(parts.hostname)
        if ("." + self.region + ".") not in parts.hostname or kw.get("allow_redirects") is not False:
            raise AssertionError("unexpected scope")
        response = super().handle(req, **kw)
        op = self.log[-1][1]
        data = json.loads(response.content)
        args = parse_qs(parts.query)
        if op == "tenancies":
            data["homeRegionKey"] = self.key
        elif op == "regionSubscriptions":
            data[0]["regionKey"] = self.key
        elif op == "availabilityDomains":
            data = [dict(name=x, compartmentId=self.spec["tenancy"]) for x in reversed(self.names)]
        elif op in ("volumes", "bootVolumes"):
            self.visited.append((op, args["availabilityDomain"][0], args["compartmentId"][0]))
        elif op == "usage":
            self.usage_types.append(json.loads(req.body)["queryType"])
        elif req.method == "POST" and op == "instances":
            data["id"] = regional("instance", self.key.lower())
        self.tweak(op, data, args, response)
        response._content = json.dumps(data).encode("ascii")
        return response


class HomeRegion(unittest.TestCase):
    def setUp(self):
        self.f = fx.OneShot()
        self.f.setUp()
        self.addCleanup(self.f.doCleanups)
        self.stack = ExitStack()
        self.addCleanup(self.stack.close)
        self.stack.enter_context(patch.dict(os.environ, {"LOCALAPPDATA": str(self.f.base)}))
        self.slot = one_shot.Slot(self.f.base/"OCI Capacity Watch"/"once")

    def account(self, region="ap-tokyo-1", ram=6, short=False):
        f = self.f
        key, count = grant.region_entry(region)
        stem = {"us-ashburn-1": "US-ASHBURN", "us-phoenix-1": "PHX"}.get(region, region.upper())
        scope = key.lower() if short else region
        f.spec.update(region=region, domain="LAB:" + stem + "-AD-" + ("2" if count == 3 else "1"),
                      subnet=regional("subnet", scope), image=regional("image", scope),
                      nsg=regional("networksecuritygroup", scope))
        f.cfg.update(region=region)
        now = int(time.time())
        raw = review.sign(f.key, f.spec, {k: grant.digest(k.encode()) for k in grant.EVIDENCE}, now, now+600)
        f.ticket.write_bytes(raw)
        f.q.update(region=region, domain=f.spec["domain"], confirmed=grant.digest(raw), ram=ram)
        path = f.base/"placeholder.txt"
        path.write_text("Synthetic signer, no key")
        self.config = dict(f.cfg, key_file=str(path), fingerprint=":".join(["00"]*16))
        f.q["profile_binding"] = one_shot.profile_binding(self.config, f.q["confirmed"])
        self.stack.enter_context(patch.object(probe, "load_profile", return_value=self.config))
        self.cloud = Tenant(f, region, ram)
        self.cloud.install(self.stack)
        return self.cloud

    def call(self, verify=False, authorize=None):
        q = self.f.q
        if verify:
            q = dict(q, operation="preflight", ram=0, trigger="", confirmed="")
        return one_shot.run(q, authorize or self.f.approve)

    def blocked(self, reason):
        with self.assertRaisesRegex(grant.Hold, "^"+reason+"$"):
            self.call()
        self.assertEqual(self.cloud.launch, [])
        self.assertFalse(self.slot.marker.exists())
        self.assertEqual(self.f.checks, 0)

    def corrupt(self, op, change, reason):
        cloud = self.account()
        cloud.tweak = lambda name, data, args, r: change(data) if op == name else None
        self.blocked(reason)

    def statement(self, mutate, domain=grant.VERSION):
        f = self.f
        item = grant.parse(f.ticket.read_bytes())
        mutate(item["statement"])
        signature = f.key.sign(domain + grant.canonical(item["statement"]))
        item["signature"] = base64.b64encode(signature).decode()
        raw = grant.canonical(item)
        f.ticket.write_bytes(raw)
        f.q["confirmed"] = grant.digest(raw)

    def authorized(self, region, ram, short=False):
        cloud = self.account(region, ram, short)
        ready = self.call(True)
        self.assertEqual(ready["state"], "ready")
        self.assertEqual(ready["profile_binding"], self.f.q["profile_binding"])
        self.f.q["profile_binding"] = ready["profile_binding"]
        self.assertEqual((ready["home"], ready["home_key"], ready["domain"], ready["domain_count"]),
                         (region, cloud.key, self.f.spec["domain"], len(cloud.names)))
        self.assertEqual((ready["policy_version"], ready["catalog"]), (2, grant.CATALOG))
        self.assertEqual(cloud.launch, [])
        self.assertEqual(self.f.checks, 0)
        self.assertFalse(self.slot.marker.exists())
        self.assertEqual(self.call()["state"], "accepted")
        self.assertEqual(cloud.usage_types, ["USAGE_ONLY", "COST"]*2)
        for op in ("bootVolumes", "volumes"):
            for ad in cloud.names:
                self.assertEqual(cloud.visited.count((op, ad, self.f.spec["tenancy"])), 2)
        self.assertEqual(self.f.checks, 2)
        self.assertEqual(cloud.log[-2:], [("POST","computeCapacityReports"), ("POST","instances")])
        self.assertEqual(cloud.endpoints[-1], "iaas."+region+".oraclecloud.com")
        self.assertEqual(len(cloud.launch), 1)
        body = cloud.launch[0]
        self.assertEqual(body["shape"], "VM.Standard.A1.Flex")
        self.assertEqual(body["shapeConfig"], {"ocpus":1, "memoryInGBs":ram})
        self.assertEqual(body["sourceDetails"]["bootVolumeSizeInGBs"], 50)
        self.assertEqual(body["sourceDetails"]["bootVolumeVpusPerGB"], 10)
        self.assertFalse(body["createVnicDetails"]["assignPublicIp"])
        self.assertEqual(body["availabilityDomain"], self.f.spec["domain"])
        self.assertEqual(json.loads(self.slot.marker.read_bytes())["home"], region)
        self.assertEqual(json.loads(self.slot.receipt.read_bytes())["marker"], grant.digest(self.slot.marker.read_bytes()))
        with self.assertRaisesRegex(grant.Hold, "held"):
            self.call()
        self.assertEqual(len(cloud.launch), 1)

    def test_raw_home_string_is_not_a_boolean(self):
        self.corrupt("regionSubscriptions", lambda rows: rows[0].update(isHomeRegion="false"), "incomplete")

    def test_raw_owned_string_is_not_classic(self):
        self.corrupt("subscriptions", lambda d: d["items"][0].update(isClassicSubscription="false"), "incomplete")

    def test_raw_assigned_integer_is_not_classic(self):
        self.corrupt("assignedSubscriptions", lambda d: d["items"][0].update(isClassicSubscription=1), "incomplete")

    def test_raw_usage_quantity_is_not_a_boolean(self):
        self.corrupt("usage", lambda d: d["items"].append(
            dict(skuName="S", skuPartNumber="X", computedQuantity=False)), "incomplete")

    def test_raw_cost_boolean_after_valid_first_query(self):
        cloud = self.account()
        def answer(op, d, args, response):
            if op == "usage":
                row = dict(skuName="S", skuPartNumber="X", computedQuantity=0.0, computedAmount=0)
                if cloud.usage_types[-1] == "COST":
                    row.update(computedAmount=False)
                d["items"].append(row)
        cloud.tweak = answer
        self.blocked("incomplete")
        self.assertEqual(cloud.usage_types, ["USAGE_ONLY", "COST"])

    def test_raw_price_string_is_not_zero(self):
        self.corrupt("usage", lambda d: d["items"].append(
            dict(skuName="S", skuPartNumber="X", computedQuantity=0, unitPrice="0.0")), "incomplete")

    def test_raw_overage_must_be_a_string(self):
        self.corrupt("usage", lambda d: d["items"].append(
            dict(skuName="S", skuPartNumber="X", computedQuantity=0, overage=0)), "incomplete")

    def test_raw_zero_forecast_is_not_a_boolean(self):
        self.corrupt("usage", lambda d: d["items"].append(
            dict(skuName="S", skuPartNumber="X", computedQuantity=0, isForecast=0)), "incomplete")

    def raw_usage(self, fragment):
        cloud = self.account()
        original = cloud.handle
        def answer(req, **kw):
            result = original(req, **kw)
            if cloud.log[-1][1] == "usage":
                result._content = (b'{"items":[{"skuName":"S","skuPartNumber":"X","computedQuantity":0,'
                                   + fragment + b'}]}')
            return result
        cloud.handle = answer
        self.blocked("incomplete")
        self.assertEqual(cloud.usage_types, ["USAGE_ONLY"])

    def test_raw_duplicate_escaped_charge(self):
        self.raw_usage(b'"computedAmount":1,"computed\\u0041mount":0')

    def test_raw_subnormal_charge_rounded_to_zero(self):
        self.raw_usage(b'"computedAmount":1e-400')

    def test_raw_infinite_price(self):
        self.raw_usage(b'"listRate":Infinity')

    def test_raw_nan_discount(self):
        self.raw_usage(b'"discount":NaN')

    def test_raw_different_case_amount(self):
        self.raw_usage(b'"ComputedAmount":1,"computedAmount":0')

    def test_raw_inventory_wrong_empty_container(self):
        cloud = self.account()
        original = cloud.handle
        def answer(req, **kw):
            result = original(req, **kw)
            if cloud.log[-1][1] == "bootVolumes":
                result._content = b'{}'
            return result
        cloud.handle = answer
        self.blocked("incomplete")
        self.assertEqual(cloud.log[-1], ("GET", "bootVolumes"))

    def test_raw_count_boolean(self):
        self.corrupt("computeCapacityReports", lambda d: d["shapeAvailabilities"][0].update(
            availableCount=True), "incomplete")

    def test_raw_capacity_string_memory(self):
        self.corrupt("computeCapacityReports", lambda d: d["shapeAvailabilities"][0][
            "instanceShapeConfig"].update(memoryInGBs="6"), "incomplete")

    def test_raw_capacity_rounding(self):
        cloud = self.account()
        original = cloud.handle
        def answer(req, **kw):
            result = original(req, **kw)
            if cloud.log[-1][1] == "computeCapacityReports":
                self.assertIn(b'"ocpus": 1', result.content)
                result._content = result.content.replace(b'"ocpus": 1', b'"ocpus": 1.00000000000000003')
            return result
        cloud.handle = answer
        self.blocked("incomplete")
        self.assertEqual(cloud.log[-1], ("POST", "computeCapacityReports"))

    def test_raw_volume_size_fractional(self):
        self.boot_receipt(50.5, 10, "unknown")
        with self.assertRaisesRegex(grant.Hold, "held"):
            self.call()
        self.assertEqual(len(self.cloud.launch), 1)

    def test_raw_vpu_string(self):
        self.boot_receipt(50, "10", "unknown")

    def test_raw_false_quota_usage(self):
        self.corrupt("resourceAvailability", lambda d: d.update(used=False), "incomplete")

    def test_raw_fractional_usage_as_integer(self):
        self.corrupt("resourceAvailability", lambda d: d.update(used=0.5), "incomplete")

    def test_fractional_usage_inconsistent(self):
        self.corrupt("resourceAvailability", lambda d: d.update(fractionalUsage=0.01), "quota")

    def test_fractional_availability_inconsistent(self):
        self.corrupt("resourceAvailability", lambda d: d.update(fractionalAvailability=5.99), "quota")

    def test_fractional_usage_negative(self):
        self.corrupt("resourceAvailability", lambda d: d.update(fractionalUsage=-0.01), "quota")

    def test_quota_policy_lower_than_availability(self):
        self.corrupt("resourceAvailability", lambda d: d.update(effectiveQuotaValue=0.5), "quota")

    def test_consistent_fractional_availability_and_zero_charge(self):
        cloud = self.account()
        def answer(op, d, args, response):
            if op == "resourceAvailability":
                d.update(fractionalUsage=0.0, fractionalAvailability=12.25, effectiveQuotaValue=13.0)
            if op == "usage":
                d["items"].append(dict(skuName="S", skuPartNumber="X", computedQuantity=0, computedAmount=0.0,
                                        isForecast=False, overage="0.0", listRate=0))
        cloud.tweak = answer
        self.assertEqual(self.call()["state"], "accepted")
        self.assertEqual(len(cloud.launch), 1)

    def test_consent_rejects_new_key_reference_between_checks(self):
        cloud = self.account()
        ready = self.call(True)
        self.f.q["profile_binding"] = ready["profile_binding"]
        self.assertNotIn(str(self.f.base), json.dumps(ready))
        other = self.f.base/"alternate.txt"
        other.write_text("synthetic")
        before = list(cloud.log)
        with patch.object(probe, "load_profile", return_value=dict(self.config,key_file=str(other))):
            self.blocked("configuration")
        self.assertEqual(cloud.log, before)

    def test_consent_rejects_new_api_fingerprint_between_checks(self):
        cloud = self.account()
        ready = self.call(True)
        self.f.q["profile_binding"] = ready["profile_binding"]
        self.assertNotIn(self.config["fingerprint"], json.dumps(ready))
        before = list(cloud.log)
        with patch.object(probe, "load_profile", return_value=dict(self.config,fingerprint=":".join(["11"]*16))):
            self.blocked("configuration")
        self.assertEqual(cloud.log, before)

    def test_consent_rejects_missing_binding(self):
        cloud = self.account()
        del self.f.q["profile_binding"]
        self.blocked("configuration")
        self.assertFalse(cloud.log)

    def test_consent_rejects_binding_to_another_order(self):
        cloud = self.account()
        self.f.q["profile_binding"] = one_shot.profile_binding(self.config,"0"*64)
        self.blocked("configuration")
        self.assertFalse(cloud.log)

    def test_incomplete_subscription_date(self):
        self.corrupt("subscriptions", lambda d: d["items"][0].update(startDate="2020Z"), "incomplete")

    def test_wire_conflicting_spelling(self):
        self.raw_usage(b'"computed_amount":0.4,"computedAmount":0')

    def test_quota_policy_below_reported_fraction(self):
        self.corrupt("resourceAvailability", lambda d: d.update(
            fractionalAvailability=12.5, effectiveQuotaValue=12.0), "quota")

    def test_api_key_rotation_requires_new_approval(self):
        cloud = self.account()
        before = self.call(True)
        with patch.object(probe, "load_profile", return_value=dict(self.config,fingerprint=":".join(["22"]*16))):
            after = self.call(True)
            self.assertNotEqual(before["profile_binding"], after["profile_binding"])
            self.f.q["profile_binding"] = after["profile_binding"]
            self.assertEqual(self.call()["state"], "accepted")
        self.assertEqual(len(cloud.launch), 1)

    def test_legacy_phoenix_and_short_ocids(self):
        self.authorized("us-phoenix-1", 2, True)

    def test_ashburn_second_domain(self):
        self.authorized("us-ashburn-1", 6, True)

    def test_multiple_home_flags(self):
        self.corrupt("regionSubscriptions", lambda rows: rows.append(dict(rows[0], regionName="ap-seoul-1",regionKey="ICN")), "scope")

    def test_subscription_does_not_override_tenancy(self):
        self.corrupt("tenancies", lambda x: x.update(homeRegionKey="KIX"), "scope")

    def test_non_home_region_subscription(self):
        cloud = self.account()
        def elsewhere(op, data, args, r):
            if op == "tenancies":
                data["homeRegionKey"] = "SIN"
            if op == "regionSubscriptions":
                data[0]["isHomeRegion"] = False
                data.append(dict(data[0],isHomeRegion=True,regionName="ap-singapore-1",regionKey="SIN"))
        cloud.tweak = elsewhere
        self.blocked("scope")
        self.assertNotIn("subscriptions", [op for _, op in cloud.log])

    def test_subscription_not_ready(self):
        self.corrupt("regionSubscriptions", lambda x: x[0].update(status="IN_PROGRESS"), "scope")

    def test_subscription_key_alias(self):
        self.corrupt("regionSubscriptions", lambda x: x[0].update(regionKey="KIX"), "scope")

    def test_wrong_domain_owner(self):
        self.corrupt("availabilityDomains", lambda rows: rows[0].update(compartmentId="foreign"), "scope")

    def test_missing_off_target_domain(self):
        cloud = self.account("eu-frankfurt-1")
        cloud.tweak = lambda name, data, args, r: data.pop() if name=="availabilityDomains" else None
        self.blocked("incomplete")

    def test_overlapping_domain_ids(self):
        cloud = self.account("uk-london-1")
        cloud.tweak = lambda op, data, args, r: data[0].update(data[1]) if op=="availabilityDomains" else None
        self.blocked("incomplete")

    def test_unrelated_tenant_prefix(self):
        self.corrupt("availabilityDomains", lambda x: x[0].update(name="OTHER:AP-TOKYO-1-AD-1"), "scope")

    def test_used_volume_child_scope_other_ad_page_two(self):
        cloud = self.account("us-ashburn-1")
        child = "ocid1.compartment.oc1.." + "b"*32
        def inventory(op, rows, args, r):
            if op == "compartments":
                rows.append(dict(lifecycleState="ACTIVE",id=child))
            if op == "bootVolumes" and args["availabilityDomain"]==[cloud.names[2]] and args["compartmentId"]==[child]:
                if "page" not in args:
                    r.headers["opc-next-page"] = "second"
                else:
                    rows.append(dict(lifecycleState="AVAILABLE",compartmentId=child,availabilityDomain=cloud.names[2]))
        cloud.tweak = inventory
        self.blocked("existing")
        self.assertEqual(cloud.visited.count(("bootVolumes",cloud.names[2],child)), 2)

    def test_domestic_subnet_foreign_vcn(self):
        self.corrupt("subnets", lambda x: x.update(vcnId=regional("vcn","icn")), "network")

    def test_public_ip_or_traffic_cost_veto(self):
        self.account()
        self.statement(lambda d: d["policy"]["costs"].update(address=1, traffic=1))
        self.blocked("cost")
        self.assertEqual(self.cloud.log, [])

    def test_trial_balance_cannot_pay(self):
        self.account()
        self.statement(lambda d: d["policy"].update(usesTrialCredits=True))
        self.blocked("cost")

    def test_legacy_signature_domain(self):
        self.account()
        self.statement(lambda d: d["policy"].update(version=1), b"OCI Capacity Watch / single A1 / review v1\n")
        self.blocked("signature")

    def test_valid_signature_on_retired_catalog(self):
        self.account()
        self.statement(lambda d: d["policy"].update(catalog="0"*64))
        self.blocked("cost")

    def test_policy_from_another_home(self):
        self.account()
        self.statement(lambda d: d["policy"].update(homeKey="ICN"))
        self.blocked("cost")

    def test_absent_backup_quote_even_for_six(self):
        self.account()
        self.statement(lambda d: d["evidence"].pop("fallback"))
        self.blocked("cost")

    def test_volume_paid_scope_in_second_meter(self):
        cloud = self.account()
        def billed(op, data, args, r):
            if op == "usage" and cloud.usage_types[-1] == "COST":
                data["items"].append(dict(skuName="Synthetic",skuPartNumber="X",computedAmount=0.01))
        cloud.tweak = billed
        self.blocked("meter")
        self.assertEqual(cloud.usage_types, ["USAGE_ONLY", "COST"])

    def test_unrecognized_nonzero_usage(self):
        self.corrupt("usage", lambda d: d["items"].append(dict(skuName="Unidentified", skuPartNumber="X", computedQuantity=1)), "meter")

    def test_cost_zero_with_conflicting_quantity(self):
        cloud = self.account()
        def opposite(op, data, args, response):
            if op == "usage" and cloud.usage_types[-1] == "COST":
                data["items"].append(dict(skuName="A", skuPartNumber="X", computedAmount=0, computedQuantity=1))
        cloud.tweak = opposite
        self.blocked("meter")
        self.assertEqual(cloud.usage_types, ["USAGE_ONLY", "COST"])

    def test_quantity_zero_with_conflicting_cost(self):
        self.corrupt("usage", lambda d: d["items"].append(
            dict(skuName="A",skuPartNumber="X",computedAmount=0.01,computedQuantity=0)), "meter")

    def test_discount_even_with_zero_balance(self):
        self.corrupt("usage", lambda d: d["items"].append(
            dict(skuName="A",skuPartNumber="X",discount=1,computedAmount=0,computedQuantity=0)), "meter")

    def test_meter_absent_invalid_or_nonzero(self):
        tenant = self.f.spec["tenancy"]
        values = dict(sku_name="A",sku_part_number="X",computed_amount=0,computed_quantity=0.0,overage="0.0")
        readiness.require_zero_row(fx.NS(**values),"computed_amount",tenant)
        for key, value in (("is_forecast", 0), ("is_forecast", True), ("computed_amount", False),
                           ("computed_amount", None), ("computed_amount", float("nan")),
                           ("unit_price", 0.01), ("list_rate", 1), ("overages_flag", "Y"),
                           ("overage", 0), ("overage", "0.01"), ("attributed_usage", "?"),
                           ("attributed_cost", "-1"), ("tenant_id", "other")):
            with self.subTest(key=key, value=value), self.assertRaisesRegex(grant.Hold,"meter"):
                readiness.require_zero_row(fx.NS(**dict(values, **{key:value})),"computed_amount",tenant)

    def test_upgrade_after_preflight(self):
        cloud = self.account()
        self.assertEqual(self.call(True)["state"], "ready")
        cloud.tweak = lambda op,d,args,r: d["items"][0].update(paymentModel="PAY_AS_YOU_GO") if op=="subscriptions" else None
        self.blocked("billing")

    def test_home_changes_after_preflight(self):
        cloud = self.account()
        self.assertEqual(self.call(True)["state"], "ready")
        cloud.tweak = lambda op,d,args,r: d.update(homeRegionKey="KIX") if op=="tenancies" else None
        self.blocked("scope")

    def test_lost_ack_blocks_different_region(self):
        first = self.account()
        first.lost = True
        self.assertEqual(self.call()["state"], "unknown")
        self.assertEqual(len(first.launch), 1)
        later = self.account("ap-singapore-1", 2)
        with self.assertRaisesRegex(grant.Hold, "held"):
            self.call()
        self.assertEqual(later.log, [])
        self.assertFalse(self.slot.receipt.exists())

    def test_foreign_receipt_keeps_slot(self):
        cloud = self.account()
        cloud.tweak = lambda op,d,args,r: d.update(id=regional("instance","icn")) if op=="instances" and type(d) is dict else None
        self.assertEqual(self.call()["state"], "unknown")
        self.assertEqual(len(cloud.launch), 1)
        self.assertTrue(self.slot.marker.exists())
        self.assertFalse(self.slot.receipt.exists())

    def boot_receipt(self, size, vpu, outcome):
        cloud = self.account()
        def reply(op, data, args, response):
            if op=="instances" and type(data) is dict:
                data.update(sourceDetails=dict(sourceType="image", imageId=self.f.spec["image"],
                    bootVolumeSizeInGBs=size,bootVolumeVpusPerGB=vpu))
        cloud.tweak = reply
        self.assertEqual(self.call()["state"], outcome)
        self.assertEqual(len(cloud.launch),1)
        self.assertTrue(self.slot.marker.exists())
        self.assertEqual(self.slot.receipt.exists(),outcome=="accepted")

    def test_receipt_matching_boot_volume(self):
        self.boot_receipt(50,10,"accepted")

    def test_receipt_extra_boot_size_unsafe(self):
        self.boot_receipt(250,10,"unknown")

    def test_receipt_higher_storage_rate_unsafe(self):
        self.boot_receipt(50,20,"unknown")

    def test_profile_replaced_before_reservation(self):
        cloud = self.account()
        with patch.object(probe, "load_profile", side_effect=[self.config,dict(self.config,region="ap-seoul-1")]):
            with self.assertRaisesRegex(grant.Hold,"configuration"):
                self.call()
        self.assertFalse(self.slot.marker.exists())
        self.assertEqual(cloud.launch, [])

    def test_profile_removed_at_send(self):
        cloud = self.account()
        with patch.object(probe, "load_profile", side_effect=[self.config,self.config,FileNotFoundError()]):
            self.assertEqual(self.call()["state"],"unknown")
        self.assertTrue(self.slot.marker.exists())
        self.assertFalse(self.slot.receipt.exists())
        self.assertEqual(cloud.launch, [])

    def test_external_key_reference_change_at_send(self):
        cloud = self.account()
        with patch.object(probe, "load_profile", side_effect=[self.config,self.config,dict(self.config,key_file="another")]):
            self.assertEqual(self.call()["state"],"unknown")
        self.assertTrue(self.slot.marker.exists())
        self.assertEqual(cloud.launch, [])

    def test_replacement_at_last_confirmation(self):
        cloud = self.account()
        def confirm(*args):
            self.f.approve(*args)
            if self.f.checks == 2:
                self.statement(lambda d: d.update(id="2"*32))
            return True
        self.assertEqual(self.call(authorize=confirm)["state"], "unknown")
        self.assertEqual(self.f.checks, 2)
        self.assertEqual(cloud.launch, [])
        self.assertTrue(self.slot.marker.exists())

    def test_primary_becomes_available_during_fallback(self):
        cloud = self.account(ram=2)
        cloud.ram = 6
        self.assertEqual(self.call()["state"], "changed")
        self.assertEqual(cloud.launch, [])
        self.assertFalse(self.slot.marker.exists())

    def test_one_clock_tick_in_future_still_refused(self):
        cloud = self.account()
        stamp = dt.datetime.now(grant.UTC).replace(microsecond=712486)
        now = math.nextafter(stamp.timestamp(), -math.inf)
        self.assertLess(now, stamp.timestamp())
        cloud.tweak = lambda op,d,args,r: d.update(timeCreated=stamp.isoformat()) if op=="computeCapacityReports" else None
        with patch.object(one_shot,"time",fx.NS(time=lambda:now,monotonic=time.monotonic)):
            self.blocked("stale")

    def test_foreign_or_unsupported_region(self):
        for r in ("ap-chuncheon-1", "us-gov-ashburn-1", "ap-imaginary-9", "AP-OSAKA-1"):
            with self.subTest(region=r), self.assertRaisesRegex(grant.Hold, "scope"):
                grant.region_entry(r)

    def test_foreign_image_even_if_signed(self):
        self.account()
        self.statement(lambda d: d["spec"].update(image=regional("image","kix")))
        self.blocked("network")

    def test_v1_dispatch_slot_cannot_be_reset_by_upgrade(self):
        self.account("af-johannesburg-1")
        self.slot.reserve({"version":1, "state":"unknown"})
        with self.assertRaisesRegex(grant.Hold, "held"):
            self.call()
        self.assertEqual(self.cloud.log, [])

    def test_catalog_is_pinned_and_cross_checked_with_sdk(self):
        self.assertEqual(len(grant.REGIONS), 44)
        self.assertEqual([n for n,t in grant.REGIONS.items() if t[2]=="monitor"], ["ap-chuncheon-1"])
        with patch.object(Path, "read_bytes", return_value=b"changed"):
            with self.assertRaisesRegex(grant.Hold, "dependency"):
                grant.catalog()
        with patch.dict(fx.oci.regions.REGIONS_SHORT_NAMES, {"nrt":"ap-osaka-1"}):
            with self.assertRaisesRegex(grant.Hold, "scope"):
                readiness.sdk_region(fx.oci, "ap-tokyo-1")


def exercise(region, ram):
    def run(case):
        case.authorized(region, ram)
    return run


for index, (name, (_, _, mode)) in enumerate(sorted(grant.REGIONS.items())):
    if mode == "review":
        setattr(HomeRegion, "test_home_"+name.replace("-", "_"), exercise(name, (6, 2)[index%2]))


if __name__ == "__main__":
    suite = unittest.defaultTestLoader.loadTestsFromTestCase(HomeRegion)
    result = unittest.TextTestRunner(verbosity=2).run(suite)
    print("HOME_SDK", result.testsRun, "skips", len(result.skipped), "guard", fx.attempts)
    sys.exit(0 if result.wasSuccessful() and result.testsRun == 119 and not result.skipped and not fx.attempts else 1)
