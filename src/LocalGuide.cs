using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CapacityWatch {
    // This directory is a presentation layer over the embedded, verified region list.
    // A matching name, AD count or lookup result never grants a subscription.
    internal static class Places {
        static readonly Dictionary<string,string> cities=new Dictionary<string,string>(StringComparer.Ordinal) {
            {"LEJ","卡萨布兰卡|Casablanca"},{"JNB","约翰内斯堡|Johannesburg"},
            {"HSG","巴淡岛|Batam"},{"YNY","春川|Chuncheon"},{"HYD","海得拉巴|Hyderabad"},
            {"JBP","古来|Kulai"},{"MEL","墨尔本|Melbourne"},{"BOM","孟买|Mumbai"},
            {"KIX","大阪|Osaka"},{"ICN","首尔|Seoul"},{"SIN","新加坡|Singapore"},
            {"XSP","新加坡 2|Singapore 2"},{"SYD","悉尼|Sydney"},{"NRT","东京|Tokyo"},
            {"YUL","蒙特利尔|Montreal"},{"YYZ","多伦多|Toronto"},{"AMS","阿姆斯特丹|Amsterdam"},
            {"FRA","法兰克福|Frankfurt"},{"MAD","马德里|Madrid"},{"ORF","马德里 3|Madrid 3"},
            {"MRS","马赛|Marseille"},{"LIN","米兰|Milan"},{"CDG","巴黎|Paris"},
            {"ARN","斯德哥尔摩|Stockholm"},{"NRQ","都灵|Turin"},{"ZRH","苏黎世|Zurich"},
            {"MTZ","耶路撒冷|Jerusalem"},{"AUH","阿布扎比|Abu Dhabi"},{"DXB","迪拜|Dubai"},
            {"JED","吉达|Jeddah"},{"RUH","利雅得|Riyadh"},{"MTY","蒙特雷|Monterrey"},
            {"QRO","克雷塔罗|Queretaro"},{"BOG","波哥大|Bogota"},{"SCL","圣地亚哥|Santiago"},
            {"GRU","圣保罗|Sao Paulo"},{"VAP","瓦尔帕莱索|Valparaiso"},{"VCP","维涅杜|Vinhedo"},
            {"CWL","卡迪夫|Cardiff"},{"LHR","伦敦|London"},{"IAD","阿什本|Ashburn"},
            {"ORD","芝加哥|Chicago"},{"PHX","凤凰城|Phoenix"},{"SJC","圣何塞|San Jose"}
        };
        internal static string City(string id) {
            string pair;
            return cities.TryGetValue(HomeRegions.Key(id),out pair)?pair.Split('|')[L.English?1:0]:L.S("其他区域","Other region");
        }
        internal static string[] Find(string search) {
            string q=(search??"").Trim();
            return HomeRegions.Names().Where(delegate(string id){
                string key=HomeRegions.Key(id),pair;
                cities.TryGetValue(key,out pair);
                return (id+" "+key+" "+pair).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0;
            }).OrderByDescending(k=>String.Equals(k,q,StringComparison.OrdinalIgnoreCase)).ThenBy(k=>k,StringComparer.Ordinal).ToArray();
        }
    }

    // Arithmetic only. No USD estimate, permission, signature, cloud call or launch type here.
    internal sealed class Allowance {
        internal const int CpuHours=1500, RamHours=9000, StorageGb=200, BootGb=50;
        internal readonly int Hours, Memory;
        internal readonly decimal? CpuTotal, RamTotal, StorageTotal;
        internal readonly bool Invalid;
        internal bool Over {
            get {return CpuTotal>CpuHours || RamTotal>RamHours || StorageTotal>StorageGb;}
        }
        internal bool Incomplete {
            get {return Invalid || !CpuTotal.HasValue || !RamTotal.HasValue || !StorageTotal.HasValue;}
        }
        internal string Summary {
            get {
                if(Invalid)return L.S("输入需更正","Check the inputs");
                if(Over)return L.S("超出参考额度","Exceeds reference");
                if(Incomplete)return L.S("缺少现有用量","Usage missing");
                return L.S("在参考额度内","Within reference");
            }
        }
        internal static int HoursLeft(DateTimeOffset stamp) {
            DateTime u=stamp.UtcDateTime;
            // Count the current hour once, even on the last tick of a month.
            return (DateTime.DaysInMonth(u.Year,u.Month)-u.Day+1)*24-u.Hour;
        }
        static decimal? Amount(string raw,ref bool bad) {
            string v=(raw??"").Trim();
            if(v=="")return null;
            decimal d;
            if(v.Length>14 || !Regex.IsMatch(v,@"\A(?:0|[1-9][0-9]{0,6})(?:\.[0-9]{1,6})?\z") ||
               !Decimal.TryParse(v,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out d)) {
                bad=true;return null;
            }
            return d;
        }
        internal Allowance(int hours,int memory,string cpu,string ram,string gb) {
            if(hours<1 || hours>744 || (memory!=6 && memory!=2))throw new ArgumentOutOfRangeException();
            Hours=hours;Memory=memory;
            bool bad=false;
            CpuTotal=Amount(cpu,ref bad)+hours;
            RamTotal=Amount(ram,ref bad)+hours*memory;
            StorageTotal=Amount(gb,ref bad)+BootGb;
            Invalid=bad;
        }
    }

    internal sealed class ActivitySummary {
        internal readonly int Total,Primary,Fallback,Empty,Other;
        internal readonly bool Truncated;
        internal ActivitySummary(Book history,long now) {
            // These are recorded observations, not requests, launches, stock or an uptime measurement.
            foreach(Sample row in history.Rows) {
                if(row.Checked<=now-86400 || row.Checked>now || row.Checked<=0)continue;
                Total++;
                if(row.Winner()==1)Primary++;
                else if(row.Winner()==2)Fallback++;
                else if(row.Negative())Empty++;
                else Other++;
            }
            Truncated=history.Rows.Count>=180 && history.Rows.Last().Checked>now-86400;
        }
    }
    internal static class LocalSummary {
        internal static string Next(Issue error) {
            switch(error) {
                case Issue.Missing:case Issue.Invalid:
                    return L.S("重新选取完整的本机 JSON 报告，保留原件。","Select a complete local JSON report. Keep the original.");
                case Issue.Partial:case Issue.Protocol:case Issue.Older:
                    return L.S("等下一份完整的新报告。缺少首选结果时不能改用备选。","Wait for a complete new report. A missing primary is not a reason to switch.");
                case Issue.Clock:case Issue.Stale:
                    return L.S("核对系统时间与上游更新时间。过期数据不参与选档。","Check the clock and source time. Expired results cannot select a shape.");
                case Issue.Auth:case Issue.Configuration:
                    return L.S("检查配置名、密钥路径和系统时间。不要把密钥内容发给他人。","Check the profile name, key path and clock. Keep private keys private.");
                case Issue.Forbidden:
                    return L.S("请管理员核实该区域的查询权限。不要授予额外管理权限。","Ask the administrator to verify read access. Do not add admin rights.");
                case Issue.Throttled:case Issue.Cooldown:
                    return L.S("等到保护间隔结束。不要重复刷新或启动另一份程序。","Wait for the cooldown. Avoid repeated checks or a second copy.");
                case Issue.Connection:case Issue.Timeout:case Issue.Service:
                    return L.S("本轮库存未知。检查连接后再试，保留 TLS 校验。","Capacity is unknown. Check connectivity and retry later. Keep TLS verification on.");
                case Issue.Scope:
                    return L.S("核对配置中的区域、可用域和报告来源。不同区域的记录不能混用。","Check the region, AD and source. Do not combine different regions.");
                case Issue.Dependency:
                    return L.S("在快速开始执行离线自检。请完整解压，勿单独移动 EXE。","Run the package check in Quick start. Extract every file together.");
                case Issue.Disk:
                    return L.S("保留原始记录。检查空间和目录权限，不要删除提交记录。","Keep all records. Check free space and permissions. Never clear dispatch history.");
                case Issue.Busy: return L.S("请等待当前读取完成，不要重复发起检查。","Wait for the current read. Do not start a second check.");
                case Issue.Cancelled:return L.S("读取已取消，等待下次手动检查。","Read cancelled. Check again when ready.");
                default:return L.S("尚无完整结论，请重新核对数据来源。","No complete result. Check the selected source.");
            }
        }
        // Export allowlist: static identifiers, a UTC mint time and coarse counts only.
        // Never serialize Settings, Book, Sample, exception text or cloud identifiers.
        internal static string Report(Session run,long now,bool held,bool armed,bool dispatching) {
            var view=run.Latest==null?null:run.Latest.Display(now);
            var a=new ActivitySummary(run.History,now);
            string state=run.WriteBlocked?"STORAGE":run.Pending?"READING":view==null?"NO_CURRENT_REPORT":
                !Enum.IsDefined(typeof(Issue),view.Problem)?"UNKNOWN":view.Problem!=Issue.None?view.Problem.ToString():
                view.Negative()?"BOTH_EMPTY":view.Winner()==1?"PRIMARY_REPORTED":view.Winner()==2?"ALTERNATE_REPORTED":"UNSUPPORTED";
            string source=run.Options.Mode==Modes.Cloud?"OCI":run.Options.Mode==Modes.Local?"FILE":run.Options.Mode==Modes.Demo?"DEMO":"OTHER";
            return String.Join("\r\n",new[]{
                "OCI Capacity Watch / 0.8.0 / diagnostic v1",
                "UTC="+DateTimeOffset.FromUnixTimeSeconds(now).UtcDateTime.ToString("yyyy-MM-dd HH:mm",Util.Inv),
                "SOURCE="+source, "WATCHING="+(run.Watching?"YES":"NO"),"OBSERVATION="+state,
                "AUTO="+(dispatching?"CHECKING":held?"LOCKED":armed?"ARMED":"OFF"),
                "RETAINED_24H="+a.Total.ToString(Util.Inv),
                "INDETERMINATE="+a.Other.ToString(Util.Inv),
                "LOCAL_ONLY / NO BILLING OR LAUNCH ATTESTATION"})+
                (source=="OCI"?"\r\n"+Reliability.Direct(run.History,now).Plain():"");
        }
    }
}
