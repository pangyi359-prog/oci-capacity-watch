using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CapacityWatch {
    internal static class Sources {
        public const int TimeoutMs=40000;
        public static byte[] Resource(string name) {
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using(var m=new MemoryStream()){
                if(s==null)throw new FileNotFoundException();
                s.CopyTo(m);return m.ToArray();
            }
        }
        public static Sample Read(Settings c,int demo,CancellationToken token) {
            if(token.IsCancellationRequested)return Sample.Bad(Issue.Cancelled,Util.Now);
            if(c.Mode==Modes.Demo)return Reports.Demo(demo,Util.Now);
            if(c.Mode==Modes.Local) {
                try {
                    if(!Util.LocalPath(c.LocalFile) || !c.LocalFile.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
                        return Sample.Bad(Issue.Missing,Util.Now);
                    string text=Util.ReadSmall(c.LocalFile,1048576);
                    return Reports.Local(text,Util.Now);
                }catch(InvalidDataException){return Sample.Bad(Issue.Invalid,Util.Now);}
                catch {return Sample.Bad(Issue.Missing,Util.Now);}
            }
            if(c.Mode!=Modes.Cloud || c.Validate()!=null)return Sample.Bad(Issue.Configuration,Util.Now);
            try {return Direct(c,token);}
            catch {return Sample.Bad(Issue.Dependency,Util.Now,c.Region);}
        }
        public static string Request(Settings c,string nonce) {
            return Util.Json().Serialize(new {version=1,nonce=nonce,region=c.Region,domain=c.Domain,
                profile=c.Profile,fd=c.Fault,targets=c.Targets()});
        }
        internal static ProcessStartInfo IsolatedPython(Settings c,string dir,string probe) {
            var info=new ProcessStartInfo(c.Python,"-I -B -X utf8 \""+probe+"\"") {
                CreateNoWindow=true,UseShellExecute=false,WorkingDirectory=dir,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)
            };
            info.EnvironmentVariables.Clear();
            foreach(string key in new[]{"SystemRoot","WINDIR","TEMP","TMP","USERPROFILE","LOCALAPPDATA","APPDATA","PROGRAMDATA","PROGRAMFILES"})
                if(Environment.GetEnvironmentVariable(key)!=null)info.EnvironmentVariables[key]=Environment.GetEnvironmentVariable(key);
            info.EnvironmentVariables["PATH"]=Environment.SystemDirectory;
            if(Portable.Matches(c.Python)) {
                if(!Portable.HasSystemRuntime(Environment.SystemDirectory))throw new InvalidDataException();
                info.WorkingDirectory=Portable.DirectoryName;
            }
            info.EnvironmentVariables["LOCALAPPDATA"]=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            info.EnvironmentVariables["OCI_HEADER_PARSING_ERROR_MAX_RETRIES"]="0";
            return info;
        }
        static Sample Direct(Settings c,CancellationToken token) {
            string dir=AppDomain.CurrentDomain.BaseDirectory;
            string probe=Path.Combine(dir,"bridge","probe.py");
            string nonce=Guid.NewGuid().ToString("N");
            long start=Util.Now;
            if(!Util.LocalPath(probe))return Sample.Bad(Issue.Dependency,start,c.Region);
            // Keep a read lease on the distributed bridge while Python runs.
            using(var runtime=Portable.For(c))
            using(var file=new FileStream(probe,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var p=new Process()) {
                var expected=Resource("probe.py");
                if(file.Length!=expected.Length)return Sample.Bad(Issue.Dependency,start,c.Region);
                using(var buf=new MemoryStream()) {
                    file.CopyTo(buf);
                    if(!expected.SequenceEqual(buf.ToArray()))return Sample.Bad(Issue.Dependency,start,c.Region);
                }
                p.StartInfo=IsolatedPython(c,dir,probe);
                if(token.IsCancellationRequested)return Sample.Bad(Issue.Cancelled,start);
                p.Start();
                try {
                    var output=Drain(p.StandardOutput,32768);
                    var errors=Drain(p.StandardError,0);
                    byte[] bytes=Encoding.UTF8.GetBytes(Request(c,nonce));
                    var sw=Stopwatch.StartNew();
                    // Send only the UTF-8 payload, independent of the Windows console code page.
                    using(var input=p.StandardInput.BaseStream)input.Write(bytes,0,bytes.Length);
                    while(!p.WaitForExit(100)) {
                        if(token.IsCancellationRequested || sw.ElapsedMilliseconds>=TimeoutMs)
                            return Sample.Bad(token.IsCancellationRequested ? Issue.Cancelled:Issue.Timeout,Util.Now,c.Region);
                    }
                    if(token.IsCancellationRequested)return Sample.Bad(Issue.Cancelled,Util.Now);
                    if(!Task.WaitAll(new Task[]{output,errors},1500) || p.ExitCode!=0 || output.Result==null)
                        return Sample.Bad(Issue.Protocol,Util.Now,c.Region);
                    return Reports.Bridge(output.Result,c,start,Util.Now,nonce);
                } finally {
                    if(!p.HasExited) {p.Kill();p.WaitForExit(2000);}
                }
            }
        }
        internal static async Task<string> Drain(StreamReader source,int limit) {
            char[] buf=new char[2048];
            var sb=new StringBuilder();
            int n;bool tooLarge=false;
            while((n=await source.ReadAsync(buf,0,buf.Length).ConfigureAwait(false))>0) {
                if(!tooLarge && sb.Length+n<=limit)sb.Append(buf,0,n);else tooLarge=true;
            }
            return tooLarge ? null:sb.ToString();
        }
    }

    // All state mutation happens on the dispatcher thread. A cancelled run cannot publish later.
    internal sealed class Session {
        readonly RequestClock pacing=new RequestClock();
        readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
        readonly LocalStore store;
        readonly Func<Settings,int,CancellationToken,Sample> read;
        public Settings Options {get;private set;}
        public Book History {get;private set;}
        public Sample Latest {get;private set;}
        public bool Watching {get;private set;}
        public bool Pending {get;private set;}
        public long Due {get;private set;}
        public long Started {get;private set;}
        public bool WriteBlocked {get;private set;}
        public int Scenario=1;
        public event Action Changed=delegate {};
        public event Action Stopped=delegate {};
        public event Action<Sample> Alerted=delegate {};
        public event Action<Sample> Observed=delegate {};
        CancellationTokenSource running;
        int generation;

        public Session(LocalStore store,Settings c,Func<Settings,int,CancellationToken,Sample> reader=null) {
            this.store=store; read=reader??Sources.Read;
            Apply(c);
        }
        public void Apply(Settings c) {
            if(Pending)throw new InvalidOperationException();
            Stop();
            Options=c.Clone(); Options.Mode=c.Mode;
            WriteBlocked=false;Latest=null;Due=0;
            try {
                History=store.Load(Options);
                if(c.Mode==Modes.Demo) {Latest=History.Rows[0];Scenario=1;}
            }catch {
                History=new Book{ScopeKey=c.Scope()};BlockDisk();
            }
            Changed();
        }
        void BlockDisk() {
            WriteBlocked=true;
            Latest=Sample.Bad(Issue.Disk,Util.Now);
            Stop();
        }
        public void Stop() {
            generation++;Watching=false;Due=0;
            if(running!=null)running.Cancel();
            Stopped();
        }
        public void SetWatching(bool value) {
            if(!value){Stop();Changed();return;}
            if(WriteBlocked || Pending)return;
            Watching=true; Due=Options.Mode==Modes.Cloud?History.NextCloud:0;
            Changed();
        }
        internal long NextRead(long now) {
            return Options.Mode==Modes.Cloud?pacing.Earliest(History,now):0;
        }
        public bool Cooling(long now) {return NextRead(now)>now;}
        public int Cadence() {return Options.Mode==Modes.Cloud ? Options.Interval:Options.Mode==Modes.Local ? 10 : 30;}
        public async Task Check(bool allowAlerts=true) {
            if(Pending || WriteBlocked || Cooling(Util.Now))return;
            var c=Options.Clone();long start=Util.Now;
            // A shared region tile can limit alerts, never grant them.
            c.Alerts=c.Alerts && allowAlerts;
            if(c.Mode==Modes.Cloud && c.Validate()!=null) {
                Latest=Sample.Bad(Issue.Configuration,start);Stop();Changed();return;
            }
            if(c.Mode==Modes.Cloud) {
                try {History.BeginCloud(start,c.Interval);store.Save(c,History);pacing.Remember(History,start);}
                catch { BlockDisk();Changed();return; }
            }
            var timer=Stopwatch.StartNew();
            Pending=true;Started=start;int epoch=++generation;
            running=new CancellationTokenSource();
            var cancel=running.Token;int demo=Scenario;
            Changed();
            Sample received;
            try {received=await Task.Run(()=>read(c,demo,cancel)).ConfigureAwait(false);}
            catch {received=Sample.Bad(Issue.Service,Util.Now);}
            await ui.InvokeAsync(()=>Complete(c,epoch,cancel,received,timer));
        }
        void Complete(Settings c,int epoch,CancellationToken cancel,Sample received,Stopwatch timer) {
            ui.VerifyAccess();
            Pending=false;running.Dispose();running=null;
            if(epoch!=generation || cancel.IsCancellationRequested){Changed();return;}
            long now=Util.Now;
            bool freshPair=false;
            try {
                if(c.Mode==Modes.Cloud && RequestClock.Skewed(Started,now,timer.Elapsed.TotalSeconds))
                    received=Sample.Bad(Issue.Clock,now,c.Region);
                var oldFirst=History.Rows.FirstOrDefault();
                var next=History.Accept(received,now,c.Alerts,c.Mode==Modes.Local);
                if(c.Mode==Modes.Cloud)freshPair=History.FinishCloud(next,now,c.Interval,oldFirst);
                if(c.Mode!=Modes.Local || oldFirst!=History.Rows.FirstOrDefault())store.Save(c,History);
                if(c.Mode==Modes.Cloud)pacing.Remember(History,now);
                Latest=next;
                if(c.Mode==Modes.Cloud && Book.MustPause(next.Problem))Stop();
                Due=Watching ? (c.Mode==Modes.Cloud ? History.NextCloud:now+Cadence()) : 0;
            }catch {BlockDisk();}
            Changed();
            if(!WriteBlocked && Latest.Alert!=0 && !Latest.IsExpired(Util.Now))Alerted(Latest);
            if(freshPair && !WriteBlocked && Watching && c.Mode==Modes.Cloud && epoch==generation &&
               Latest.Problem==Issue.None && History.Rows.Count>0 && ReferenceEquals(Latest,History.Rows[0]) &&
               !Latest.IsExpired(Util.Now))Observed(Latest);
        }
    }
}
