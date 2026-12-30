using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text;

namespace CapacityWatch {
    internal sealed class Book {
        public int Version {get;set;}
        public string ScopeKey {get;set;}
        public string LatestId {get;set;}
        public long LatestReport {get;set;}
        public long LatestGood {get;set;}
        public long NextCloud {get;set;}
        public int Failures {get;set;}
        // 0 = normal, 1 = require an observation, 2 = observation saved, wait for a distinct clean pair.
        public int Recovery {get;set;}
        public bool OpenRead {get;set;}
        public List<long> Pulses {get;set;}
        public int Winner {get;set;}
        public string CurrentRegion {get;set;}
        public List<Sample> Rows {get;set;}
        public Book(){ Version=1; Rows=new List<Sample>(); Pulses=new List<long>(); LatestId=""; CurrentRegion=""; }
        public bool Valid(string key) {
            // Legacy clients reject v2. Never let a v1 writer silently erase an in-flight
            // reservation, recovery hold or compact direct history.
            return (Version==2 || (Version==1 && Recovery==0 && !OpenRead && Pulses!=null && Pulses.Count==0)) &&
                ScopeKey==key && Rows!=null && Rows.Count<=180 &&
                Recovery>=0 && Recovery<=2 && Observations.Valid(Pulses) &&
                Winner>=0 && Winner<=2 && LatestId!=null && LatestId.Length<=64 &&
                NextCloud>=0 && NextCloud<=253402214400L && Failures>=0 && Failures<=10 &&
                LatestReport>=LatestGood && LatestGood>=0 && LatestReport<=253402214400L &&
                (CurrentRegion=="" || Util.Region(CurrentRegion)) && Rows.TrueForAll(x=>x!=null &&
                x.A!=null && x.B!=null && x.Alert>=0 && x.Alert<=2 && x.Id!=null &&
                Enum.IsDefined(typeof(Issue),x.Problem) && Enum.IsDefined(typeof(Capacity),x.A.Status) &&
                Enum.IsDefined(typeof(Capacity),x.B.Status) && (x.Region=="" || Util.Region(x.Region)));
        }
        public static bool MustPause(Issue i) {
            return i==Issue.Auth || i==Issue.Forbidden || i==Issue.Configuration ||
                   i==Issue.Dependency || i==Issue.Scope || i==Issue.Protocol || i==Issue.Disk || i==Issue.Clock;
        }
        public void Reserve(long now,int interval) {
            if(now<NextCloud)throw new InvalidOperationException();
            NextCloud=now+interval;
        }
        // Mark the read on disk before starting the worker. Cancellation, loss of power,
        // or an older book ending on an error all require a new observation-only round.
        internal void BeginCloud(long now,int interval) {
            Reserve(now,interval);
            if(OpenRead || Failures>0 || (Rows.Count>0 && (Version!=2 || Rows[0].Problem!=Issue.None)))
                Recovery=1;
            OpenRead=true;Version=2;
        }
        internal bool FinishCloud(Sample next,long now,int interval,Sample previous) {
            if(!OpenRead)throw new InvalidOperationException();
            bool added=Rows.Count!=0 && ReferenceEquals(next,Rows[0]) && !ReferenceEquals(next,previous);
            var outcome=Observations.Of(next,added && !next.IsExpired(now),false);
            if(next.Problem==Issue.Clock && Pulses.Count!=0 && now<=Observations.At(Pulses.Last())) {
                // Preserve the previous durable watermark. Never manufacture an earlier observation.
                Recovery=1;Delay(next,now,interval);return false;
            }
            Observations.Append(Pulses,now,interval,outcome);
            Delay(next,now,interval);
            OpenRead=false;
            if(!Observations.KnownPair(outcome)){Recovery=1;return false;}
            if(Recovery==1){Recovery=2;return false;}
            Recovery=0;
            return true;
        }
        public void Delay(Sample s,long now,int seconds) {
            if(s.Problem==Issue.None || MustPause(s.Problem)) {
                Failures=0;
                NextCloud=Math.Max(NextCloud,now+seconds);
            }else{
                Failures=Math.Min(Failures+1,10);
                long wait=Math.Min(Math.Max(1800,seconds),seconds*(1L<<Failures));
                NextCloud=Math.Max(Math.Max(NextCloud,s.RetryAfter),now+wait);
            }
        }
        public Sample Accept(Sample input,long now,bool alerts,bool local) {
            Sample s=input.Display(now);
            s.Alert=0;
            if(s.Region!="" && CurrentRegion!="" && s.Region!=CurrentRegion)
                s=Sample.Bad(Issue.Scope,now,s.Region);
            // A valid expired observation still advances the seen watermark (never LatestGood).
            bool stale=s.Problem==Issue.Stale && s.Report>0 && !String.IsNullOrEmpty(s.Id);
            if((s.Problem==Issue.None || s.Problem==Issue.Partial || stale) && ScopeKey!="demo") {
                if(s.Report<LatestReport)s=Sample.Bad(Issue.Older,now,s.Region);
                else if(s.Report==LatestReport && LatestReport>0) {
                    var prior=Rows.FirstOrDefault(r=>r.Id==LatestId && r.Report==LatestReport);
                    if(s.Id!=LatestId || prior==null || !SameLifetime(s,prior))
                        s=Sample.Bad(Issue.Protocol,now,s.Region);
                    else if(Same(s,prior))return s;
                    // Persist the transition into expiry exactly once. A previously expired
                    // observation never becomes a live row again, even after a restart.
                    else if(!stale)s=Sample.Bad(Issue.Protocol,now,s.Region);
                }else if(s.Id==LatestId || Rows.Any(r=>r.Id==s.Id && s.Id.Length>0)){
                    s=Sample.Bad(Issue.Protocol,now,s.Region);
                }else{
                    LatestId=s.Id; LatestReport=s.Report;CurrentRegion=s.Region;
                }
            }
            if(s.Problem==Issue.None) {
                LatestGood=s.Report;
                int next=s.Winner();
                if(next!=0 && Winner!=next && alerts)s.Alert=next;
                if(s.Negative() || next!=0)Winner=next;
            }
            if(local && Rows.Count!=0 && s.Problem!=Issue.None) {
                Sample last=Rows[0];
                if(last.Problem==s.Problem && last.Id==s.Id &&
                   (s.Id!="" || s.Report==last.Report))return s;
            }
            Rows.Insert(0,s);
            if(Rows.Count>180)Rows.RemoveRange(180,Rows.Count-180);
            return s;
        }
        static bool SameLifetime(Sample a,Sample b) {
            return a.Region==b.Region && a.Checked==b.Checked && a.Period==b.Period && a.Expires==b.Expires;
        }
        static bool Same(Sample a,Sample b) {
            return a.A.Status==b.A.Status && a.B.Status==b.B.Status && a.A.Count==b.A.Count &&
                a.B.Count==b.B.Count && a.Problem==b.Problem;
        }
        public static Book Demo(long now) {
            var b=new Book{ScopeKey="demo"};
            int[] timeline={0,0,0,4,0,0,0,0,0,0,0,3,0,0,0,1,1,0,0,0,0,0,0,0,4,0,0,0,0,0,0,0,0,0,0,1};
            for(int i=0;i<timeline.Length;i++) {
                long t=now-(timeline.Length-i-1)*30;
                b.Accept(Reports.Demo(timeline[i],t),t,true,false);
            }
            return b;
        }
    }
    internal sealed class LocalStore {
        public readonly string DirectoryPath;
        public LocalStore(string dir) {DirectoryPath=dir;Directory.CreateDirectory(dir);}
        public FileStream Lease() {
            return new FileStream(Path.Combine(DirectoryPath,"window.lck"),FileMode.OpenOrCreate,
                                  FileAccess.ReadWrite,FileShare.None);
        }
        static void Atomic(string file, string raw) {
            // Preserve the same-volume replace without appending a GUID to an already long path.
            string tmp=Path.Combine(Path.GetDirectoryName(file),"ocw-"+Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try {
                byte[] bytes=Encoding.UTF8.GetBytes(raw);
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    created=true;
                    f.Write(bytes,0,bytes.Length);
                    f.Flush(true);
                }
                if(File.Exists(file))File.Replace(tmp,file,null);
                else File.Move(tmp,file);
                created=false;
            }finally { if(created && File.Exists(tmp))File.Delete(tmp); }
        }
        public void SaveSettings(Settings c) {
            Atomic(Path.Combine(DirectoryPath,"preferences.json"),Util.Json().Serialize(c));
        }
        internal void Remember(string name,string value) {
            if(name!="language.txt" && name!="welcome.txt" && name!="regions.json")throw new ArgumentException();
            Atomic(Path.Combine(DirectoryPath,name),value);
        }
        public Settings SettingsOrDemo() {
            string file=Path.Combine(DirectoryPath,"preferences.json");
            if(!File.Exists(file))return new Settings();
            var s=JsonInput.Parse<Settings>(Util.ReadSmall(file,8192));
            if(s==null || (s.Mode!=Modes.Demo && s.Mode!=Modes.Local && s.Mode!=Modes.Cloud)
                || s.Primary==null || s.Secondary==null) throw new InvalidDataException();
            return s;
        }
        string FileFor(Settings c) {return Path.Combine(DirectoryPath,"history-"+c.Scope()+".json");}
        public Book Load(Settings c) {
            if(c.Mode==Modes.Demo)return Book.Demo(Util.Now);
            string f=FileFor(c);
            if(!File.Exists(f))return new Book{ScopeKey=c.Scope()};
            FieldsEnvelope stored=JsonInput.Parse<FieldsEnvelope>(Util.ReadSmall(f,1048576));
            if(stored==null || stored.Payload==null || stored.Checksum!=Util.Digest(stored.Payload))
                throw new InvalidDataException();
            var b=JsonInput.Parse<Book>(stored.Payload);
            if(b==null || !b.Valid(c.Scope()))throw new InvalidDataException();
            return b;
        }
        public void Save(Settings c,Book b) {
            if(c.Mode==Modes.Demo)return;
            if(!b.Valid(c.Scope()))throw new InvalidDataException();
            string raw=Util.Json().Serialize(b);
            var env=new FieldsEnvelope{Payload=raw,Checksum=Util.Digest(raw)};
            var bytes=Util.Json().Serialize(env);
            if(Encoding.UTF8.GetByteCount(bytes)>1048576)throw new InvalidDataException();
            Atomic(FileFor(c),bytes);
        }
        public sealed class FieldsEnvelope {
            public string Payload{get;set;}
            public string Checksum{get;set;}
        }
    }
}
