using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Fields=System.Collections.Generic.Dictionary<string,object>;

namespace CapacityWatch {
    internal sealed class Decision {
        public string Code,Hash,Name,Account,Image,Subnet,Resource,Plan,Login,Nsg,ProfileBinding;
        public string Home,Domain,Fault,HomeKey;
        public int DomainCount;
        public int Ram;
        public bool Public;
        public long Expires;
        public Decision(string reason) {Code=reason;}
        public static bool HashText(string s) {return Regex.IsMatch(s??"",@"\A[0-9a-f]{64}\z");}
        static bool Tag(string s) {return Regex.IsMatch(s??"",@"\A[0-9a-f]{12}\z");}
        public static Decision Parse(string line, string nonce, int ram, int steps) {
            var data=JsonInput.Parse<Fields>(line);
            string code=Reports.Str(data,"state");
            if(Reports.Num(data,"version")!=1 || Reports.Str(data,"nonce")!=nonce ||
                !Regex.IsMatch(code??"",@"\A[a-z]{2,20}\z"))throw new InvalidDataException();
            var d=new Decision(code);
            if(code=="ready") {
                d.Home=Reports.Str(data,"home");d.HomeKey=Reports.Str(data,"home_key");
                d.Domain=Reports.Str(data,"domain");d.Fault=Reports.Str(data,"fd");
                d.DomainCount=Reports.Num(data,"domain_count");
                d.ProfileBinding=Reports.Str(data,"profile_binding");
                if(data.Count!=21 || !HashText(d.ProfileBinding) || !(Reports.Get(data,"domain_count") is int) ||
                   !(Reports.Get(data,"policy_version") is int) || Reports.Num(data,"policy_version")!=2 ||
                   Reports.Str(data,"catalog")!=HomeRegions.Catalog || !HomeRegions.Domain(d.Home,d.Domain,true) ||
                   d.HomeKey!=HomeRegions.Key(d.Home) || d.DomainCount!=HomeRegions.Count(d.Home) ||
                   (d.Fault!="" && !Regex.IsMatch(d.Fault??"",@"\AFAULT-DOMAIN-[123]\z")))throw new InvalidDataException();
                d.Hash=Reports.Str(data,"checksum");d.Name=Reports.Str(data,"name");
                d.Account=Reports.Str(data,"tenancy");d.Subnet=Reports.Str(data,"subnet");d.Image=Reports.Str(data,"image");
                d.Plan=Reports.Str(data,"plan");d.Login=Reports.Str(data,"login");d.Nsg=Reports.Str(data,"nsg");
                if(!HashText(d.Plan) || !Tag(d.Login) || (d.Nsg!="" && !Tag(d.Nsg)))throw new InvalidDataException();
                object pub=Reports.Get(data,"public");
                object end=Reports.Get(data,"expires");
                if(!(end is int || end is long))throw new InvalidDataException();
                d.Expires=Convert.ToInt64(end);
                if(ram!=0 || steps!=0 || !HashText(d.Hash) || !Tag(d.Account) || !Tag(d.Image) || !Tag(d.Subnet) ||
                    !Regex.IsMatch(d.Name??"",@"\A[a-zA-Z][a-zA-Z0-9-]{0,39}\z") || !(pub is bool) ||
                    d.Expires<=Util.Now || d.Expires>Util.Now+86400)throw new InvalidDataException();
                d.Public=(bool)pub;
            }else if(code=="accepted") {
                d.Resource=Reports.Str(data,"resource");d.Ram=Reports.Num(data,"ram");
                if(data.Count!=5 || steps!=2 || (ram!=2 && ram!=6) || d.Ram!=ram || !Tag(d.Resource))throw new InvalidDataException();
            }else if(steps!=0)return new Decision("unknown");
            else if(code=="changed" && ram==0)throw new InvalidDataException();
            return d;
        }
        public bool Matches(Settings c) {
            return c!=null && Home==c.Region && Domain==c.Domain && Fault==c.Fault &&
                HomeRegions.Domain(Home,Domain,true) && HomeKey==HomeRegions.Key(Home) && DomainCount==HomeRegions.Count(Home);
        }
        public string Summary() {
            return L.S("已核主区域  ","Verified home  ")+Home+"  ·  "+HomeKey+"\n"+Domain+"  ·  "+
                (Fault==""?L.S("不限定故障域","Any fault domain"):Fault)+"\n"+
                Name+L.T("  ·  租户 ")+Account+L.T("  ·  子网 ")+Subnet+L.T("  ·  镜像 ")+Image+
                L.T("\nSSH 公钥摘要 ")+Login+"  ·  "+(Nsg==""?L.T("不附加 NSG"):"NSG "+Nsg)+"  ·  "+(Public?L.T("分配临时公网 IPv4"):L.T("只使用私网地址"))+L.T("  ·  有效至 ")+Util.At(Expires,"MM-dd HH:mm:ss")+L.T("（本机时间）");
        }
    }

