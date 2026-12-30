using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using Fields=System.Collections.Generic.Dictionary<string,object>;

namespace CapacityWatch {
    internal static partial class Tests {
        static string WithInventory(long at,bool retry,Action<Fields,Fields,Fields> amend=null) {
            var row=JsonInput.Parse<Fields>(EvidenceLine(at));
            var round=Reports.Obj(row,"round");
            round["compartments"]=new[]{"PRIVATE-ROOT"};
            var entries=new List<object>();
            int index=0;
            foreach(string kind in new[]{"instances","bootVolumes","volumes"}) {
                if(kind=="bootVolumes" && retry)entries.Add(new {step=kind,page=1,attempt=1,sent=1,
                    compartmentIndex=0,result="read_timeout",ms=12000});
                entries.Add(new {step=kind,compartmentIndex=0,page=1,attempt=retry&&kind=="bootVolumes"?2:1,
                    sent=1,result="ok",http=200,requestSHA256=Util.Digest("trace-"+(++index)),records=0,more=false,ms=900});
            }
            round["inventory_reads"]=new {complete=true,retries=retry?1:0,pages=3,start=AtUtc(at),attempts=entries};
            if(retry)Reports.Obj(round,"errors")["inventory_recheck"]=new {code="FRESH_INVENTORY_ROUND_REQUIRED"};
            row=JsonInput.Parse<Fields>(Util.Json().Serialize(row));
            round=Reports.Obj(row,"round");
            if(amend!=null)amend(row,round,Reports.Obj(round,"inventory_reads"));
            return Util.Json().Serialize(row);
        }
        static Fields TraceAt(Fields trace,int k) {return (Fields)((IList)trace["attempts"])[k];}
        static void RunReviewChecks() {
            long now=Util.Now, t=now-18;
            var legacy=Counts(now,EvidenceLine(t));
            Confirm(legacy.Last.Review.Scan==InventoryScan.Legacy && legacy.Last.Inventory==Lookup.Recorded &&
                !legacy.Last.ObservationOnly,"pre-trace history remains descriptive only");
            Func<long,int,string> timed=(start,duration)=>WithInventory(start,false,(o,r,v)=>o["transition"]=new {at_utc=AtUtc(start+duration)});
            string slow=timed(now-250,91);
            var times=Counts(now,timed(now-1500,90),timed(now-1100,-1),timed(now-750,3800),slow,EvidenceLine(t));
            Confirm(times.Day.Slow==1 && times.Day.Timed==2 && times.Day.Total==5 && !times.Last.Slow,
                "slow check boundary ignores missing negative and future timestamps");
            Confirm(Counts(now,slow).Last.Slow && Counts(now,slow).Last.Good,"slow round retains capacity observation");
            Confirm(RejectLog(()=>RunHistory.FromRows(slow,new[]{timed(now-250,90)},now,System.Threading.CancellationToken.None)),
                "duration mismatch rejected");
            Confirm(!Counts(now,timed(now-2,60)).Last.RoundTicks.HasValue,"future end cannot support a measured interval");
            string clean=WithInventory(t,false);
            var ok=Counts(now,clean);
            Confirm(ok.Last.Review.Scan==InventoryScan.Observed && !ok.Last.ObservationOnly && ok.Last.Review.Pages==3 &&
                ok.Last.Inventory==Lookup.Recorded && ok.Last.Usage==Lookup.Recorded,"concrete three-list trace");
            string recovered=WithInventory(t,true);
            var trial=Counts(now,recovered);
            Confirm(trial.Last.Review.Scan==InventoryScan.Recovered && trial.Last.ObservationOnly &&
                trial.Last.Inventory==Lookup.Recorded && trial.Last.Good && trial.Last.Review.Pages==3,
                "inventory retry keeps capacity but blocks dispatch");
            var hybrid=Counts(now,WithInventory(t,true,(o,r,v)=>{
                Reports.Obj(r,"errors").Remove("inventory_recheck");o["mode"]="AUTO_CREATE_ARMED";o["auto_create_allowed"]=true;}));
            Confirm(hybrid.Last.ObservationOnly && hybrid.Decision(now).Contains("观察") &&
                !hybrid.Decision(now).Contains("开启"),"observed retry wins over apparent permission");
            var explicitFlag=Counts(now,WithInventory(t,false,(o,r,v)=>Reports.Obj(r,"errors")["inventory_recheck"]=null));
            Confirm(explicitFlag.Last.ObservationOnly,"inventory flag alone cannot be skipped");
            var stale=Counts(now,WithInventory(t,false,(o,r,v)=>o["transition"]=new {reason="FULL_OBSERVATION_EXPIRED"}));
            Confirm(stale.Last.Review.Expired && stale.Last.ObservationOnly && stale.Last.Good,"fresh capacity cannot renew an expired round");
            var late=Counts(now,WithInventory(t,false,(o,r,v)=>v["complete"]=false));
            Confirm(late.Last.Review.Scan==InventoryScan.Incomplete && late.Last.ObservationOnly &&
                late.Last.Inventory==Lookup.Unknown && late.Last.Usage==Lookup.Unknown && late.Last.Good,
                "interrupted trace cannot certify leftover fields");
            string multi=WithInventory(t,false,(o,r,v)=>{
                var first=TraceAt(v,0);first["more"]=true;var next=new Fields(first);
                next["more"]=false;next["requestSHA256"]=Util.Digest("page-2");next["page"]=2;
                var list=((IList)v["attempts"]).Cast<object>().ToList();
                list.Insert(1,next);v["attempts"]=list;v["pages"]=4;
            });
            Confirm(Counts(now,multi).Last.Review.Pages==4,"full continuation and final page");
            var negatives=new Dictionary<string,Action<Fields,Fields,Fields>> {
                {"null trace",(o,r,v)=>r["inventory_reads"]=null},
                {"string flag",(o,r,v)=>v["complete"]="true"},
                {"partial count",(o,r,v)=>v["pages"]=2},
                {"excess count",(o,r,v)=>v["pages"]=65},
                {"retry absent",(o,r,v)=>v["retries"]=1},
                {"retry repeated",(o,r,v)=>v["retries"]=2},
                {"bad start",(o,r,v)=>v["start"]="xx"},
                {"old timestamp",(o,r,v)=>v["start"]=AtUtc(t-86400)},
                {"clock sum",(o,r,v)=>TraceAt(v,0)["ms"]=59990},
                {"more active than listed",(o,r,v)=>Reports.Obj(r,"inventory")["boot_volumes"]=new[]{new {status="AVAILABLE"}}},
                {"missing list",(o,r,v)=>v.Remove("attempts")},
                {"deleted page",(o,r,v)=>TraceAt(v,0)["more"]=true},
                {"broken continuation",(o,r,v)=>TraceAt(v,1)["page"]=2},
                {"missing input",(o,r,v)=>TraceAt(v,1)["sent"]=false},
                {"missing ID",(o,r,v)=>TraceAt(v,2).Remove("requestSHA256")},
                {"repeated ID",(o,r,v)=>TraceAt(v,2)["requestSHA256"]=TraceAt(v,0)["requestSHA256"]},
                {"wrong ID shape",(o,r,v)=>TraceAt(v,1)["requestSHA256"]=new string('x',64)},
                {"http failure",(o,r,v)=>TraceAt(v,1)["http"]=429},
                {"malformed status",(o,r,v)=>TraceAt(v,2)["result"]=null},
                {"truncated scopes",(o,r,v)=>r["compartments"]=new[]{"PRIVATE-ROOT","PRIVATE-CHILD"}},
                {"unknown scope",(o,r,v)=>r.Remove("compartments")},
                {"wrong scope",(o,r,v)=>TraceAt(v,2)["compartmentIndex"]=1},
                {"shuffled steps",(o,r,v)=>TraceAt(v,0)["step"]="volumes"},
                {"negative records",(o,r,v)=>TraceAt(v,2)["records"]=-1},
                {"slow response",(o,r,v)=>TraceAt(v,1)["ms"]=60001},
                {"invalid time",(o,r,v)=>TraceAt(v,2)["ms"]=-1},
                {"missing page",(o,r,v)=>((IList)v["attempts"])[1]=null}
            };
            foreach(var x in negatives) {
                string bad=WithInventory(t,false,x.Value);
                var r=Counts(now,bad).Last;
                Confirm(r.Review.Scan==InventoryScan.Inconsistent && r.Inventory==Lookup.Unknown &&
                    r.Usage==Lookup.Unknown && r.ObservationOnly && r.Good,"trace rejected "+x.Key);
                Confirm(RejectLog(()=>RunHistory.FromRows(clean,new[]{bad},now,System.Threading.CancellationToken.None)),
                    "trace mismatch "+x.Key);
            }
            foreach(string k in new[]{"requestSHA256","ms","records"}) {
                var before=WithInventory(t,false,(o,r,v)=>{
                    if(k=="requestSHA256")TraceAt(v,0)[k]=Util.Digest("other");
                    else TraceAt(v,0)[k]=(int)TraceAt(v,0)[k]+1;
                });
                Confirm(RejectLog(()=>RunHistory.FromRows(before,new[]{clean},now,System.Threading.CancellationToken.None)),
                    "different valid trace rejected "+k);
            }
            var unfinished=Counts(now,WithInventory(t,false,(o,r,v)=>{
                Reports.Obj(r,"errors").Remove("r1");r["r1"]=new {status="IN_PROGRESS"};}));
            Confirm(unfinished.Last.PriorUnresolved,"live pending work item with no error");
            foreach(string key in new[]{"r1","transition","state","inventory_reads"}) {
                string changed=WithInventory(t,false,(o,r,v)=>{
                    if(key=="transition")o[key]=new {reason="FULL_OBSERVATION_EXPIRED"};
                    else if(key=="r1")r[key]=new {status="UNKNOWN"};
                    else if(key=="state")o[key]="CREATE_UNKNOWN";
                    else r.Remove(key);
                });
                Confirm(RejectLog(()=>RunHistory.FromRows(clean,new[]{changed},now,System.Threading.CancellationToken.None)),
                    "state mismatch rejected "+key);
            }
            var lag=Counts(now,WithInventory(t,false,(o,r,v)=>r["read_quality"]=new{elapsed_ms=90001}));
            Confirm(lag.Last.ObservationOnly && lag.Last.Review.Expired,"old observation with new capacity");
            var closedOnly=Counts(now,WithInventory(t,false,(o,r,v)=>TraceAt(v,1)["records"]=1));
            Confirm(!closedOnly.Last.ObservationOnly && closedOnly.Last.Review.Pages==3,
                "filtered terminal record cannot mimic an active instance");
            var after=Counts(now,recovered,WithInventory(t+6,false));
            Confirm(after.Last.Review.Pages==3 && !after.Last.ObservationOnly &&
                after.All.Total==2 && after.All.Available==0,"next full round does not retain retry label");
        }

