using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CapacityWatch {
    internal static partial class Tests {
        static void V(bool ok,string id) {Expect(ok,"v5 "+id);}
        static Settings DemoReport(string dir,string name,string region="ap-osaka-1") {
            string path=Path.Combine(dir,name+".json");
            string text=Fixture(new[]{Empty()},new[]{Available(2)},Util.Now-1,"board-"+name)
                .Replace("ap-osaka-1",region);
            File.WriteAllText(path,text);
            return new Settings{Mode=Modes.Local,LocalFile=path,Alerts=false};
        }
        static Settings Bundled(string region="ap-osaka-1") {
            return new Settings{Mode=Modes.Cloud,Profile="EXAMPLE",Python=Portable.Interpreter,UsePortable=true,
                Region=region,Domain="TEST:"+region.ToUpperInvariant()+"-AD-1"};
        }
        static void WelcomeChecks() {
            var folder=TempDir();
            var storage=new LocalStore(folder);
            var start=new Dashboard(storage,new Settings(),false,false);
            try {
                HiddenWindow(start.Window);
                V(start.Ui<TextBlock>("PageTitle").Text=="快速开始","ordinary blank profile opens wizard");
                V(!start.Run.Pending && !start.Run.Watching && !start.Ui<Button>("EnableAuto").IsEnabled,"no worker on first open");
                start.Window.MinWidth=720;start.Window.Width=760;start.Window.Height=550;Pump();
                V(((FrameworkElement)start.Window.Content).LayoutTransform.Value.M11<1,"narrow desktop scales controls");
            }finally{start.Window.Close();}
            var ui=new Dashboard(storage,new Settings(),false,true);
            try {
                HiddenWindow(ui.Window);
                V(ui.FirstVisit(),"new profile shows quick start");
                V(!ui.Run.Watching && !ui.Run.Pending && ui.Run.Options.Mode==Modes.Demo,"offline start");
                Press(ui,"WelcomeButton");
                V(Visible(ui.Window).Contains("先看演示"),"welcome main action");
                V(!ui.Ui<Button>("Once").IsVisible && !ui.Ui<Button>("Toggle").IsVisible,"welcome hides monitoring");
                V(!ui.Ui<Button>("EnableAuto").IsEnabled,"welcome auto off");
                V(!File.Exists(Path.Combine(folder,"preferences.json")),"welcome does not select profile");
                Press(ui,"LanguageButton");
                V(L.English && Visible(ui.Window).Contains("Explore the demo"),"English live welcome");
                V(Util.ReadSmall(Path.Combine(folder,"language.txt"),8)=="en","language saved");
                L.English=false;L.Initialize(folder);
                V(L.English,"language survives reopen");
                ui.ChooseStart(1);Pump();
                V(!ui.FirstVisit() && ui.Ui<StackPanel>("LocalForm").IsVisible,"local opens form");
                V(!ui.Run.Watching && ui.Run.Options.Mode==Modes.Demo,"wizard no implicit read");
                ui.Ui<TextBox>("FileInput").Text=@"D:\fixtures\工作区\英文.json";
                ui.SwitchLanguage();Pump();
                V(!L.English && ui.Ui<TextBox>("FileInput").Text==@"D:\fixtures\工作区\英文.json","switch keeps user text");
                V(ui.Ui<TextBlock>("PageTitle").Text=="连接设置","switch updates navigation");
                V(Util.ReadSmall(Path.Combine(folder,"language.txt"),8)=="zh","Chinese preference");
                ui.Page(7);ui.ChooseStart(2);Pump();
                V(ui.Ui<StackPanel>("CloudForm").IsVisible && ui.Ui<TextBox>("Profile").Text=="DEFAULT","OCI opens default profile");
                V(ui.Ui<TextBox>("RegionInput").Text=="ap-osaka-1","OCI first region");
                ui.Ui<Expander>("ConnectHelp").IsExpanded=true;Pump();
                V(Visible(ui.Window).Contains("key_file") && ui.Ui<TextBox>("Profile").Text=="DEFAULT" && !ui.Run.Pending,"inline help does not query OCI");
                V(ui.Ui<TextBox>("Ram1").Text=="6" && ui.Ui<TextBox>("Ram2").Text=="2","OCI first and second shape");
                V(!ui.Run.Pending && !ui.Run.Watching && ui.Run.Options.Mode==Modes.Demo,"setup does not call cloud");
                ui.Page(7);ui.ChooseStart(0);Pump();
                V(ui.Ui<Border>("SampleMark").IsVisible && ui.Ui<ComboBox>("Scenario").IsVisible,"demo is labeled");
                V(ui.Run.Options.Mode==Modes.Demo && ui.Run.History.Rows.Count>0,"demo has data without account");
                V(!File.Exists(Path.Combine(folder,"preferences.json")),"demo preserves prior preferences");
                ui.SwitchLanguage();
                foreach(int idx in new[]{0,1,2,3,4,5,6,7,8}){
                    ui.Page(idx);if(idx==3)ui.SelectMode(2);
                    Pump();
                    string text=Visible(ui.Window).Replace("中文","");
                    V(text.Length>60 && !Regex.IsMatch(text,@"[\u4e00-\u9fff]"),"English visible labels "+idx);
                }
                ui.Page(3);ui.SelectMode(2);Pump();
                V(ui.Ui<Button>("ReadDomains").Content.ToString()=="Read ADs","English OCI helper");
                V(ui.Ui<Button>("UseDomain").Content.ToString()=="Use AD","English domain picker");
                V(ui.Ui<ComboBox>("Scenario").Items.Cast<ComboBoxItem>().All(x=>!Regex.IsMatch(x.Content.ToString(),@"[\u4e00-\u9fff]")),"English scenario choices");
                V(L.T("TOKEN-123")=="TOKEN-123" && L.T("ap-tokyo-1")=="ap-tokyo-1","unknown identifiers preserved");
                ui.Page(6);Pump();
                V(ui.Board.Rows.Count==0 && Visible(ui.Window).Contains("simulated"),"no implicit region reads");
                ui.Page(0);ui.Run.SetWatching(true);ui.Page(6);Pump();
                V(ui.Ui<StackPanel>("Overview").IsVisible && ui.Run.Watching,"board cannot hijack main watch");
                ui.Run.Stop();ui.HideToast();
                ui.Page(8);Pump();
                V(!Visuals<PasswordBox>(ui.Window).Any(x=>x.IsVisible),"no forwarding form for demo");
                ui.Page(0);ui.SwitchLanguage();
                V(!L.English && ui.Ui<TextBlock>("PageTitle").Text=="监控概览","Chinese restores fields");
                ui.Page(1);Pump();
                V(Visible(ui.Window).Contains("库存观察"),"history trends visible");
                ui.Page(2);Pump();
                V(Visible(ui.Window).Contains("已关闭"),"forwarding starts off");
            }finally {ui.Window.Close();L.English=false;}
            var saved=new Settings{Mode=Modes.Demo};var existing=new LocalStore(TempDir());existing.SaveSettings(saved);
            var known=new Dashboard(existing,saved,false,true);
            try{V(!known.FirstVisit(),"existing preferences bypass welcome");}finally{known.Window.Close();}
            L.English=true;
            var inspector=new RunInspector("","",true);
            try {
                HiddenWindow(inspector.Window);
                long stamp=Util.Now;
                inspector.Draw(Counts(stamp,LogLine(stamp-10,0,1)),stamp);Pump();
                V(!Regex.IsMatch(Visible(inspector.Window),@"[\u4e00-\u9fff]"),"English standalone history");
                V(Visible(inspector.Window).Contains("Attempts recorded"),"English attempt count separate");
            }finally{inspector.Window.Close();L.English=false;}
        }
        static void TrendChecks() {
            long now=Util.Now;
            var rows=new[]{Live(2,now),Live(1,now-300),Live(0,now-600),Live(5,now-900),
                Live(3,now-1700),Live(0,now-3600),Live(2,now+1)};
            var trend=new Trend(rows,now,1);
            V(trend.Total.Total==5,"trend open left interval and future exclusion");
            V(trend.Total.Primary==1 && trend.Total.Secondary==1,"trend primary fallback separated");
            V(trend.Total.Comparable==3 && trend.Total.Empty==1,"trend eligible denominator");
            V(trend.Total.Unknown==2 && trend.Total.Observed=="66.7%","trend unknown and throttled excluded");
            V(trend.Bins.Length==12 && trend.Bins.Sum(b=>b.Total)==5,"trend bins conserve rows");
            V(trend.Bins[11].Primary==1 && trend.Bins[10].Secondary==1,"trend boundary bins");
            V(trend.Bins[0].Total==0 && trend.Bins[0].Observed=="—","trend gaps empty");
            V(new Trend(rows,now,24).Total.Total==6 && new Trend(rows,now,168).Total.Total==6,"trend longer windows");
            V(new Trend(new Sample[0],now,6).Total.Observed=="—","trend no denominator");
            var unknown=Live(1,now);unknown.A.Status=Capacity.Unsupported;
            V(new Trend(new[]{unknown},now,1).Total.Unknown==1,"trend ambiguous fallback excluded");
            var decayed=Live(2,now-300);
            V(decayed.IsExpired(now) && new Trend(new[]{decayed},now,1).Total.Primary==1,"historic result independent of current state");
            Rejects(()=>new Trend(rows,now,0),"v5 trend invalid window");
        }
        static void BoardChecks() {
            var original=SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try {
                var dir=TempDir();var store=new LocalStore(Path.Combine(dir,"profile"));
                var files=Enumerable.Range(1,5).Select(i=>DemoReport(dir,"report"+i,i==2?"ap-tokyo-1":"ap-osaka-1")).ToList();
                var live=new Session(store,files[0]);int observed=0,notice=0;
                live.Observed+=s=>observed++;
                var model=new RegionBoard(store,live,(c,s)=>notice++);
                V(!model.Blocked && !model.Ready(Util.Now),"board empty and idle");
                V(!model.Add(new Settings()),"board skips demo");
                V(model.Add(files[0]) && ReferenceEquals(model.Rows[0].Run,live),"board shares exact active scope");
                V(!model.Add(files[0].Clone()),"board duplicate blocked");
                V(model.Add(files[1]),"board second file added");
                string before=Util.ReadSmall(files[0].LocalFile,65536);
                Wait(model.Check(()=>{}));
                V(model.Rows.All(r=>r.Run.Latest!=null && r.Run.Latest.Winner()==2),"board local samples parsed");
                V(model.Rows[1].Visible(Util.Now).Region=="ap-tokyo-1","board region identity");
                V(model.Rows[0].Visible(Util.Now+2000).Winner()==0,"board expires old results");
                V(!model.Ready(Util.Now) && !live.Watching,"board cadence separate");
                V(before==Util.ReadSmall(files[0].LocalFile,65536),"board input unchanged");
                V(observed==0 && notice==0,"board no dispatch and silent files");
                V(model.Add(files[2]) && model.Add(files[3]) && !model.Add(files[4]),"board four sources maximum");
                string path=Path.Combine(store.DirectoryPath,"regions.json");
                var payload=Util.ReadSmall(path,65536);
                V(!payload.Contains("Python") && !payload.Contains("secret") && !payload.Contains("once"),"pins exclude executables and approval");
                var reopened=new RegionBoard(store,new Session(store,new Settings()),null);
                V(reopened.Rows.Count==4 && reopened.Rows.All(r=>r.Run.Latest==null && !r.Run.Watching),"pins reopen inactive");
                V(reopened.Rows[0].Run.History.Rows.Count==1,"pins preserve history");
                reopened.Remove(0);
                V(store.Load(files[0]).Rows.Count==1 && reopened.Rows.Count==3,"unpin does not delete records");
                File.Delete(files[1].LocalFile);
                var missing=new RegionBoard(store,live,null);
                V(missing.Rows[0].Paused && missing.Rows[0].Run==null && missing.Rows.Count==3,"missing source isolated");
                Wait(missing.Check(()=>{}));
                V(missing.Rows[1].Run.Latest.Winner()==2,"other sources still update");
                File.WriteAllText(path,payload.Replace("report3","other"));
                var invalid=new RegionBoard(store,live,null);
                V(invalid.Blocked && invalid.Rows.Count==0 && !invalid.Add(files[4]),"pin digest mismatch blocks intake");
                V(Util.ReadSmall(path,65536).Contains("other"),"pin corruption not overwritten");
                int calls=0,active=0,peak=0;
                var store2=new LocalStore(TempDir());
                var board=new RegionBoard(store2,new Session(store2,new Settings()),null,delegate(Settings c,int n,CancellationToken token){
                    calls++;peak=Math.Max(peak,++active);Thread.Sleep(12);active--;
                    if(c.LocalFile==files[0].LocalFile)throw new IOException();
                    return Live(2,Util.Now);
                });
                board.Add(files[0]);board.Add(files[2]);
                Wait(board.Check(()=>{}));
                V(calls==2 && peak==1,"serial board isolation");
                V(board.Rows[0].Run.Latest.Problem==Issue.Service && board.Rows[1].Run.Latest.Winner()==1,"board reader failure unrelated");
                int started=0;
                var cancel=new RegionBoard(new LocalStore(TempDir()),live,null,delegate(Settings c,int n,CancellationToken token){
                    Interlocked.Increment(ref started);token.WaitHandle.WaitOne(2500);return Live(1,Util.Now);
                });
                cancel.Add(files[2]);cancel.Add(files[3]);
                var job=cancel.Check(()=>{});
                WaitUntil(()=>started>0);
                V(cancel.Busy && !cancel.Add(files[4]),"board cannot change during cycle");
                Rejects(()=>cancel.Remove(0),"v5 board cannot remove during cycle");
                Wait(cancel.Check(()=>{}));
                cancel.Stop();Wait(job);
                V(started==1 && !cancel.Busy && !cancel.Rows.Any(r=>r.Run.History.Rows.Any()),"cancel drops late data and remaining queries");
                var untrusted=CloudOpts();File.WriteAllText(untrusted.Python,"test");
                Rejects(()=>RegionPin.Create(untrusted),"v5 no arbitrary interpreter on board");
            } finally{SynchronizationContext.SetSynchronizationContext(original);}
        }

        static SecureString SessionKey() {
            var value=new SecureString();
            foreach(char c in new string('Q',12))value.AppendChar(c);
            return value;
        }
        static void ForwardChecks() {
            var c=Bundled();
            V(ForwardChannel.Valid("email","sample@qq.com",new string('X',12)),"email fixture");
            V(!ForwardChannel.Valid("email","e@example.invalid",new string('X',12)),"mail hosts bounded");
            V(!ForwardChannel.Valid("email","me@qq.com\n",new string('X',12)),"mail line break refused");
            V(ForwardChannel.Valid("telegram","-12345","12345:"+new string('X',35)),"numeric bot destination");
            V(!ForwardChannel.Valid("telegram","@sample","12345:"+new string('X',35)),"unbound handle refused");
            V(!ForwardChannel.Valid("telegram","1","12345:"+new string('X',35)+"/path"),"unsafe bot key refused");
            V(!ForwardChannel.Valid("custom","1","other"),"no arbitrary relay");
            using(var key=SessionKey()){
                Rejects(()=>new ForwardChannel(new Settings(),"email","sample@qq.com",key),"v5 demo cannot forward");
                Rejects(()=>new ForwardChannel(new Settings{Mode=Modes.Local},"email","sample@qq.com",key),"v5 local cannot forward");
                Rejects(()=>new ForwardChannel(CloudOpts(),"email","sample@qq.com",key),"v5 custom interpreter cannot forward");
                long now=Util.Now;
                using(var channel=new ForwardChannel(c,"email","sample@qq.com",key)) {
                    var s=Live(2,now);
                    V(!channel.Claim(c,s,now),"no remote alert without alert transition");
                    s.Alert=2;
                    V(!channel.Claim(c,s,now),"relay choice must match report");
                    s.Alert=1;
                    var other=c.Clone();other.Profile="OTHER";
                    V(!channel.Claim(other,s,now),"recipient bound to exact OCI scope");
                    other=c.Clone();other.Alerts=false;
                    V(!channel.Claim(other,s,now),"relay honors global opt out");
                    V(!channel.Claim(c,s,now+240),"relay stale refused");
                    s.Region="ap-tokyo-1";
                    V(!channel.Claim(c,s,now),"relay region mismatch");
                    s.Region=c.Region;
                    V(channel.Claim(c,s,now),"relay fresh selected shape");
                    V(!channel.Claim(c,s,now),"same relay claim idempotent");
                    var packet=channel.Packet(c,s);
                    string raw=Encoding.UTF8.GetString(packet);
                    V(!raw.Contains(c.Profile) && !raw.Contains(c.Domain) && !raw.Contains("ocid1.") && !raw.Contains(c.Python),"relay excludes account and AD");
                    V(!raw.Contains(s.Id) && raw.Contains("VM.Standard.A1.Flex") && raw.Contains("\"memory\":6"),"relay minimal resource summary");
                    V(ForwardChannel.Dispatch(packet,new CancellationToken(true))=="blocked" && packet.All(b=>b==0),"cancelled relay no child and clears bytes");
                    var fallback=Live(1,now+1);fallback.Alert=2;
                    V(channel.Claim(c,fallback,now+1) && Encoding.UTF8.GetString(channel.Packet(c,fallback)).Contains("\"memory\":2"),"relay fallback after confirmed empty");
                }
            }
            var view=View(c);
            try {
                view.Page(8);Pump();
                var field=Visuals<PasswordBox>(view.Window).First(x=>x.IsVisible);
                field.Password="example-only";
                view.Page(2);Pump();
                V(field.Password.Length==0,"relay field cleared on navigation");
                V(Visible(view.Window).Contains("已关闭"),"draft never enables forwarding");
            }finally{view.Window.Close();}
        }
        static void V5Checks() {
            int start=passed.Count;
            WelcomeChecks();TrendChecks();BoardChecks();ForwardChecks();
            PauseChecks();BoardConsentChecks();ManualDuringWatch();PauseFromCheck();
            ReportLanguageChecks();RowLabels();FirstCheckHints();
            Console.WriteLine("V5_CHECKS "+(passed.Count-start));
            if(passed.Count-start!=277)throw new Exception("Incomplete 0.5 desktop suite.");
        }
        static void BundleChecks() {
            int start=passed.Count;
            V(Portable.Inspect()==0,"actual app check imports pinned SDK");
            V(File.Exists(Portable.Interpreter),"bundled interpreter present");
            byte[] invalid=Encoding.UTF8.GetBytes("{}");
            V(ForwardChannel.Dispatch(invalid,CancellationToken.None)=="blocked" && invalid.All(x=>x==0),"real isolated relay rejects empty packet");
            V(Bundled().Validate()==null,"real portable path accepted");
            var foreign=CloudOpts();foreign.UsePortable=true;
            File.WriteAllText(foreign.Python,"test fixture");
            V(foreign.Validate()!=null,"moved runtime requires explicit selection");
            Rejects(()=>Portable.For(foreign),"v5 moved interpreter never started");
            var view=View(new Settings());
            try{
                view.Page(7);view.ChooseStart(2);
                V(view.Ui<TextBox>("PyInput").Text==Portable.Interpreter,"bundled path prefill");
                V(!view.Run.Pending && view.Run.Options.Mode==Modes.Demo,"prefill no cloud traffic");
            }finally{view.Window.Close();}
            var dir=TempDir();
            File.WriteAllText(Path.Combine(dir,"index.sha256"),"invalid");
            Rejects(()=>Portable.Open(dir),"v5 corrupt catalog rejected");
            File.Copy(Path.Combine(Portable.DirectoryName,"index.sha256"),Path.Combine(dir,"index.sha256"),true);
            Rejects(()=>Portable.Open(dir),"v5 incomplete runtime rejected");
            using(var lease=Portable.Open(Portable.DirectoryName)) {
                bool locked=false;
                try{using(var file=new FileStream(Path.Combine(Portable.DirectoryName,"sdk.zip"),FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){}}
                catch(IOException){locked=true;}
                V(locked,"runtime files leased during SDK use");
            }
            var store=new LocalStore(TempDir());int count=0,inFlight=0,dispatched=0;
            Func<Settings,int,CancellationToken,Sample> make=delegate(Settings opt,int n,CancellationToken token) {
                Interlocked.Increment(ref count);
                if(Interlocked.Increment(ref inFlight)!=1)throw new InvalidOperationException();
                var s=Live(2,Util.Now);s.Region=opt.Region;Interlocked.Decrement(ref inFlight);
                return s;
            };
            var current=new Session(store,Bundled(),make);
            current.Observed+=s=>dispatched++;
            var board=new RegionBoard(store,current,null,make);
            V(board.Add(Bundled()) && board.Add(Bundled("ap-tokyo-1")),"two mock cloud scopes");
            foreach(var r in board.Rows.Where(r=>r.Run!=current))r.Run.Observed+=s=>dispatched++;
            Wait(board.Check(()=>{}));
            V(count==2 && board.Rows.All(r=>r.Run.Latest!=null && r.Run.Latest.Region==r.Options.Region),"cloud reports isolated");
            V(dispatched==0 && !current.Watching && !board.Rows.Any(x=>x.Run.Watching),"available board never reaches launch observation");
            V(!board.Ready(Util.Now) && current.Cooling(Util.Now),"cloud shares main cooldown");
            var recovered=new RegionBoard(store,new Session(store,new Settings()),null,make);
            Wait(recovered.Check(()=>{}));
            V(count==2 && !recovered.Ready(Util.Now),"restart does not reset rate limit");
            V(recovered.Rows.All(x=>x.Run.History.Rows.Count==1 && x.Visible(Util.Now)==null),"persisted data never live on restart");
            Console.WriteLine("BUNDLE_CHECKS "+(passed.Count-start));
            if(passed.Count-start!=17)throw new Exception("Incomplete 0.5 portable suite.");
        }
    }
}
