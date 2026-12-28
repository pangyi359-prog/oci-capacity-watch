using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Fields=System.Collections.Generic.Dictionary<string,object>;

namespace CapacityWatch {
    internal static partial class Tests {
        static void Press(Dashboard view,string button){
            view.Ui<Button>(button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        static void ExampleAccount(Dashboard ui) {
            ui.Page(3);ui.SelectMode(2);
            ui.Ui<TextBox>("PyInput").Text=@"C:\Apps\CapacityWatch\ocw-runtime\python.exe";
            ui.Ui<TextBox>("Profile").Text="EXAMPLE";
            ui.Ui<TextBox>("RegionInput").Text="ap-tokyo-1";
            ui.ShowDiscovery(new Discovery("read"){
                Domains=new[]{"TEST:AP-TOKYO-1-AD-1"},Home="match",Billing="classic_term",
                HomeRegion="ap-tokyo-1",Subscribed=new[]{"ap-tokyo-1","ap-singapore-1"},
                Quota="measured",Cores=2,Memory=12
            },new Settings {Mode=Modes.Cloud,Region="ap-tokyo-1",Profile="EXAMPLE",Python=ui.Ui<TextBox>("PyInput").Text});
            ui.Ui<TextBlock>("DiscoveryMeta").Text=L.S("模拟数据  ·  未连接账户","Sample  ·  No account access");
            ui.Ui<TextBlock>("DiscoveryTitle").Text=L.S("演示  ·  1 个可用域","Demo  ·  1 AD");
            Pump();
        }
        static int GuideChecks() {
            int begin=passed.Count;
            string parent=TempDir();
            string dir=Path.Combine(parent,"OCI Capacity Watch","sdk-0.3.0");
            string exe=Path.Combine(dir,"Scripts","python.exe"), marker=Path.Combine(dir,".ocw-setup-complete");
            Expect(Dashboard.DedicatedSdk(parent)==null,"empty SDK not discovered");
            Directory.CreateDirectory(Path.GetDirectoryName(exe));
            File.WriteAllText(exe,"fixture only");
            Expect(Dashboard.DedicatedSdk(parent)==null,"interrupted install has no marker");
            File.WriteAllText(marker,new string('0',64));
            Expect(Dashboard.DedicatedSdk(parent)==null,"other lock not discovered");
            File.WriteAllText(marker,Util.Digest(System.Text.Encoding.ASCII.GetString(Sources.Resource("dependencies"))));
            Expect(Dashboard.DedicatedSdk(parent)==exe,"completed local SDK path usable");
            var c=CloudOpts();
            File.WriteAllText(c.Python,"fixture, not executable");
            c.Domain="";
            string nonce=new string('a',32), domain="TEST:AP-OSAKA-1-AD-1";
            Expect(Discovery.Validate(c,true)==null && c.Validate()!=null,"domain discovery allowed before domain input");
            Expect(Discovery.Validate(new Settings(),true)!=null,"no discovery in demo");
            var other=c.Clone();other.Region="ap-tokyo-1";
            Expect(Discovery.Validate(other,true)==null && Discovery.Validate(other,false)==null &&
                Discovery.Query(other,true,nonce).Contains("\"home\""),"home check available outside Osaka");
            var wrong=c.Clone();wrong.Profile="bad\nprofile";
            Expect(Discovery.Validate(wrong,false)!=null,"malformed profile refused");
            wrong=c.Clone();wrong.Python=Path.Combine(temp,"bad.exe");
            Expect(Discovery.Validate(wrong,false)!=null,"unavailable interpreter refused");
            var query=JsonInput.Parse<Fields>(Discovery.Query(c,false,nonce));
            Expect(query.Count==5 && Reports.Str(query,"kind")=="domains" && !query.ContainsKey("permit"),"guide has no action parameters");
            Expect(Discovery.Run(c,true,new CancellationToken(true)).Status=="cancelled","cancel before worker");
            Expect(Discovery.Run(new Settings(),false,CancellationToken.None).Status=="configuration","blocked before worker in demo");
            var check=JsonInput.Parse<Fields>(Util.Json().Serialize(new{version=1,kind="home",nonce=nonce,
                home_region=c.Region,subscribed=new[]{c.Region},
                region=c.Region,status="read",domains=new[]{domain},home="match",subscription="classic_term",
                quota="measured",cores=2,memory=12}));
            Func<Fields,Discovery> read=f=>Discovery.Parse(Util.Json().Serialize(f),c,true,nonce);
            Action<string,object,string> reject=(field,value,name)=>{
                var bad=new Fields(check);bad[field]=value;Expect(read(bad).Status=="invalid",name);
            };
            var ok=read(check);
            Expect(ok.Status=="read" && ok.Domains[0]==domain && ok.Billing=="classic_term","quota and subscription results independent");
            Expect(ok.QuotaLabel().Contains("2 核 / 12 GB") && !ok.QuotaLabel().Contains("免费"),"quota is not price");
            Expect(Discovery.Reason(ok.Billing).Contains("有效期"),"subscription uncertainty explained");
            reject("version",true,"non numeric version");
            reject("nonce",new string('b',32),"session substitution refused");
            reject("region","ap-tokyo-1","region substitution refused");
            reject("kind","domains","check type mismatch");
            reject("status","accepted","not an order response");
            reject("domains",new string[0],"empty domains not accepted");
            reject("domains",new[]{domain,domain},"duplicate domain in result");
            reject("domains",new[]{"TEST:AP-TOKYO-1-AD-1"},"wrong domain region");
            reject("domains",new[]{domain+"\n"},"domain suffix");
            reject("domains",new[]{domain,"TEST:AP-OSAKA-1-AD-2"},"multi AD cannot claim Osaka match");
            reject("domains","TEST:AP-OSAKA-1-AD-1","non array response");
            reject("billing","paid","unexpected response field");
            reject("home","outside","out of scope cannot have checked subscription");
            reject("subscription","bogus","unknown subscription code");
            reject("subscription","timeout","timeout cannot report quota after abort");
            reject("quota","skip","unavailable quota cannot carry values");
            reject("cores",-1,"negative capacity");
            reject("memory","12","string quota");
            var malformed=new Fields(check);malformed.Remove("memory");
            Expect(read(malformed).Status=="invalid","missing memory bound");
            string json=Util.Json().Serialize(check);
            Expect(Discovery.Parse("{\"version\":1,"+json.Substring(1),c,true,nonce).Status=="invalid","duplicate response key");
            Expect(Discovery.Parse(json+json,c,true,nonce).Status=="invalid","multiple responses");
            Expect(Discovery.Parse(json.PadRight(4097),c,true,nonce).Status=="invalid","oversize response");
            Expect(Discovery.Parse(json,c,false,nonce).Status=="invalid","osaka payload rejected for basic");
            var basic=new Fields(check);
            basic.Remove("home_region");basic.Remove("subscribed");
            basic["kind"]="domains";basic["home"]=basic["quota"]=basic["subscription"]="skip";
            basic["cores"]=basic["memory"]=-1;
            var one=Discovery.Parse(Util.Json().Serialize(basic),c,false,nonce);
            Expect(one.Status=="read" && one.Domains.Length==1 && one.Quota=="skip","basic result shape");
            var denied=new Fields(check);denied["subscription"]="forbidden";
            Expect(read(denied).Quota=="measured","subscription read failure need not hide remaining quota");
            var two=new Fields(check);two["memory"]=2;
            Expect(read(two).QuotaLabel().Contains("仅够备选"),"two GB quota only");
            two["cores"]=0;
            Expect(read(two).QuotaLabel().Contains("均不足"),"zero cores limits");
            two["quota"]="used";
            Expect(read(two).QuotaLabel().Contains("已有用量"),"nonzero usage not eligible");
            var failure=JsonInput.Parse<Fields>(Util.Json().Serialize(new{version=1,kind="home",nonce=nonce,region=c.Region,status="auth"}));
            Expect(read(failure).Status=="auth","safe SDK code");
            failure["raw"]="hidden";
            Expect(read(failure).Status=="invalid","error text cannot escape");
            int alerts=0;
            var ui=View(new Settings(),(t,b,a)=>alerts++);
            try {
                Expect(ui.Ui<Border>("SampleMark").IsVisible && !ui.Ui<Button>("SaveTop").IsVisible,"demo plainly labeled");
                ui.Page(5);Press(ui,"AutoSettings");
                Expect(ui.Ui<StackPanel>("CloudForm").IsVisible && !ui.Run.Watching,"setup opens without querying");
                Expect(!ui.Ui<Button>("Once").IsVisible && ui.Ui<Button>("SaveTop").IsVisible,"sticky save in editor");
                Expect(ui.Ui<TextBlock>("DiscoveryText").Text.Contains("已用和剩余配额"),"guide discloses used and available quota");
                // A portable build now prefills its interpreter. Exercise the
                // original missing-interpreter case explicitly on both layouts.
                ui.Ui<TextBox>("PyInput").Clear();
                Press(ui,"ReadDomains");
                Expect(ui.Ui<TextBlock>("DiscoveryText").Text.Contains("Python"),"missing Python prompts setup");
                ui.Ui<TextBox>("PyInput").Text=c.Python;
                ui.ShowDiscovery(ok,c);Pump();
                Expect(ui.Ui<Grid>("EvidenceGrid").IsVisible && ui.Ui<TextBlock>("PlanEvidence").Text.Contains("有效期"),"subscription gap visible");
                Expect(ui.Ui<TextBlock>("LimitsEvidence").Text.Contains("12 GB"),"independent quota evidence shown");
                Expect(ui.Ui<TextBox>("Domain").Text=="" && ui.Ui<Button>("UseDomain").IsEnabled,"not applied until user action");
                Press(ui,"UseDomain");
                Expect(ui.Ui<TextBox>("Domain").Text==domain && ui.Run.Options.Mode==Modes.Demo,"only fills editor");
                Expect(!ui.Run.Watching && !ui.Run.Pending && !ui.Ui<Button>("EnableAuto").IsEnabled,"discovery cannot arm or poll");
                ui.Ui<TextBox>("Profile").Text="UPDATED";
                Expect(!ui.Ui<Grid>("EvidenceGrid").IsVisible && ui.Ui<ComboBox>("FoundDomains").Items.Count==0,"profile change retires result");
                Expect(ui.Ui<TextBox>("Domain").Text=="","filled domain retired with profile");
                ui.Ui<TextBox>("Profile").Text=c.Profile;
                ui.ShowDiscovery(one,c);
                Expect(!ui.Ui<Grid>("EvidenceGrid").IsVisible && ui.Ui<DockPanel>("DomainPick").IsVisible,"basic does not show financial checklist");
                ui.Ui<TextBox>("RegionInput").Text=other.Region;
                Expect(ui.Ui<Button>("HomeCheck").IsEnabled && !ui.Ui<DockPanel>("DomainPick").IsVisible &&
                    !ui.Ui<Grid>("EvidenceGrid").IsVisible,"non Osaka invalidation");
                ui.ShowDiscovery(ok,c);
                Expect(!ui.Ui<Grid>("EvidenceGrid").IsVisible,"late reply ignored");
                ui.Ui<TextBox>("RegionInput").Text=c.Region;
                ui.Ui<TextBox>("Domain").Text="";
                one.Domains=new[]{domain,"TEST:AP-OSAKA-1-AD-2"};
                ui.ShowDiscovery(one,c);
                Expect(!ui.Ui<Button>("UseDomain").IsEnabled && ui.Ui<ComboBox>("FoundDomains").SelectedIndex<0,"multiple domains require choice");
                ui.Ui<ComboBox>("FoundDomains").SelectedIndex=1;Press(ui,"UseDomain");
                Expect(ui.Ui<TextBox>("Domain").Text==one.Domains[1],"chosen domain not first");
                ui.Ui<TextBox>("Domain").Text="";
                ui.ShowDiscovery(ok,c);
                var stamp=typeof(Dashboard).GetField("foundAt",BindingFlags.NonPublic|BindingFlags.Instance);
                stamp.SetValue(ui,Util.Now-Discovery.Lifetime);
                Press(ui,"UseDomain");
                Expect(ui.Ui<TextBox>("Domain").Text=="","expired result not applied");
                stamp.SetValue(ui,Util.Now+500L);
                Press(ui,"UseDomain");
                Expect(ui.Ui<TextBox>("Domain").Text=="","clock rollback invalidates result");
                ui.ShowDiscovery(new Discovery("cancelled"),c);
                Expect(!ui.Ui<Grid>("EvidenceGrid").IsVisible && ui.Ui<TextBlock>("DiscoveryText").Text.Contains("取消"),"cancelled result clears evidence");
                ui.ShowDiscovery(ok,c);ui.SelectMode(1);ui.SelectMode(2);
                Expect(ui.Ui<ComboBox>("FoundDomains").Items.Count==0,"mode switch clears domains");
                ui.ShowDiscovery(ok,c);ui.Ui<TextBox>("PyInput").Text="";
                Expect(!ui.Ui<Grid>("EvidenceGrid").IsVisible,"interpreter change clears evidence");
                ui.Ui<TextBox>("PyInput").Text=c.Python;ui.ShowDiscovery(ok,c);Press(ui,"UseDomain");
                Press(ui,"SaveTop");
                Expect(ui.Run.Options.Mode==Modes.Cloud && ui.Run.Options.Domain==domain && !ui.Run.Pending && !ui.Run.Watching,"save returns with no automatic read");
                Expect(!ui.Ui<Border>("SampleMark").IsVisible && ui.Ui<ComboBox>("FoundDomains").Items.Count==0,"no temporary evidence after save");
                ui.Page(5);Pump();
                Expect(!ui.Ui<Button>("EnableAuto").IsEnabled && ui.Ui<TextBlock>("AutoState").Text=="默认关闭","setup does not confer consent");
                Expect(alerts==0,"no system alerts from guide");
            }finally{ui.Window.Close();}
            return passed.Count-begin;
        }
    }
}
