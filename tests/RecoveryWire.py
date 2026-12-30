"""Offline cross-component cases. The original fixture installs its network and file
audit guard before importing the SDK. No provider, cloud profile or listener is used."""
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
import Provision as fixtures
import datetime as dt
import json
import time
from email.utils import format_datetime
from types import SimpleNamespace
import unittest
from unittest.mock import patch

action=fixtures.action
probe=fixtures.probe
g=fixtures.g

class StableWire(unittest.TestCase):
    def setUp(self):
        self.sample=fixtures.OneShot()
        self.addCleanup(self.sample.doCleanups)
        self.sample.setUp()

    def test_recheck_must_have_distinct_root(self):
        for ident in ('trigger/edge','Trigger/new','TRIGGER','TRiGGer/A/B'):
            self.sample.fresh["capacity"]["request_id"]=ident
            self.sample.stop('stale')
            self.assertFalse(self.sample.slot.directory.exists())

    def test_ambiguous_identifiers(self):
        for value in (None,False,1,[],{},'','/a','//','a/','a//b','a,abc','value;extra','空','a+b','a b','a'*301):
            self.sample.fresh["capacity"]["request_id"]=value
            self.sample.stop('incomplete')
            self.assertFalse(self.sample.slot.directory.exists())

    def test_independent_uppercase_and_child(self):
        self.sample.fresh["capacity"]["request_id"]="ABC:019/RESPONSE/EDGE"
        self.assertEqual(self.sample.execute()['state'],'accepted')
        marker=json.loads(self.sample.slot.marker.read_bytes())
        self.assertEqual(marker['observed'],g.digest(b'report|abc:019'))
        self.assertEqual(len(self.sample.calls),1)

    def test_ambiguous_receipt(self):
        self.sample.reject_receipt(lambda response:response.headers.update({'opc-request-id':'mock//call'}))

    def test_alias_of_trigger_cannot_ack(self):
        self.sample.reject_receipt(lambda response:response.headers.update({'opc-request-id':'TRIGGER/new'}))

    def test_alias_of_recheck_cannot_ack(self):
        self.sample.fresh['capacity']['request_id']='Fresh/a'
        self.sample.reject_receipt(lambda response:response.headers.update({'opc-request-id':'fReSh/b'}))

    def test_retry_after_missing(self):
        for status in (429,503,504):
            result=probe.service_error(SimpleNamespace(status=status,headers={}))
            self.assertEqual(result["retry_after"],0)

    def test_retry_after_http_date(self):
        now=dt.datetime.now(dt.timezone.utc)
        stamp=format_datetime(now+dt.timedelta(seconds=1800),usegmt=True)
        result=probe.service_error(SimpleNamespace(status=503,headers={"ReTrY-aFtEr":stamp}))
        self.assertEqual(result["error"],"service")
        self.assertLessEqual(result["retry_after"],1801)
        self.assertGreaterEqual(result["retry_after"],1797)

    def test_ambiguous_retry_after_stops(self):
        for headers in ({"retry-after":"12","Retry-After":"77"},{"Retry-After":False},
             {"Retry-After":"22, 10"},{"retry-after":"0.3"},{"retry-after":"-1"},{"retry-after":"2147483648"},
             {"retry-after":"Tue, 02 Feb 2027 00:00:00"},{"retry-after":""},{"retry-after":"Sun, 02 Feb 2027 00:00:00 GMT"}):
            self.assertEqual(probe.service_error(SimpleNamespace(status=429,headers=headers)),{"error":"invalid"})

    def test_minimum_wait_boundaries(self):
        for value in ('0','24','000030','2147483647',' 8000 '):
            self.assertEqual(probe.service_error(SimpleNamespace(status=429,headers={"Retry-After":value})),
                             {"error":"throttle","retry_after":int(value)})

    def test_cost_components_both_sizes(self):
        d=json.loads(self.sample.raw)["statement"]
        for key in ('monthly6','monthly2','usesTrialCredits','paidOveragePossible','otherCreators','pendingRequest'):
            for wrong in (1,0.01,True,"0",None):
                altered=fixtures.copy.deepcopy(d)
                altered["policy"][key]=wrong
                with self.assertRaisesRegex(g.Hold,"cost"):g.check_statement(altered,time.time())
        for component in d['policy']['costs']:
            altered=fixtures.copy.deepcopy(d)
            altered['policy']['costs'][component]=0.01
            with self.assertRaisesRegex(g.Hold,"cost"):g.check_statement(altered,time.time())
        self.assertEqual(self.sample.calls,[])

    def test_four_separate_review_inputs(self):
        d=json.loads(self.sample.raw)["statement"]
        for first in g.EVIDENCE:
            for other in g.EVIDENCE:
                if first==other:continue
                altered=fixtures.copy.deepcopy(d)
                altered['evidence'][first]=altered['evidence'][other]
                with self.assertRaisesRegex(g.Hold,"cost"):g.check_statement(altered,time.time())
        self.assertEqual(self.sample.calls,[])

    def test_no_second_preference_after_unknown(self):
        flow=self.sample
        flow.q['ram']=6
        flow.fresh=fixtures.cap('AVAILABLE','AVAILABLE',1,1)
        def interrupted(client,sdk,body,token,guard):
            guard()
            flow.calls.append(body.shape_config.memory_in_gbs)
            raise TimeoutError()
        self.assertEqual(flow.execute(send=interrupted),{"state":"unknown"})
        self.assertEqual(flow.calls,[6])
        flow.q['ram']=2
        flow.fresh=fixtures.cap()
        flow.slot=action.Slot(flow.base/"test-slot")
        with self.assertRaisesRegex(g.Hold,'held'):flow.execute(send=interrupted)
        self.assertEqual(flow.calls,[6])

    def test_wrong_shape_has_no_second_try(self):
        self.sample.q['ram']=6
        self.sample.fresh=fixtures.cap("OUT_OF_HOST_CAPACITY","AVAILABLE",0,2)
        self.assertEqual(self.sample.execute(),dict(state='changed'))
        self.assertEqual(self.sample.calls,[])
        self.assertFalse(self.sample.slot.directory.exists())

    def test_revocation_during_approval(self):
        def remove(*_):
            self.sample.ticket.unlink()
            return True
        with self.assertRaises(g.Hold):self.sample.execute(approve=remove)
        self.assertEqual(self.sample.calls,[])
        self.assertFalse(self.sample.slot.directory.exists())

    def test_failure_after_reservation_locks(self):
        with patch.object(self.sample.slot,'acknowledge',side_effect=OSError()):
            self.assertEqual(self.sample.execute(),dict(state='unknown'))
        self.assertTrue(self.sample.slot.marker.exists())
        self.assertEqual(len(self.sample.calls),1)
        with self.assertRaisesRegex(g.Hold,'held'):self.sample.execute()
        self.assertEqual(len(self.sample.calls),1)

if __name__=="__main__":
    suite=unittest.defaultTestLoader.loadTestsFromTestCase(StableWire)
    expected=suite.countTestCases()
    result=unittest.TextTestRunner(verbosity=2).run(suite)
    print("RECOVERY_WIRE",result.testsRun,"SKIPS",len(result.skipped),"GUARD",fixtures.attempts)
    sys.exit(0 if expected==16 and result.testsRun==expected and result.wasSuccessful() and not result.skipped and not fixtures.attempts else 1)