        static void ReviewScreens(string folder,bool en) {
            L.English=en;
            var v=new RunInspector("","",true);
            string lang=en?"en":"zh";
            try {
                HiddenWindow(v.Window);long now=Util.Now;
                long at=now-16;
                v.Draw(Counts(now,WithInventory(at,true)),now);Pump();
                var s=Visible(v.Window);
                Confirm(s.Contains(en?"Inventory retry":"清单已重试") && s.Contains(en?"Observation only":"本轮仅供观察")
                    && s.Contains(en?"Both price proofs missing":"6 GB 和 2 GB 均缺凭据")
                    && s.Contains(en?"Old request unresolved":"旧请求未取得终态"),"recovery and dual proof on startup "+lang);
                Confirm(!Regex.IsMatch(s,"PRIVATE|trace-|fixture|DO-NOT-ECHO|NotAuthorizedOrNotFound|FRESH_INVENTORY|TEST:"),
                    "only labelled facts on screen "+lang);
                var notes=Visuals<System.Windows.FrameworkElement>(v.Window).Where(x=>x.Name=="InputNote" || x.Name=="FeeNote" ||
                    x.Name=="OldNote").Select(x=>System.Windows.Automation.AutomationProperties.GetName(x)).ToArray();
                Confirm(notes.Length==3 && notes.All(n=>n.Length>=10 && !n.Contains("PRIVATE")),"accessible notes "+lang);
                var sc=Visuals<ScrollViewer>(v.Window).First();
                if(folder!=null)Snapshot(v.Window,Path.Combine(folder,lang+"-retry.png"));
                v.Window.Width=790;v.Window.Height=578;Pump();
                Confirm(sc.ScrollableWidth<1 && sc.ScrollableHeight>0,"retry compact scrolling "+lang);
                v.Draw(Counts(now,WithInventory(now-118,false,(o,r,j)=>o["transition"]=new {at_utc=AtUtc(now-10)})),now);Pump();
                Confirm(Visible(v.Window).Contains(en?"Slow check":"整轮超过 90 秒") && Visible(v.Window).Contains("1 / 1"),"slow check visible "+lang);
                v.Draw(Counts(now,WithInventory(at,false,(o,r,j)=>j["complete"]=false)),now);Pump();
                Confirm(Visible(v.Window).Contains(en?"Incomplete inventory":"清单读取未完成"),"interrupted trace visible "+lang);
                v.Draw(Counts(now,WithInventory(at,false,(o,r,j)=>j["pages"]=9)),now);Pump();
                Confirm(Visible(v.Window).Contains(en?"Inconsistent inventory":"清单记录不一致"),"bad trace visible "+lang);
                v.Draw(Counts(now,WithInventory(at,false)),now);Pump();
                s=Visible(v.Window);
                Confirm(!s.Contains(en?"Inventory retry":"清单已重试") &&
                    s.Contains(en?"3 pages and usage":"3 页，已记录用量"),"retry warning replaced on complete read "+lang);
                if(folder!=null)Snapshot(v.Window,Path.Combine(folder,lang+"-trace.png"));
                v.Draw(Counts(now,WithInventory(at-7200,true)),now);Pump();
                s=Visible(v.Window);
                Confirm(s.Contains(en?"Stale · press F5":"快照过期，请按 F5") &&
                    !s.Contains(en?"Inventory retry":"清单已重试"),"expired advice suppressed "+lang);
                v.Draw(Counts(now,WithInventory(at,false,(o,r,j)=>o["transition"]=new {reason="FULL_OBSERVATION_EXPIRED"})),now);Pump();
                Confirm(Visible(v.Window).Contains(en?"Expired · wait":"整轮超时"),"round timeout visible "+lang);
                v.Draw(Counts(now,WithInventory(at,false,(o,r,j)=>o["intent"]=new {id="PRIVATE-ID"})),now);Pump();
                Confirm(Visible(v.Window).Contains(en?"do not resend":"禁止重发") && !Visible(v.Window).Contains("PRIVATE-ID"),
                    "intent warning takes precedence "+lang);
                v.Draw(Counts(now,WithInventory(at,false,(o,r,j)=>r["work_requests"]=new[]{new {status="ACCEPTED"}})),now);Pump();
                Confirm(Visible(v.Window).Contains(en?"Work requests recorded":"存在工作请求"),"existing work visible "+lang);
                v.Draw(Counts(now,WithInventory(at,false,(o,r,j)=>{Reports.Obj(r,"inventory")["instances"]=new[]{new {id="DO-NOT-ECHO"}};TraceAt(j,0)["records"]=1;})),now);Pump();
                Confirm(Visible(v.Window).Contains(en?"Check existing resources":"存在资源记录") &&
                    !Visible(v.Window).Contains("DO-NOT-ECHO"),"instance warning visible "+lang);
            } finally {v.Window.Close();L.English=false;}
        }
    }
}
