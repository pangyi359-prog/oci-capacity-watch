using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace CapacityWatch {
    internal static partial class Tests {
        static void FollowAssert(bool result,string key) {Confirm(result,"follow "+key);}
        static void FollowTimeChecks() {
            var c=new FollowClock();
            FollowAssert(!c.Ready(999,true,false),"off until requested");
            c.Set(true,100);
            FollowAssert(c.Ready(100,true,false) && !c.Ready(100,false,false) && !c.Ready(100,true,true),"visible and single worker");
            c.Verified(107);
            FollowAssert(!c.Ready(121,true,false) && c.Ready(122,true,false) && c.FullDue==407,"steady time due");
            c.Unchanged(130);
            FollowAssert(c.Due==145 && c.FullDue==407,"hint does not refresh evidence");
            c.Unchanged(402);
            FollowAssert(c.Due==407,"full pass cannot starve");
            c.Failure(410,false);
            FollowAssert(c.Waiting && c.Failures==1 && c.Due==415 && !c.Ready(414,true,false),"first retry");
            c.Failure(415,false);
            FollowAssert(c.Waiting && c.Failures==2 && c.Due==430,"second retry");
            c.Failure(430,false);
            FollowAssert(c.Waiting && c.Failures==3 && c.Due==460,"third retry");
            c.Failure(460,false);
            FollowAssert(!c.Enabled && !c.Ready(20000,true,false),"exhausted never spins");
            c.Set(true,470);c.Failure(471,false);c.Verified(481);
            FollowAssert(c.Enabled && c.Failures==0 && c.Due==496,"good read clears retry budget");
            c.Failure(498,true);
            FollowAssert(!c.Ready(20000,true,false),"permanent stop");
        }
        static void FollowSourceChecks() {
            var dir=TempDir();var state=Path.Combine(dir,"状态.json");var log=Path.Combine(dir,"巡检.jsonl");
            var reader=new RunRefresh();var t=Util.Now-1200;
            var rows=Enumerable.Range(0,350).Select(x=>LogLine(t+x*3,x%2,0)).ToArray();
            var original="\uFEFF"+String.Join("\r\n",rows)+"\r\n";
            File.WriteAllText(state,rows.Last());File.WriteAllText(log,original);
            Func<LogPin,RunHistory> run=pin=>reader.Read(state,log,Util.Now,CancellationToken.None,null,pin);
            try {
                var sample=run(null);
                FollowAssert(sample.All.Total==350 && sample.Seal.Length>2*65536 && sample.Seal.Length==new FileInfo(log).Length,
                    "multi block raw CRLF and BOM");
                FollowAssert(sample.ChangeSignal.Same(RunSignal.Probe(state,log)),"matching input hint");
                var mt=File.GetLastWriteTimeUtc(state);
                File.WriteAllText(state,rows.Last().Replace("fixture-scope","changed-scope"));
                File.SetLastWriteTimeUtc(state,mt);
                FollowAssert(!sample.ChangeSignal.Same(RunSignal.Probe(state,log)),"same timestamp changed state contents");
                File.WriteAllText(state,rows.Last());
                var extra=LogLine(t+1100,0,1);
                File.AppendAllText(log,extra+"\n");File.WriteAllText(state,extra);
                FollowAssert(!sample.ChangeSignal.Same(RunSignal.Probe(state,log)),"appended log detected");
                var next=run(sample.Seal);
                FollowAssert(next.All.Total==351 && next.All.Fallback==1 && next.Last.Good && reader.Reused==350,
                    "appended log revalidates original bytes");
                var before=File.GetLastWriteTimeUtc(log);
                string changed=original.Replace("report-"+(t+600),"Report-"+(t+600))+extra+"\n";
                File.WriteAllText(log,changed);
                File.SetLastWriteTimeUtc(log,before);
                FollowAssert(next.ChangeSignal.Same(RunSignal.Probe(state,log)),"attributes alone cannot authenticate content");
                bool stopped=false;
                try {run(next.Seal);}catch(HistoryReplaced){stopped=true;}
                FollowAssert(stopped && reader.Retained==0 && reader.Reused==0,"full pass detects edited prefix even when hint matches");
                File.WriteAllText(log,original);File.WriteAllText(state,rows.Last());
                stopped=false;
                try {run(next.Seal);}catch(HistoryReplaced){stopped=true;}
                FollowAssert(stopped && reader.Retained==0,"coherent old pair rejected");
                File.WriteAllText(state,extra);File.WriteAllText(log,original+extra+"\n");
                FollowAssert(run(next.Seal).All.Total==351 && reader.Reused==0,"exact pair after rejection rechecked cold");
                File.AppendAllText(log,"{");
                FollowAssert(RejectLog(()=>run(next.Seal)) && reader.Retained==0,"incomplete write cannot supply result");
                File.WriteAllText(log,original+extra+"\n");
                bool invalid=RejectLog(()=>RunSignal.Probe(Path.Combine(dir,"missing.json"),log));
                FollowAssert(invalid && RejectLog(()=>RunSignal.Probe(state,state)) &&
                    RejectLog(()=>RunSignal.Probe(@"\\file.invalid\reports\state.json",log)),"missing wrong extension and nonlocal paths refused");
                File.WriteAllText(state,extra.Replace("fixture-scope","changed-scope"));
                FollowAssert(RejectLog(()=>run(next.Seal)) && reader.Retained==0,"scope change still refused");
                File.WriteAllText(state,extra);
                var changedPair=LogLine(t+1110,1,0,1).Replace("fixture-scope","changed-scope");
                File.WriteAllText(state,changedPair);File.AppendAllText(log,changedPair+"\n");
                FollowAssert(RejectLog(()=>run(next.Seal)),"valid prefix never permits tenant change");
                File.WriteAllText(state,extra);File.WriteAllText(log,original+extra+"\n");
                using(var src=new CancellationTokenSource()) {
                    bool stoppedRead=false;
                    try {reader.Read(state,log,Util.Now,src.Token,delegate{src.Cancel();},next.Seal);}catch(OperationCanceledException){stoppedRead=true;}
                    FollowAssert(stoppedRead && reader.Retained==0,"cancelled verified prefix cannot publish");
                }
                FollowAssert(Directory.GetFiles(dir).Length==2 && Directory.GetDirectories(dir).Length==0,"no watch sidecars");
            } finally {reader.Close();}
        }

        static void FollowMenuChecks(string folder,bool en) {
            var old=L.English;L.English=en;
            var lang=en?"en":"zh";
            var dir=TempDir();var state=Path.Combine(dir,"local.json");
            File.WriteAllText(state,LogLine(Util.Now-8));
            var u=View(new Settings{Mode=Modes.Local,LocalFile=state});
            try {
                u.Page(1);Pump();
                var once=Visuals<Button>(u.Window).Single(x=>x.Name=="ReadUpstreamOnce");
                var live=Visuals<Button>(u.Window).Single(x=>x.Name=="ReadUpstreamLive");
                FollowAssert(live.IsVisible && once.IsVisible && live.IsEnabled && once.IsEnabled &&
                    live.Content.ToString()==(en?"Follow log changes":"跟随日志更新"),"dashboard separate choices "+lang);
                FollowAssert(!u.Run.Watching && !u.Run.Pending && !u.Ui<Button>("EnableAuto").IsEnabled,
                    "dashboard entry does not start a job "+lang);
                u.Window.Width=950;u.Window.Height=640;Pump();
                var panel=(WrapPanel)live.Parent;
                FollowAssert(live.TranslatePoint(new Point(live.ActualWidth,0),panel).X<=panel.ActualWidth+1 &&
                    once.TranslatePoint(new Point(once.ActualWidth,0),panel).X<=panel.ActualWidth+1,"small menu width "+lang);
                if(folder!=null)Snapshot(u.Window,Path.Combine(folder,"menu-"+lang+".png"));
            } finally {u.Window.Close();L.English=old;}
            var demo=View(new Settings());
            try {
                demo.Page(1);Pump();
                FollowAssert(!Visuals<Button>(demo.Window).Any(x=>x.Name=="ReadUpstreamLive"),"demo has no follow control "+lang);
            } finally {demo.Window.Close();}
        }
        static void FollowViewChecks(string folder,bool en) {
            var prior=L.English;L.English=en;
            var directory=TempDir();
            string state=Path.Combine(directory,"status.json"),log=Path.Combine(directory,"checks.jsonl");
            var t=Util.Now-80;
            string a=LogLine(t,1),b=LogLine(t+30,0,1),c=LogLine(t+60);
            File.WriteAllText(state,a);File.WriteAllText(log,a+"\n");
            var w=new RunInspector(state,log,false,true);
            Action<string,bool> check=(msg,ok)=>FollowAssert(ok,msg+(en?" en":" zh"));
            Action advance=delegate {Wait(w.FollowIfDue(w.NextProbe));Pump();};
            Action press=delegate {w.FollowButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();};
            string prefix=folder==null?null:Path.Combine(folder,en?"following-en":"following-zh");
            try {
                HiddenWindow(w.Window);WaitUntil(()=>w.Current!=null && !w.Busy);
                var old=w.Current;
                check("live opener",w.Following && w.FollowButton.IsVisible && old.All.Preferred==1 && Visible(w.Window).Contains(en?"Following":"跟随本机"));
                check("no account or command leak",!Visible(w.Window).Contains(directory) && !Visible(w.Window).Contains("fixture-scope") &&
                    !Visible(w.Window).Contains("report-") && Visuals<Button>(w.Window).Count(x=>x.IsVisible && x.IsEnabled)==2);
                advance();check("no change skips expensive reparse",Object.ReferenceEquals(w.Current,old));
                File.WriteAllText(state,b);
                advance();
                check("partial pair hidden",w.Current==null && w.Following && w.Failures==1 && !Visible(w.Window).Contains("× 1"));
                check("retry has no manual prompt",!Visible(w.Window).Contains("稍后手动刷新") && Visible(w.Window).Contains(en?"files settle":"两份文件写完"));
                if(prefix!=null)Snapshot(w.Window,prefix+"-waiting.png");
                File.AppendAllText(log,b+"\n");advance();
                check("successful retry",w.Current!=null && w.Current.All.Fallback==1 && w.Current.All.Total==2 && w.Failures==0);
                press();
                File.AppendAllText(log,c+"\n");File.WriteAllText(state,c);
                Wait(w.FollowIfDue(Int64.MaxValue));
                check("manual pause",!w.Following && w.Current.All.Total==2 && w.Current.Last.Observation.Winner()==2);
                check("no late probe after pause",!w.Probing && !w.Busy && !Visible(w.Window).Contains(en?"every 15 s":"每 15 秒"));
                press();WaitUntil(()=>!w.Busy);
                check("manual restart full check",w.Following && w.Current.All.Total==3 && w.Current.Last.Observation.Negative());
                var completed=w.Current;
                w.Window.Hide();Wait(w.FollowIfDue(Int64.MaxValue));Pump();
                check("hidden has no reads",w.Following && Object.ReferenceEquals(completed,w.Current) && !w.Probing);
                w.Window.Show();Pump();
                Wait(w.FollowIfDue(Int64.MaxValue));Pump();
                check("full pass on unchanged files",w.Following && w.Current!=null && !Object.ReferenceEquals(completed,w.Current) && w.ReusedRows==3);
                if(prefix!=null)Snapshot(w.Window,prefix+".png");
                w.Window.Width=790;w.Window.Height=600;Pump();
                var view=Visuals<ScrollViewer>(w.Window).First();
                check("compact layout",view.ScrollableWidth<1 && view.ScrollableHeight>0 && w.FollowButton.IsVisible &&
                    Visuals<TextBlock>(w.Window).Single(x=>x.Name=="FollowHint").ActualWidth>250);
                if(prefix!=null)Snapshot(w.Window,prefix+"-compact.png");
                File.WriteAllText(state,a);File.WriteAllText(log,a+"\n");
                advance();
                check("paired rollback hides previous stock",!w.Following && w.Current==null && w.ReusedRows==0 &&
                    Visible(w.Window).Contains(en?"History changed":"历史发生替换"));
                Wait(w.Reload());
                check("manual F5 cannot clear pin",!w.Following && w.Current==null && w.ReusedRows==0);
                File.WriteAllText(log,a+"\n"+b+"\n"+c+"\n");File.WriteAllText(state,c);
                Wait(w.Reload());
                check("manual recovery remains paused",!w.Following && w.Current!=null && w.Current.All.Total==3);
                press();WaitUntil(()=>!w.Busy);
                File.WriteAllText(state,"{");
                for(int i=0;i<4;i++)advance();
                check("persistent bad pair stops",!w.Following && w.Current==null && w.Failures==3 &&
                    Visible(w.Window).Contains(en?"Retries stopped":"已停止自动重读"));
                File.WriteAllText(state,c);
                Wait(w.FollowIfDue(Int64.MaxValue));
                check("no silent resume",w.Current==null && !w.Following);
                press();WaitUntil(()=>!w.Busy);
                check("explicit resume",w.Following && w.Current!=null && w.Current.All.Total==3);
                var range=Visuals<RadioButton>(w.Window).Single(x=>x.Name=="Range1");
                range.IsChecked=true;Pump();Wait(w.FollowIfDue(Int64.MaxValue));Pump();
                check("range remains selected",w.Current!=null && range.IsChecked==true);
                var task=w.FollowIfDue(w.NextProbe);
                press();Wait(task);
                check("pause during probe",!w.Probing && !w.Following && !w.Busy);
                press();WaitUntil(()=>!w.Busy);
                var late=w.FollowIfDue(w.NextProbe);
                w.Window.Close();Wait(late);Pump();
                check("closed does not resume",!w.Following && !w.Probing && w.ReusedRows==0 && !w.Window.IsVisible);
                check("no write or cache",File.ReadAllText(state)==c && File.ReadAllText(log)==a+"\n"+b+"\n"+c+"\n" &&
                    Directory.GetFileSystemEntries(directory).Length==2);
            } finally {if(w.Window.IsVisible)w.Window.Close();L.English=prior;}
        }
    }
}
