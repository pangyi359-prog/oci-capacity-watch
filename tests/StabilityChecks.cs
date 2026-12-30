using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace CapacityWatch {
    internal static class StabilityChecks {
        [STAThread] public static int Main(string[] args) {return Tests.StabilityEntry(args);}
    }
    internal static partial class Tests {
        static void Confirm(bool ok,string name){Expect(ok,"v080 "+name);}
        static void MustFail(Action action,string name) {
            try {action();}catch(InvalidDataException) {Confirm(true,name);return;}
            throw new Exception("Expected invalid data for "+name);
        }
        static Sample Certain(long time,int variant=2) {
            var s=Live(variant,time);
            s.Id=Util.Digest("fixture-"+time+"-"+variant);
            return s;
        }
        static bool Advance(Book b,Sample s,long time) {
            b.BeginCloud(time,300);
            var prior=b.Rows.FirstOrDefault();
            var x=b.Accept(s,time,true,false);
            return b.FinishCloud(x,time,300,prior);
        }
        static void PaceChecks() {
            var cfg=CloudOpts();
            File.WriteAllText(cfg.Python,"Local file only, never executed.");
            long t=Util.Now-36000;
            foreach(var issue in new[]{Issue.Auth,Issue.Forbidden,Issue.Connection,Issue.Throttled,Issue.Timeout,
                    Issue.Missing,Issue.Stale,Issue.Partial,Issue.Invalid,Issue.Dependency,Issue.Clock,Issue.Protocol,Issue.Scope}) {
                var store=new LocalStore(TempDir());
                Book b=store.Load(cfg);
                Confirm(!Advance(b,Sample.Bad(issue,t),t) && b.Recovery==1 && !b.OpenRead,"suppress "+issue);
                store.Save(cfg,b);b=store.Load(cfg);
                Confirm(b.NextCloud>=t+300 && b.Pulses.Count==1 && !Observations.KnownPair(Observations.Kind(b.Pulses[0])),"retained "+issue);
                long next=b.NextCloud;
                Confirm(!Advance(b,Certain(next),next) && b.Recovery==2 && b.Rows[0].Alert==1,"alert only "+issue);
                store.Save(cfg,b);b=store.Load(cfg);
                Confirm(Advance(b,Certain(b.NextCloud,1),b.NextCloud) && b.Recovery==0 && b.Pulses.Count==3,"second distinct "+issue);
            }
            var disk=new LocalStore(TempDir());
            var book=disk.Load(cfg);
            Confirm(Advance(book,Certain(t),t),"uninterrupted first pair");
            book.BeginCloud(t+300,300);disk.Save(cfg,book);
            book=disk.Load(cfg);
            Confirm(book.OpenRead && book.NextCloud==t+600 && book.Pulses.Count==1,"begin marker survives interruption");
            Confirm(!Advance(book,Certain(t+600),t+600) && book.Recovery==2,"reopen observation only");
            var x=Certain(t+900,1);
            x.A=new Reading(Capacity.Unsupported,0);
            Confirm(!Advance(book,x,t+900) && book.Recovery==1,"unsupported interrupts recovery");
            Confirm(!Advance(book,Certain(t+1200),t+1200),"must resume again");
            Confirm(!Advance(book,book.Rows[0],t+1500) && book.Recovery==1,"same object cannot count twice");
            Confirm(Observations.Kind(book.Pulses.Last())==Signal.Other,"duplicate remains inconclusive");
            var old=Util.Json().Serialize(new { Version=1,ScopeKey=cfg.Scope(),LatestId="",CurrentRegion="",Rows=new Sample[0],Failures=2 });
            var legacy=JsonInput.Parse<Book>(old);
            Confirm(legacy.Valid(cfg.Scope()) && legacy.Pulses.Count==0,"070 history loads without inventing points");
            Confirm(!Advance(legacy,Certain(t),t) && legacy.Recovery==2,"legacy error conservatively recovers");
            var store2=new LocalStore(TempDir());
            var pending=store2.Load(cfg);
            pending.BeginCloud(t,300);store2.Save(cfg,pending);
            var session=new Session(store2,cfg,(c,n,ct)=>Certain(Util.Now,1));
            int dispatch=0,alerts=0;
            session.Observed+=sample=>dispatch++;
            session.Alerted+=sample=>alerts++;
            session.SetWatching(true);Wait(session.Check());
            Confirm(alerts==1 && dispatch==0 && session.Latest.Winner()==2,"interrupted direct read shows alert without action");
            var saved=store2.Load(cfg);
            Confirm(!saved.OpenRead && saved.Recovery==2 && saved.Pulses.Count==1,"durable recovery before alert");
            var blocked=new LocalStore(TempDir());
            var bad=blocked.Load(cfg);
            bad.BeginCloud(t,300);
            blocked.Save(cfg,bad);
            var slow=new ManualResetEventSlim();
            var interrupted=new Session(blocked,cfg,(c,n,ct)=>{slow.Wait(2500);return Certain(Util.Now);});
            interrupted.Observed+=sample=>dispatch++;interrupted.SetWatching(true);
            var wait=interrupted.Check();interrupted.Stop();slow.Set();Wait(wait);
            Confirm(blocked.Load(cfg).OpenRead && dispatch==0 && !interrupted.Watching,"cancel never clears pending read");
            var store3=new LocalStore(TempDir());
            var session3=new Session(store3,cfg,(c,i,ct)=>{throw new IOException();});
            session3.SetWatching(true);Wait(session3.Check());
            Confirm(store3.Load(cfg).Recovery==1 && session3.Cooling(Util.Now),"thrown read requires a new pair");
            int watch=0;
            var prior=new LocalStore(TempDir());
            var b2=prior.Load(cfg);
            Advance(b2,Sample.Bad(Issue.Timeout,t),t);
            Advance(b2,Certain(t+600,1),t+600);
            prior.Save(cfg,b2);
            var stable=new Session(prior,cfg,(c,i,ct)=>Certain(Util.Now));
            stable.Observed+=v=>{var state=prior.Load(cfg);if(state.OpenRead || state.Recovery!=0 || state.Pulses.Count!=3)throw new Exception();watch++;};
            stable.SetWatching(true);Wait(stable.Check());Wait(stable.Check());
            Confirm(watch==1,"only new saved clean pair reaches observer");
        }
        static void DelayChecks() {
            long stamp=Util.Now;
            double elapsed=1;
            var delay=new RequestClock(()=>elapsed);
            var a=new Book{ScopeKey="a",NextCloud=stamp+987};
            var b=new Book{ScopeKey="b",NextCloud=stamp+300};
            delay.Remember(a,stamp);
            delay.Remember(b,stamp);
            elapsed+=300;
            Confirm(delay.Earliest(a,stamp+3600)==stamp+3600+687,"server pause survives clock forward");
            Confirm(delay.Earliest(b,stamp+300)==stamp+300,"separate monitored scopes");
            Confirm(delay.Earliest(a,stamp-1000)==stamp+987,"clock rewind keeps UTC floor");
            elapsed+=686.9;
            Confirm(delay.Earliest(a,stamp+3600)==stamp+3601,"fractional remaining delay rounds up");
            elapsed+=1;
            Confirm(delay.Earliest(a,stamp+3600)<=stamp+3600,"elapsed delay can finish");
            Confirm(!RequestClock.Skewed(stamp,stamp+2,1.3) && !RequestClock.Skewed(stamp,stamp+5,0),"small clock differences tolerated");
            Confirm(RequestClock.Skewed(stamp,stamp-1,0) && RequestClock.Skewed(stamp,stamp+60,2) &&
                RequestClock.Skewed(stamp,stamp+1,Double.NaN),"unreliable elapsed read");
            var row=LogLine(stamp-5);
            string other=row.Replace("\"identity\":{","\"identity\":{\"request_id\":\"different\",");
            Confirm(RejectLog(()=>RunHistory.FromRows(row,new[]{other},stamp,CancellationToken.None)),"pair binds identity observation");
        }
        static void CorrelationChecks() {
            long now=Util.Now;
            var c=CloudOpts();
            string nonce=new string('b',32);
            Func<string,long,Sample> probe=(id,t)=>Reports.Bridge(Util.Json().Serialize(new{version=1,nonce=nonce,
                region=c.Region,domain=c.Domain,fd=c.Fault,primary=c.Primary.Key(),secondary=c.Secondary.Key(),
                capacity=Cap(t,new[]{Empty()},new[]{Available(1)},id)}),c,t-2,t,nonce);
            var h=new Book{ScopeKey=c.Scope()};
            var first=probe("ABC:019/first",now-600);
            var second=probe("aBC:019/other",now-300);
            Confirm(first.Id==Util.Digest("report|abc:019") && first.Id==second.Id,"same family as bridge");
            Confirm(Advance(h,first,now-600) && !Advance(h,second,now-300) && h.Recovery==1 &&
                h.Rows[0].Problem==Issue.Protocol,"changed suffix cannot become a second read");
            foreach(var bad in new[]{"part//id","/first","head/","a,b","a b","a\r","a;b","首","a+b",new string('b',301)}) {
                var sample=probe(bad,now);
                Confirm(sample.Winner()==0 && (sample.Problem==Issue.Protocol || sample.Problem==Issue.Invalid),
                    "ambiguous id "+Util.Digest(bad).Substring(0,12));
            }
            foreach(var value in new[]{"-1","1.5","true","null","\"13\"","2147483648"}) {
                string raw="{\"version\":1,\"nonce\":\""+nonce+"\",\"error\":\"throttle\",\"retry_after\":"+value+"}";
                Confirm(Reports.Bridge(raw,c,now,now,nonce).Problem==Issue.Protocol,"malformed delay "+value);
            }
            var old=new Book{ScopeKey=c.Scope()};
            old.Accept(Certain(now-300),now-300,false,false);
            Confirm(old.Version==1 && !Advance(old,probe("new/1",now),now) && old.Recovery==2 && old.Version==2,
                    "earlier direct identifiers need an observation after upgrade");
            old.Version=1;
            Confirm(!old.Valid(c.Scope()),"new observation data cannot masquerade as v1");
            old.Version=2;
            old.BeginCloud(now+300,300);
            var clockError=old.Accept(Sample.Bad(Issue.Clock,now-1),now-1,false,false);
            Confirm(!old.FinishCloud(clockError,now-1,300,null) && old.Recovery==1 && old.OpenRead &&
                old.Pulses.Count==1 && old.NextCloud==now+600,"clock rollback retains read and deadline");
            int combinations=0;
            foreach(Capacity a in Enum.GetValues(typeof(Capacity)))foreach(Capacity b in Enum.GetValues(typeof(Capacity))) {
                foreach(int n in new[]{-1,0,1,7})foreach(int m in new[]{-1,0,1,7}) {
                    var pair=Certain(now);
                    pair.A=new Reading(a,n);pair.B=new Reading(b,m);
                    bool pa=a==Capacity.Available && n>0,pb=b==Capacity.Available && m>0;
                    bool ea=a==Capacity.Empty && n==0,eb=b==Capacity.Empty && m==0;
                    int want=(pa||ea) && (pb||eb)?(pa?6:pb?2:0):0;
                    if(LaunchGate.Preferred(pair)!=want || Observations.KnownPair(Observations.Of(pair,true,false))!=((pa||ea)&&(pb||eb)))
                        throw new Exception("Pair rule failed "+a+" "+b+" "+n+" "+m);
                    combinations++;
                }
            }
            Confirm(combinations==256,"all 256 target and quantity combinations");
        }
        static void CompactChecks() {
            var t=Util.Now;
            foreach(Signal signal in Enum.GetValues(typeof(Signal))) {
                foreach(int p in new[]{60,300,3600}) {
                    long word=Observations.Pack(t,p,signal);
                    Confirm(Observations.Period(word)==p && Observations.Kind(word)==signal && Observations.At(word)==t,"round trip "+signal+" "+p);
                }
            }
            MustFail(()=>Observations.Pack(t,59,Signal.Empty),"interval low");
            MustFail(()=>Observations.Pack(t,3601,Signal.Empty),"interval high");
            MustFail(()=>Observations.Pack(0,300,Signal.Empty),"stamp zero");
            MustFail(()=>Observations.Pack(t,300,(Signal)99),"bad signal");
            var c=CloudOpts();
            var disk=new LocalStore(TempDir());
            var b=disk.Load(c);
            b.Version=2;
            long z=t-30*86400L;
            for(int i=0;i<43200;i++) {
                long stamp=z+60*i;
                Observations.Append(b.Pulses,stamp,60,(Signal)(i%8));
                if(i>=43200-180)b.Accept(Certain(stamp),stamp,true,false);
            }
            Confirm(b.Pulses.Count==43200 && b.Rows.Count==180 && b.Valid(c.Scope()),"full 30 days plus original detail ring");
            disk.Save(c,b);
            Confirm(Directory.GetFiles(disk.DirectoryPath).Length==1 && new FileInfo(Directory.GetFiles(disk.DirectoryPath)[0]).Length<1048576,"retained payload fits old read limit");
            var copy=disk.Load(c);
            Confirm(copy.Pulses.SequenceEqual(b.Pulses) && copy.Rows.Count==180,"verified book reopens at full rate");
            var r=Reliability.Direct(copy,t-1);
            Confirm(r.Day.All.Count==1440 && r.Week.All.Count==10080 && r.Month.All.Count==43200,"sliding retention by hour");
            Confirm(r.Month.All.First==10800 && r.Month.All.Second==10800 && r.Month.All.Selectable==16200 &&
                    r.Month.All.Fallback==5400 && r.Month.All.Empty==5400 && r.Month.All.Unknown==21600,"30 day algebra");
            Confirm(r.Month.DaysObserved==30 && r.Month.Gaps==0 && r.Month.Segments.Sum(a=>a.Good)==21600 &&
                    r.Day.Hours.All(a=>a.Count==60),"segments and hours conserve checks");
            Observations.Append(copy.Pulses,t,60,Signal.First);
            Confirm(copy.Pulses.Count==43200 && Observations.At(copy.Pulses[0])==z+60,"moving window evicts exact lower edge");
            MustFail(()=>Observations.Append(copy.Pulses,t,60,Signal.Empty),"refuse repeated time");
            MustFail(()=>Observations.Append(copy.Pulses,t-1,60,Signal.Empty),"refuse backwards time");
            long value=copy.Pulses[0];
            copy.Pulses[1]=value;
            Confirm(!copy.Valid(c.Scope()),"duplicate pulse rejected");
            copy.Pulses=new List<long>{value|15};
            Confirm(!copy.Valid(c.Scope()),"unknown encoding rejected");
            copy.Pulses=null;Confirm(!copy.Valid(c.Scope()),"missing list rejected");
            copy.Pulses=new List<long>();copy.Recovery=3;
            Confirm(!copy.Valid(c.Scope()),"bad recovery state rejected");
            MustFail(()=>disk.Save(c,copy),"invalid history never overwrites original");
            Confirm(disk.Load(c).Pulses.Count==43200,"prior bytes still usable");
            Confirm(disk.Load(new Settings{Mode=Modes.Cloud,Region="eu-frankfurt-1"}).Pulses.Count==0,"per scope isolation");
            var full=Reliability.Direct(disk.Load(c),t+31*86400L);
            Confirm(full.Month.All.Count==0 && full.Month.All.Validity=="—","aged-out observations unavailable");
            var a1=new Tally{Good=2999,Count=3000};
            Confirm(a1.Validity==">99.9%" && new Tally{Good=1,Count=3000}.Validity=="<0.1%","never round away a failure or a success");
        }
        static void StatsChecks() {
            long now=Util.Now;
            var stats=new Reliability(now);
            foreach(int age in new[]{2592000,2591999,604800,604799,86400,86399,3600,3599,0,-1})stats.Add(now-age,300,Signal.Empty);
            Confirm(stats.Month.All.Count==8 && stats.Week.All.Count==6 && stats.Day.All.Count==4 && stats.Ahead==1,"half-open periods exclude future");
            Confirm(stats.Day.Hours[23].Count==2 && stats.Day.Hours[22].Count==1 && stats.Day.Hours[0].Count==1,"hour boundaries");
            var s=new Reliability(now);
            s.Add(now-2101,300,Signal.Identity);
            s.Add(now-2000,300,Signal.Link);
            s.Add(now-1400,300,Signal.First);
            s.Add(now-1200,300,Signal.Limit);
            s.Add(now-599,300,Signal.Both,true);
            s.Add(now-300,300,Signal.Second);
            s.Add(now,300,Signal.Other);
            var w=s.Day;var a=w.All;
            Confirm(w.Gaps==1 && w.LongestSpacing==601 && w.Recovered==1 && w.Interrupted==1 && w.CurrentRun==1 && w.LongestRun==2,"two intervals exact, no imputed recovery across a gap");
            Confirm(a.Identity==1 && a.Link==1 && a.Limited==1 && a.Other==1 && a.Unknown==4 &&
                a.Good==3 && a.Validity=="42.9%","failure classes disjoint");
            Confirm(a.First==2 && a.Second==2 && a.Both==1 && a.Fallback==1 && a.Selectable==3 && a.Empty==0,"both sightings with one choice");
            Confirm(w.LastPrimary==now-599 && w.LastSecondary==now-300 && w.LastUnknown==now &&
                    w.LastRecovery==now-1400 && w.Deferred==1,"last confirmed observations and recovery only");
            foreach(Coverage range in new[]{s.Day,s.Week,s.Month}) {
                Confirm(range.Segments.Sum(x=>x.Count)==a.Count && range.Days.Sum(x=>x.Good)==a.Good &&
                     range.Days.Sum(x=>x.Fallback)==a.Fallback,"conserve window "+range.Days.Length);
            }
            long t=now-20;
            var log=Counts(now,LogLine(t-1800,1,0,0,"family/root"),LogLine(t-1500,0,2,0,"Family/edge"),
                LogLine(t-1200,failure:"capacity"),LogLine(t-900,failure:"identity"),LogLine(t-600,failure:"coordinator"),
                LogLine(t-300,1,2),LogLine(t,0,2));
            var month=log.Quality.Month.All;
            Confirm(log.Duplicates==1 && month.Good==2 && month.Other==2 && month.First==1 && month.Second==2,"rollups computed after collision resolution");
            Confirm(month.Identity==1 && month.Limited==1 && month.Link==1 && month.Count==log.All.Total,"log classes precedence");
            var line=LogLine(t,1,2);
            foreach(var fragment in new[]{"\"read_quality\":{\"class\":\"x\"}","\"identity_reads\":{\"complete\":false}",
                     "\"read_stages\":{}"}) {
                string changed=line.Replace("\"round\":{","\"round\":{"+fragment+",");
                Confirm(RejectLog(()=>RunHistory.FromRows(line,new[]{changed},now,CancellationToken.None)),"pair binds "+fragment.Split('"')[1]);
            }
            foreach(string field in new[]{"read_control","read_hold","polling_mode","next_check_utc"}) {
                string changed="{\""+field+"\":true,"+line.Substring(1);
                Confirm(RejectLog(()=>RunHistory.FromRows(line,new[]{changed},now,CancellationToken.None)),"pair binds "+field);
            }
            var mismatch=line.Replace("\"errors\":{}","\"errors\":{\"inventory\":{\"http\":429}}");
            Confirm(RejectLog(()=>RunHistory.FromRows(line,new[]{mismatch},now,CancellationToken.None)),"different error detail invalidates pair");
            string recheck=line.Replace("\"errors\":{}","\"errors\":{\"identity_recheck\":{\"code\":\"again\"}}");
            Confirm(Counts(now,recheck).Quality.Day.Deferred==1,"recovered report is explicitly observation-only");
            foreach(var status in new[]{"true","null","1","\"false\""}) {
                string held="{\"read_hold\":"+status+","+line.Substring(1);
                var h=Counts(now,held);
                Confirm(h.Quality.Day.All.Selectable==0 && h.Last.ReadHold && !h.Last.Good && Reports.Local(held,now).Winner()==0,"read hold blocks availability "+status);
            }
            var h2=Counts(now,LogLine(t,1,-1));
            Confirm(h2.Day.Unknown==1 && h2.Quality.Day.All.Unknown==1,"unsupported alternate no valid pair");
            Confirm(!Regex.IsMatch(log.Quality.Plain(),"report-|TEST:|scope|ap-osaka|DO-NOT-ECHO|family",RegexOptions.IgnoreCase),"no identifiers in history excerpt");
        }
        static string EvidenceLine(long at,bool throttle=false,bool inventoryFail=false,bool usageFail=false,bool usageHold=false) {
            var raw=LogLine(at,failure:throttle?"capacity":null);
            var row=JsonInput.Parse<Dictionary<string,object>>(raw);
            var round=Reports.Obj(row,"round");var errors=Reports.Obj(round,"errors");
            errors["r1"]=new {http=404,code="NotAuthorizedOrNotFound"};
            round.Remove("r1_reconciliation");
            if(inventoryFail)errors["inventory"]=new {code="RequestException",message="INVENTORY-PRIVATE"};
            else round["inventory"]=new {instances=new object[]{},boot_volumes=new object[]{},block_volumes=new object[]{}};
            if(usageFail)errors["usage"]=new {code="RequestException",message="USAGE-PRIVATE"};
            if(!usageFail && !inventoryFail)round["usage"]=new {metered_cpu_hours_utc_month=0.25, metered_ram_gb_hours_utc_month=5,
                volume_gb=0,remaining_month_hours=64,service_limits=new {label="USAGE-PRIVATE"}};
            string missing="EXACT_OSAKA_PRICE_EVIDENCE_MISSING";
            var price=new {pricing=new {reason=missing,verified=false},reason=inventoryFail || usageFail || usageHold?"LIVE_FREE_USAGE_UNVERIFIED":missing};
            round["estimates"]=new {FORMAL=price,TEMP=price};
            return Util.Json().Serialize(row);
        }
        static void EvidenceChecks() {
            long now=Util.Now;long at=now-18;
            string a=EvidenceLine(at-300,inventoryFail:true),b=EvidenceLine(at,true),c=EvidenceLine(at);
            var loss=Counts(now,a);var h=Counts(now,a,b);var day=h.Quality.Day;
            Confirm(loss.Last.Good && loss.Last.Inventory==Lookup.Failed && loss.Last.Usage==Lookup.Unknown &&
                loss.Last.UsageUnverified && loss.Last.PriorUnresolved,"inventory failure leaves capacity readable and usage unconfirmed");
            Confirm(loss.Last.PrimaryQuote==QuoteObservation.Missing && loss.Last.AlternateQuote==QuoteObservation.Missing,
                "nested price proof missing even with a separate usage reason");
            Confirm(h.Last.PriorUnresolved && h.Last.Inventory==Lookup.Recorded && h.Last.Usage==Lookup.Recorded &&
                !h.Last.Good && h.Last.Observation.Problem==Issue.Throttled,"throttle after inventory recovery stays unknown for capacity");
            Confirm(day.InventoryFailures==1 && day.UsageFailures==0 && day.InventoryUnknown==0 &&
                day.UsageUnknown==1 && day.MixedReads==1 && day.LastMixed==at-300 && day.All.Limited==1 &&
                day.All.Empty==1 && day.All.Unknown==1,"two alternating failures count independently");
            Confirm(day.FileCounts()=="24 | 1 0 | 0 1 | 1" && h.Quality.Week.FileCounts()=="168 | 1 0 | 0 1 | 1" &&
                h.Quality.Month.FileCounts()=="720 | 1 0 | 0 1 | 1","file counts remain separate from capacity output");
            var two=Counts(now,EvidenceLine(at,false,true,true));
            Confirm(two.Quality.Day.MixedReads==1 && two.Quality.Day.InventoryFailures==1 && two.Quality.Day.UsageFailures==1 &&
                two.Quality.Day.UsageUnknown==0 && two.Quality.Day.InventoryUnknown==0,"one overlap despite simultaneous failures");
            var never=Counts(now,EvidenceLine(at,true,true,true));
            Confirm(never.Quality.Day.MixedReads==0 && never.Quality.Day.LastMixed==0 && never.Quality.Day.All.Good==0,
                "no overlap with an unknown capacity result");
            var alone=Counts(now,EvidenceLine(at,usageFail:true));
            Confirm(alone.Last.Inventory==Lookup.Recorded && alone.Last.Usage==Lookup.Failed && alone.Last.Good,
                "usage only failure preserves a valid independent inventory");
            Confirm(Counts(now,EvidenceLine(at,usageHold:true)).Last.Usage==Lookup.Unknown,
                "unverified usage beats a numeric record");
            var plain=Counts(now,LogLine(at));
            Confirm(plain.Last.Inventory==Lookup.Unknown && plain.Last.Usage==Lookup.Unknown &&
                plain.Quality.Day.MixedReads==0 && plain.Quality.Day.InventoryFailures==0,"older logs do not imply complete or failed inventory");
            var bounds=Counts(now,EvidenceLine(now-2592000,inventoryFail:true),EvidenceLine(now-604800,inventoryFail:true),
                EvidenceLine(now-86400,inventoryFail:true),EvidenceLine(now-1,inventoryFail:true),EvidenceLine(now+1,inventoryFail:true));
            Confirm(bounds.Quality.Day.InventoryFailures==1 && bounds.Quality.Week.InventoryFailures==2 &&
                bounds.Quality.Month.InventoryFailures==3 && bounds.Quality.Ahead==1,"separate lookups use the same half-open windows");
            string both=c.Replace("\"r1\":{","\"inventory\":null,\"usage\":null,\"r1\":{");
            var flagged=Counts(now,both);
            Confirm(flagged.Last.Inventory==Lookup.Failed && flagged.Last.Usage==Lookup.Failed,
                "error keys override leftover fields even with no error detail");
            string scope=c.Replace("\"r1\":{","\"compartments\":null,\"r1\":{");
            Confirm(Counts(now,scope).Last.Inventory==Lookup.Unknown && Counts(now,scope).Last.Usage==Lookup.Unknown,
                "unknown scope cannot look like complete readings");
            foreach(var bad in new[]{"1","false","null","\"\"","[null]","[5]"}) {
                var broken=Counts(now,c.Replace("\"instances\":[]","\"instances\":"+bad));
                Confirm(broken.Last.Inventory==Lookup.Unknown && broken.Last.Usage==Lookup.Unknown,"invalid inventory fields "+bad);
            }
            foreach(var bad in new[]{"true","null","\"0\"","-1","{}"}) {
                var broken=Counts(now,c.Replace("\"volume_gb\":0","\"volume_gb\":"+bad));
                Confirm(broken.Last.Inventory==Lookup.Recorded && broken.Last.Usage==Lookup.Unknown,"invalid usage fields "+bad);
            }
            foreach(var key in new[]{"instances","volume_gb","compartments","work_requests","r1_audit","r1_reconciliation"}) {
                var alt=key=="instances"?c.Replace("\"instances\":[]","\"instances\":[{\"n\":1}]"):
                    key=="volume_gb"?c.Replace("\"volume_gb\":0","\"volume_gb\":1"):
                    c.Replace("\"round\":{","\"round\":{\""+key+"\":null,");
                Confirm(RejectLog(()=>RunHistory.FromRows(c,new[]{alt},now,CancellationToken.None)),"bind secondary evidence "+key);
            }
            var prior=c.Replace("\"round\":{","\"round\":{\"r1_reconciliation\":{\"state\":\"EXPIRED_NO_LIVE_RESOURCE\",\"last_successful_status\":\"ACCEPTED\"},");
            Confirm(RejectLog(()=>RunHistory.FromRows(prior,new[]{prior.Replace("ACCEPTED","FAILED")},now,CancellationToken.None)),
                "same historic label cannot mask a changed prior outcome");
            var stable=Counts(now,prior, EvidenceLine(at+4,inventoryFail:true));
            Confirm(stable.Last.Authorized==false && stable.OrderCount=="0" && stable.Decision(now).Contains("仅监控"),
                "diagnostics grant no dispatch authority");
        }
        static void EvidenceScreens(string folder,bool en) {
            L.English=en;
            var v=new RunInspector("","",true);
            string lang=en?"en":"zh";
            try {
                HiddenWindow(v.Window);long now=Util.Now;
                string a=EvidenceLine(now-20,inventoryFail:true),b=EvidenceLine(now-15,true);
                v.Draw(Counts(now,a),now);Pump();
                string s=Visible(v.Window);
                Confirm(s.Contains(en?"Last inventory":"末行资源清单") && s.Contains(en?"Failed":"查询失败") &&
                    s.Contains(en?"Missing price proof":"缺少费用凭据") && s.Contains(en?"Stock cannot":"请勿依据库存"),"incomplete round warning "+lang);
                Confirm(!Regex.IsMatch(s,"PRIVATE|DO-NOT-ECHO|NotAuthorizedOrNotFound|fixture-scope|TEST:") &&
                    (!en || !Regex.IsMatch(s,@"[\u4e00-\u9fff]")),"no ancillary data shown "+lang);
                if(folder!=null)Snapshot(v.Window,Path.Combine(folder,lang+"-inventory.png"));
                v.Draw(Counts(now,a,b),now);Pump();s=Visible(v.Window);
                Confirm(s.Contains(en?"Last valid pair":"最近一次容量有效") && !s.Contains(en?"Stock cannot":"请勿依据库存") &&
                    !s.Contains("USAGE-PRIVATE"),"resolved inventory cannot clear earlier overlap "+lang);
                SelectWindow(v,1);
                var box=Visuals<Expander>(v.Window).Single(ex=>ex.Name=="TrendEvidence");
                box.IsExpanded=true;Pump();
                var txt=Visuals<TextBox>(v.Window).Single(e=>e.IsVisible && e.Name=="TrendPreview");
                Confirm(txt.Text.Contains("INVENTORY_FAILED") && txt.Text.Contains("24 | 1 0 | 0 1 | 1") &&
                    !Regex.IsMatch(txt.Text,"PRIVATE|DO-NOT-ECHO|NotAuthorizedOrNotFound|fixture-scope|TEST:"),
                    "only counts in diagnostics "+lang);
                var sc=Visuals<ScrollViewer>(v.Window).First();
                v.Window.Width=790;v.Window.Height=578;sc.ScrollToBottom();Pump();
                Confirm(sc.ScrollableWidth<1,"evidence pane compact "+lang);
                if(folder!=null)Snapshot(v.Window,Path.Combine(folder,lang+"-related.png"));
            } finally {v.Window.Close();L.English=false;}
        }
        static void SelectWindow(RunInspector v,int index) {
            var tab=Visuals<RadioButton>(v.Window).Single(b=>b.Name=="Range"+index && b.IsVisible);
            if(!tab.IsEnabled)throw new Exception("Disabled range");
            tab.IsChecked=true;Pump();
        }
        static void HistoryScreens(string folder,bool en) {
            L.English=en;
            var v=new RunInspector("","",true);
            string lang=en?"en":"zh";
            try {
                HiddenWindow(v.Window);
                long now=Util.Now;
                var samples=new List<string>();
                for(int i=719;i>=0;i--) {
                    if(i==93 || i==94 || (i>=322 && i<=327))continue;
                    string issue=i%71==44?"identity":i%19==2?"capacity":i%123==7?"coordinator":null;
                    samples.Add(LogLine(now-12-3600*i,i==7 || i==102 || i==280?1:0,
                        i==7 || i==19 || i==60 || i==109?1:0,0,null,issue).Replace("\"interval_seconds\":300","\"interval_seconds\":3600"));
                }
                var data=Counts(now,samples.ToArray());
                v.Draw(data,now);Pump();
                Confirm(Visuals<RadioButton>(v.Window).Count(b=>b.IsVisible)==4,"ranges present "+lang);
                foreach(var mode in new[]{1,2,3}) {
                    SelectWindow(v,mode);
                    var w=mode==1?data.Quality.Day:mode==2?data.Quality.Week:data.Quality.Month;
                    string key=lang+" range "+mode;
                    var text=Visible(v.Window);
                    Confirm(text.Contains(en?"Observed per target":"两档分别观测") && text.Contains(w.All.Validity) &&
                        text.Contains(en?"Demo":"模拟数据") && !text.Contains("DO-NOT-ECHO"),"quality projection "+key);
                    Confirm(!text.Contains("fixture-scope") && !text.Contains("report-") && !text.Contains("AD-1") &&
                        (!en || !Regex.IsMatch(text,@"[\u4e00-\u9fff]")),"language and privacy "+key);
                    Confirm(Visuals<RadioButton>(v.Window).Count(b=>b.IsChecked==true)==1,"one active range "+key);
                    var sc=Visuals<ScrollViewer>(v.Window).First();
                    Confirm(sc.ScrollableWidth<1,"full width "+key);
                    if(folder!=null)Snapshot(v.Window,Path.Combine(folder,lang+"-range-"+mode+".png"));
                    var box=Visuals<Expander>(v.Window).Single(ex=>ex.Name=="TrendEvidence");
                    box.IsExpanded=true;Pump();
                    var excerpt=Visuals<TextBox>(v.Window).Single(e=>e.IsVisible && e.Name=="TrendPreview");
                    Confirm(excerpt.IsReadOnly && excerpt.Text.Contains("DEMO") && excerpt.Text.Contains("720 | ") &&
                        !Regex.IsMatch(excerpt.Text,"fixture|ap-osaka|TEST:|DO-NOT-ECHO|report-|ocid1"),"local excerpt "+key);
                    v.Window.Width=790;v.Window.Height=578;Pump();
                    Confirm(sc.ScrollableWidth<1 && sc.ScrollableHeight>0,"compact "+key);
                    sc.ScrollToBottom();Pump();
                    if(folder!=null && mode==3)Snapshot(v.Window,Path.Combine(folder,lang+"-range-narrow.png"));
                    sc.ScrollToTop();v.Window.Width=1040;v.Window.Height=790;Pump();
                }
                v.Draw(data,now+9000);Pump();
                Confirm(Visible(v.Window).Contains(en?"Stale snapshot":"旧快照"),"expired selected tab "+lang);
                SelectWindow(v,0);
                Confirm(Visible(v.Window).Contains(en?"6 GB":"首选 · 1 核") && !Visible(v.Window).Contains("Selectable / valid"),"overview restored "+lang);
                v.Draw(Counts(now,LogLine(now-32*86400)),now);
                SelectWindow(v,3);
                Confirm(Visible(v.Window).Contains(en?"No retained checks":"没有留存记录"),"empty window "+lang);
                var failures=Counts(now,LogLine(now-15,failure:"identity"));
                v.Draw(failures,now);Pump();
                Confirm(Visible(v.Window).Contains(en?"No usable pair":"没有可判读"),"unknown distinct from empty "+lang);
            }finally {v.Window.Close();L.English=false;}
        }
        static void ReviewReload() {
            var dir=TempDir();
            var state=Path.Combine(dir,"state.json");var rows=Path.Combine(dir,"checks.jsonl");
            string good=LogLine(Util.Now-20,1,1);
            File.WriteAllText(state,good);File.WriteAllText(rows,good);
            var v=new RunInspector(state,rows);
            try {
                HiddenWindow(v.Window);
                WaitUntil(()=>v.Current!=null && !v.Busy);
                SelectWindow(v,2);Confirm(Visible(v.Window).Contains("曾出现可选"),"fresh data on week tab");
                File.WriteAllText(rows,good.Substring(0,good.Length-1));
                Wait(v.Reload());
                Confirm(v.Current==null && !Visible(v.Window).Contains("曾出现可选") && !Visuals<RadioButton>(v.Window).Any(b=>b.IsVisible),"invalid refresh hides all tabs");
                File.WriteAllText(rows,good);Wait(v.Reload());Pump();
                Confirm(v.Current!=null && Visuals<RadioButton>(v.Window).Single(b=>b.Name=="Range2").IsChecked==true,"range saved on retry");
                var t=v.Reload();
                v.Cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Wait(t);
                Confirm(v.Current==null && Visible(v.Window).Contains("已取消") && !Visible(v.Window).Contains("曾出现可选"),"cancel does not leak old rollups");
                Confirm(File.ReadAllText(state)==good && File.ReadAllText(rows)==good,"viewer never updates inputs");
            }finally{v.Window.Close();}
        }
        static void HealthScreens(string folder,bool en) {
            L.English=en;
            var c=CloudOpts();c.Profile="SENSITIVE";c.Domain="HIDDEN123:AP-OSAKA-1-AD-1";
            File.WriteAllText(c.Python,"Never run");
            var ui=View(c);
            string lang=en?"en":"zh";
            try {
                var book=ui.Run.History;
                long now=Util.Now;
                for(int i=2016;i>0;i--)Observations.Append(book.Pulses,now-i*300,300,i%109==0?Signal.Link:i%97==0?Signal.Limit:i%155==0?Signal.Identity:Signal.Empty);
                book.Recovery=2;
                ui.Page(9);Pump();
                Confirm(Visible(ui.Window).Contains(en?"Read restored":"已恢复读取"),"recovery guidance "+lang);
                Confirm(Visible(ui.Window).Contains(en?"Direct checks":"直连记录"),"multi-window rollup "+lang);
                Confirm(Visuals<TextBlock>(ui.Window).Any(block=>block.IsVisible && block.Text=="0.8.0")
                    && !Visible(ui.Window).Contains("0.8 local") && !Visible(ui.Window).Contains("0.7 local"),"version badge "+lang);
                string report=LocalSummary.Report(ui.Run,now,false,false,false);
                Confirm(report.Contains("720 | 2016") && !Regex.IsMatch(report,"SENSITIVE|HIDDEN|ap-osaka|TEST:|ocid1|python|\\\\",RegexOptions.IgnoreCase),"private direct summary "+lang);
                int runs=0;
                var release=new ManualResetEventSlim();
                ui.ProbeFixture=delegate {Interlocked.Increment(ref runs);release.Wait(3000);return 0;};
                Push(ui,"CheckBundle");
                Confirm(ui.CheckingKit && !Element<Button>(ui,"CheckBundle").IsEnabled,"inflight disabled "+lang);
                release.Set();WaitUntil(()=>!ui.CheckingKit);
                Confirm(runs==1 && !ui.Run.Watching && !ui.Run.Pending && Element<TextBlock>(ui,"KitResult").Text.Contains(en?"passed locally":"通过本机自检"),"offline result "+lang);
                if(folder!=null)Snapshot(ui.Window,Path.Combine(folder,lang+"-health.png"));
                ui.Page(7);Pump();
                Confirm(Visible(ui.Window).Contains(en?"Package verified":"自检通过"),"shared diagnostic result "+lang);
                ui.ProbeFixture=()=>14;Push(ui,"WelcomeCheck");WaitUntil(()=>!ui.CheckingKit);
                ui.Page(9);Pump();
                Confirm(Element<TextBlock>(ui,"KitResult").Text.EndsWith(Dashboard.KitResultText(14)),"welcome failure clears previous state "+lang);
                foreach(int code in new[]{10,11,12,13,14,130}) {
                    ui.ProbeFixture=()=>code;Push(ui,"CheckBundle");WaitUntil(()=>!ui.CheckingKit);
                    Confirm(Element<TextBlock>(ui,"KitResult").Text.EndsWith(Dashboard.KitResultText(code)) &&
                        !Dashboard.KitResultText(code).Contains(en?"passed locally":"通过本机自检"),"local explanation "+lang+" "+code);
                }
                ui.ProbeFixture=delegate {throw new IOException("SECRET");};
                Push(ui,"CheckBundle");WaitUntil(()=>!ui.CheckingKit);
                Confirm(!Visible(ui.Window).Contains("SECRET") && !ui.Run.Watching && !ui.Ui<Button>("EnableAuto").IsEnabled,"failed self-check no side effects "+lang);
                ui.Run.SetWatching(true);Pump();
                Confirm(!Element<Button>(ui,"CheckBundle").IsEnabled,"do not probe while watching "+lang);
                ui.Run.SetWatching(false);Pump();
                ui.Page(5);Pump();
                Confirm(Visible(ui.Window).Contains(en?"Read restored":"已恢复读取") && !ui.Ui<Button>("EnableAuto").IsEnabled,"auto page recovery disclosure "+lang);
            }finally{ui.Window.Close();L.English=false;}
        }
        static void ClosingProbe() {
            var ui=View(new Settings());
            var latch=new ManualResetEventSlim();
            try {
                ui.Page(9);Pump();
                ui.ProbeFixture=delegate {latch.Wait(5000);return 13;};
                Push(ui,"CheckBundle");ui.Window.Close();Pump();
                Confirm(!ui.Window.IsEnabled && ui.Window.IsVisible,"wait for self-check when closing");
                latch.Set();WaitUntil(()=>!ui.Window.IsVisible);
                Confirm(!ui.CheckingKit,"self-check settled on close");
            }finally{latch.Set();if(ui.Window.IsVisible)ui.Window.Close();}
        }
        internal static int StabilityEntry(string[] args) {
            Console.OutputEncoding=new UTF8Encoding(false);
            string folder=args.Length==2 && args[0]=="--screens"?args[1]:null;
            if(args.Length!=0 && folder==null)return 2;
            if(folder!=null) {
                if(Directory.Exists(folder) || File.Exists(folder))return 3;
                Directory.CreateDirectory(folder);
            }
            temp=Path.Combine(Path.GetTempPath(),"ocw-tests-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            var previousContext=SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            try {
                PaceChecks();DelayChecks();CorrelationChecks();CompactChecks();StatsChecks();EvidenceChecks();RunReviewChecks();ReviewReload();RefreshChecks();RefreshWindow();
                ManualHistoryChecks(false);ManualHistoryChecks(true);
                FollowTimeChecks();FollowSourceChecks();
                FollowViewChecks(folder,false);FollowViewChecks(folder,true);
                FollowMenuChecks(folder,false);FollowMenuChecks(folder,true);
                foreach(bool en in new[]{false,true}) {HistoryScreens(folder,en);HealthScreens(folder,en);EvidenceScreens(folder,en);ReviewScreens(folder,en);}
                ClosingProbe();
                Console.WriteLine("STABILITY_080 count="+passed.Count+" skipped=0");return 0;
            }catch(Exception e){Console.Error.WriteLine("FAILED after "+passed.Count+" checks: "+e);return 1;}
            finally{
                SynchronizationContext.SetSynchronizationContext(previousContext);
                if(Directory.Exists(temp) && Path.GetDirectoryName(Path.GetFullPath(temp)).TrimEnd('\\')==
                   Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') && Path.GetFileName(temp).StartsWith("ocw-tests-"))
                    Directory.Delete(temp,true);
            }
        }
    }
}
