using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CapacityWatch {
    // Separate entry point keeps the original regression suite intact.
    internal static class LocalChecks {
        [STAThread] public static int Main(string[] args) {return Tests.LocalEntry(args);}
    }
    internal static partial class Tests {
        static void LocalAssert(bool value,string label){Expect(value,"local070 "+label);}
        static T Element<T>(Dashboard d,string name) where T:FrameworkElement {
            return Visuals<T>(d.Window).Single(x=>x.Name==name && x.IsVisible);
        }
        static void Push(Dashboard d,string name) {
            var b=Element<Button>(d,name);
            if(!b.IsEnabled)throw new InvalidOperationException("Disabled: "+name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
        }
        static void CheckAlgebra() {
            var a=new Allowance(744,6,"0","0","0");
            LocalAssert(a.CpuTotal==744 && a.RamTotal==4464 && a.StorageTotal==50 && !a.Over && !a.Incomplete,"primary 31 days");
            var b=new Allowance(744,2,"0","0","0");
            LocalAssert(b.CpuTotal==744 && b.RamTotal==1488 && b.StorageTotal==50,"fallback not additive");
            var equal=new Allowance(744,6,"756","4536","150");
            LocalAssert(equal.CpuTotal==1500 && equal.RamTotal==9000 && equal.StorageTotal==200 && !equal.Over,"limits inclusive");
            LocalAssert(new Allowance(744,6,"756.000001","4536","150").Over,"one millionth over CPU");
            LocalAssert(new Allowance(744,6,"756","4536.000001","150").Over,"one millionth over memory");
            LocalAssert(new Allowance(744,6,"756","4536","150.000001").Over,"one millionth over storage");
            LocalAssert(new Allowance(744,6,"0","5000","0").Over && !new Allowance(744,2,"0","5000","0").Over,"different RAM outcomes");
            for(int k=0;k<3;k++) {
                var raw=new[]{"0","0","0"};raw[k]="";
                var r=new Allowance(744,6,raw[0],raw[1],raw[2]);
                LocalAssert(r.Incomplete && !r.Invalid && !r.Over,"missing amount "+k);
            }
            var known=new Allowance(1,2,"","9000","");
            LocalAssert(known.Over && known.Incomplete && !known.StorageTotal.HasValue,"known excess independent of missing data");
            int n=0;
            foreach(string invalid in new[]{"1e2","NaN","1,2","01",".5","-1","1.","Infinity","９","0.0000001","0\n1","0x1","9 9","5 USD",new string('0',201)}){
                var r=new Allowance(24,6,invalid,"0","0");
                LocalAssert(r.Invalid && !r.CpuTotal.HasValue && r.Incomplete,"reject invalid numeric "+(++n));
            }
            Rejects(()=>new Allowance(0,6,"0","0","0"),"local070 no zero hours");
            Rejects(()=>new Allowance(745,6,"0","0","0"),"local070 no 745 hours");
            Rejects(()=>new Allowance(744,4,"0","0","0"),"local070 unsupported tier");
            Func<string,int> at=t=>Allowance.HoursLeft(DateTimeOffset.Parse(t,CultureInfo.InvariantCulture));
            LocalAssert(at("2028-02-01T00:00:00Z")==696 && at("2027-02-01T00:00:00Z")==672,"leap calendar");
            LocalAssert(at("2026-12-31T23:59:59Z")==1 && at("2027-01-01T08:00:00+08:00")==744,"UTC month boundary");
            LocalAssert(at("2026-12-29T00:00:01Z")==72 && at("2026-12-29T01:00:00Z")==71,"round remaining hours up");
            LocalAssert(at("2026-12-29T00:00:00+08:00")==80,"local day does not change UTC month");
            LocalAssert(Allowance.HoursLeft(DateTimeOffset.MaxValue)==1 &&
                Allowance.HoursLeft(DateTimeOffset.MinValue)==744,"complete UTC clock domain");
            LocalAssert(at("2028-02-29T23:59:59.9999999Z")==1 &&
                at("2028-03-01T00:00:00Z")==744,"last tick before leap rollover");
            var old=Thread.CurrentThread.CurrentCulture;
            try {Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("de-DE");
                 LocalAssert(new Allowance(2,6,"1.5","2","0").CpuTotal==3.5m,"invariant decimal");}
            finally{Thread.CurrentThread.CurrentCulture=old;}
        }
        static void CheckCatalog() {
            var ids=HomeRegions.Names();
            LocalAssert(ids.Length==44 && ids.Distinct().Count()==44 && ids.Count(HomeRegions.EligibleRegion)==43,"catalog size");
            LocalAssert(Places.Find("SIN").Contains("ap-singapore-1") && Places.Find("新加坡").Length==2,"Singapore listings");
            LocalAssert(Places.Find("NRT").Single()=="ap-tokyo-1" && Places.Find("  tokYo  ").Single()=="ap-tokyo-1","code and city");
            LocalAssert(Places.Find("unknown-123").Length==0 && !HomeRegions.EligibleRegion("ap-unknown-1"),"no guessed region");
            LocalAssert(!HomeRegions.EligibleRegion("ap-chuncheon-1") && Places.Find("春川").Length==1,"monitor-only exception");
            foreach(var id in ids){
                L.English=false;string zh=Places.City(id);L.English=true;string en=Places.City(id);L.English=false;
                LocalAssert(zh!="其他区域" && en!="Other region" && Regex.IsMatch(zh,@"[\u4e00-\u9fff]") &&
                    !Regex.IsMatch(en,@"[\u4e00-\u9fff]") && Places.Find(id).First()==id && Places.Find(zh).Contains(id) &&
                    Places.Find(en).Contains(id) && Places.Find(HomeRegions.Key(id)).Contains(id),"location "+id);
            }
        }
        static void CheckPrivacy() {
            var cfg=CloudOpts();cfg.Profile="PRIVATE_PROFILE";cfg.Region="ap-tokyo-1";cfg.Domain="ACCOUNTSECRET:AP-TOKYO-1-AD-1";
            var session=new Session(new LocalStore(TempDir()),cfg);
            var now=Util.Now;
            var note=LocalSummary.Report(session,now,false,false,false);
            LocalAssert(note.Contains("NO_CURRENT_REPORT") && note.Contains("SOURCE=OCI") && note.Contains("AUTO=OFF"),"safe idle projection");
            LocalAssert(!note.Contains("PRIVATE_PROFILE") && !note.Contains("ACCOUNTSECRET") && !note.Contains("ap-tokyo") && !note.Contains("python") && !note.Contains("\\") && !note.Contains("ocid1."),"no sensitive input");
            LocalAssert(LocalSummary.Report(session,now,true,true,false).Contains("AUTO=LOCKED"),"terminal beats armed");
            LocalAssert(LocalSummary.Report(session,now,false,true,true).Contains("AUTO=CHECKING"),"submitting displayed separately");
            string folder=TempDir();
            var first=Dashboard.SaveLocalSummary(folder,note);
            var second=Dashboard.SaveLocalSummary(folder,note);
            LocalAssert(first!=second && File.ReadAllText(first).Trim()==note && File.ReadAllText(second).Trim()==note,"save twice no overwrite");
            Rejects(()=>Dashboard.SaveLocalSummary(Path.Combine(folder,"absent"),note),"local070 refuses missing destination");
            Rejects(()=>Dashboard.SaveLocalSummary(@"\\invalid\share",note),"local070 local folder only");
            var b=new Book();
            b.Rows.Add(Sample.Bad(Issue.Auth,now-86400));b.Rows.Add(Sample.Bad(Issue.Protocol,now+1));
            b.Rows.Add(Sample.Bad(Issue.Throttled,now-5));b.Rows.Add(Sample.Bad(Issue.Stale,now-86401));
            b.Rows.Add(new Sample{Checked=now-10,A=new Reading(Capacity.Empty),B=new Reading(Capacity.Available,2)});
            b.Rows.Add(new Sample{Checked=now-11,A=new Reading(Capacity.Available,1),B=new Reading(Capacity.Available,2)});
            b.Rows.Add(new Sample{Checked=now-100,A=new Reading(Capacity.Empty),B=new Reading(Capacity.Empty)});
            b.Rows.Add(new Sample{Checked=now-12,A=new Reading(Capacity.Unknown),B=new Reading(Capacity.Available,1)});
            var hist=new ActivitySummary(b,now);
            LocalAssert(hist.Total==5 && hist.Empty==1 && hist.Other==2 && hist.Primary==1 && hist.Fallback==1,"retained window and no guessed fallback");
            foreach(var v in new[]{true,false}){
                L.English=v;
                foreach(Issue i in Enum.GetValues(typeof(Issue))) {
                    var message=LocalSummary.Next(i);
                    LocalAssert(message.Length>=10 && Regex.IsMatch(message,@"[\u4e00-\u9fff]")!=v &&
                        message!=null && !message.Contains("PRIVATE_PROFILE"),"diagnostic "+(v?"en":"zh")+" "+i);
                }
            }
        }
        static void CheckSteps(string images) {
            int messages=0;
            var ui=View(new Settings(),(t,b,snd)=>messages++);
            try {
                ui.Page(7);Pump();Push(ui,"ChooseStart2");
                LocalAssert(ui.GuideStep==1 && ui.Ui<StackPanel>("ConnectGroup").IsVisible && !ui.Ui<Button>("SaveTop").IsVisible,"guided entry");
                LocalAssert(ui.Ui<TextBox>("RegionInput").Text=="" && ui.Ui<TextBlock>("ModeTag").Text.Contains("草稿"),"fresh profile does not assume Osaka");
                LocalAssert(!ui.Run.Watching && !ui.Run.Pending && ui.Run.Options.Mode==Modes.Demo,"draft has no connection");
                ui.Save();
                LocalAssert(ui.Run.Options.Mode==Modes.Demo,"save blocked in early steps");
                var p=ui.Ui<TextBox>("PyInput");p.Text="";
                Press(ui,"StepNext");
                LocalAssert(ui.GuideStep==1 && !String.IsNullOrEmpty(ui.Ui<TextBlock>("SetError").Text),"missing SDK handled");
                p.Text=@"C:\Apps\CapacityWatch\ocw-runtime\python.exe";
                ui.Ui<TextBox>("Profile").Text="EXAMPLE";
                LocalAssert(ui.Ui<TextBlock>("SetError").Text=="","edited profile dismisses old validation");
                var query=Element<TextBox>(ui,"CitySearch");query.Text="tokyo";Pump();
                LocalAssert(Element<ComboBox>(ui,"CityOptions").Items.Count==1,"directory search");
                if(images!=null)Snapshot(ui.Window,Path.Combine(images,"guide-1.png"));
                query.Text="no match";Pump();
                LocalAssert(!Element<Button>(ui,"PickCity").IsEnabled,"no implicit match");
                query.Text="东京";Pump();
                ui.Ui<TextBox>("Domain").Text="TEST:AP-OSAKA-1-AD-1";
                Push(ui,"PickCity");
                LocalAssert(ui.Ui<TextBox>("RegionInput").Text=="ap-tokyo-1" && ui.Ui<TextBox>("Domain").Text=="","changing region removes AD");
                var c=CloudOpts();File.WriteAllText(c.Python,"synthetic fixture, never run");
                p.Text=c.Python;c.Region="ap-tokyo-1";c.Profile="EXAMPLE";c.Domain="TEST:AP-TOKYO-1-AD-1";
                Press(ui,"StepNext");
                LocalAssert(ui.GuideStep==2 && ui.Ui<Border>("DiscoveryCard").IsVisible && !ui.Run.Watching,"step two lookup optional");
                Press(ui,"StepNext");LocalAssert(ui.GuideStep==2,"empty AD stays on step");
                ui.ShowDiscovery(new Discovery("read"){Domains=new[]{c.Domain},Home="match",Billing="fields",
                    HomeRegion=c.Region,Quota="used",Cores=1,Memory=2},c);Pump();
                LocalAssert(ui.Ui<StackPanel>("QuotaCompare").IsVisible && Visible(ui.Window).Contains("配额不足") &&
                    Visible(ui.Window).Contains("配额够用") && !ui.Ui<Button>("EnableAuto").IsEnabled,"remaining quota distinguishes presets without grant");
                ui.Ui<TextBox>("Profile").Text="ANOTHER";Pump();
                LocalAssert(!ui.Ui<StackPanel>("QuotaCompare").IsVisible && ui.Ui<StackPanel>("QuotaCompare").Children.Count==0,"profile change drops quota evidence");
                ui.Ui<TextBox>("Profile").Text=c.Profile;
                ui.ShowDiscovery(new Discovery("read"){Domains=new[]{c.Domain},Home="match",Billing="forbidden",
                    HomeRegion=c.Region,Quota="forbidden"},c);Pump();
                LocalAssert(!ui.Ui<StackPanel>("QuotaCompare").IsVisible,"missing quota never shown as zero");
                ui.ShowDiscovery(new Discovery("read"){Domains=new[]{c.Domain},Home="match",Billing="fields",
                    HomeRegion=c.Region,Subscribed=new[]{c.Region,"ap-singapore-1"},Quota="measured",Cores=2,Memory=12},c);
                ui.Ui<TextBlock>("DiscoveryMeta").Text="DEMO  ·  NO NETWORK";Pump();
                ui.Ui<TextBox>("Domain").Text="OTHER:AP-TOKYO-1-AD-1";
                Press(ui,"StepNext");LocalAssert(ui.GuideStep==2,"wrong tenancy AD rejected with fresh list");
                Press(ui,"UseDomain");
                LocalAssert(ui.Ui<TextBox>("Domain").Text==c.Domain,"AD copied by explicit click");
                LocalAssert(ui.Ui<TextBlock>("DiscoveryText").Text.Contains("下一步") && ui.Ui<TextBlock>("SetError").Text=="","AD validation message follows actual next step");
                if(images!=null)Snapshot(ui.Window,Path.Combine(images,"guide-2.png"));
                Press(ui,"StepNext");
                LocalAssert(ui.GuideStep==3 && ui.Ui<Border>("ReminderGroup").IsVisible,"target editor");
                ui.Ui<TextBox>("Ram2").Text="6";Press(ui,"StepNext");
                LocalAssert(ui.GuideStep==3 && !String.IsNullOrEmpty(ui.Ui<TextBlock>("SetError").Text),"duplicate pair rejected");
                Press(ui,"RestorePair");
                ui.Ui<TextBox>("IntervalInput").Text="33";Press(ui,"StepNext");
                LocalAssert(ui.GuideStep==3,"interval floor");
                ui.Ui<TextBox>("IntervalInput").Text="300";
                LocalAssert(ui.Ui<TextBlock>("SetError").Text=="","interval correction clears prior error");
                if(images!=null)Snapshot(ui.Window,Path.Combine(images,"guide-3.png"));
                Press(ui,"StepNext");
                LocalAssert(ui.GuideStep==4 && ui.Ui<Button>("Save").IsVisible && !ui.Ui<Button>("StepNext").IsVisible &&
                    ui.Ui<StackPanel>("ReviewFields").IsVisible && ui.Run.Options.Mode==Modes.Demo,"summary before save");
                if(images!=null)Snapshot(ui.Window,Path.Combine(images,"guide-4.png"));
                Press(ui,"StepBack");LocalAssert(ui.GuideStep==3 && ui.Ui<TextBox>("Ram2").Text=="2","back keeps draft");
                ui.SwitchLanguage();Pump();LocalAssert(L.English && ui.GuideStep==3 && ui.Ui<TextBox>("Profile").Text=="EXAMPLE","language keeps draft");
                Press(ui,"StepNext");
                LocalAssert(ui.GuideStep==4 && !Regex.IsMatch(Visible(ui.Window).Replace("中文",""),@"[\u4e00-\u9fff]"),"English summary");
                Press(ui,"Save");
                LocalAssert(ui.Run.Options.Mode==Modes.Cloud && ui.Run.Options.Region==c.Region && ui.Run.Options.Domain==c.Domain &&
                    ui.Run.Options.Primary.Ram==6 && ui.Run.Options.Secondary.Ram==2 && !ui.Run.Pending && !ui.Run.Watching &&
                    ui.Run.Latest==null && !ui.Ui<Button>("EnableAuto").IsEnabled,"save has no cloud read or launch");
                ui.Page(9);Pump();
                LocalAssert(Visible(ui.Window).Contains("monitor-only") && !Visible(ui.Window).Contains("EXAMPLE"),"custom interpreter explained");
                ui.Page(3);Pump();Press(ui,"SetupSteps");Press(ui,"ExitSteps");
                LocalAssert(ui.GuideStep==0 && ui.Ui<Button>("SaveTop").IsVisible,"expert form still available");
                Press(ui,"SetupSteps");ui.Ui<TextBox>("Profile").Text="NOT_SAVED";Press(ui,"CancelSettings");
                LocalAssert(ui.Run.Options.Profile=="EXAMPLE" && !ui.Run.Watching && messages==0,"cancel no change or real notification");
            }finally {ui.Window.Close();L.English=false;}
        }
        static void CheckTools(string images) {
            var ui=View(new Settings());
            try {
                ui.Page(0);Pump();Press(ui,"OpenHealth");
                LocalAssert(ui.Ui<TextBlock>("PageTitle").Text=="状态诊断" && !ui.Ui<Button>("Once").IsVisible,"health route");
                var expand=Element<Expander>(ui,"HealthDetails");expand.IsExpanded=true;Pump();
                var report=Element<TextBox>(ui,"HealthPreview");
                LocalAssert(report.IsReadOnly && report.Text.Contains("SOURCE=DEMO") && !report.Text.Contains("ap-osaka-1"),"preview redacted");
                LocalAssert(Visible(ui.Window).Contains("演示  ·"),"demo headline explicitly marked");
                ui.Run.SetWatching(true);Pump();
                LocalAssert(Element<Expander>(ui,"HealthDetails").IsExpanded && Element<TextBox>(ui,"HealthPreview").Text.Contains("WATCHING=YES"),"open preview updates with watch state");
                ui.Run.Stop();Pump();
                ui.Page(0);ui.Page(9);Pump();
                LocalAssert(!Element<Expander>(ui,"HealthDetails").IsExpanded,"leaving diagnostics hides preview");
                ui.Page(10);Pump();
                LocalAssert(Visible(ui.Window).Contains("缺少现有用量") && !ui.Run.Watching,"blank means unknown");
                var inp=Enumerable.Range(0,3).Select(i=>Element<TextBox>(ui,"Usage"+i)).ToArray();
                inp[0].Text="0";inp[1].Text="5000";inp[2].Text="0";Pump();
                LocalAssert(Visible(ui.Window).Contains("超出参考额度") && Visible(ui.Window).Contains("在参考额度内"),"compare two plans");
                if(images!=null)Snapshot(ui.Window,Path.Combine(images,"budget-compare.png"));
                inp[1].Text="1e2";Pump();
                LocalAssert(Visible(ui.Window).Contains("输入需更正"),"invalid input visible");
                inp[1].Text="0";Pump();
                Element<ComboBox>(ui,"PlannerHorizon").SelectedIndex=1;Pump();
                LocalAssert(Visible(ui.Window).Contains("UTC"),"UTC horizon");
                ui.SwitchLanguage();Pump();
                LocalAssert(Element<ComboBox>(ui,"PlannerHorizon").SelectedIndex==1 && Element<TextBox>(ui,"Usage0").Text=="0","language keeps numeric input");
                Push(ui,"ClearUsage");LocalAssert(Element<TextBox>(ui,"Usage1").Text=="","clear all");
                LocalAssert(Enumerable.Range(0,3).All(i=>!Element<TextBox>(ui,"Usage"+i).CanUndo),"cleared usage stays out of undo stack");
                var old=Element<TextBox>(ui,"Usage2");old.Text="161";ui.Page(9);Pump();
                LocalAssert(old.Text=="","leaving clears planner");
                ui.Page(10);Pump();LocalAssert(Element<TextBox>(ui,"Usage2").Text=="" && !Visible(ui.Window).Contains("USD 0"),"no sticky amount or quote");
                ui.Run.SetWatching(true);ui.Page(9);Pump();
                LocalAssert(ui.Run.Watching && ui.Ui<Button>("Toggle").IsVisible && !ui.Ui<Button>("EnableAuto").IsEnabled,"does not interrupt watch");
                ui.Page(10);Pump();LocalAssert(ui.Run.Watching && ui.Ui<Button>("Toggle").IsVisible,"planner keeps watch");
                ui.Run.Stop();
                foreach(bool en in new[]{false,true}){
                    if(L.English!=en)ui.SwitchLanguage();
                    foreach(int width in new[]{1200,952,768}) {
                        ui.Window.MinWidth=710;ui.Window.MinHeight=480;
                        ui.Window.Width=width;ui.Window.Height=width==1200?812:width==952?665:528;
                        foreach(int page in new[]{9,10}){
                            ui.Page(page);Pump();
                            string label=(en?"en":"zh")+"-"+width+"-"+page;
                            var text=Visible(ui.Window).Replace("中文","");
                            LocalAssert(text.Length>40 && (!en || !Regex.IsMatch(text,@"[\u4e00-\u9fff]")),"labels "+label);
                            LocalAssert(ui.Ui<ScrollViewer>("Scroll").ScrollableWidth==0 && ui.Window.IsVisible,"fit "+label);
                            if(images!=null)Snapshot(ui.Window,Path.Combine(images,label+".png"));
                        }
                    }
                }
            }finally{ui.Window.Close();L.English=false;}
        }
        static void CheckProgress() {
            long now=Util.Now;
            var lines=Enumerable.Range(0,512).Select(i=>LogLine(now-10-300*(511-i))).ToArray();
            var counts=new System.Collections.Generic.List<int>();
            var result=RunHistory.FromRows(lines.Last(),lines,now,CancellationToken.None,counts.Add);
            LocalAssert(counts.SequenceEqual(new[]{256,512}) && result.All.Total==512 && result.All.Good==512,"log progress reports provisional counts");
            bool interrupted=false;
            using(var stop=new CancellationTokenSource()) {
                try{RunHistory.FromRows(lines.Last(),lines,now,stop.Token,n=>{if(n==512)stop.Cancel();});}
                catch(OperationCanceledException){interrupted=true;}
            }
            LocalAssert(interrupted,"cancel at final progress prevents release");
            int reported=0;
            LocalAssert(RejectLog(()=>RunHistory.FromRows(lines[510],lines,now,CancellationToken.None,n=>reported=n)) &&
                reported==512,"progress completion cannot override mismatched last row");
        }
        static void CheckNarrowGuide(string folder) {
            var ui=View(new Settings());
            try{
                ui.Window.MinWidth=710;ui.Window.MinHeight=480;ui.Window.Width=768;ui.Window.Height=530;
                ui.SwitchLanguage();ui.Page(7);Pump();Push(ui,"ChooseStart2");
                var c=CloudOpts();File.WriteAllText(c.Python,"placeholder");
                ui.Ui<TextBox>("Profile").Text="EXAMPLE";ui.Ui<TextBox>("PyInput").Text=c.Python;
                ui.Ui<TextBox>("RegionInput").Text="ap-singapore-1";ui.Ui<TextBox>("Domain").Text="TEST:AP-SINGAPORE-1-AD-1";
                for(int n=1;n<=4;n++){
                    Pump();
                    LocalAssert(ui.GuideStep==n && ui.Ui<ScrollViewer>("Scroll").ScrollableWidth==0 &&
                        (n==4?ui.Ui<Button>("Save"):ui.Ui<Button>("StepNext")).IsVisible,"compact wizard step "+n);
                    LocalAssert(!Regex.IsMatch(Visible(ui.Window).Replace("中文",""),@"[\u4e00-\u9fff]"),"English guided step "+n);
                    if(n<4)Press(ui,"StepNext");
                }
                Press(ui,"CancelSettings");
                LocalAssert(!ui.Run.Watching && !ui.Run.Pending && ui.Run.Options.Mode==Modes.Demo,"narrow guide cancel keeps demo");
                ui.Page(5);Pump();
                ui.Ui<Expander>("ProofHelp").IsExpanded=true;Press(ui,"TryOrder");
                LocalAssert(Visible(ui.Window).Contains("Windows code signing") && ui.Ui<ScrollViewer>("Scroll").ScrollableWidth==0,"compact price guide and rehearsal");
                if(folder!=null)Snapshot(ui.Window,Path.Combine(folder,"en-768-practice.png"));
            }finally{ui.Window.Close();L.English=false;}
        }
        static void CheckInspection(string folder){
            long now=DateTimeOffset.Parse("2026-12-28T17:42:00Z",Util.Inv).ToUnixTimeSeconds();
            string one=LogLine(now-12);
            string other=one.Replace("\"FORMAL\":{\"reason\"","\"TEMP\":{\"reason\"");
            string both=one.Replace("\"estimates\":{","\"estimates\":{\"TEMP\":{\"reason\":\"EXACT_OSAKA_PRICE_EVIDENCE_MISSING\"},");
            var first=Counts(now,one).Last;var second=Counts(now,other).Last;
            LocalAssert(first.QuoteMissing && second.QuoteMissing && first.PrimaryQuote==QuoteObservation.Missing &&
                first.AlternateQuote==QuoteObservation.Absent && second.AlternateQuote==QuoteObservation.Missing &&
                second.PrimaryQuote==QuoteObservation.Absent,"quote roles not interchangeable");
            LocalAssert(RejectLog(()=>RunHistory.FromRows(one,new[]{other},now,CancellationToken.None)),"reject switched price roles in last row");
            string price=one.Replace("\"reason\":\"EXACT_OSAKA_PRICE_EVIDENCE_MISSING\"","\"estimated_monthly_charge_usd\":0");
            LocalAssert(Counts(now,price).Last.PrimaryQuote==QuoteObservation.Unverified,"zero is not verified by local inspection");
            LocalAssert(RejectLog(()=>RunHistory.FromRows(price,new[]{price.Replace("usd\":0","usd\":1")},now,CancellationToken.None)),
                "reject changed amount under same quote classification");
            string intent=one.Replace("\"round\":","\"intent\":{\"id\":\"SECRET-INTENT\"},\"round\":");
            LocalAssert(RejectLog(()=>RunHistory.FromRows(one,new[]{intent},now,CancellationToken.None)),"intent changes detected");
            var data=Counts(now,LogLine(now-86500,0,0,0,null,"identity"),LogLine(now-611,0,0,0,null,"identity"),
                LogLine(now-311,0,0,0,null,"capacity"),both);
            LocalAssert(data.All.IdentityErrors==2 && data.Day.IdentityErrors==1 && !data.Last.IdentityError &&
                data.Last.IdentityReported && data.Day.Unknown==2 && data.Day.Good==1,"identity vs capacity errors in retained day");
            var v=new RunInspector("","",true);
            try{
                HiddenWindow(v.Window);
                v.Draw(data,now);Pump();var visible=Visible(v.Window);
                LocalAssert(visible.Contains("6 GB · 缺少费用凭据") && visible.Contains("2 GB · 缺少费用凭据") &&
                    visible.Contains("早期请求") && visible.Contains("近 24 小时异常 1"),"viewer shows both price holds and prior request");
                if(folder!=null)Snapshot(v.Window,Path.Combine(folder,"hold.png"));
                v.Draw(Counts(now,intent),now);Pump();
                LocalAssert(Visible(v.Window).Contains("创建意图记录") && !Visible(v.Window).Contains("SECRET-INTENT"),"intent warning without identifiers");
                L.English=true;
                v.Draw(Counts(now,price),now);Pump();
                LocalAssert(Visible(v.Window).Contains("Recorded, not verified") && Visible(v.Window).Contains("No price record"),"price neither proof nor empty");
                v.Draw(data,now+1000);Pump();
                LocalAssert(Visible(v.Window).Contains("6 GB · Missing price proof") && !Visible(v.Window).Contains("SECRET"),"old hold remains explicitly historical");
            }finally{v.Window.Close();L.English=false;}
            if(folder!=null)RenderInspector(folder);
        }
        static void CheckTraining(string folder) {
            var ui=View(new Settings());
            try{
                ui.Page(5);Pump();
                var hint=ui.Ui<Expander>("ProofHelp");hint.IsExpanded=true;Pump();
                LocalAssert(Visible(ui.Window).Contains("Windows 代码签名") && Visible(ui.Window).Contains("不能复用首选报价"),"separate Windows signing from cloud cost proof");
                hint.IsExpanded=false;Press(ui,"TryOrder");
                var first=Element<ComboBox>(ui,"Practice0");var again=Element<ComboBox>(ui,"Practice1");
                var condition=Element<ComboBox>(ui,"Practice2");var summary=Element<TextBlock>(ui,"PracticeResult");
                LocalAssert(first.Items.Count==8 && again.Items.Count==8 && condition.Items.Count==4 &&
                    summary.Text.Contains("缺少零费用"),"offline selection starts with no pricing evidence");
                for(int state=0;state<4;state++) {
                    condition.SelectedIndex=state;
                    bool ok=true;int primary=0,fallback=0,n=0;
                    for(int a=0;a<8;a++)for(int b=0;b<8;b++) {
                        first.SelectedIndex=a;again.SelectedIndex=b;n++;
                        string result=summary.Text;
                        bool six=result.Contains("演练选 6 GB"), two=result.Contains("演练选 2 GB");
                        if(six)primary++;if(two)fallback++;
                        ok&=six==(a<2 && b<2 && state==3) && two==(a==2 && b==2 && state==3) &&
                            result.StartsWith("模拟",StringComparison.Ordinal) && !ui.Ui<Button>("EnableAuto").IsEnabled &&
                            !ui.Ui<Button>("VerifyPermit").IsEnabled && !ui.Run.Watching && !ui.Run.Pending;
                    }
                    LocalAssert(ok && n==64 && primary==(state==3?4:0) && fallback==(state==3?1:0),"two reports 64 combinations policy "+state);
                }
                first.SelectedIndex=2;again.SelectedIndex=0;Pump();
                LocalAssert(summary.Text.Contains("目标改变"),"different target waits");
                first.SelectedIndex=4;again.SelectedIndex=2;Pump();
                LocalAssert(summary.Text.Contains("未知不代表缺货"),"unknown never promotes fallback");
                first.SelectedIndex=2;again.SelectedIndex=2;
                ui.Ui<Border>("RehearsalBg").BringIntoView();Pump();
                if(folder!=null)Snapshot(ui.Window,Path.Combine(folder,"practice.png"));
                ui.SwitchLanguage();Pump();
                LocalAssert(!ui.Ui<Border>("RehearsalBg").IsVisible,"changing language clears simulated result");
                Press(ui,"TryOrder");Pump();
                LocalAssert(Element<TextBlock>(ui,"PracticeResult").Text.Contains("Missing zero-cost evidence") &&
                    !Regex.IsMatch(Visible(ui.Window).Replace("中文",""),@"[\u4e00-\u9fff]"),"English dry run");
                Element<ComboBox>(ui,"Practice2").SelectedIndex=1;Pump();
                LocalAssert(Element<TextBlock>(ui,"PracticeResult").Text.Contains("404") &&
                    !ui.Ui<CheckBox>("OneConsent").IsEnabled && ui.Run.Latest!=null,"old receipt stays unresolved");
                LocalAssert(!Training.Explain(-1,0,3).Contains("6 GB") && !Training.Explain(0,0,4).Contains("6 GB"),"no selection for unknown cases");
            }finally{ui.Window.Close();L.English=false;}
        }
        internal static int LocalEntry(string[] args){
            Console.OutputEncoding=new UTF8Encoding(false);
            string folder=args.Length==2 && args[0]=="--screens"?args[1]:null;
            if(args.Length!=0 && folder==null)return 2;
            if(folder!=null)Directory.CreateDirectory(folder);
            temp=Path.Combine(Path.GetTempPath(),"ocw-tests-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try{
                CheckAlgebra();CheckCatalog();CheckPrivacy();
                CheckSteps(folder);CheckTools(folder);CheckInspection(folder);CheckTraining(folder);CheckProgress();CheckNarrowGuide(folder);
                Console.WriteLine("LOCAL_070 count="+passed.Count+" skipped=0");return 0;
            }catch(Exception e){Console.Error.WriteLine("FAILED after "+passed.Count+" checks: "+e);return 1;}
            finally {
                if(Directory.Exists(temp) && Path.GetDirectoryName(Path.GetFullPath(temp)).TrimEnd('\\')==
                   Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') && Path.GetFileName(temp).StartsWith("ocw-tests-"))
                    Directory.Delete(temp,true);
            }
        }
    }
}
