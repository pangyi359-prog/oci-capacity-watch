using System;
using System.Collections;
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
    // A diagnostic result cannot represent a capacity sample or a signed review.
    internal sealed class Discovery {
        public const int Lifetime=300;
        static readonly string[] errors={"configuration","dependency","auth","scope","forbidden","timeout",
            "throttle","connection","incomplete","service","invalid"};
        static readonly string[] plans={"fields","term","classic","classic_term","mismatch","payment","unsupported","count"};
        public string Status,Home,Billing,Quota;
        public string HomeRegion="";
        public string[] Subscribed=new string[0];
        public int Cores=-1,Memory=-1;
        public string[] Domains=new string[0];
        public Discovery(string status){Status=status;}

        public static string Validate(Settings c,bool extended) {
            if(c.Mode!=Modes.Cloud)return L.T("请切换至 OCI 直连。");
            if(!Util.LocalPath(c.Python) || !String.Equals(Path.GetFileName(c.Python),"python.exe",StringComparison.OrdinalIgnoreCase))
                return L.S("请使用内置环境，或选择可信的 Python 3.12 x64。","Choose the bundled runtime or a trusted Python 3.12 x64 interpreter.");
            if(!Regex.IsMatch(c.Profile??"",@"\A[a-zA-Z0-9_.-]{1,64}\z"))return L.T("请填写本机 OCI 配置名称。");
            if(!Util.Region(c.Region))return L.T("请填写配置所用的区域，例如 ap-osaka-1。");
            return null;
        }
        static void Need(bool value){if(!value)throw new InvalidDataException();}
        static string Kind(bool extended){return extended?"home":"domains";}
        public static string Query(Settings c,bool extended,string nonce) {
            return Util.Json().Serialize(new {version=1,kind=Kind(extended),nonce=nonce,region=c.Region,profile=c.Profile});
        }
        public static Discovery Parse(string line,Settings c,bool extended,string nonce) {
            try {
                Need(!String.IsNullOrEmpty(line) && line.Length<=4096 && Regex.IsMatch(nonce??"",@"\A[0-9a-f]{32}\z"));
                var d=JsonInput.Parse<Fields>(line);
                Need(Reports.Num(d,"version")==1 && Reports.Str(d,"nonce")==nonce && Reports.Str(d,"region")==c.Region &&
                     Util.Region(c.Region) && Reports.Str(d,"kind")==Kind(extended));
                string status=Reports.Str(d,"status");
                if(status!="read"){
                    Need(d.Count==5 && errors.Contains(status));
                    return new Discovery(status);
                }
                var list=Reports.Get(d,"domains") as IList;
                Need(d.Count==(extended?13:11) && list!=null && list.Count>=1 && list.Count<=16);
                var domains=list.Cast<string>().ToArray();
                Need(domains.All(x=>HomeRegions.Domain(c.Region,x,false)) &&
                     domains.Distinct(StringComparer.OrdinalIgnoreCase).Count()==list.Count);
                string home=Reports.Str(d,"home"), billing=Reports.Str(d,"subscription"), quota=Reports.Str(d,"quota");
                Need(Reports.Get(d,"cores") is int && Reports.Get(d,"memory") is int);
                int n=Reports.Num(d,"cores"), m=Reports.Num(d,"memory");
                string region="";string[] subscribed=new string[0];
                if(!extended)Need(home=="skip");
                else {
                    region=Reports.Str(d,"home_region");
                    var names=Reports.Get(d,"subscribed") as IList;
                    Need(names!=null && names.Count<=64);
                    subscribed=names.Cast<string>().ToArray();
                    if(errors.Contains(home))Need(region=="" && subscribed.Length==0);
                    else {
                        Need(Util.Region(region) && subscribed.All(Util.Region) &&
                             subscribed.Distinct().Count()==subscribed.Length && subscribed.Contains(region) &&
                             subscribed.Contains(c.Region));
                        if(home=="outside")Need(region!=c.Region);
                        else if(home=="monitor")Need(region==c.Region && !HomeRegions.EligibleRegion(region));
                        else Need(home=="match" && region==c.Region && HomeRegions.Complete(region,domains));
                    }
                }
                if(home!="match")Need(billing=="skip" && quota=="skip");
                else {
                    Need(plans.Contains(billing) || errors.Contains(billing));
                    if(errors.Contains(billing) && billing!="forbidden")Need(quota=="skip");
                    else Need(quota=="measured" || quota=="used" || errors.Contains(quota));
                }
                Need((quota=="measured" || quota=="used")?(n>=0 && m>=0):(n==-1 && m==-1));
                return new Discovery(status){Domains=domains,Home=home,HomeRegion=region,Subscribed=subscribed,
                    Billing=billing,Quota=quota,Cores=n,Memory=m};
            }catch{return new Discovery("invalid");}
        }
        public static string Reason(string code) {
            switch(code) {
                case "dependency":return L.T("SDK 或程序文件不匹配。请使用完整解压包和专用环境。");
                case "configuration":return L.T("未能读取配置。请核对配置名、密钥路径和文件权限。");
                case "auth":return L.T("身份验证失败。请检查本机系统时间和 API 配置。");
                case "forbidden":return L.T("没有读取权限。请向管理员核实，不要授予写权限。");
                case "scope":return L.T("区域、身份或资源范围不符，无法确认。");
                case "timeout":return L.T("读取超时。请稍后再试。");
                case "throttle":return L.T("OCI 已限流。暂停查询，稍后手动重试。");
                case "connection":return L.T("连接失败。请检查网络或选择本地报告。");
                case "service":return L.T("服务暂时不可用。请稍后再试。");
                case "cancelled":return L.T("本次读取已取消。");
                case "skip":return L.T("未检查");
                case "match":return L.S("与当前配置一致，仍需独立核价","Matches this profile. Separate cost review required.");
                case "outside":return L.S("当前区域仅可监控，请另选主区域配置","Monitoring only here. Select a profile in the home region.");
                case "monitor":return L.S("该区域仅可监控，不支持免费自动创建","Monitoring only. Automatic free provisioning is unavailable here.");
                case "fields":return L.T("订阅字段齐全，仍需核价");
                case "term":return L.T("有效期未通过核验");
                case "classic":return L.T("缺少经典订阅确认");
                case "classic_term":return L.T("订阅类型及有效期均未确认");
                case "unsupported":return L.T("订阅版本、服务或状态不符合要求");
                case "count":return L.T("无法确认唯一归属与分配记录");
                case "mismatch":return L.T("归属与分配记录不匹配");
                case "payment":return L.T("当前订阅计费类型不受支持");
                case "invalid":return L.T("无法验证检查结果，请核对程序版本和文件。");
                default:return L.T("只读证据不完整，无法确认。");
            }
        }
        public string QuotaLabel() {
            if(Quota!="used" && Quota!="measured")return Reason(Quota);
            string available=L.T("剩余 ")+Cores+L.T(" 核 / ")+Memory+" GB";
            return available+(Quota=="used"?L.T(" · 已有用量"):Cores<1 || Memory<2?L.T(" · 两档均不足"):Memory<6?L.T(" · 仅够备选"):L.T(" · 两档均够"));
        }

        public static Discovery Run(Settings c,bool extended,CancellationToken token) {
            if(token.IsCancellationRequested)return new Discovery("cancelled");
            if(Validate(c,extended)!=null)return new Discovery("configuration");
            string dir=AppDomain.CurrentDomain.BaseDirectory, nonce=Guid.NewGuid().ToString("N");
            string script=Path.Combine(dir,"bridge","diagnose.py");
            var leases=new List<FileStream>();
            try {
                foreach(string name in new[]{"diagnose.py","probe.py","grant.py","readiness.py","home_regions.tsv"}) {
                    string path=Path.Combine(dir,"bridge",name);
                    if(!Util.LocalPath(path))return new Discovery("dependency");
                    var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                    leases.Add(fs);
                    byte[] target=Sources.Resource(name=="home_regions.tsv"?"home-regions":name);
                    if(fs.Length!=target.Length)return new Discovery("dependency");
                    using(var temp=new MemoryStream()){
                        fs.CopyTo(temp);
                        if(!target.SequenceEqual(temp.ToArray()))return new Discovery("dependency");
                    }
                }
                using(var runtime=Portable.For(c))
                using(var p=new Process()){
                    p.StartInfo=Sources.IsolatedPython(c,dir,script);
                    if(token.IsCancellationRequested)return new Discovery("cancelled");
                    p.Start();
                    try {
                        var timer=Stopwatch.StartNew();
                        var output=Sources.Drain(p.StandardOutput,4096);
                        var errors=Sources.Drain(p.StandardError,0);
                        byte[] payload=Encoding.UTF8.GetBytes(Query(c,extended,nonce));
                        using(var stream=p.StandardInput.BaseStream)stream.Write(payload,0,payload.Length);
                        while(!p.WaitForExit(100)) {
                            if(token.IsCancellationRequested)return new Discovery("cancelled");
                            if(timer.ElapsedMilliseconds>=90000)return new Discovery("timeout");
                        }
                        if(token.IsCancellationRequested)return new Discovery("cancelled");
                        if(timer.ElapsedMilliseconds>=90000)return new Discovery("timeout");
                        if(!Task.WaitAll(new Task[]{output,errors},1500) || p.ExitCode!=0 || output.Result==null)
                            return new Discovery("invalid");
                        return Parse(output.Result,c,extended,nonce);
                    }finally{
                        if(!p.HasExited){p.Kill();p.WaitForExit(2000);}
                    }
                }
            }catch {return new Discovery(token.IsCancellationRequested?"cancelled":"dependency");}
            finally {foreach(var fs in leases)fs.Dispose();}
        }
    }
}
