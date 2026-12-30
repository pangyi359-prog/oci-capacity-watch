using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace CapacityWatch {
    internal static partial class Tests {
        static Sample Live(int variant,long now) {
            var s=Reports.Demo(variant,now);
            s.Checked=s.Received=s.Report=now;
            s.Period=300;
            return s;
        }
        static int AutoChecks() {
            int start=passed.Count;
            var c=CloudOpts();
            File.WriteAllText(c.Python,"Fixture path only. Never executed.");
            string pin=Util.Digest("reviewer"),ticket="review.ocw",nonce=new string('c',32);
            string receipt=Util.Json().Serialize(new{version=1,nonce=nonce,state="ready",checksum=Util.Digest("order"),
                profile_binding=Util.Digest("profile resource"),
                home=c.Region,home_key="KIX",domain=c.Domain,domain_count=1,fd=c.Fault,policy_version=2,catalog=HomeRegions.Catalog,
                name="sample",tenancy="aabbccddeeff",subnet="112233445566",image="abcdef987654",
                plan=Util.Digest("plan"),login="abcd1234ee66",nsg="",expires=Util.Now+600,@public=false});
            var d=Decision.Parse(receipt,nonce,0,0);
            var gate=new LaunchGate();
            Expect(!gate.Enabled && gate.Review==null,"startup does not arm");
            Expect(!LaunchGate.Supported(new Settings()) && !LaunchGate.Supported(new Settings{Mode=Modes.Local}),"monitor sources cannot authorize");
            var wrong=c.Clone();wrong.Region="ap-tokyo-1";
            Expect(!LaunchGate.Supported(wrong),"other region cannot create");
            wrong=c.Clone();wrong.Secondary.Ram=4;
            Expect(!LaunchGate.Supported(wrong),"other capacity policy cannot create");
            Expect(!gate.Enable(c,ticket,pin,true,true),"no verified plan");
            gate.SetReview(c,ticket,pin,d);
            Expect(!gate.Enabled && gate.Valid(c,ticket,pin,Util.Now),"ready remains disabled");
            Expect(!gate.Enable(c,ticket,pin,false,true),"needs separate opt-in");
            Expect(!gate.Enable(c,ticket,pin,true,false),"needs final confirmation");
            Expect(!gate.Enable(c,ticket,"invalid",true,true),"reviewer must remain pinned");
            Expect(!gate.Enable(c,"other",pin,true,true),"order cannot be swapped");
            Expect(gate.Enable(c,ticket,pin,true,true),"explicit session authorization");
            Expect(!gate.Enable(c,ticket,pin,true,true),"no double arm");
            var now=gate.Since;
            var sample=Live(2,now);
            Func<Sample,int> decide=s=>gate.Candidate(c,ticket,pin,s,true,now);
            Expect(decide(sample)==6,"direct primary selected");
            sample.B=new Reading(Capacity.Available,4);
            Expect(decide(sample)==6,"both available still choose 6");
            Expect(decide(Live(1,now))==2,"explicit out of capacity permits 2");
            Expect(decide(Live(0,now))==0,"both unavailable wait");
            Expect(decide(Live(5,now))==0,"partial cannot trigger");
            sample.A=new Reading(Capacity.Unsupported);
            Expect(decide(sample)==0,"incompatible primary never downgraded");
            sample=Live(2,now);sample.B=new Reading();
            Expect(decide(sample)==0,"second row required");
            sample=Live(1,now);sample.A.Count=1;
            Expect(decide(sample)==0,"inconsistent negative count");
            sample=Live(2,now);sample.Region="us-ashburn-1";
            Expect(decide(sample)==0,"mismatched live region");
            sample=Live(2,now);sample.Id="";
            Expect(decide(sample)==0,"requires request identity");
            sample=Live(2,now);sample.Checked--;
            Expect(decide(sample)==0,"cannot act on pre-authorization query");
            sample=Live(1,now);sample.Report++;
            Expect(decide(sample)==0,"future report rejected");
            sample=Live(1,now);sample.Received++;
            Expect(decide(sample)==0,"future receipt rejected");
            sample=Live(1,now);
            Expect(gate.Candidate(c,ticket,pin,sample,true,now+61)==0,"short trigger lifetime");
            Expect(gate.Candidate(c,ticket,pin,sample,false,now)==0,"pause prevents selection");
            Expect(!gate.Valid(c,ticket,pin,now-1),"clock rollback blocks session");
            Expect(!gate.Valid(c,ticket,pin,d.Expires),"expiry is exclusive");
            wrong=c.Clone();wrong.Profile="NEXT";
            Expect(!gate.Valid(wrong,ticket,pin,now),"profile change requires review");
            wrong=c.Clone();wrong.Fault="FAULT-DOMAIN-1";
            Expect(!gate.Valid(wrong,ticket,pin,now),"fault domain change requires review");
            gate.Reset();
            Expect(!gate.Enabled && decide(sample)==0 && gate.Review==null,"cancel removes all authority");
            Rejects(()=>Decision.Parse(receipt,"wrong",0,0),"receipt bound to nonce");
            Rejects(()=>Decision.Parse(receipt,nonce,2,0),"readiness not submission");
            var success=Util.Json().Serialize(new{version=1,nonce=nonce,state="accepted",ram=2,resource="778899aaeeff"});
            Expect(Decision.Parse(success,nonce,2,2).Code=="accepted","receipt paired with two parent checks");
            Rejects(()=>Decision.Parse(success,nonce,2,1),"receipt requires second authorization");
            Rejects(()=>Decision.Parse(success,nonce,6,2),"receipt bound to approved memory");
            var failed=Util.Json().Serialize(new{version=1,nonce=nonce,state="timeout"});
            Expect(Decision.Parse(failed,nonce,2,1).Code=="unknown","possible dispatch remains unknown");
            string work=TempDir();
            Expect(!OrderBridge.Held(work),"clean dispatch slot");
            Directory.CreateDirectory(Path.Combine(work,"once"));
            File.WriteAllText(Path.Combine(work,"once","intent.json"),"");
            Expect(OrderBridge.Held(work),"empty dispatch file blocks retries");
            var local=new LocalStore(TempDir());local.SaveSettings(c);
            string saved=File.ReadAllText(Path.Combine(local.DirectoryPath,"preferences.json"));
            Expect(!saved.Contains("Enabled") && !saved.Contains(pin) && !saved.Contains(ticket) && !saved.Contains(d.Hash)
                && !saved.Contains(d.ProfileBinding),"no consent or authorization in preferences");
            var client=View(new Settings());
            try {
                client.Page(5);Pump();
                Expect(client.Ui<StackPanel>("AutoPage").IsVisible && client.Ui<TextBlock>("AutoState").Text=="默认关闭","visible initial state");
                Expect(!client.Ui<Button>("EnableAuto").IsEnabled && !client.Ui<Button>("PickPermit").IsEnabled,"demo has no path to real resource creation");
                client.Ui<Button>("TryOrder").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Expect(client.Ui<Border>("RehearsalBg").IsVisible && client.Ui<TextBlock>("Rehearsal").Text.Contains("提交 0 次"),"offline interactive rehearsal");
                Expect(!client.Run.Watching && !client.Ui<Button>("EnableAuto").IsEnabled,"rehearsal cannot grant approval");
            }finally{client.Window.Close();}
            var direct=View(c);
            try {
                direct.Page(5);Pump();
                Expect(direct.Ui<Button>("PickPermit").IsEnabled && !direct.Ui<Button>("VerifyPermit").IsEnabled,"direct mode starts with no permit");
                direct.Ui<TextBox>("PermitInput").Text=ticket;direct.Ui<TextBox>("PinInput").Text=pin;
                Expect(direct.Ui<Button>("VerifyPermit").IsEnabled && !direct.Ui<CheckBox>("OneConsent").IsEnabled &&
                    !direct.Ui<Button>("EnableAuto").IsEnabled,"verification precedes consent");
                direct.Run.SetWatching(true);Pump();
                Expect(!direct.Ui<Button>("VerifyPermit").IsEnabled && !direct.Ui<Button>("EnableAuto").IsEnabled,"normal monitoring cannot implicitly arm");
            }finally{direct.Window.Close();}
            c.Alerts=false;
            var log=new LocalStore(TempDir());
            int events=0;
            var session=new Session(log,c,(opts,i,ct)=>Live(2,Util.Now));
            session.Observed+=s=>{ if(session.Pending || log.Load(c).LatestId!=s.Id)throw new Exception("out of sequence");events++;};
            session.SetWatching(true);Wait(session.Check());
            Expect(events==1 && session.Latest.Alert==0,"fresh persisted silent observation fires once");
            Wait(session.Check());
            Expect(events==1,"cooldown cannot fire twice");
            var reopened=new Session(log,c,(opts,i,ct)=>Live(2,Util.Now));
            reopened.Observed+=s=>events++;
            reopened.SetWatching(true);Wait(reopened.Check());
            Expect(events==1,"no replay on session reopen");
            var manual=new Session(new LocalStore(TempDir()),c,(opts,i,ct)=>Live(2,Util.Now));
            manual.Observed+=s=>events++;Wait(manual.Check());
            Expect(events==1,"manual query without monitoring cannot dispatch");
            var partial=new Session(new LocalStore(TempDir()),c,(opts,i,ct)=>Live(5,Util.Now));
            partial.Observed+=s=>events++;partial.SetWatching(true);Wait(partial.Check());
            Expect(events==1,"incomplete report never fires event");
            return passed.Count-start;
        }
    }
}
