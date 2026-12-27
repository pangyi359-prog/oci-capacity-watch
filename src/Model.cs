using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Globalization;
using System.Web.Script.Serialization;

namespace CapacityWatch {
    internal static class Util {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static string Digest(string text) {
            using (var h=SHA256.Create()) {
                return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").ToLowerInvariant();
            }
        }
        public static bool LocalPath(string s) {
            if (String.IsNullOrWhiteSpace(s) || s.Length>245 || !Regex.IsMatch(s,@"\A[A-Za-z]:\\") ||
                s.Substring(2).IndexOf(':')>=0 || s.IndexOfAny(Path.GetInvalidPathChars())>=0) return false;
            try {
                var root=Path.GetPathRoot(s);
                var type=new DriveInfo(root).DriveType;
                if (type!=DriveType.Fixed && type!=DriveType.Removable) return false;
                var p=Path.GetFullPath(s);
                if (!String.Equals(p,s,StringComparison.OrdinalIgnoreCase)) return false;
                string current=root;
                foreach (var part in p.Substring(root.Length).Split('\\')) {
                    if (String.IsNullOrWhiteSpace(part) || part.EndsWith(".") || part.EndsWith(" ")) return false;
                    current=Path.Combine(current,part);
                    if ((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0) return false;
                }
                return true;
            } catch { return false; }
        }
        public static string ReadSmall(string file, int limit) {
            using (var fs=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                if(fs.Length<1 || fs.Length>limit) throw new InvalidDataException();
                byte[] b=new byte[(int)fs.Length]; int off=0, n;
                while(off<b.Length && (n=fs.Read(b,off,b.Length-off))!=0) off+=n;
                if(off!=b.Length || fs.Length!=off) throw new InvalidDataException();
                return new UTF8Encoding(false,true).GetString(b).TrimStart('\uFEFF');
            }
        }
        public static JavaScriptSerializer Json() {
            return new JavaScriptSerializer { MaxJsonLength=1048576, RecursionLimit=36 };
        }
        public static long Now { get { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } }
        public static string At(long s, string fmt="HH:mm:ss") {
            if(s<=0 || s>253402214400L) return "—";
            return DateTimeOffset.FromUnixTimeSeconds(s).ToLocalTime().ToString(fmt,Inv);
        }
        public static string Span(long sec) {
            if(sec<0) return "—";
            if(sec>=3600) return (sec/3600)+L.T(" 小时 ")+(sec%3600/60)+L.T(" 分");
            return sec>=60 ? (sec/60)+L.T(" 分 ")+(sec%60)+L.T(" 秒") : sec+L.T(" 秒");
        }
        public static bool Region(string s) {
            return s!=null && Regex.IsMatch(s,@"\A[a-z]{2}-[a-z0-9-]{2,30}-[1-9][0-9]?\z");
        }
    }
    internal static class Modes {
        public const string Demo="demo", Local="local", Cloud="cloud";
        public static string Title(string mode) {
            return mode==Demo ? L.T("离线演示") : mode==Local ? L.T("本地报告") : L.T("OCI 直连");
        }
    }
    internal sealed class Target {
        public string Shape { get; set; }
        public int Cpu { get; set; }
        public int Ram { get; set; }
        public Target() {}
        public Target(string shape,int cpu,int ram) { Shape=shape; Cpu=cpu; Ram=ram; }
        public string Key() { return Shape+"|"+Cpu.ToString(Util.Inv)+"|"+Ram.ToString(Util.Inv); }
        public string Spec() { return Cpu+" OCPU  /  "+Ram+" GB"; }
        public string Label() { return (Shape??"").Replace("VM.Standard.","").Replace(".Flex"," Flex"); }
        public bool Valid() {
            return Regex.IsMatch(Shape??"",@"\AVM\.Standard[0-9]*\.(?:[A-Za-z0-9-]+\.)?Flex\z")
                && Shape.Length<=55 && Cpu>=1 && Cpu<=128 && Ram>=1 && Ram<=2048;
        }
    }
    internal sealed class Settings {
        public string Mode { get; set; }
        public string LocalFile { get; set; }
        public string Python { get; set; }
        public bool UsePortable { get; set; }
        public string Profile { get; set; }
        public string Region { get; set; }
        public string Domain { get; set; }
        public string Fault { get; set; }
        public Target Primary { get; set; }
        public Target Secondary { get; set; }
        public int Interval { get; set; }
        public bool Alerts { get; set; }
        public bool Sound { get; set; }
        public Settings() {
            Mode=Modes.Demo; LocalFile=""; Python=""; Profile="DEFAULT";
            Region="ap-osaka-1"; Domain=""; Fault=""; Interval=300;
            Primary=new Target("VM.Standard.A1.Flex",1,6);
            Secondary=new Target("VM.Standard.A1.Flex",1,2);
            Alerts=true;
        }
        public Settings Clone() { return Util.Json().Deserialize<Settings>(Util.Json().Serialize(this)); }
        public Target[] Targets() {
            return Mode==Modes.Cloud ? new[]{Primary,Secondary} :
                new[]{new Target("VM.Standard.A1.Flex",1,6),new Target("VM.Standard.A1.Flex",1,2)};
        }
        public string Scope() {
            if(Mode==Modes.Local) return Util.Digest("v1|file|"+(LocalFile??"").ToUpperInvariant());
            if(Mode==Modes.Demo) return Util.Digest("demo");
            return Util.Digest(String.Join("|","v1",Mode,Region,Domain,Fault,Profile,Primary.Key(),Secondary.Key()));
        }
        public string Validate() {
            if(Mode==Modes.Demo) return null;
            if(Mode==Modes.Local) {
                if(!Util.LocalPath(LocalFile) || !LocalFile.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
                    return L.T("请选择本机普通目录下存在的 JSON 报告。");
                return null;
            }
            if(Mode!=Modes.Cloud) return L.T("请选择数据来源。");
            if((UsePortable || Portable.IsBundle(Python)) && !Portable.Matches(Python))
                return L.T("程序包已移动。请重新选择本程序包的内置环境。");
            if(!Util.LocalPath(Python) || !String.Equals(Path.GetFileName(Python),"python.exe",StringComparison.OrdinalIgnoreCase))
                return L.T("请选择可信 Python 环境中的 python.exe。");
            if(!Regex.IsMatch(Profile??"",@"\A[a-zA-Z0-9_.-]{1,64}\z")) return L.T("配置名称只允许字母、数字、点、横线及下划线。");
            if(!Util.Region(Region)) return L.T("请输入区域标识，例如 ap-osaka-1。");
            if(!Regex.IsMatch(Domain??"",@"\A[A-Za-z0-9]+:"+Regex.Escape(Region.ToUpperInvariant())+@"-AD-[1-9][0-9]?\z"))
                return L.T("请从 OCI 复制本区域完整的可用域名称，包含冒号前的前缀。");
            if(Fault!="" && !Regex.IsMatch(Fault??"",@"\AFAULT-DOMAIN-[123]\z")) return L.T("请检查故障域。");
            if(Interval<60 || Interval>3600) return L.T("巡检间隔应为 60–3600 秒。");
            if(Primary==null || Secondary==null || !Primary.Valid() || !Secondary.Valid()) return L.T("请输入标准 Flex 规格及有效的整数 OCPU、内存。");
            if(Primary.Key()==Secondary.Key()) return L.T("主选和备选不能完全相同。");
            return null;
        }
    }
    internal enum Capacity { Unknown, Available, Empty, Unsupported }
    internal enum Issue {
        None, Missing, Invalid, Partial, Stale, Clock, Busy, Auth, Forbidden, Throttled,
        Timeout, Connection, Configuration, Scope, Dependency, Protocol, Older, Service, Disk, Cooldown, Cancelled
    }
    internal static class Labels {
        public static string State(Capacity c) {
            switch(c) {
                case Capacity.Available:return L.T("有库存");
                case Capacity.Empty:return L.T("暂无库存");
                case Capacity.Unsupported:return L.T("不支持");
                default:return L.T("待确认");
            }
        }
        public static string Error(Issue e) {
            switch(e) {
                case Issue.None:return L.T("报告完整");
                case Issue.Missing:return L.T("未找到可用报告");
                case Issue.Invalid:return L.T("报告格式有误");
                case Issue.Partial:return L.T("数据不完整");
                case Issue.Stale:return L.T("报告已过期");
                case Issue.Clock:return L.T("时间异常");
                case Issue.Auth:return L.T("认证失败");
                case Issue.Forbidden:return L.T("查询权限不足");
                case Issue.Throttled:return L.T("请求受限 · 429");
                case Issue.Timeout:return L.T("查询超时");
                case Issue.Connection:return L.T("网络连接异常");
                case Issue.Configuration:return L.T("配置需要检查");
                case Issue.Scope:return L.T("报告范围不符");
                case Issue.Dependency:return L.T("直连环境未就绪");
                case Issue.Older:return L.T("收到较旧报告");
                case Issue.Disk:return L.T("记录保存失败");
                case Issue.Cooldown:return L.T("等待重试");
                case Issue.Cancelled:return L.T("检查已取消");
                case Issue.Busy:return L.T("检查中");
                case Issue.Protocol:return L.T("未能验证响应");
                default:return L.T("服务暂不可用");
            }
        }
        public static string Detail(Issue e) {
            switch(e) {
                case Issue.Throttled:return L.T("请等待重试，不将限流计作缺货。");
                case Issue.Auth:case Issue.Forbidden:return L.T("请核对配置与容量报告权限。直连已暂停。");
                case Issue.Stale:return L.T("上次结果已失效，请检查数据源是否仍在更新。");
                case Issue.Older:return L.T("时间早于已保存的报告，保留历史记录。");
                case Issue.Partial:return L.T("缺少有效行或出现矛盾，暂不发送补货提醒。");
                case Issue.Clock:return L.T("请检查系统时钟和报告时区。");
                case Issue.Scope:return L.T("请核对区域、可用域和目标规格。");
                case Issue.Dependency:return L.T("请选择装有指定 OCI SDK 的 Python 3.12 环境。");
                case Issue.Disk:return L.T("请检查本机存储空间，当前不发送提醒。");
                case Issue.Configuration:return L.T("检查本机 SDK 环境、配置名称与可用域。");
                case Issue.Missing:case Issue.Invalid:return L.T("请在连接设置中选择受支持的本地报告。");
                case Issue.Timeout:case Issue.Connection:return L.T("未获得最新结果，稍后重试。");
                default:return L.T("本轮无法确认库存，未将异常当作缺货。");
            }
        }
    }
    internal sealed class Reading {
        public Capacity Status {get;set;}
        public int Count {get;set;}
        public Reading() { Count=-1; }
        public Reading(Capacity status,int count=-1) { Status=status; Count=count; }
        public string Summary() {return Status==Capacity.Available && Count>0 ? L.T("有货 × ")+Count : Labels.State(Status);}
    }
    // Keep observed values in memory only. Resolve the language on the UI thread,
    // including after the report expires or the user changes the display language.
    internal sealed class ReportOrigin {
        readonly bool? enabled;
        readonly int attempts,interval;
        readonly long lag;
        public ReportOrigin(bool? enabled,int attempts,int interval,long lag) {
            this.enabled=enabled;this.attempts=attempts;this.interval=interval;this.lag=lag;
        }
        public string Describe() {
            var note=new List<string>();
            if(enabled.HasValue)note.Add(enabled.Value?L.T("上游创建开关已开"):L.T("上游创建开关已关"));
            if(attempts>=0)note.Add(L.T("上游登记 ")+attempts+(attempts==1?L.S(" 次"," attempt"):L.T(" 次")));
            note.Add(L.T("上游周期 ")+interval+L.T(" 秒"));
            if(lag>=0)note.Add(L.T("报告时差 ")+lag+L.T(" 秒"));
            return String.Join("    ·    ",note);
        }
    }
    internal sealed class Sample {
        public long Checked {get;set;}
        public long Report {get;set;}
        public long Expires {get;set;}
        public long Received {get;set;}
        public long RetryAfter {get;set;}
        public string Id {get;set;}
        public string Region {get;set;}
        public int Period {get;set;}
        public Issue Problem {get;set;}
        public Reading A {get;set;}
        public Reading B {get;set;}
        public int Alert {get;set;}
        [ScriptIgnore] internal ReportOrigin Origin;
        [ScriptIgnore] public string OriginNote {get{return Origin==null?null:Origin.Describe();}}
        public Sample() { A=new Reading();B=new Reading(); Region="";Id=""; }
        public static Sample Bad(Issue e,long now,string region="") {
            return new Sample{Checked=now,Received=now,Expires=now+60,Problem=e,Region=region};
        }
        public int Winner() {
            if(Problem!=Issue.None) return 0;
            if(A.Status==Capacity.Available) return 1;
            if(A.Status==Capacity.Empty && B.Status==Capacity.Available) return 2;
            return 0;
        }
        public bool Negative() {return Problem==Issue.None && A.Status==Capacity.Empty && B.Status==Capacity.Empty;}
        public bool IsExpired(long now) {
            return (Problem==Issue.None || Problem==Issue.Partial) &&
              (now>=Expires || Report>now+30 || Received>now+30 || Report<=0);
        }
        public Sample Display(long now) {
            if(!IsExpired(now))return this;
            // Expiration removes the counts, not the identity of the observed report.
            return new Sample{Id=Id,Checked=Checked,Received=Received,Report=Report,Expires=Expires,Period=Period,Region=Region,
                Problem=Report>now+30 || Received>now+30 ? Issue.Clock:Issue.Stale,Origin=Origin};
        }
        public string Headline() {
            if(Problem!=Issue.None) return Labels.Error(Problem);
            if(Winner()==1) return L.T("首选规格有货");
            if(Winner()==2) return L.T("备选规格有货");
            if(Negative()) return L.T("两档暂时无货");
            if(B.Status==Capacity.Available) return L.T("备选有货，首选不受支持");
            return L.T("存在不支持的规格");
        }
    }
}
