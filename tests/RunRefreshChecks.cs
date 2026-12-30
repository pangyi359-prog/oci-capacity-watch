using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;

namespace CapacityWatch {
    internal static partial class Tests {
        // Ordinary manual windows must retain the last verified prefix, just like live views.
        static void ManualHistoryChecks(bool en) {
            var prior=L.English;L.English=en;
            string folder=TempDir(),state=Path.Combine(folder,"state.json"),log=Path.Combine(folder,"rows.jsonl");
            long t=Util.Now-100;
            string a=LogLine(t,1,0),b=LogLine(t+30),c=LogLine(t+60,0,1);
            string original=a+" \n"+b+"\n";
            var codec=new UTF8Encoding(false,true);
            Action<string,string> pair=(s,h)=>{File.WriteAllText(state,s,codec);File.WriteAllText(log,h,codec);};
            Action<string,bool> check=(label,ok)=>Confirm(ok,"manual snapshot "+label+(en?" en":" zh"));
            pair(b,original);
            var win=new RunInspector(state,log);
            try {
                HiddenWindow(win.Window);WaitUntil(()=>!win.Busy && win.Current!=null);
                check("first complete pair",win.Current.All.Total==2 && win.Current.Last.Observation.Negative() && !win.Following);
                Action refresh=delegate {
                    win.Refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    WaitUntil(()=>!win.Busy);Pump();
                };
                Func<bool> blocked=()=>win.Current==null && win.ReusedRows==0 && !win.Following &&
                    !Visuals<RadioButton>(win.Window).Any(x=>x.IsVisible) &&
                    Visible(win.Window).Contains(en?"History changed":"历史发生替换");
                pair(a,a+" \n");
                refresh();
                check("reject shorter pair",blocked());
                Wait(win.Reload());Pump();
                check("reject retry of shorter pair",blocked());
                pair(b,a+"\t\n"+b+"\n");
                refresh();
                check("reject equal length replacement",blocked());
                pair(c,a+"\t\n"+b+"\n"+c+"\n");
                refresh();
                check("reject append to changed prefix",blocked());
                pair(c,original+c+"\n");
                refresh();
                check("recover exact prefix plus append",win.Current!=null && win.Current.All.Total==3 &&
                    win.Current.Last.Observation.Winner()==2 && !win.Following);
                pair(b,original);
                Wait(win.Reload());Pump();
                check("advance checkpoint after recovery",blocked());
                pair(c,original+c+"\n");
                refresh();
                check("read only and no follow",win.Current!=null && !win.Following && !win.Probing &&
                    File.ReadAllText(state)==c && File.ReadAllText(log)==original+c+"\n");
            } finally {win.Window.Close();L.English=prior;}
        }
        static void RefreshChecks() {
            var dir=TempDir();
            string state=Path.Combine(dir,"note.json"), log=Path.Combine(dir,"history.jsonl");
            var utf8=new UTF8Encoding(false,true);
            var reader=new RunRefresh();
            long wall=Util.Now,now=wall;
            string first=LogLine(wall-86399,0,1), last=WithInventory(wall-40,false);
            Action<string[]> set=lines=>{
                File.WriteAllText(state,lines.Last(),utf8);
                File.WriteAllText(log,String.Join("\n",lines)+"\n",utf8);
            };
            Func<RunHistory> reload=()=>reader.Read(state,log,now,CancellationToken.None);
            Func<RunHistory, bool> same=result=>Util.Json().Serialize(result)==Util.Json().Serialize(
                RunHistory.Read(state,log,now,CancellationToken.None));
            var lang=L.English;
            try {
                L.English=false;
                set(new[]{first,last});
                var a=reload();
                Confirm(reader.Reused==0 && reader.Retained==2 && a.All.Total==2 && a.Day.Total==2 && same(a),"refresh first pass under complete validation");
                a.First.Problem="changed";a.Last.Observation.A.Count=4242;
                a.Last.Observation.B.Count=4243;a.Last.Authorized=true;a.Last.Observation.Id="changed";
                var b=reload();
                Confirm(reader.Reused==2 && same(b) && b.First.Good && b.Last.Authorized==false &&
                    b.Last.Observation.A.Count!=4242 && b.Last.Observation.B.Count!=4243 && b.Last.Observation.Id!="changed",
                    "refresh protects nested data from display mutations");
                now=wall+2;var moved=reload();
                Confirm(reader.Reused==2 && moved.Day.Total==1 && same(moved),"refresh recalculates rolling day from current observation");
                now=wall+600;var late=reload();
                Confirm(reader.Reused==2 && !late.Fresh(now) && late.Decision(now).Contains("过期") && same(late),"refresh never renews an old report");
                now=wall;var rewind=reload();
                Confirm(reader.Reused==0 && same(rewind),"refresh backward clock reparse");
                now=wall+3601;var distant=reload();
                Confirm(reader.Reused==0 && same(distant),"refresh idle over hour reparse");
                now=wall;
                reload();L.English=true;var translated=reload();
                Confirm(reader.Reused==0 && same(translated),"refresh language change drops prior interpretation");
                L.English=false;
                var file2=Path.Combine(dir,"other.jsonl"); File.Copy(log,file2);
                reload();
                var isolated=reader.Read(state,file2,now,CancellationToken.None);
                Confirm(reader.Reused==0 && same(isolated),"refresh separates input paths");
                reload();
                var separate=new RunRefresh();
                var different=separate.Read(state,log,now,CancellationToken.None);
                Confirm(separate.Reused==0 && same(different),"refresh separate windows never share local rows");
                separate.Close();
                Confirm(separate.Retained==0 && separate.Reused==0,"refresh closed window clears retained entries");
                bool disposed=false;
                try {separate.Read(state,log,now,CancellationToken.None);}catch(ObjectDisposedException){disposed=true;}
                Confirm(disposed,"refresh closed reader cannot publish");

                var extra=LogLine(wall-8,1,1);
                set(new[]{first,last,extra});
                var appended=reload();
                Confirm(reader.Reused==2 && appended.Last.Observation.Winner()==1 && same(appended),"refresh appended result read after known prefix");
                long size=new FileInfo(log).Length;var stamp=File.GetLastWriteTimeUtc(log);
                string edit=LogLine(wall-86399,1,0);
                set(new[]{edit,last,extra});File.SetLastWriteTimeUtc(log,stamp);
                var changed=reload();
                Confirm(reader.Reused==2 && new FileInfo(log).Length==size && changed.First.Observation.Winner()==1 && same(changed),
                        "refresh checks modified middle data despite equal size and mtime");
                set(new[]{edit,last});
                var cut=reload();
                Confirm(reader.Reused==2 && reader.Retained==2 && cut.Last.Fingerprint==b.Last.Fingerprint && same(cut),
                        "refresh truncation cannot retain a removed winner");
                File.WriteAllText(state,WithInventory(wall-40,true),utf8);
                Confirm(RejectLog(()=>reload()) && reader.Retained==0,"refresh always reparses status and binds matching trace");
                set(new[]{first,last});var clean=reload();
                Confirm(reader.Reused==0 && same(clean),"refresh mismatch discards speculative records");
                File.WriteAllText(log,first+"\n"+last.Substring(0,last.Length-1),utf8);
                Confirm(RejectLog(()=>reload()) && reader.Retained==0,"refresh torn last line refused");
                set(new[]{first,last});reload();
                File.WriteAllText(log,first+"\n\n"+last,utf8);
                Confirm(RejectLog(()=>reload()) && reader.Retained==0,"refresh blank lines remain a hard error");
                set(new[]{first,last});reload();
                File.WriteAllText(log,first+"\n"+last.Replace("fixture-scope","other-scope"),utf8);
                Confirm(RejectLog(()=>reload()) && reader.Retained==0,"refresh recomputes tenant scope");
                set(new[]{first,last});reload();
                set(new[]{first,last,LogLine(wall-10).Replace("TEST:AP-OSAKA-1-AD-1","OTHER-AD")});
                Confirm(RejectLog(()=>reload()) && reader.Retained==0,"refresh rejects changed availability domain after reused prefix");
                set(new[]{first,last});reload();
                set(new[]{first,last,first});
                Confirm(RejectLog(()=>reload()) && reader.Retained==0,"refresh order checked across reused and new rows");
                set(new[]{first,last});reload();
                set(new[]{LogLine(wall-86399,attempts:1),last});
                var counters=reload();
                Confirm(reader.Reused==1 && counters.CounterProblem && same(counters),"refresh older row edit forces full count regression check");
                set(new[]{first,last});reload();
                set(new[]{first,last,LogLine(wall-7,id:"report-"+(wall-86399))});
                var conflict=reload();
                Confirm(reader.Reused==2 && conflict.Duplicates==1 && !conflict.First.Good && !conflict.Last.Good && same(conflict),
                        "refresh newly conflicting request invalidates previous occurrence");
                set(new[]{first,last});
                var shorter=reload();
                Confirm(reader.Reused==2 && shorter.First.Good && shorter.Duplicates==0 && same(shorter),
                        "refresh recomputes conflict for exact input without carrying UI mutation");
                File.WriteAllText(log,"\ufeff"+first+"\r\n"+last,utf8);
                var delimiters=reload();
                Confirm(reader.Reused==2 && same(delimiters),"refresh handles BOM CRLF and final missing newline under full file hash");
                set(new[]{first,last});reload();
                File.AppendAllText(log,LogLine(wall-7),utf8);
                Confirm(RejectLog(()=>reload()) && reader.Retained==0,"refresh rejects appended data before matching status");
                set(new[]{first,last});reload();
                File.WriteAllBytes(log,new byte[]{0xff,0x80,0x0a});
                bool malformed=false;
                try {reload();}catch(DecoderFallbackException){malformed=true;}
                Confirm(malformed && reader.Retained==0,"refresh invalid UTF8 never yields old data");

                string future=LogLine(wall-5,1,0,lag:40);
                set(new[]{first,future});
                var before=reload();
                Confirm(!before.Last.Good && same(before),"refresh future report initially unknown");
                now=wall+42;var arrived=reload();
                Confirm(reader.Reused==1 && arrived.Last.Good && same(arrived),"refresh time-sensitive report reparsed when time advances");
                now=wall;
                string ending=WithInventory(wall-59,false,(o,r,v)=>o["transition"]=new {at_utc=AtUtc(wall+45)});
                set(new[]{first,ending});var unmeasured=reload();
                Confirm(!unmeasured.Last.RoundTicks.HasValue && same(unmeasured),"refresh future transition initially not timed");
                now=wall+50;var matured=reload();
                Confirm(reader.Reused==1 && matured.Last.Slow && same(matured),"refresh duration rechecked at time boundary");
                now=wall;
                set(new[]{first,LogLine(wall+45)});
                Confirm(RejectLog(()=>reload()),"refresh rejects future poll even with known first record");

                // The normalized pairing digest is independent of dictionary insertion order.
                string standard=LogLine(wall-8);
                Func<string,string> tagged=part=>standard.Insert(1,"\"read_control\":"+part+",");
                string x=tagged("{\"z\":[],\"图\":{\"only\":{}},\"9\":null,\"a\":[1,2]}");
                string y=tagged("{\"a\":[1,2],\"9\":null,\"z\":[],\"图\":{\"only\":{}}}");
                set(new[]{first,x});
                var sortedA=reload();
                File.WriteAllText(state,y,utf8);
                var sortedB=reload();
                Confirm(reader.Reused==2 && sortedB.Last.Fingerprint==sortedA.Last.Fingerprint && same(sortedB),
                    "refresh ordinal map order includes Unicode empty singleton and nested objects");
                File.WriteAllText(state,y.Replace("[1,2]","[2,1]"),utf8);
                Confirm(RejectLog(()=>reload()) && reader.Retained==0,"refresh array order remains evidence");
                File.WriteAllText(state,y.Replace("[1,2]","[1,\"2\"]"),utf8);
                Confirm(RejectLog(()=>reload()),"refresh typed scalar change remains evidence");
                File.WriteAllText(state,y.Replace("\"only\":{}","\"other\":{}"),utf8);
                Confirm(RejectLog(()=>reload()),"refresh singleton key remains evidence");
                File.WriteAllText(state,y.Replace("\"z\":[]","\"z\":[],\"\\u005a\":[]"),utf8);
                Confirm(RejectLog(()=>reload()),"refresh escaped duplicate still rejected before projection");

                var many=Enumerable.Range(0,260).Select(i=>LogLine(wall-30000+100*i)).ToArray();
                set(many);reload();
                var cancel=new CancellationTokenSource();
                bool cancelled=false;
                try {reader.Read(state,log,wall,cancel.Token,i=>cancel.Cancel());}catch(OperationCanceledException){cancelled=true;}
                Confirm(cancelled && reader.Retained==0 && reader.Reused==0,"refresh cancel after progress discards partial results");
                var retry=reload();
                Confirm(reader.Reused==0 && retry.All.Total==260 && same(retry),"refresh cancellation recovery from full input");
                bool blocked=false;
                var normal=reader.Read(state,log,wall,CancellationToken.None,delegate {
                    try{reload();}catch(InvalidOperationException){blocked=true;}
                });
                Confirm(blocked && reader.Reused==260 && same(normal),"refresh rejects nested read and preserves original pass");
                bool badPair=RejectLog(()=>reader.Read(state,log,wall,CancellationToken.None,delegate {File.WriteAllText(state,last,utf8);}));
                Confirm(badPair && reader.Retained==0,"refresh final status reread catches concurrent replacement");
                set(many);reload();
                bool edited=RejectLog(()=>reader.Read(state,log,wall,CancellationToken.None,delegate {
                    File.AppendAllText(log,LogLine(wall-3)+"\n",utf8);
                }));
                Confirm(edited && reader.Retained==0,"refresh source append during parse refused after file checks");
                set(many);reload();
                bool closed=false;
                try{reader.Read(state,log,wall,CancellationToken.None,delegate{reader.Close();});}catch(OperationCanceledException){closed=true;}
                Confirm(closed && reader.Retained==0 && reader.Reused==0,"refresh close during read cannot republish");
                Confirm(Directory.GetFiles(dir).Length==3 && Directory.GetDirectories(dir).Length==0,
                    "refresh writes no cache to the source directory");
            } finally {reader.Close();L.English=lang;}
        }
        static void RefreshWindow() {
            var dir=TempDir();
            var state=Path.Combine(dir,"current.json"); var log=Path.Combine(dir,"read.jsonl");
            long t=Util.Now-60;
            string a=LogLine(t,1,0),b=LogLine(t+20);
            File.WriteAllText(state,a);File.WriteAllText(log,a+"\n");
            var win=new RunInspector(state,log);
            try {
                HiddenWindow(win.Window);
                WaitUntil(()=>win.Current!=null && !win.Busy);
                Confirm(win.ReusedRows==0 && win.Current.All.Preferred==1,"refresh WPF initial data has no cross-window cache");
                win.Refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitUntil(()=>!win.Busy);
                Confirm(win.ReusedRows==1 && win.Current!=null && win.Current.All.Preferred==1,"refresh WPF toolbar rechecks known log");
                File.AppendAllText(log,b+"\n");File.WriteAllText(state,b);
                Wait(win.Reload());Pump();
                Confirm(win.ReusedRows==1 && win.Current.Last.Observation.Negative() && win.Current.All.Total==2,
                    "refresh WPF append removes previous current stock");
                File.WriteAllText(state,a);
                Wait(win.Reload());Pump();
                Confirm(win.ReusedRows==0 && win.Current==null && !Visible(win.Window).Contains("曾出现可选"),
                    "refresh WPF mismatched files hide previous counters");
                File.WriteAllText(state,b);
                Wait(win.Reload());Pump();
                Confirm(win.ReusedRows==0 && win.Current!=null && win.Current.All.Total==2,"refresh WPF recovery reprocesses input");
            } finally {win.Window.Close();}
            Confirm(win.ReusedRows==0,"refresh WPF close releases session");
        }
    }
}
