using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Fields=System.Collections.Generic.Dictionary<string,object>;

namespace CapacityWatch {
    // Descriptive, local-only data. Nothing here grants permission or supplies billing evidence.
    internal enum InventoryScan { Legacy, Incomplete, Inconsistent, Observed, Recovered }
    internal sealed class RunReview {
        public readonly InventoryScan Scan;
        public readonly bool Expired, Recheck, PriorPending, HasResources, ExistingWork, UnknownScope;
        public readonly bool IdentityRetry, InventoryRetry;
        public readonly int Pages;
        static readonly string[] Steps={"instances","bootVolumes","volumes"};

        static bool Error(Fields errors,string key) {return errors!=null && errors.ContainsKey(key);}
        static bool Flag(Fields source,string key,bool value) {return Object.Equals(Reports.Get(source,key),value);}
        static bool PositiveList(Fields source,string key) {
            var list=Reports.Get(source,key) as IList;
            return list!=null && list.Count>0;
        }
        public RunReview(Fields source,Fields round,Fields errors) {
            var trace=Reports.Obj(round,"inventory_reads");
            Scan=Inspect(source,round,trace);
            Pages=Scan==InventoryScan.Observed || Scan==InventoryScan.Recovered?Reports.Num(trace,"pages"):0;
            string why=Reports.Str(Reports.Obj(source,"transition"),"reason");
            Expired=why=="FULL_OBSERVATION_EXPIRED" || (Scan!=InventoryScan.Legacy &&
                Reports.Num(Reports.Obj(round,"read_quality"),"elapsed_ms")>90000);
            var prior=Reports.Obj(round,"r1");
            string state=Reports.Str(prior,"status");
            PriorPending=why=="OLD_WR_TERMINAL_UNPROVED" || state=="ACCEPTED" || state=="IN_PROGRESS";
            var inv=Reports.Obj(round,"inventory");
            HasResources=PositiveList(inv,"instances") || PositiveList(inv,"boot_volumes") || PositiveList(inv,"block_volumes");
            ExistingWork=PositiveList(round,"work_requests");
            UnknownScope=errors==null || Error(errors,"compartments");
            IdentityRetry=Error(errors,"identity_recheck") || Reports.Num(Reports.Obj(round,"identity_reads"),"retries")>0;
            InventoryRetry=Error(errors,"inventory_recheck") || why=="FRESH_INVENTORY_ROUND_REQUIRED" ||
                Reports.Num(trace,"retries")>0;
            Recheck=IdentityRetry || InventoryRetry || Expired || Error(errors,"read_resume") ||
                Flag(Reports.Obj(round,"read_quality"),"resume",true) ||
                Scan==InventoryScan.Inconsistent || Scan==InventoryScan.Incomplete;
        }

        // Never present an interrupted series as a recovered, complete read. Receive only
        // the compact trace, no raw request IDs or cursors. Old versions have no trace.
        static InventoryScan Inspect(Fields source,Fields round,Fields trace) {
            if(!round.ContainsKey("inventory_reads"))return InventoryScan.Legacy;
            if(Flag(trace,"complete",false))return InventoryScan.Incomplete;
            if(!Flag(trace,"complete",true))return InventoryScan.Inconsistent;
            var start=RunRow.Timestamp(Reports.Str(trace,"start"));
            var checkedAt=RunRow.Timestamp(Reports.Str(source,"checked_at_utc"));
            if(start==DateTimeOffset.MinValue || checkedAt==DateTimeOffset.MinValue || start<checkedAt ||
                (start-checkedAt).TotalSeconds>3600)return InventoryScan.Inconsistent;
            int pages=Reports.Num(trace,"pages"), retries=Reports.Num(trace,"retries");
            var rows=Reports.Get(trace,"attempts") as IList;
            var scopes=Reports.Get(round,"compartments") as IList;
            if(scopes==null || scopes.Count<1 || scopes.Count>21 || pages<3*scopes.Count || pages>64 ||
                (retries!=0 && retries!=1) || rows==null || rows.Count!=pages+retries)
                return InventoryScan.Inconsistent;
            var scopesSeen=new HashSet<string>(StringComparer.Ordinal);
            foreach(object value in scopes)
                if(String.IsNullOrWhiteSpace(value as string) || !scopesSeen.Add((string)value))
                    return InventoryScan.Inconsistent;
            var seen=new HashSet<string>(StringComparer.Ordinal);
            var totals=new long[3];long elapsed=0;
            int step=0, page=1, scope=0, attempt=1, retried=0;
            foreach(object obj in rows) {
                Fields row=obj as Fields;
                int ms=Reports.Num(row,"ms");
                if(scope>=scopes.Count || step>=3 || Reports.Num(row,"compartmentIndex")!=scope ||
                   Reports.Str(row,"step")!=Steps[step] || Reports.Num(row,"page")!=page ||
                   Reports.Num(row,"attempt")!=attempt || Reports.Num(row,"sent")!=1 || ms<0 || ms>60000)
                    return InventoryScan.Inconsistent;
                // Per-request milliseconds are rounded to nearest ms.
                elapsed+=ms;
                if(elapsed>60000+rows.Count)return InventoryScan.Inconsistent;
                string result=Reports.Str(row,"result");
                if(result!="ok") {
                    if(retried!=0 || retries!=1 || page!=1 || row.ContainsKey("http") ||
                       (result!="connect_timeout" && result!="read_timeout" && result!="dns_again" && result!="reset"))
                        return InventoryScan.Inconsistent;
                    retried=1;attempt=2;continue;
                }
                string id=Reports.Str(row,"requestSHA256");
                if(Reports.Num(row,"http")!=200 || Reports.Num(row,"records")<0 ||
                   !(Reports.Get(row,"more") is bool) || id==null || id.Length!=64 ||
                   !Regex.IsMatch(id,@"\A[a-f0-9]{64}\z") || !seen.Add(id))
                    return InventoryScan.Inconsistent;
                totals[step]+=Reports.Num(row,"records");
                attempt=1;
                if(Flag(row,"more",true)){page++;continue;}
                page=1;
                if(++step==3){step=0;scope++;}
            }
            if(retries!=retried || scope!=scopes.Count || step!=0 || page!=1 || attempt!=1)
                return InventoryScan.Inconsistent;
            var inventory=Reports.Obj(round,"inventory");
            int i=0;
            foreach(string key in new[]{"instances","boot_volumes","block_volumes"}) {
                // Active lists filter out terminal resources, but cannot gain extra resources.
                var active=Reports.Get(inventory,key) as IList;
                if(active==null || active.Count>totals[i++])return InventoryScan.Inconsistent;
            }
            return retried==1?InventoryScan.Recovered:InventoryScan.Observed;
        }
    }
}