    internal sealed class LaunchGate {
        public Decision Review {get;private set;}
        public bool Enabled {get;private set;}
        public string Binding {get;private set;}
        public long Since {get;private set;}
        public static bool Supported(Settings c) {
            return c!=null && c.Primary!=null && c.Secondary!=null && c.Mode==Modes.Cloud &&
                HomeRegions.Domain(c.Region,c.Domain,true) &&
                c.Primary.Key()=="VM.Standard.A1.Flex|1|6" && c.Secondary.Key()=="VM.Standard.A1.Flex|1|2";
        }
        static string Bind(Settings c,string path,string pin) {
            return Util.Digest(Util.Json().Serialize(new {settings=c,permit=path,pin=pin}));
        }
        public void Reset() {Enabled=false;Review=null;Binding=null;Since=0;}
        public void SetReview(Settings c,string path,string pin,Decision d) {
            Reset();
            if(!Supported(c) || d==null || d.Code!="ready" || !d.Matches(c) || d.Expires<=Util.Now || !Decision.HashText(d.Hash)
                || !Decision.HashText(d.ProfileBinding) || !Decision.HashText(pin) || String.IsNullOrEmpty(path))return;
            Review=d;Binding=Bind(c,path,pin);Since=Util.Now;
        }
        public bool Valid(Settings c,string path,string pin,long now) {
            return Review!=null && Since<=now && now<Review.Expires && Supported(c) && Review.Matches(c) && Binding==Bind(c,path,pin);
        }
        public bool Enable(Settings c,string path,string pin,bool consent,bool finalConfirmation) {
            if(Enabled || !consent || !finalConfirmation || !Valid(c,path,pin,Util.Now))return false;
            Since=Util.Now;Enabled=true;return true;
        }
        public int Candidate(Settings c,string path,string pin,Sample s,bool watching,long now) {
            if(!watching || !Enabled || !Valid(c,path,pin,now) || s==null || s.Problem!=Issue.None ||
               s.IsExpired(now) || s.Checked<Since || s.Checked>now || s.Report<Since || s.Report>now ||
               s.Received<s.Checked || s.Received>now || now-s.Report>60 ||
               s.Region!=c.Region || !Decision.HashText(s.Id))return 0;
            return Preferred(s);
        }
        internal static int Preferred(Sample s) {
            if(s==null || s.Problem!=Issue.None || !Known(s.A) || !Known(s.B))return 0;
            if(s.A.Status==Capacity.Available && s.A.Count>0)return 6;
            if(s.A.Status==Capacity.Empty && s.A.Count==0 && s.B.Status==Capacity.Available && s.B.Count>0)return 2;
            return 0;
        }
        static bool Known(Reading row) {
            return row!=null && ((row.Status==Capacity.Available && row.Count>0) ||
                (row.Status==Capacity.Empty && row.Count==0));
        }
    }

