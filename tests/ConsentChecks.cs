using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CapacityWatch {
    internal static partial class Tests {
        // Synthetic consent only. No network, Windows delivery or real profile.
        static readonly BindingFlags PrivateInstance=BindingFlags.Instance|BindingFlags.NonPublic;
        static ForwardChannel TestChannel(Dashboard view) {
            var field=typeof(Dashboard).GetField("forwarding",PrivateInstance);
            if(field.GetValue(view)!=null)throw new InvalidOperationException();
            using(var password=SessionKey()) {
                var channel=new ForwardChannel(view.Run.Options,"email","sample@qq.com",password);
                field.SetValue(view,channel);
                return channel;
            }
        }
        static void PauseChecks() {
            var field=typeof(Dashboard).GetField("forwarding",PrivateInstance);
            foreach(string reason in new[]{"user","session","invalid","disable","accepted","unknown","rejected"}) {
                var c=Bundled();
                var view=View(c);
                var relay=TestChannel(view);
                try {
                    view.Page(0);Pump();
                    V(field.GetValue(view)==relay,"session consent allowed before watch "+reason);
                    view.Run.SetWatching(true);
                    V(field.GetValue(view)==relay && view.Run.Watching,"watch keeps explicit consent "+reason);
                    if(reason=="user")Press(view,"Toggle");
                    else if(reason=="session")view.Run.SetWatching(false);
                    else if(reason=="invalid") {
                        // Fail validation before a reader can possibly be reached.
                        view.Run.Options.Python="";view.Run.Options.Domain="";
                        Wait(view.Run.Check());
                    } else if(reason=="disable") {
                        view.Page(5);
                        view.Ui<Button>("DisableAuto").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    } else {
                        var operation=new CancellationTokenSource();
                        typeof(Dashboard).GetField("actionStop",PrivateInstance).SetValue(view,operation);
                        var outcome=new Decision(reason=="rejected"?"unverified":reason);
                        typeof(Dashboard).GetMethod("FinishOrder",PrivateInstance).Invoke(view,new object[]{
                            outcome,c,"","",6,operation.Token});
                    }
                    Pump();
                    V(!view.Run.Watching && field.GetValue(view)==null,"all pause paths revoke "+reason);
                    var fresh=Live(2,Util.Now);fresh.Alert=1;
                    Rejects(()=>relay.Packet(c,fresh),"v5 disposed relay after "+reason);
                    view.Run.SetWatching(true);
                    V(field.GetValue(view)==null,"restart cannot restore consent "+reason);
                }finally{view.Window.Close();}
            }
            var stopField=typeof(Dashboard).GetField("relayStop",PrivateInstance);
            var consent=View(Bundled());
            using(var sending=new CancellationTokenSource()) {
                try {
                    TestChannel(consent);consent.Run.SetWatching(true);
                    stopField.SetValue(consent,sending);
                    consent.Run.Stop();
                    V(sending.IsCancellationRequested && field.GetValue(consent)==null,"pause cancels in-flight relay");
                }finally {stopField.SetValue(consent,null);consent.Window.Close();}
            }
            var draft=View(Bundled());
            try {
                draft.Run.SetWatching(true);
                draft.Page(8);Pump();
                var key=Visuals<PasswordBox>(draft.Window).First(x=>x.IsVisible);
                key.Password="draft-only";draft.Run.SetWatching(false);Pump();
                V(key.Password.Length==0 && field.GetValue(draft)==null,"stop clears relay draft");
                V(draft.Ui<TextBlock>("PageTitle").Text=="库存提醒","stop exits discarded editor");
            }finally{draft.Window.Close();}
        }
        static void BoardConsentChecks() {
            var original=SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try {
                foreach(int index in new[]{0,1,2,3}) {
                    var chosen=DemoReport(TempDir(),"quiet"+index);chosen.Alerts=(index&1)!=0;
                    chosen.Sound=false;
                    var current=chosen.Clone();current.Alerts=(index&2)!=0;current.Sound=true;
                    var store=new LocalStore(TempDir());
                    int count=0,observed=0;
                    var active=new Session(store,current);
                    active.Alerted+=s=>count++;
                    active.Observed+=s=>observed++;
                    var board=new RegionBoard(store,active,null);
                    if(!board.Add(chosen))throw new InvalidOperationException();
                    var saved=board.Rows.Single();
                    V(ReferenceEquals(active,saved.Run) && saved.Options.Alerts==(index==3) && !saved.Options.Sound,"board keeps stricter preferences "+index);
                    Wait(board.Check(()=>{}));
                    V(active.Latest.Winner()==2 && observed==0 && count==(index==3?1:0),"shared board consent "+index);
                    V(active.Options.Alerts==current.Alerts && active.Options.Sound && !active.Watching,"board never rewrites main preferences "+index);
                    var restart=new RegionBoard(store,new Session(store,current),null);
                    V(restart.Rows[0].Options.Alerts==(index==3) && !restart.Rows[0].Options.Sound,"board silence survives reopening "+index);
                }
            }finally{SynchronizationContext.SetSynchronizationContext(original);}
        }
        static void PauseFromCheck() {
            var c=CloudOpts();File.WriteAllText(c.Python,"inert fixture");
            foreach(Issue reason in new[]{Issue.Auth,Issue.Forbidden,Issue.Configuration,Issue.Dependency,
                    Issue.Scope,Issue.Protocol,Issue.Disk,Issue.Clock,Issue.Timeout,Issue.Service}) {
                int stopped=0,events=0;
                var run=new Session(new LocalStore(TempDir()),c,(o,i,t)=>Sample.Bad(reason,Util.Now,o.Region));
                run.Stopped+=delegate {stopped++;};
                run.Alerted+=s=>events++;
                run.Observed+=s=>events++;
                run.SetWatching(true);Wait(run.Check());
                bool pause=reason!=Issue.Timeout && reason!=Issue.Service;
                V(run.Latest.Problem==reason && run.Watching!=pause && stopped==(pause?1:0),"reader pause "+reason);
                V(!run.Pending && events==0 && (pause?run.Due==0:run.Due>0),"no dispatch on failure "+reason);
            }
            var home=TempDir();var store=new LocalStore(home);
            int reads=0,revoked=0;
            var broken=new Session(store,c,delegate(Settings o,int i,CancellationToken t){reads++;return Live(2,Util.Now);});
            broken.Stopped+=delegate {revoked++;};
            Directory.CreateDirectory(Path.Combine(home,"history-"+c.Scope()+".json"));
            broken.SetWatching(true);Wait(broken.Check());
            V(broken.WriteBlocked && !broken.Watching && revoked==1 && reads==0,"failed reservation revokes before read");
        }
        static void ReportLanguageChecks() {
            foreach(bool english in new[]{false,true}) {
                var c=DemoReport(TempDir(),"language");
                long now=Util.Now;
                int attempts=english?1:2;
                string json=LogLine(now-5,0,1,attempts,lag:3);
                File.WriteAllText(c.LocalFile,json);
                int notices=0;
                var view=View(c,(a,b,s)=>notices++);
                try {
                    if(english)view.SwitchLanguage();
                    view.Run.SetWatching(true);Wait(view.Run.Check());Pump();
                    var sample=view.Run.Latest;
                    V(sample.Winner()==2 && sample.Period==300 && sample.Report-sample.Checked==3,
                        "source timing before language change "+english);
                    string snapshot=Util.Json().Serialize(view.Run.History);
                    V(!snapshot.Contains("Origin") && !snapshot.Contains("attempts") && !snapshot.Contains("上游")
                        && !snapshot.Contains("Writer"),"display fields excluded from saved book "+english);
                    // A re-read on language change would replace the known report with an error.
                    File.WriteAllText(c.LocalFile,"{}");
                    var stale=sample.Display(sample.Expires+2);
                    for(int i=0;i<3;i++) {
                        if(i!=0){view.SwitchLanguage();Pump();}
                        string id=english+" change "+i;
                        string expected=(i==1?!english:english)?
                            "Writer creation off    ·    Writer recorded "+attempts+(attempts==1?" attempt":" attempts")+
                            "    ·    Writer interval 300 s    ·    Report lag 3 s":
                            "上游创建开关已关    ·    上游登记 "+attempts+" 次    ·    上游周期 300 秒    ·    报告时差 3 秒";
                        var line=view.Ui<TextBlock>("Origin");
                        V(line.IsVisible && line.Text==expected && sample.OriginNote==expected,"current report language "+id);
                        V(stale.Problem==Issue.Stale && stale.Winner()==0 && stale.OriginNote==expected,
                            "expired projection uses selected language "+id);
                        V(ReferenceEquals(sample,view.Run.Latest) && view.Run.Watching && !view.Run.Pending &&
                            Util.Json().Serialize(view.Run.History)==snapshot && notices==0,
                            "changing language never re-reads or alerts "+id);
                    }
                    var missing=Reports.Local(Fixture(new[]{Empty()},new[]{Available(1)},now-1),now);
                    V(missing.OriginNote.StartsWith(english?"Writer interval ":"上游周期 "),"no inferred upstream permission "+english);
                    string zero=LogLine(now-5).Replace("\"auto_create_allowed\":false","\"auto_create_allowed\":true");
                    V(Reports.Local(zero,now).OriginNote.StartsWith(english?"Writer creation on    ·    Writer recorded 0 attempts":
                        "上游创建开关已开    ·    上游登记 0 次"),"explicit zero upstream attempts "+english);
                    string bad=zero.Replace("\"launch_attempts\":0","\"launch_attempts\":false");
                    V(!Reports.Local(bad,now).OriginNote.Contains(english?"recorded":"登记"),"unknown attempts are not zero "+english);
                }finally{view.Window.Close();L.English=false;}
            }
        }
        static void RowLabels() {
            foreach(bool english in new[]{false,true}) {
                var view=View(Bundled());
                try {
                    if(english)view.SwitchLanguage();
                    for(int count=0;count<=2;count++) {
                        if(count>0) {
                            var s=Live(1,Util.Now-count);s.Alert=1;
                            view.Run.History.Rows.Add(s);
                        }
                        string id=english+" count "+count;
                        view.Page(0);Pump();
                        V(view.Ui<TextBlock>("ChartCount").Text==(english?new[]{"No checks yet","1 check","Last 2 checks"}:
                            new[]{"暂无已记录的结果","最近 1 条","最近 2 条"})[count],"overview sample count "+id);
                        foreach(int p in new[]{1,2}) {
                            view.Page(p);Pump();
                            string label=english?count+(p==1?" record":" alert")+(count==1?"":"s"):
                                count+" 条"+(p==1?"记录":"提醒");
                            V(Visible(view.Window).Contains(label+"   ·   "+(english?"Local time":"本机时间")),
                                "page count "+p+" "+id);
                        }
                    }
                }finally{view.Window.Close();L.English=false;}
            }
        }
        static void FirstCheckHints() {
            foreach(bool english in new[]{false,true}) {
                var view=View(Bundled());
                try {
                    if(english)view.SwitchLanguage();
                    string pause=english?"Pause scheduled monitoring to check manually.":"监控期间会定时检查，暂停后可手动检查。";
                    string wait=english?"Wait for the next permitted check":"保护间隔内不能重复请求";
                    string idle=english?"Check now or start monitoring.":"点击「立即检查」获取当前报告，或开始持续监控。";
                    string scheduled=english?"Monitoring is on. Waiting for the first scheduled check.":"监控已开启，正在等待首次自动检查。";
                    var once=view.Ui<Button>("Once");
                    var note=view.Ui<TextBlock>("HeadlineNote");
                    var title=view.Ui<TextBlock>("Headline");
                    string ready=english?"Ready to check":"等待首次检查";
                    foreach(bool running in new[]{true,false})foreach(bool cooling in new[]{false,true}) {
                        view.Run.History.NextCloud=cooling?Util.Now+900:0;
                        view.Run.SetWatching(running);Pump();
                        string id=(english?"en":"zh")+(running?" watching":" paused")+(cooling?" cooling":" ready");
                        string hint=running?(cooling?pause+"\n"+wait:pause):cooling?wait:null;
                        string line=running?scheduled:cooling?wait:idle;
                        string heading=running?(english?"Waiting for scheduled check":"等待自动检查"):
                            cooling?(english?"Check available later":"稍后可再检查"):ready;
                        V(title.Text==heading,"overview title matches availability "+id);
                        V(once.IsEnabled==(!running && !cooling) && ToolTipService.GetShowOnDisabled(once)
                            && (string)once.ToolTip==hint,"manual action explains state "+id);
                        V(System.Windows.Automation.AutomationProperties.GetHelpText(once)==(hint??""),
                            "manual action accessible help "+id);
                        V(note.Text==line && (string)note.ToolTip==line && view.Run.Latest==null,
                            "first check guidance "+id);
                    }
                    // Cooldown expires between draws. Refresh the labels without scheduling a read.
                    typeof(Dashboard).GetMethod("RefreshLabels",PrivateInstance).Invoke(view,new object[]{Util.Now+901});
                    V(title.Text==ready,"ready title returns on tick "+english);
                    V(once.IsEnabled && once.ToolTip==null && note.Text==idle && (string)note.ToolTip==idle,
                        "cooldown cleared without navigation "+english);
                    view.Run.Apply(DemoReport(TempDir(),"first-read"));
                    var task=view.Run.Check();
                    string pending=english?"Checking capacity…":"正在检查库存，请稍候。";
                    bool reading=title.Text==(english?"Reading report":"正在读取报告");
                    bool working=view.Run.Pending && !once.IsEnabled && note.Text==pending && (string)note.ToolTip==pending;
                    Wait(task);
                    V(reading,"pending check has accurate title "+english);
                    V(title.Text==view.Run.Latest.Headline(),"result title replaces first-check status "+english);
                    V(working,"in-flight first check "+english);
                    V(view.Run.Latest.Winner()==2 && note.Text!=pending && note.Text!=idle && note.Text==(string)note.ToolTip,
                        "first result replaces instructions "+english);
                }finally{view.Window.Close();L.English=false;}
            }
        }
        static void ManualDuringWatch() {
            var view=View(new Settings());
            try{
                view.Run.SetWatching(true);Pump();
                V(!view.Ui<Button>("Once").IsEnabled,"no manual check while watching");
                var top=view.Run.Latest;
                view.Ui<Button>("Once").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                V(ReferenceEquals(view.Run.Latest,top) && !view.Run.Pending,"manual check cannot impersonate watch");
                view.Run.SetWatching(false);Pump();
                V(view.Ui<Button>("Once").IsEnabled,"manual check restored after pause");
            }finally{view.Window.Close();}
        }
    }
}
