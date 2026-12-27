using System;
using System.Linq;
using System.Threading;

namespace CapacityWatch {
    // Keep the raw report constant and move only the poll clock, or change just one input field.
    internal static class ReportIdentityChecks {
        const long Epoch=1740000000;
        const string Primary="{\"status\":\"AVAILABLE\",\"available_count\":7,\"fault_domain\":null}";
        const string Backup="{\"status\":\"OUT_OF_HOST_CAPACITY\",\"available_count\":0,\"fault_domain\":null}";
        static string At(int offset) {return DateTimeOffset.FromUnixTimeSeconds(Epoch+offset).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ",Util.Inv);}
        static string Input(int observed,string first=Primary,bool secondaryFirst=false,string id="rep",int report=0) {
            string a="\"FORMAL\":["+first+"]",b="\"TEMP\":["+Backup+"]";
            return "{\"region\":\"ap-osaka-1\",\"tenancy\":\"demo\",\"interval_seconds\":300,"+
                "\"checked_at_utc\":\""+At(observed)+"\",\"launch_attempts\":2,\"auto_create_allowed\":false,"+
                "\"mode\":\"MONITORING_ONLY\",\"round\":{\"errors\":{},\"capacity\":{\"request_id\":\""+id+
                "\",\"generated_at\":\""+At(report)+"\",\"rows\":{"+(secondaryFirst?b+","+a:a+","+b)+"}}}}";
        }
        static RunHistory Load(params string[] lines) {
            return RunHistory.FromRows(lines.Last(),lines,Epoch+3600,CancellationToken.None);
        }
        static bool SamePair(string a,string b) {
            try {
                var h=RunHistory.FromRows(a,new[]{b},Epoch+2,CancellationToken.None);
                return h.All.Good==1 && h.Last.Observation.A.Count==7;
            }catch(RunDataError){return false;}
        }
        static bool Once(string a,string b) {
            var h=Load(a,b);
            return h.All.Good==1 && h.All.Total==2 && h.All.Unknown==1 && h.Duplicates==1 && h.All.Preferred==1
                && h.First.Good && !h.Last.Good && h.OrderCount=="2" && h.LatestGood==h.First;
        }
        static bool Conflict(string a,string b) {
            var h=Load(a,b);
            return h.All.Good==0 && h.All.Unknown==2 && h.Duplicates==1 && h.LatestGood==null;
        }
        public static void Verify(Action<bool,string> check) {
            string baseline=Input(0);
            foreach(int seconds in new[]{1,60,61,300,600,3600})
                check(Once(baseline,Input(seconds)),"report replay after "+seconds+" seconds preserves the first valid observation");
            string swapped="{\"fault_domain\":null,\"available_count\":7,\"status\":\"AVAILABLE\"}";
            check(Once(baseline,Input(1,Primary,true)),"report duplicate with role keys reordered");
            check(SamePair(baseline,Input(0,Primary,true)),"report snapshot with role keys reordered");
            check(Once(baseline,Input(1,swapped)),"report duplicate with member keys reordered");
            check(SamePair(baseline,Input(0,swapped)),"report snapshot with member keys reordered");
            string extra=Primary.Insert(1,"\"extra\":{\"z\":1,\"a\":[{\"b\":true,\"a\":null}]},");
            string sorted=swapped.Insert(1,"\"extra\":{\"a\":[{\"a\":null,\"b\":true}],\"z\":1},");
            check(Once(Input(0,extra),Input(300,sorted,true)),"report recursive ordering in late repeated rows");
            check(SamePair(Input(0,extra),Input(0,sorted,true)),"report recursive ordering in snapshot");
            check(!SamePair(Input(0,extra),Input(0,sorted.Replace("\"z\":1","\"z\":2"))),"report different nested details block pairing");
            check(Conflict(baseline,Input(1,swapped.Replace(":7",":9"))),"report quantity changes revoke original");
            check(Conflict(baseline,Input(600,swapped.Replace(":7",":9"))),"report late quantity changes still revoke original");
            check(Conflict(baseline,Input(600,id:"REP/other")),"report case-insensitive root does not hide a different identifier");
            check(Conflict(baseline,Input(600,report:600)),"report root reused with a later generation timestamp");
            check(Conflict(baseline,Input(1,swapped.Replace(":7",":\"7\""))),"report textual quantity is a different input");
            string seq=Primary.Insert(1,"\"labels\":[\"a\",\"b\"],");
            check(Conflict(Input(0,seq),Input(1,seq.Replace("\"a\",\"b\"","\"b\",\"a\""))),"report array order remains significant");
            check(Conflict(Input(0,seq),Input(1,seq.Replace("\"a\",\"b\"","\"a,b\""))),"report array boundaries remain significant");
            check(Once(baseline,Input(300).Replace("\"errors\":{}","\"errors\":{\"identity\":{\"http\":504}}")),"report coordinator error on duplicate cannot retract earlier data");
            var recovered=Load(baseline,Input(61),Input(300,swapped,true),Input(600),Input(900,id:"second",report:900));
            check(recovered.All.Total==5 && recovered.All.Good==2 && recovered.Duplicates==3 &&
                recovered.Last.Good && recovered.LatestGood==recovered.Last,"report independent observation after multiple stale duplicates");
            var conflict=Load(baseline,Input(1,swapped),Input(300,Backup),Input(600,Primary));
            check(conflict.All.Total==4 && conflict.All.Good==0 && conflict.Duplicates==3,"report repeated copy cannot rehabilitate disputed content");
            check(Once(baseline,Input(61).Replace(At(0),At(0).Replace("Z","+00:00"))),"report equal absolute timestamp at another representation");
        }
    }
}