    internal static class OrderBridge {
        static void Line(Stream input,string message) {
            byte[] bytes=Encoding.UTF8.GetBytes(message+"\n");
            if(bytes.Length>8192)throw new InvalidDataException();
            input.Write(bytes,0,bytes.Length);input.Flush();
        }
        static async Task<string> ReadLine(StreamReader input) {
            var b=new char[1];var result=new StringBuilder();
            while(result.Length<2048) {
                if(await input.ReadAsync(b,0,1).ConfigureAwait(false)==0)break;
                if(b[0]=='\n')return result.ToString().TrimEnd('\r');
                result.Append(b[0]);
            }
            throw new InvalidDataException();
        }
        public static bool Held(string root) {
            try {
                var p=Path.Combine(root,"once");
                return File.Exists(p) || Directory.Exists(p) && Directory.EnumerateFileSystemEntries(p).Any();
            }catch{return true;}
        }
        public static Decision Invoke(Settings c,string path,string pin,string checksum,string profileBinding,int ram,string trigger,
                                      long expires,CancellationToken stop) {
            bool submit=ram!=0;
            if(stop.IsCancellationRequested)return new Decision("cancelled");
            // The order and review pin must never be forwarded to a user-selected interpreter.
            if(c==null || !Portable.Matches(c.Python))return new Decision("dependency");
            if(!LaunchGate.Supported(c) || c.Validate()!=null || !Decision.HashText(pin) || !Util.LocalPath(path) ||
               !path.EndsWith(".ocw",StringComparison.OrdinalIgnoreCase))return new Decision("configuration");
            if(submit && (ram!=2 && ram!=6 || !Decision.HashText(checksum) || !Decision.HashText(profileBinding) ||
                          !Decision.HashText(trigger) || expires<=Util.Now))
                return new Decision("invalid");
            string nonce=Guid.NewGuid().ToString("N");
            string dir=AppDomain.CurrentDomain.BaseDirectory;
            var files=new List<FileStream>();
            int steps=0;
            try {
                foreach(string name in new[]{"grant.py","readiness.py","probe.py","one_shot.py","home_regions.tsv"}) {
                    var src=Path.Combine(dir,"bridge",name);
                    if(!Util.LocalPath(src))return new Decision("dependency");
                    var f=new FileStream(src,FileMode.Open,FileAccess.Read,FileShare.Read);
                    files.Add(f);
                    var embedded=Sources.Resource(name=="home_regions.tsv"?"home-regions":name);
                    if(embedded.Length!=f.Length)return new Decision("dependency");
                    using(var content=new MemoryStream()){
                        f.CopyTo(content);
                        if(!embedded.SequenceEqual(content.ToArray()))return new Decision("dependency");
                    }
                }
                // Prevent replacement between signature checks in the same transaction.
                files.Add(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read));
                string payload=Util.Json().Serialize(new {version=1,nonce=nonce,region=c.Region,domain=c.Domain,
                    profile=c.Profile,fd=c.Fault,targets=c.Targets(),permit=path,pin=pin,
                    operation=submit?"attempt":"preflight",confirmed=checksum,profile_binding=profileBinding,trigger=trigger,ram=ram});
                using(var runtime=Portable.For(c))
                using(var p=new Process()) {
                    p.StartInfo=Sources.IsolatedPython(c,dir,Path.Combine(dir,"bridge","one_shot.py"));
                    if(stop.IsCancellationRequested)return new Decision("cancelled");
                    p.Start();
                    try {
                        var errors=Sources.Drain(p.StandardError,0);
                        var started=Stopwatch.StartNew();
                        using(var input=p.StandardInput.BaseStream) {
                            Line(input,payload);
                            while(true) {
                                var next=ReadLine(p.StandardOutput);
                                while(!next.Wait(60)) {
                                    if(stop.IsCancellationRequested || started.ElapsedMilliseconds>=130000)
                                        return new Decision(steps>0?"unknown":stop.IsCancellationRequested?"cancelled":"timeout");
                                }
                                var value=next.Result;
                                if(value.StartsWith("READY ",StringComparison.Ordinal)) {
                                    int phase=steps+1;
                                    var expect=nonce+":"+phase+":"+checksum+":"+ram;
                                    if(!submit || phase>2 || value!="READY "+expect || expires<=Util.Now ||
                                       stop.IsCancellationRequested || started.ElapsedMilliseconds>=120000)
                                        return new Decision(steps>0?"unknown":"cancelled");
                                    steps=phase;
                                    Line(input,"CONTINUE "+expect);
                                    continue;
                                }
                                if(!p.WaitForExit(3000) || p.ExitCode!=0 || !errors.Wait(500))throw new InvalidDataException();
                                return Decision.Parse(value,nonce,ram,steps);
                            }
                        }
                    }finally {
                        if(!p.HasExited){p.Kill();p.WaitForExit(2000);}
                    }
                }
            }catch{return new Decision(steps>0?"unknown":"unverified");}
            finally{foreach(var f in files)f.Dispose();}
        }
    }
}
