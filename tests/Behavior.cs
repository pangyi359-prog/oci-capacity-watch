using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CapacityWatch {
    internal static partial class Tests {
        const long N=1790000000;
        static string Time(long seconds) {return DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("o");}
        static object Available(object count= null,string fd=null){
            return new {status="AVAILABLE",available_count=count, fault_domain=fd};
        }
        static object Empty(string fd=null){return new {status="OUT_OF_HOST_CAPACITY",available_count=(int?)null,fault_domain=fd};}
        static object Cap(long t,object[] a,object[] b,string id="mock-1"){
            return new{generated_at=Time(t),request_id=id,rows=new{FORMAL=a,TEMP=b}};
        }
        static string Fixture(object[] a,object[] b,long when=N,string id="mock-1",object errors=null){
            return Util.Json().Serialize(new {interval_seconds=300,region="ap-osaka-1",checked_at_utc=Time(when-10),
                round=new {capacity=Cap(when,a,b,id),errors=errors}});
        }
        static Sample Read(object a,object b){
            return Reports.Local(Fixture(new[]{a},new[]{b}),N);
        }
        static Settings CloudOpts(){
            return new Settings{Mode=Modes.Cloud,Domain="TEST:AP-OSAKA-1-AD-1",Python=Path.Combine(TempDir(),"python.exe")};
        }
        static void Rejects(Action action,string key){
            bool refused=false;
            try{action();}catch{refused=true;}
            Expect(refused,key);
        }
        static void Wait(Task t) {
            var time=DateTime.UtcNow;
            while(!t.IsCompleted && DateTime.UtcNow-time<TimeSpan.FromSeconds(10)) {Pump();Thread.Sleep(10);}
            if(!t.IsCompleted)throw new TimeoutException();
            t.GetAwaiter().GetResult();
        }
        static string ExpiredExample(){
            return Fixture(new[]{Empty()},new[]{Available(2)},N-200,"old-sample")
                .Replace("\"interval_seconds\":300","\"interval_seconds\":15");
        }
        static void Expiration(){
            var old=ExpiredExample();
            var c=new Settings{Mode=Modes.Local,LocalFile=Path.Combine(TempDir(),"report.json")};
            var store=new LocalStore(TempDir());
            var book=store.Load(c);
            var stale=book.Accept(Reports.Local(old,N),N,true,true);
            Expect(stale.Problem==Issue.Stale && stale.Id.Length==64 && stale.Alert==0 &&
                stale.A.Status==Capacity.Unknown && stale.B.Status==Capacity.Unknown,"first expired observation retains ID only");
            store.Save(c,book);book=store.Load(c);
            Expect(book.LatestReport==N-200 && book.LatestGood==0 && book.Winner==0 &&
                book.CurrentRegion=="ap-osaka-1","stale observation advances only the seen watermark");
            book.Accept(Reports.Local(old,N+1),N+1,true,true);
            Expect(book.Rows.Count==1,"repeat stale sample coalesced");
            string extended=old.Replace("\"interval_seconds\":15","\"interval_seconds\":300");
            var rejected=book.Accept(Reports.Local(extended,N+1),N+1,true,true);
            Expect(rejected.Problem==Issue.Protocol && rejected.Winner()==0 && rejected.Alert==0,"first stale cannot be revived by interval");
            rejected=book.Accept(Reports.Local(Fixture(new[]{Available(1)},new[]{Empty()},N-230,"other"),N),N,true,true);
            Expect(rejected.Problem==Issue.Older && rejected.Alert==0,"earlier valid response behind stale watermark");
            rejected=book.Accept(Reports.Local(Fixture(new[]{Available(1)},new[]{Empty()},N-1,"old-sample"),N),N,true,true);
            Expect(rejected.Problem==Issue.Protocol && rejected.Alert==0,"first stale cannot be revived with new time and targets");
            string fresh=Fixture(new[]{Available(2)},new[]{Empty()},N-1,"new-sample");
            var resumed=book.Accept(Reports.Local(fresh,N),N,true,true);
            Expect(resumed.Alert==1 && book.LatestGood==N-1,"genuinely new result after stale receipt");
            var aged=book.Accept(Reports.Local(fresh,N+490),N+490,true,true);
            Expect(aged.Problem==Issue.Stale && aged.Alert==0 && book.Winner==1,"fresh to expired preserves deduplication");
            store.Save(c,book);book=store.Load(c);
            var reset=book.Accept(Reports.Local(fresh,N),N,true,true);
            Expect(reset.Problem==Issue.Protocol && reset.Winner()==0 && reset.Alert==0,"expired observation stays inactive after local clock rewind");
            Expect(Read(new{status="OUT_OF_HOST_CAPACITY"},Available(1)).Problem==Issue.Partial,"missing FD not an aggregate shortage");
            Expect(Read(Empty(),new{status="AVAILABLE",available_count=1}).Problem==Issue.Partial,"missing FD not an aggregate available result");
            Expect(Read(Empty(),new{status="AVAILABLE",available_count=1,fault_domain=""}).Problem==Issue.Partial,"empty FD refused");
            Expect(Read(new{status="HARDWARE_NOT_SUPPORTED",fault_domain=(string)null},Available(2)).A.Status==Capacity.Unsupported,"explicit unsupported status");
        }
        static void Core(){
            Expiration();
            Expect(new Settings().Mode==Modes.Demo,"offline initial mode");
            var o=CloudOpts();
            File.WriteAllText(o.Python,"non-executable test fixture");
            Expect(o.Validate()==null,"valid explicit commercial region input");
            o.Profile="bad/name"; Expect(o.Validate()!=null,"profile outside allowed syntax"); o.Profile="DEFAULT";
            o.Fault="FAULT-DOMAIN-4";Expect(o.Validate()!=null,"unknown fault domain");o.Fault="";
            o.Domain="X:AP-TOKYO-1-AD-1";Expect(o.Validate()!=null,"region mismatch in form");o.Domain="TEST:AP-OSAKA-1-AD-1";
            o.Interval=59;Expect(o.Validate()!=null,"too frequent query");o.Interval=90;
            o.Primary.Ram=2;Expect(o.Validate()!=null,"duplicate primary and fallback");o.Primary.Ram=6;
            Expect(new Target("VM.Standard3.Flex",1,6).Valid(),"standard3 accepted");
            Expect(!new Target("VM.Standard3.Flex",0,6).Valid(),"zero CPU refused");
            Expect(!Util.LocalPath(@"\\server\share\status.json"),"network report rejected");
            Expect(!Util.LocalPath(@"z:\abc:other"),"non-file stream refused");
            var token=new string('a',32);
            string q=Sources.Request(o,token);
            Expect(!q.Contains("python.exe") && !q.Contains("fingerprint") && !q.Contains("tenancy"),"minimal bridge request");
            string response=Util.Json().Serialize(new {version=1,nonce=token,region=o.Region,domain=o.Domain,fd="",
                primary=o.Primary.Key(),secondary=o.Secondary.Key(),capacity=Cap(N,new[]{Empty()},new[]{Available(2)})});
            Expect(Reports.Bridge(response,o,N-1,N,token).Winner()==2,"bridge roundtrip");
            Expect(Reports.Bridge(response,o,N-1,N,"incorrect").Problem==Issue.Protocol,"wrong correlation rejected");
            Expect(Reports.Bridge(response.Replace(o.Domain,"other"),o,N-1,N,token).Problem==Issue.Scope,"wrong domain rejected");
            Expect(Reports.Bridge(response.Replace(o.Primary.Key(),o.Secondary.Key()),o,N-1,N,token).Problem==Issue.Scope,"wrong shape key rejected");
            string throttle=Util.Json().Serialize(new {version=1,nonce=token,error="throttle",retry_after=780});
            var rate=Reports.Bridge(throttle,o,N,N,token);
            Expect(rate.Problem==Issue.Throttled && rate.RetryAfter==N+780,"honor Retry-After");
            Expect(Read(Available(1),Available(2)).Winner()==1,"both available primary wins");
            Expect(Read(Empty("FAULT-DOMAIN-1"),Available(1)).Winner()==0,"one explicit FD cannot prove regional shortage");
            var demo=Book.Demo(N);
            Expect(demo.Accept(Reports.Demo(0,N),N,true,false).Negative() &&
                demo.Accept(Reports.Demo(2,N),N,true,false).Winner()==1,"demo can change twice in the same second");
            Expect(Read(Empty(),Available(2)).Winner()==2,"explicit primary shortage");
            Expect(Read(Empty(),Empty()).Negative(),"both explicitly empty");
            Expect(Read(Available(),Available(2)).Winner()==0,"missing count cannot trigger fallback");
            Expect(Read(Available(true),Empty()).Problem==Issue.Partial,"boolean is not count");
            Expect(Read(Available(0),Empty()).Problem==Issue.Partial,"zero count is not available");
            Expect(Read(Available(2.5),Empty()).Problem==Issue.Partial,"fraction is not count");
            Expect(Read(new{status="HARDWARE_NOT_SUPPORTED",fault_domain=(string)null},Available(2)).Winner()==0,"unsupported differs from shortage");
            Expect(Read(new{status="OUT_OF_HOST_CAPACITY",available_count=2,fault_domain=(string)null},Available(1)).Problem==Issue.Partial,"conflicting shortage rejected");
            Expect(Read(new{status="UNRECOGNIZED",fault_domain=(string)null},Available(1)).Problem==Issue.Partial,"unknown provider status");
            Expect(Read(Available(2,"FAULT-DOMAIN-4"),Empty()).Problem==Issue.Partial,"unexpected FD");
            Expect(Reports.Local(Fixture(new object[0],new[]{Available(1)}),N).Problem==Issue.Partial,"missing primary");
            Expect(Reports.Local(Fixture(new[]{Empty(),Empty()},new[]{Available(1)}),N).Problem==Issue.Partial,"duplicate implicit FD");
            Expect(Reports.Local(Fixture(new[]{Empty("FAULT-DOMAIN-1"),Available(2,"FAULT-DOMAIN-2")},new[]{Available(1)}),N).Winner()==1,"explicit FD set");
            var ok=Fixture(new[]{Empty()},new[]{Available(2)});
            Expect(Reports.Local(ok,N+441).Problem==Issue.Stale,"old is never current");
            Expect(Reports.Local(ok,N-50).Problem==Issue.Clock,"future report");
            Expect(Reports.Local(ok.Replace("mock-1",""),N).Problem==Issue.Invalid,"missing provider id");
            Expect(Reports.Local(ok.Replace("ap-osaka-1","???"),N).Problem==Issue.Invalid,"unknown region syntax");
            Expect(Reports.Local(ok.Replace("region\"","region\":\"ap-osaka-1\",\"region\""),N).Problem==Issue.Invalid,"duplicate property");
            Expect(Reports.Local(ok.Replace("+00:00",""),N).Problem==Issue.Invalid,"no timezone");
            Expect(Reports.Local(ok.Substring(0,ok.Length-2),N).Problem==Issue.Invalid,"partial JSON");
            Expect(Reports.Local(ok+" true",N).Problem==Issue.Invalid,"trailing data");
            Expect(Reports.Local("{\"__type\":\"ignored\"}",N).Problem==Issue.Invalid,"no type metadata");
            var baseline=new[]{Empty()};
            Func<int,Issue> err=code=>Reports.Local(Fixture(baseline,baseline,N,"req",new{capacity=new{http=code}}),N).Problem;
            Expect(err(429)==Issue.Throttled,"429 not stockout");
            Expect(err(401)==Issue.Auth && err(403)==Issue.Forbidden,"auth statuses");
            Expect(err(504)==Issue.Timeout,"timeout");
            Expect(Reports.Local(Fixture(baseline,baseline,N,"req",new{r1=new{http=404}}),N).Negative(),"old incident not needed for read-only monitoring");
            var c=new Settings{Mode=Modes.Local,LocalFile=Path.Combine(TempDir(),"status.json")};
            File.WriteAllText(c.LocalFile,ok);
            var store=new LocalStore(TempDir());
            var b=store.Load(c);
            var first=b.Accept(Reports.Local(ok,N),N,true,true);
            Expect(first.Alert==2,"first available event");
            store.Save(c,b);b=store.Load(c);
            Expect(b.Rows.Count==1 && b.Rows[0].Alert==2,"receipt reload");
            Expect(b.Accept(Reports.Local(ok,N),N,true,true).Alert==0 && b.Rows.Count==1,"same sample after restart");
            Expect(b.Accept(Reports.Local(ok.Replace("mock-1","other"),N),N,true,true).Problem==Issue.Protocol,"different request at same time");
            var extended=Reports.Local(ok.Replace("\"interval_seconds\":300","\"interval_seconds\":3600"),N+600);
            Expect(b.Accept(extended,N+600,true,true).Problem==Issue.Protocol,"same request cannot extend lifetime");
            var shifted=Reports.Local(ok.Replace(Time(N-10),Time(N)),N);
            Expect(b.Accept(shifted,N,true,true).Problem==Issue.Protocol,"same request cannot change its start time");
            var o2=Reports.Local(Fixture(baseline,baseline,N-100,"past"),N);
            Expect(b.Accept(o2,N,true,true).Problem==Issue.Older && b.LatestGood==N,"late reply cannot replace newer data");
            b.Accept(Sample.Bad(Issue.Timeout,N+1),N+1,true,true);
            b.Accept(Sample.Bad(Issue.Timeout,N+2),N+2,true,true);
            Expect(b.Rows.Count(x=>x.Problem==Issue.Timeout)==1,"unchanged file failure coalesced");
            Expect(b.Accept(Reports.Demo(1,N+4),N+4,true,true).Alert==0,"temporary unknown never rearms");
            Expect(b.Accept(Reports.Demo(2,N+6),N+6,true,true).Alert==1,"primary restored and preferred");
            b.Accept(Reports.Demo(0,N+8),N+8,true,true);
            Expect(b.Accept(Reports.Demo(2,N+10),N+10,true,true).Alert==1,"rearm on explicit empty");
            Expect(b.Accept(Reports.Demo(1,N+13),N+13,false,true).Alert==0,"muted suppresses alert");
            for(int i=1;i<=201;i++)b.Accept(Reports.Demo(0,N+30+i),N+30+i,true,true);
            store.Save(c,b);
            Expect(store.Load(c).Rows.Count==180,"bounded persistent history");
            var another=c.Clone();another.LocalFile+=".other";
            Expect(store.Load(another).Rows.Count==0,"different path history isolation");
            var changed=o.Clone();changed.Secondary.Ram=4;
            Expect(o.Scope()!=changed.Scope() && o.Scope()!=c.Scope(),"configuration-specific ledger");
            b=new Book{ScopeKey=o.Scope()};b.Reserve(N,300);
            Rejects(()=>b.Reserve(N+1,300),"cooldown duplicate refused");
            b.Delay(rate,N,300);store.Save(o,b);
            Expect(store.Load(o).NextCloud==N+780,"backoff survives reopen");
            for(int i=0;i<10;i++)b.Delay(Sample.Bad(Issue.Connection,N),N,300);
            Expect(b.NextCloud==N+1800 && b.Failures==10,"bounded retries");
            Expect(Book.MustPause(Issue.Forbidden) && Book.MustPause(Issue.Auth),"auth stops continuous requests");
            var path=Path.Combine(store.DirectoryPath,"history-"+c.Scope()+".json");
            File.WriteAllText(path,"damaged");
            var broken=new Session(store,c);broken.SetWatching(true);
            Expect(broken.WriteBlocked && !broken.Watching && File.ReadAllText(path)=="damaged","corrupt history preserved and paused");
            using(store.Lease())Rejects(()=>store.Lease(),"single writer lease");
            var blocked=new CancellationTokenSource();blocked.Cancel();
            Expect(Sources.Read(c,0,blocked.Token).Problem==Issue.Cancelled,"cancel before I/O");
            File.WriteAllText(c.LocalFile,new string('X',1048577));
            Expect(Sources.Read(c,0,CancellationToken.None).Problem==Issue.Invalid,"oversize report");
            var readStore=new LocalStore(TempDir());
            var latch=new ManualResetEventSlim(false);int count=0;
            var session=new Session(readStore,c,(settings,i,cancel)=>{
                Interlocked.Increment(ref count);latch.Wait(TimeSpan.FromSeconds(5));return Reports.Demo(1,Util.Now);
            });
            session.SetWatching(true);
            var t=session.Check();var other=session.Check();
            session.Stop();latch.Set();Wait(t);Wait(other);
            Expect(count==1 && session.Latest==null && !session.Pending && !session.Watching,"concurrent request suppressed, late response discarded");
            var alerts=0;long now=Util.Now;
            string text=Fixture(new[]{Available(1)},baseline,now-1,"sample-present");
            File.WriteAllText(c.LocalFile,text);
            var reader=new Session(readStore,c);
            reader.Alerted+=s=>{Expect(readStore.Load(c).Rows[0].Alert==1,"alert saved before delivery");alerts++;};
            int owner=Thread.CurrentThread.ManagedThreadId;bool correct=true;
            reader.Changed+=()=>correct &= (Thread.CurrentThread.ManagedThreadId==owner);
            Wait(reader.Check());Wait(reader.Check());
            Expect(correct,"async completion returned to owner thread");
            Expect(alerts==1 && File.ReadAllText(c.LocalFile)==text,"read-only live-file adapter and one alert");
            var reopened=new Session(readStore,c);reopened.Alerted+=s=>alerts++;Wait(reopened.Check());
            Expect(alerts==1 && reopened.History.Rows.Count==1,"restart suppresses reminder");
            File.WriteAllText(c.LocalFile,"{");
            Wait(reopened.Check());
            Expect(reopened.Latest.Problem==Issue.Invalid && reopened.History.LatestGood==now-1,"malformed file keeps last success");
            File.WriteAllText(c.LocalFile,text);
            Wait(reopened.Check());Expect(alerts==1 && reopened.Latest.Winner()==1,"recovery with identical file");
            var dir=TempDir();var badstore=new LocalStore(dir);
            var disk=new Session(badstore,c);disk.Alerted+=s=>alerts++;
            Directory.CreateDirectory(Path.Combine(dir,"history-"+c.Scope()+".json"));
            Wait(disk.Check());
            Expect(disk.WriteBlocked && alerts==1 && disk.Latest.Problem==Issue.Disk,"disk failure prevents alert");
        }
        static void RestartCase(string folder,string step) {
            if(!System.Text.RegularExpressions.Regex.IsMatch(folder,@"\Aocw-reopen-[0-9a-f]{32}\z"))
                throw new ArgumentException();
            string dir=Path.Combine(Path.GetTempPath(),folder);
            string input=Path.Combine(dir,"sample.json");
            var cfg=new Settings{Mode=Modes.Local,LocalFile=input};
            var disk=new LocalStore(dir);
            var b=disk.Load(cfg);
            var sample=Reports.Local(Fixture(new[]{Available(1)},new[]{Empty()},N),N);
            var cloud=new Settings{Mode=Modes.Cloud,Domain="TEST:AP-OSAKA-1-AD-1"};
            var expiredSource=new Settings{Mode=Modes.Local,LocalFile=Path.Combine(dir,"expired.json")};
            var expired=disk.Load(expiredSource);
            if(step=="write"){
                Expect(expired.Accept(Reports.Local(ExpiredExample(),N),N,true,true).Problem==Issue.Stale,"first process records stale only");
                disk.Save(expiredSource,expired);
                Expect(b.Accept(sample,N,true,true).Alert==1,"first process alert");
                disk.Save(cfg,b);
                var backoff=disk.Load(cloud);
                backoff.Reserve(N,300);backoff.Delay(Sample.Bad(Issue.Throttled,N),N,300);
                disk.Save(cloud,backoff);
            }else if(step=="read"){
                string changed=ExpiredExample().Replace("\"interval_seconds\":15","\"interval_seconds\":300");
                var replay=expired.Accept(Reports.Local(changed,N),N,true,true);
                Expect(replay.Problem==Issue.Protocol && replay.Alert==0 && replay.Winner()==0,"new process will not revive a stale original");
                var earlier=expired.Accept(Reports.Local(Fixture(new[]{Available(1)},new[]{Empty()},N-210,"other"),N),N,true,true);
                Expect(earlier.Problem==Issue.Older && earlier.Alert==0,"new process retains first expired watermark");
                Expect(b.Accept(sample,N,true,true).Alert==0 && b.Rows.Count==1,"new process sees original alert");
                Expect(disk.Load(cloud).NextCloud==N+600,"new process sees throttled deadline");
            }else throw new ArgumentException();
        }
        static void Gui(){
            int notificationRequests=0;
            var ui=View(new Settings(),(title,body,sound)=>notificationRequests++);
            try{
                Expect(ui.Ui<TextBlock>("Headline").Text=="备选规格有货","demo visible");
                Expect(ui.Ui<TextBlock>("ModeTag").Text=="离线演示","demo labeled");
                ui.Run.Scenario=0;Wait(ui.Run.Check());
                ui.Run.Scenario=2;Wait(ui.Run.Check());
                Expect(notificationRequests==0 && ui.Ui<Border>("Toast").IsVisible,"demo toast never asks Windows to send");
                ui.Run.Scenario=0;Wait(ui.Run.Check());
                Expect(!ui.Ui<Border>("Toast").IsVisible,"withdraw arrival immediately on empty");
                ui.Run.Scenario=1;Wait(ui.Run.Check());
                Expect(ui.Ui<Border>("Toast").IsVisible,"fallback toast is present");
                ui.Run.Scenario=3;Wait(ui.Run.Check());
                Expect(!ui.Ui<Border>("Toast").IsVisible,"withdraw arrival immediately on throttle");
                ui.Run.Scenario=2;Wait(ui.Run.Check());
                Expect(ui.Ui<Border>("Toast").IsVisible && ui.Ui<TextBlock>("ToastTitle").Text.Contains("首选"),"new winner replaces toast");
                ui.Run.Latest.Expires=Util.Now-1;ui.Page(0);Pump();
                Expect(!ui.Ui<Border>("Toast").IsVisible && ui.Ui<TextBlock>("Headline").Text=="报告已过期","withdraw arrival on expiry");
                ui.Notify("设置提示","仍然有效");
                ui.Run.Scenario=0;Wait(ui.Run.Check());
                Expect(ui.Ui<Border>("Toast").IsVisible && ui.Ui<TextBlock>("ToastTitle").Text=="设置提示","ordinary message survives stock refresh");
                ui.HideToast();
                ui.Page(1);Pump();
                Expect(ui.Ui<StackPanel>("SecondaryPage").Children.Count>0,"history mounted");
                ui.Page(2);Pump();
                Expect(ui.Ui<StackPanel>("SecondaryPage").IsVisible,"alerts mounted");
                ui.Page(3);ui.SelectMode(2);Pump();
                Expect(ui.Ui<StackPanel>("CloudForm").IsVisible && !ui.Ui<Button>("Once").IsEnabled,"form cannot send");
                ui.Save();Expect(ui.Ui<TextBlock>("SetError").Text.Length>0 && ui.Run.Options.Mode==Modes.Demo,"empty config rejected");
                ui.SelectMode(1);
                var f=Path.Combine(TempDir(),"status.json");
                File.WriteAllText(f,Fixture(new[]{Available(3)},new[]{Empty()},Util.Now-1));
                ui.Ui<TextBox>("FileInput").Text=f;ui.Save();Pump();
                Expect(ui.Run.Options.Mode==Modes.Local && !ui.Run.Watching && ui.Run.Latest==null,"save is not activation");
                ui.HideToast();Wait(ui.Run.Check());Pump();
                Expect(ui.Ui<TextBlock>("Headline").Text=="首选规格有货" && ui.Ui<Border>("Toast").IsVisible,"arrival preview");
                ui.HideToast();Wait(ui.Run.Check());
                Expect(!ui.Ui<Border>("Toast").IsVisible,"no duplicate pop-up");
                Expect(notificationRequests==1,"one request at notification boundary");
                Expect(ui.Ui<TextBlock>("Origin").IsVisible,"only current local snapshot has source diagnostics");
                ui.Page(4);Pump();
                Expect(ui.Ui<StackPanel>("SecondaryPage").Children.Count>=5,"guide renders");
            }finally{ui.Window.Close();}
        }
    }
}
