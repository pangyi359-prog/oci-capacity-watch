using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Diagnostics;

namespace CapacityWatch {
    internal static partial class Tests {
        static string AtUtc(long t){return DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ",Util.Inv);}
        static object OneTarget(int count) {
            return new {status=count<0?"HARDWARE_NOT_SUPPORTED":count==0?"OUT_OF_HOST_CAPACITY":"AVAILABLE",
                available_count=count<=0?(int?)null:count,fault_domain=(string)null};
        }
        static string LogLine(long t,int a=0,int b=0,int attempts=0,string id=null,string failure=null,int lag=2) {
            var errors=new Dictionary<string,object>();
            if(failure!=null)errors[failure]=new {http=failure=="capacity"?429:504,message="DO-NOT-ECHO"};
            return Util.Json().Serialize(new {
                tenancy="fixture-scope", region="ap-osaka-1", checked_at_utc=AtUtc(t), interval_seconds=300,
                mode="MONITORING_ONLY", auto_create_allowed=false, launch_attempts=attempts,
                round=new {identity=new {region="ap-osaka-1",ad="TEST:AP-OSAKA-1-AD-1"},
                    errors=errors,estimates=new {FORMAL=new {reason="EXACT_OSAKA_PRICE_EVIDENCE_MISSING"}},
                    r1_reconciliation=new {state="EXPIRED_NO_LIVE_RESOURCE"},
                    capacity=failure==null?(object)new {generated_at=AtUtc(t+lag),request_id=id??"report-"+t,
                        rows=new {FORMAL=new[]{OneTarget(a)},TEMP=new[]{OneTarget(b)}}}:null}
            });
        }
        static RunHistory Counts(long now,params string[] lines) {
            return RunHistory.FromRows(lines.Last(),lines,now,CancellationToken.None);
        }
        static bool RejectLog(Action action) {
            try {action();return false;}catch(RunDataError){return true;}
        }
        static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject {
            if(root is T)yield return (T)root;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach(T child in Visuals<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
        }
        static string Visible(Window w) {
            return String.Join("\n",Visuals<TextBlock>(w).Where(t=>t.IsVisible).Select(t=>t.Text));
        }
        static void HiddenWindow(Window w) {
            w.WindowStartupLocation=WindowStartupLocation.Manual;
            w.ShowActivated=false;w.ShowInTaskbar=false;w.Left=-22000;w.Top=-20000;
            w.SizeToContent=SizeToContent.Manual;w.Width=1040;w.Height=790;
            w.Show();Pump();
        }
        static void WaitUntil(Func<bool> end) {
            var watch=Stopwatch.StartNew();
            while(!end() && watch.Elapsed.TotalSeconds<10) {Pump();Thread.Sleep(10);}
            Pump();
            if(!end())throw new TimeoutException("inspector did not settle");
        }
        static void RenderInspector(string path) {
            var panel=new RunInspector("","",true);
            try {
                HiddenWindow(panel.Window);
                long t=DateTimeOffset.Parse("2026-01-15T03:40:10Z",Util.Inv).ToUnixTimeSeconds();
                var lines=new List<string>();
                for(int i=0;i<288;i++) {
                    if(i==72 || i==73 || (i>=157 && i<=161))continue;
                    int a=(i>=106 && i<=108)?1:0, b=i==247 || i==248?2:0;
                    string f=i==190 || i==265 || i==87?"capacity":i==48?"identity":null;
                    lines.Add(LogLine(t-10-(287-i)*300,a,b,0,null,f));
                }
                var data=Counts(t,lines.ToArray());
                panel.Draw(data,t);
                Snapshot(panel.Window,Path.Combine(path,"inspector.png"));
                panel.Window.Width=790;panel.Window.Height=600;
                Snapshot(panel.Window,Path.Combine(path,"inspector-small.png"));
                var positive=Counts(t,LogLine(t-10,0,1));
                panel.Draw(positive,t);
                Snapshot(panel.Window,Path.Combine(path,"inspector-available.png"));
                panel.Draw(positive,t+600);
                Snapshot(panel.Window,Path.Combine(path,"inspector-stale.png"));
            }finally{panel.Window.Close();}
        }
        static int RunChecks() {
            int first=passed.Count;
            long t=Util.Now-10,now=t+10;
            string nil=LogLine(t), good=LogLine(t,1,2),alt=LogLine(t,0,1);
            var h=Counts(now,LogLine(t-86400),LogLine(t-4200,1,1),LogLine(t-3600,0,1),LogLine(t-300,failure:"capacity"),nil);
            Expect(h.All.Total==5 && h.All.BothEmpty==2 && h.All.Unknown==1,"log totals distinguish failures");
            Expect(h.All.Available==2 && h.All.Preferred==1 && h.All.Fallback==1,"log primary selected once per observation");
            Expect(h.Day.Total==4 && h.Day.Good==3 && h.Day.BothEmpty==1,"log last 24 hours exclude older history");
            Expect(h.Hours[23].Total==2 && h.Hours[22].Total==2 && h.Hours.Sum(b=>b.Total)==h.Day.Total,"log hour bins reconcile");
            Expect(h.All.Gaps==2 && h.LatestIssues.Single().Problem=="请求限流","log gaps and throttle explicit");
            Expect(h.OrderCount=="0" && h.Decision(now)=="仅监控，自动创建关闭","log polls never counted as attempts");
            Expect(h.Last.QuoteMissing && h.Last.PriorUnresolved,"log pricing and prior evidence are separate");
            Expect(h.Fresh(h.FreshUntil-1) && !h.Fresh(h.FreshUntil),"log report expires on the boundary");
            Expect(!h.Fresh(now-8) && !h.Fresh(now+900),"log clock shift cannot restore freshness");
            var top=Counts(now,good);
            Expect(top.All.Preferred==1 && top.All.Fallback==0,"log priority when both available");
            Expect(Counts(now,alt).All.Fallback==1,"log secondary only on explicit primary shortage");
            Expect(Counts(now,LogLine(t,-1,2)).All.Unknown==1,"log unsupported primary never selects fallback");
            Expect(Counts(now,LogLine(t,1,0).Replace("\"available_count\":1","\"available_count\":0")).All.Unknown==1,"log inconsistent positive count");
            Expect(Counts(now,nil.Replace("\"available_count\":null","\"available_count\":1")).All.Unknown==1,"log shortage with positive quantity");
            Expect(Counts(now,good.Replace("\"fault_domain\":null","\"other\":null")).All.Unknown==1,"log missing FD never implies aggregate");
            Expect(Counts(now,nil.Replace("\"fault_domain\":null","\"fault_domain\":\"FAULT-DOMAIN-1\"")).All.Unknown==1,"log partial FD shortage unverified");
            Expect(Counts(now,LogLine(t,failure:"identity")).Issues.ContainsKey("身份查询异常"),"log identity failure retained");
            Expect(Counts(now,LogLine(t,failure:"coordinator")).Issues.ContainsKey("请求超时"),"log coordinator timeout retained");
            Expect(Counts(now,LogLine(t,id:" ")).All.Unknown==1 && Counts(now,LogLine(t,id:"x//y")).All.Unknown==1,"log identifier validation");
            Expect(Counts(now,LogLine(t,1,1,lag:41)).All.Unknown==1,"log future report never counted as usable");
            Expect(Counts(now,LogLine(t,1,1,lag:-61)).All.Unknown==1,"log stale response before observation");
            Expect(Counts(now,LogLine(t-7200,1,1,lag:3601)).All.Unknown==1,"log response with implausible latency");
            Expect(Counts(now,LogLine(t-3600,1,1)).All.Good==1 && !Counts(now,LogLine(t-3600,1,1)).Fresh(now),"log historical availability not current");
            Expect(Counts(now,LogLine(t,attempts:1)).OrderCount=="1","log attempt counter preserved");
            Expect(Counts(now,nil.Replace("\"launch_attempts\":0","\"launch_attempts\":false")).OrderCount=="未确认","log invalid counter distinct from zero");
            var rollback=Counts(now,LogLine(t-300,attempts:1),nil);
            Expect(rollback.CounterProblem && rollback.OrderCount=="未确认" && rollback.Decision(now).Contains("异常"),"log attempt decrease cannot show zero");
            Expect(Counts(now,nil.Replace("false","true")).Decision(now).Contains("未确认"),"log contradictory creation settings");
            Expect(Counts(now,nil.Replace("false","\"false\"")).Decision(now).Contains("未确认"),"log string false not authorization");
            Expect(Counts(now,nil.Replace("MONITORING_ONLY","AUTO_CREATE_ARMED").Replace("false","true")).Decision(now).Contains("待核对"),"log active upstream is informational");
            Expect(Counts(now,nil.Replace("MONITORING_ONLY","INSTANCE_RUNNING")).Decision(now).Contains("上游报告"),"log marks external instance claims");
            Expect(Counts(now,nil.Replace("MONITORING_ONLY","UNRECOGNIZED")).Decision(now).Contains("未确认"),"log unknown mode");
            Expect(Counts(now,nil.Replace("EXACT_OSAKA_PRICE_EVIDENCE_MISSING","NO_DATA")).Last.QuoteMissing==false,"log missing label not affirmative evidence");
            var edge=Counts(now,LogLine(now-86400),LogLine(now-86399),LogLine(now-3600),LogLine(now-3599));
            Expect(edge.Day.Total==3 && edge.Hours[0].Total==1 && edge.Hours[22].Total==1 && edge.Hours[23].Total==1,"log exact hour and day boundaries");
            var repeat=Counts(now,LogLine(t-2,1,0,0,"repeated",null,4),LogLine(t,1,0,0,"repeated"));
            Expect(repeat.Duplicates==1 && repeat.All.Good==1 && !repeat.Last.Good,"log repeated report counted once");
            var collision=Counts(now,LogLine(t-2,1,0,0,"r/A",null,4),LogLine(t,0,1,0,"R/B"));
            Expect(collision.Duplicates==1 && collision.All.Good==0 && collision.All.Unknown==2,"log conflicting root revokes first report");
            var rewind=Counts(now,LogLine(t-20,1,0,0,"first",null,25),LogLine(t,0,1,0,"second"));
            Expect(rewind.All.Good==1 && rewind.Last.Problem=="报告时间未推进","log report timestamp regression not current");
            Expect(RejectLog(()=>Counts(now,LogLine(t-300).Replace("fixture-scope","second"),nil)),"log refuses mixed tenancies");
            Expect(RejectLog(()=>Counts(now,LogLine(t-300).Replace("ap-osaka-1","ap-tokyo-1"),nil)),"log refuses mixed regions");
            Expect(RejectLog(()=>Counts(now,LogLine(t-300).Replace("AD-1","AD-2"),nil)),"log refuses mixed availability domains");
            Expect(RejectLog(()=>Counts(now,nil.Replace("TEST:AP-OSAKA-1-AD-1"," "))),"log invalid availability domain");
            Expect(RejectLog(()=>Counts(now,nil.Replace("\"identity\":{","\"identity\":{\"region\":\"ap-tokyo-1\",\"unused\":\"x\","))),"log duplicate identity region");
            Expect(RejectLog(()=>Counts(now,nil.Replace("\"identity\":{\"region\":\"ap-osaka-1\"","\"identity\":{\"region\":\"ap-tokyo-1\""))),"log inconsistent identity region");
            Expect(RejectLog(()=>Counts(now,nil.Replace("fixture-scope"," "))),"log empty tenant marker");
            Expect(RejectLog(()=>Counts(now,nil.Replace(AtUtc(t),AtUtc(t).TrimEnd('Z')))),"log requires timestamp zone");
            Expect(RejectLog(()=>Counts(now,LogLine(now+31))),"log rejects future checks");
            Expect(RejectLog(()=>Counts(now,nil.Replace("\"interval_seconds\":300","\"interval_seconds\":10"))),"log invalid cadence");
            Expect(RejectLog(()=>Counts(now,nil,nil)) && RejectLog(()=>Counts(now,nil,LogLine(t-1))),"log repeated or decreasing check time");
            Expect(RejectLog(()=>Counts(now,"null")) && RejectLog(()=>Counts(now,"{}")),"log rejects empty objects");
            Expect(RejectLog(()=>Counts(now,nil+"x")),"log trailing data rejected");
            Expect(RejectLog(()=>Counts(now,"{\"\\u0072egion\":\"ap-osaka-1\","+nil.Substring(1))),"log escaped duplicate key");
            Expect(RejectLog(()=>Counts(now,"{\"REGION\":\"ap-osaka-1\","+nil.Substring(1))),"log case-variant duplicate key");
            Expect(RejectLog(()=>Counts(now,"{\"__t\\u0079pe\":\"x\","+nil.Substring(1))),"log escaped type indicator");
            Expect(RejectLog(()=>RunHistory.FromRows(good,new[]{nil},now,CancellationToken.None)),"log state and last row disagree");
            Expect(RejectLog(()=>RunHistory.FromRows(nil,new string[0],now,CancellationToken.None)),"log empty scan rejected");
            Expect(RejectLog(()=>RunHistory.FromRows(nil,new[]{nil.Replace("EXPIRED_NO_LIVE_RESOURCE","UNKNOWN")},now,CancellationToken.None)),"log last prior evidence must agree");
            Expect(RejectLog(()=>RunHistory.FromRows(nil,new[]{nil.Replace("\"launch_attempts\":0","\"launch_attempts\":1")},now,CancellationToken.None)),"log counter bound to last row");
            Expect(RejectLog(()=>RunHistory.FromRows(nil,new[]{nil.Replace("false","true")},now,CancellationToken.None)),"log permission bound to last row");
            Expect(RejectLog(()=>RunHistory.FromRows(nil,new[]{nil.Replace("\"fault_domain\":null","\"fault_domain\":null,\"scope\":1")},now,CancellationToken.None)),"log changed row details on equal counts");
            var err=Counts(now,Enumerable.Range(0,8).Select(i=>LogLine(t-(7-i)*300,failure:"identity")).ToArray());
            Expect(err.LatestIssues.Count==5 && err.LatestIssues.First().Time==t && err.All.Unknown==8,"log limits user-facing samples without changing totals");
            var dir=TempDir();
            string state=Path.Combine(dir,"状态.json"),log=Path.Combine(dir,"记录.jsonl");
            File.WriteAllText(state,good,Encoding.UTF8);
            File.WriteAllText(log,LogLine(t-300)+"\r\n"+good,Encoding.UTF8);
            Func<RunHistory> load=()=>RunHistory.Read(state,log,now,CancellationToken.None);
            var pair=load();
            Expect(pair.All.Total==2 && pair.All.Preferred==1,"log UTF-8 BOM and CRLF with no terminal newline");
            File.WriteAllText(log,good+"\n",new UTF8Encoding(false));
            Expect(load().All.Total==1,"log UTF-8 without BOM and terminal LF");
            string padded=good.Insert(1,"\"ignore\":\""+new string('a',65535)+"\",");
            File.WriteAllText(log,padded+"\n");
            Expect(load().Last.Good,"log line split across internal buffers");
            File.WriteAllText(log,new string(' ',RunHistory.Limit+1)+good);
            Expect(RejectLog(()=>load()),"log record over byte limit");
            File.WriteAllText(log,"");
            Expect(RejectLog(()=>load()),"log zero length rejected");
            File.WriteAllText(log,good+"\n\n");
            Expect(RejectLog(()=>load()),"log blank row not silently skipped");
            File.WriteAllText(log,good+"\n{");
            Expect(RejectLog(()=>load()),"log truncated row fails whole read");
            File.WriteAllBytes(log,new byte[]{0xc3,0x28});
            bool invalid=false;
            try {load();}catch(DecoderFallbackException){invalid=true;}
            Expect(invalid,"log invalid UTF-8 rejected");
            File.WriteAllText(log,good);
            Expect(RejectLog(()=>RunHistory.Read(state,state,now,CancellationToken.None)),"log must be JSONL");
            Expect(RejectLog(()=>RunHistory.Read(log,log,now,CancellationToken.None)),"log state must be JSON");
            Expect(RejectLog(()=>RunHistory.Read(state,"history.jsonl",now,CancellationToken.None)),"log relative paths denied");
            Expect(RejectLog(()=>RunHistory.Read(state,@"\\example.invalid\host\input.jsonl",now,CancellationToken.None)),"log UNC rejected before access");
            Expect(RejectLog(()=>RunHistory.Read(state,log+":stream.jsonl",now,CancellationToken.None)),"log alternate streams denied");
            bool cancel=false;
            try {RunHistory.Read(state,log,now,new CancellationToken(true));} catch(OperationCanceledException){cancel=true;}
            Expect(cancel,"log cancelled scan stops");
            using(var live=new FileStream(log,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite|FileShare.Delete)) {
                Expect(load().Last.Good && live.CanWrite,"log shares read without taking writer lease");
            }
            // A 162-character directory still fits the 77-character history name on .NET 4.8.
            // A transaction filename formed by extending that name, however, would exceed MAX_PATH.
            string deep=Path.Combine(temp,new string('l',Math.Max(1,161-temp.Length)));
            var store=new LocalStore(deep);
            var settings=new Settings{Mode=Modes.Local,LocalFile=state};
            var book=store.Load(settings);
            book.Accept(Reports.Local(good,now),now,false,false);
            store.Save(settings,book);
            string saved=Directory.GetFiles(deep,"history-*.json").Single();
            Expect(saved.Length<260 && saved.Length+37>=260 && store.Load(settings).Rows.Count==1,"history save when only temporary suffix would exceed MAX_PATH");
            var oldBook=File.ReadAllBytes(saved);
            book.Accept(Reports.Local(LogLine(t+300),now+300),now+300,false,false);
            bool denied=false;
            using(var held=new FileStream(saved,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                try {store.Save(settings,book);}
                catch(IOException){denied=true;}
                catch(UnauthorizedAccessException){denied=true;}
            }
            Expect(denied && File.ReadAllBytes(saved).SequenceEqual(oldBook),"history interrupted replacement keeps old bytes");
            Expect(Directory.GetFiles(deep).Length==1,"history interrupted replacement leaves no temp file");
            store.Save(settings,book);
            Expect(store.Load(settings).Rows.Count==2 && Directory.GetFiles(deep).Length==1,"history successful replacement under long profile");
            var oldState=File.ReadAllBytes(state);var oldLog=File.ReadAllBytes(log);
            // Direct RaiseEvent from an STA console is outside Application.Run. Install the same UI
            // context as a real WPF input dispatch so await returns to the window thread.
            var context=SynchronizationContext.Current;
            var v=new RunInspector(state,log);
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(v.Window.Dispatcher));
            try {
                HiddenWindow(v.Window);
                WaitUntil(()=>v.Current!=null && !v.Busy);
                string view=Visible(v.Window);
                Expect(view.Contains("仅监控") && view.Contains("有货 × 1") && view.Contains("登记创建尝试"),"log WPF first read and attempt separation");
                Expect(!view.Contains("fixture-scope") && !view.Contains("report-") && !view.Contains(dir),"log WPF avoids private data");
                Expect(view.Contains("费用凭据") && view.Contains("早期请求"),"log WPF two blockers visible");
                Expect(Visuals<Button>(v.Window).Count(x=>x.IsVisible)==1 && v.Refresh.IsVisible,"log WPF only refresh action");
                Expect(File.ReadAllBytes(state).SequenceEqual(oldState) && File.ReadAllBytes(log).SequenceEqual(oldLog) &&
                    Directory.GetFiles(dir).Length==2,"log viewing leaves input bytes intact");
                v.Window.Width=790;v.Window.Height=600;Pump();
                var scroll=Visuals<ScrollViewer>(v.Window).First();
                Expect(scroll.ScrollableWidth<1 && scroll.ScrollableHeight>0,"log WPF compact window scrolls vertically");
                v.Draw(v.Current,now+1200);Pump();
                Expect(Visible(v.Window).Contains("报告过期") && !Visible(v.Window).Contains("有货 ×"),"log WPF expiry hides current stock");
                File.WriteAllText(log,"{");
                v.Refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitUntil(()=>!v.Busy);
                Expect(v.Current==null && Visible(v.Window).Contains("未能核对") && !Visible(v.Window).Contains("有货 ×"),"log WPF failed refresh hides previous result");
                File.WriteAllText(log,good);
                v.Refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitUntil(()=>!v.Busy);
                Expect(v.Current!=null && v.Current.Last.Good && Visible(v.Window).Contains("有货 × 1"),"log WPF recovery after partial write");
                v.Refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                v.Cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));WaitUntil(()=>!v.Busy);
                Expect(v.Current==null && Visible(v.Window).Contains("已取消"),"log WPF cancel hides data");
                v.Refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                v.Window.Close();WaitUntil(()=>!v.Busy);
                Expect(v.Current==null && !v.Window.IsVisible,"log WPF close suppresses callbacks");
            }finally{
                if(v.Window.IsVisible)v.Window.Close();
                SynchronizationContext.SetSynchronizationContext(context);
            }
            var local=View(new Settings{Mode=Modes.Local,LocalFile=state});
            try {
                local.Page(1);Pump();
                Expect(Visible(local.Window).Contains("核对上游日志"),"log entry present in local report history");
            }finally{local.Window.Close();}
            var demo=View(new Settings());
            try {
                demo.Page(1);Pump();
                Expect(!Visible(demo.Window).Contains("核对上游日志"),"log entry absent in demo history");
                ExampleAccount(demo);
                Expect(demo.Ui<TextBlock>("DiscoveryText").Text.Contains("不能据此确认免费或付费"),"log guide does not infer billing from unsupported subscription");
            }finally{demo.Window.Close();}
            return passed.Count-first;
        }
    }
}
