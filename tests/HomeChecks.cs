using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Fields=System.Collections.Generic.Dictionary<string,object>;

namespace CapacityWatch {
    internal static partial class Tests {
        static void HomeChecks() {
            int start=passed.Count;
            var rows=Encoding.ASCII.GetString(Sources.Resource("home-regions")).Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries);
            const string tokyo="ap-tokyo-1", seoul="ap-seoul-1", iad="us-ashburn-1";
            Expect(rows.Length==44 && rows.Count(r=>r.EndsWith("\treview"))==43,"home catalog size");
            string pin=Util.Digest("issuer"), path="fixture.ocw", nonce=new string('d',32);
            foreach(var row in rows) {
                var parts=row.Split('\t');
                var current=Bundled(parts[0]);
                var blank=new LaunchGate();
                Expect(HomeRegions.Key(parts[0])==parts[1] && HomeRegions.Count(parts[0])==int.Parse(parts[2]) &&
                    LaunchGate.Supported(current)==(parts[3]=="review") && !blank.Enable(current,path,pin,true,true) &&
                    !blank.Enabled,"home catalog no authority "+parts[0]);
            }
            Expect(!LaunchGate.Supported(Bundled("ap-chuncheon-1")) && !LaunchGate.Supported(Bundled("us-example-1")),
                "home excluded regions only monitor");
            var c=Bundled(iad);
            c.Domain="LAB:US-ASHBURN-AD-2";
            c.Fault="FAULT-DOMAIN-2";
            string[] aliases={"LAB:US-ASHBURN-AD-3",c.Domain,"LAB:US-ASHBURN-AD-1"};
            Expect(HomeRegions.Complete(iad,aliases) && HomeRegions.Domain("us-phoenix-1","LAB:PHX-AD-3",true),
                "home legacy AD names verified");
            Expect(!HomeRegions.Complete(iad,new[]{aliases[0],aliases[1],"MIX:IAD-AD-1"}) &&
                !HomeRegions.Complete(iad,new[]{aliases[0],aliases[1],"LAB:US-ASHBURN-AD-4"}),"home complete AD set required");
            var packet=JsonInput.Parse<Fields>(Util.Json().Serialize(new{version=1,nonce=nonce,state="ready",checksum=Util.Digest("new receipt"),
                profile_binding=Util.Digest("preflight profile"),
                home=iad,home_key="IAD",domain=c.Domain,domain_count=3,fd=c.Fault,policy_version=2,catalog=HomeRegions.Catalog,
                name="example",tenancy="aabbccddeeff",subnet="112233445566",image="abcdef987654",
                plan=Util.Digest("plan"),login="abcd1234ee66",nsg="",expires=Util.Now+900,@public=false}));
            Func<Fields,Decision> read=value=>Decision.Parse(Util.Json().Serialize(value),nonce,0,0);
            var grant=read(packet);
            Expect(grant.Summary().Contains(c.Domain) && grant.Summary().Contains(c.Region) &&
                grant.Summary().Contains(c.Fault) && grant.Summary().Contains("IAD"),"home approval displays exact destination");
            var unbound=new Fields(packet);unbound.Remove("profile_binding");
            Rejects(()=>read(unbound),"home requires preflight profile digest");
            Expect(grant.ProfileBinding==Util.Digest("preflight profile"),"home binds the selected profile reference");
            foreach(var pair in new Fields{{"profile_binding","invalid"},{"home",tokyo},{"home_key","NRT"},{"domain","LAB:US-ASHBURN-AD-4"},
                {"domain_count",2},{"fd","FAULT-DOMAIN-4"},{"policy_version",1},{"catalog",Util.Digest("old catalog")}}) {
                var bad=new Fields(packet);bad[pair.Key]=pair.Value;
                Rejects(()=>read(bad),"home mismatched ready "+pair.Key);
            }
            var gate=new LaunchGate();
            gate.SetReview(Bundled(tokyo),path,pin,grant);
            Expect(gate.Review==null && !gate.Enabled,"home grant cannot arm a foreign region");
            gate.SetReview(c,path,pin,grant);
            Expect(!gate.Enabled && !gate.Enable(c,path,pin,true,false) && gate.Enable(c,path,pin,true,true),
                "home two confirmations required");
            var now=gate.Since;
            var primary=Live(2,now);primary.Region=iad;
            var backup=Live(1,now);backup.Region=iad;
            Expect(gate.Candidate(c,path,pin,primary,true,now)==6 &&
                gate.Candidate(c,path,pin,backup,true,now)==2,"home two plan priorities");
            primary.Region=tokyo;
            Expect(gate.Candidate(c,path,pin,primary,true,now)==0 && gate.Candidate(c,path,pin,backup,false,now)==0,
                "home foreign sample and manual check denied");
            var change=c.Clone();change.Domain=aliases[2];
            Expect(!gate.Valid(change,path,pin,now),"home AD change invalidates review");
            change=c.Clone();change.Fault="";
            Expect(!gate.Valid(change,path,pin,now),"home FD change invalidates review");
            change=c.Clone();change.Profile="OTHER";
            Expect(!gate.Valid(change,path,pin,now) && !gate.Valid(c,path,pin,grant.Expires),
                "home profile and expiry invalidate review");
            change=c.Clone();change.Python=Path.Combine(TempDir(),"python.exe");change.UsePortable=false;
            Expect(OrderBridge.Invoke(change,path,pin,grant.Hash,"",0,"",grant.Expires,CancellationToken.None).Code=="dependency",
                "home custom interpreter receives no order");
            var d=new Fields{{"version",1},{"kind","home"},{"nonce",nonce},{"region",iad},{"status","read"},
                {"domains",aliases},{"subscribed",new[]{iad,tokyo,seoul}},{"home_region",iad},{"home","match"},
                {"subscription","fields"},{"cores",2},{"memory",12},{"quota","measured"}};
            Func<Discovery> parse=()=>Discovery.Parse(Util.Json().Serialize(d),c,true,nonce);
            var found=parse();
            Expect(found.Status=="read" && found.HomeRegion==iad && found.Domains.Length==3,"home discovery complete");
            d["subscribed"]=new[]{iad,iad};
            Expect(parse().Status=="invalid","home duplicate subscription denied");
            d["subscribed"]=new[]{iad,tokyo};d["home_region"]=tokyo;
            Expect(parse().Status=="invalid","home selected subscription is not home");
            d["home"]="outside";d["subscription"]=d["quota"]="skip";d["cores"]=d["memory"]=-1;
            var outside=parse();
            Expect(outside.Status=="read" && outside.Home=="outside" && outside.HomeRegion==tokyo,
                "home outside shows real home without billing");
            var ui=View(new Settings());
            try {
                ui.Page(3);ui.SelectMode(2);
                ui.Ui<TextBox>("PyInput").Text=c.Python;ui.Ui<TextBox>("Profile").Text=c.Profile;
                ui.Ui<TextBox>("RegionInput").Text=c.Region;
                ui.ShowDiscovery(outside,c);Pump();
                var label=ui.Ui<TextBlock>("HomeEvidence").Text;
                Expect(label.Contains(tokyo) && label.Contains(iad) && ui.Ui<Grid>("EvidenceGrid").IsVisible,
                    "home outside evidence visible");
                ui.ShowDiscovery(found,c);Pump();
                Expect(ui.Ui<TextBlock>("HomeEvidence").Text.Contains(seoul) &&
                    ui.Ui<ComboBox>("FoundDomains").Items.Count==3 && !ui.Run.Watching,"home read only three domains");
                ui.Ui<TextBox>("RegionInput").Text=tokyo;Pump();
                Expect(!ui.Ui<Grid>("EvidenceGrid").IsVisible && !ui.Ui<Button>("EnableAuto").IsEnabled,
                    "home switching regions clears eligibility");
            } finally {ui.Window.Close();}
            if(passed.Count-start!=74)throw new Exception("Incomplete home checks");
            Console.WriteLine("HOME_DESKTOP "+(passed.Count-start));
        }
    }
}
