using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Fields=System.Collections.Generic.Dictionary<string,object>;

namespace CapacityWatch {
    // Read-only upstream observations. Never merge these with the app's alert or order history.
    internal sealed class RunDataError : Exception {
        public RunDataError(string reason) : base(reason) {}
    }
    internal sealed class RunRow {
        public long Time, Ticks, ReportTicks;
        public int Interval, Attempts;
        public string Scope, Domain, Region, Key, Mode, Problem, Fingerprint, Evidence;
        public bool? Authorized;
        public Sample Observation;
        public bool QuoteMissing, PriorUnresolved;
        public bool Good {get{return Problem==null;}}
        public string Outcome {get{return Good?(Observation.Negative()?L.T("两档缺货"):Observation.Winner()==1?L.T("首选可用"):L.T("备选可用")):Problem;}}

        // The upstream report is immutable. A later poll can deem it stale or fail a separate
        // identity lookup. Neither of those observation-local facts changes the report bytes.
        static void Atom(StringBuilder b,string value) {
            b.Append(value.Length.ToString(Util.Inv)).Append(':').Append(value);
        }
        static void Canonical(StringBuilder b,object value) {
            if(value==null){b.Append('n');return;}
            var map=value as Fields;
            if(map!=null) {
                b.Append('{');
                foreach(string key in map.Keys.OrderBy(k=>k,StringComparer.Ordinal)) {
                    Atom(b,key);Canonical(b,map[key]);
                }
                b.Append('}');return;
            }
            var list=value as System.Collections.IList;
            if(list!=null) {
                b.Append('[');
                foreach(var item in list)Canonical(b,item);
                b.Append(']');return;
            }
            // The scalar type matters: a quoted count is not a service integer.
            b.Append('v');Atom(b,value.GetType().Name);
            string text=value is double?((double)value).ToString("R",Util.Inv):
                value is DateTime?((DateTime)value).ToString("o",Util.Inv):Convert.ToString(value,Util.Inv);
            Atom(b,text);
        }
        static string Signature(Fields cap,DateTimeOffset generated) {
            var b=new StringBuilder();
            Canonical(b,Reports.Get(cap,"request_id"));
            if(generated==DateTimeOffset.MinValue)Canonical(b,Reports.Get(cap,"generated_at"));
            else Canonical(b,generated.UtcTicks);
            Canonical(b,Reports.Get(cap,"rows"));
            return Util.Digest(b.ToString());
        }
        static DateTimeOffset Timestamp(string value) {
            DateTimeOffset time;
            if(!Regex.IsMatch(value??"",@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z")
                || !DateTimeOffset.TryParse(value,Util.Inv,DateTimeStyles.None,out time))return DateTimeOffset.MinValue;
            return time;
        }
        static bool MissingQuote(Fields e,string role) {
            var data=Reports.Obj(e,role);
            return data!=null && Reports.Str(data,"reason")=="EXACT_OSAKA_PRICE_EVIDENCE_MISSING";
        }
        static string ErrorText(Fields round,Issue issue) {
            var errors=Reports.Obj(round,"errors");
            if(errors!=null && errors.ContainsKey("identity"))return L.T("身份查询异常");
            if(issue==Issue.Throttled)return L.T("请求限流");
            if(issue==Issue.Timeout)return L.T("请求超时");
            if(issue==Issue.Clock)return L.T("时间异常");
            if(issue==Issue.Missing)return L.T("缺少报告");
            if(issue==Issue.Partial)return L.T("容量不完整");
            if(issue==Issue.None)return L.T("规格不支持");
            return L.T("查询未确认");
        }
        public static RunRow Parse(string json,long now) {
            Fields o;
            try {o=JsonInput.Parse<Fields>(json);}
            catch {throw new RunDataError(L.T("记录不是完整的 JSON，或包含重复字段。请等待本轮写完后刷新。"));}
            if(o==null)throw new RunDataError(L.T("记录格式不受支持。"));
            var round=Reports.Obj(o,"round");
            var region=Reports.Str(o,"region");
            var tenant=Reports.Str(o,"tenancy");
            var identity=Reports.Obj(round,"identity");
            var ts=Timestamp(Reports.Str(o,"checked_at_utc"));
            int interval=Reports.Num(o,"interval_seconds");
            if(!Util.Region(region) || String.IsNullOrWhiteSpace(tenant) || tenant.Length>255 || tenant!=tenant.Trim()
               || tenant.Any(Char.IsControl) || ts.ToUnixTimeSeconds()<=0 || round==null || interval<15 || interval>3600)
                throw new RunDataError(L.T("请使用带区域、租户标记、时间、周期和 round 的同源状态及记录文件。"));
            if(identity!=null && identity.ContainsKey("region") && Reports.Str(identity,"region")!=region)
                throw new RunDataError(L.T("一条记录内的区域不一致，已停止合并。"));
            if(ts.ToUnixTimeSeconds()>now+30) throw new RunDataError(L.T("记录的检查时间晚于本机。请核对时钟。"));
            var ad=Reports.Str(identity,"ad");
            if((Reports.Get(round,"identity")!=null && identity==null) ||
               (identity!=null && identity.ContainsKey("ad") && (String.IsNullOrWhiteSpace(ad) || ad.Length>255 ||
                    ad.Any(Char.IsControl) || ad!=ad.Trim())))
                throw new RunDataError(L.T("身份或可用域标记无法识别，已停止合并。"));
            var cap=Reports.Obj(round,"capacity");
            var when=Timestamp(Reports.Str(cap,"generated_at"));
            long reported=when.ToUnixTimeSeconds();
            var rid=Reports.Str(cap,"request_id");
            bool hasId=rid!=null && rid.Length<=300 && Regex.IsMatch(rid,@"\A[A-Za-z0-9_.:-]+(?:/[A-Za-z0-9_.:-]+)*\z");
            var authorization=Reports.Get(o,"auto_create_allowed") as bool?;
            var order=Reports.Num(o,"launch_attempts");
            var mode=Reports.Str(o,"mode");
            if(mode!="MONITORING_ONLY" && mode!="AUTO_CREATE_ARMED" && mode!="INSTANCE_RUNNING")mode="unknown";
            var row=new RunRow {
                Scope=Util.Digest(region+"|"+tenant),Time=ts.ToUnixTimeSeconds(),Ticks=ts.UtcTicks,
                Domain=ad==null?null:Util.Digest(ad),Region=region,
                Evidence=Signature(cap,when),
                ReportTicks=when.UtcTicks,Interval=interval,Attempts=order,Authorized=authorization,Mode=mode,
                Key=hasId?Util.Digest(rid.Split('/')[0].ToLowerInvariant()):"",
                QuoteMissing=MissingQuote(Reports.Obj(round,"estimates"),"FORMAL") || MissingQuote(Reports.Obj(round,"estimates"),"TEMP"),
                PriorUnresolved=Reports.Str(Reports.Obj(round,"r1_reconciliation"),"state")=="EXPIRED_NO_LIVE_RESOURCE"
            };
            // Classify historical reports at observation time. Never recycle a historical result as current inventory.
            var s=Reports.LocalParsed(o,Math.Max(row.Time,reported));
            row.Observation=s;
            if(reported>now+30)row.Problem=L.T("时间异常");
            else if(s.Problem!=Issue.None || (!s.Negative() && s.Winner()==0))row.Problem=ErrorText(round,s.Problem);
            else if(!hasId)row.Problem=L.T("标识未确认");
            else if(reported>row.Time+3600)row.Problem=L.T("报告延迟异常");
            row.Fingerprint=Util.Digest(String.Join("|",row.Scope,row.Domain,row.Evidence,row.Ticks,row.ReportTicks,interval,order,mode,authorization,
                row.Key,s.Id,s.Problem,s.A.Status,s.A.Count,s.B.Status,s.B.Count,row.Problem,row.QuoteMissing,row.PriorUnresolved));
            return row;
        }
    }
    internal sealed class RunTotals {
        public int Total,Good,Preferred,Fallback,BothEmpty,Gaps;
        public int Unknown {get{return Total-Good;}}
        public int Available {get{return Preferred+Fallback;}}
        public void Add(RunRow row) {
            ++Total;
            if(!row.Good)return;
            ++Good;
            if(row.Observation.Negative())++BothEmpty;
            else if(row.Observation.Winner()==1)++Preferred;
            else ++Fallback;
        }
    }
    internal sealed class RunHistory {
        internal const int Limit=1048576, MaxRows=100000, MaxBytes=268435456;
        public readonly RunTotals All=new RunTotals(), Day=new RunTotals();
        public readonly RunTotals[] Hours=Enumerable.Range(0,24).Select(_=>new RunTotals()).ToArray();
        public readonly Dictionary<string,int> Issues=new Dictionary<string,int>();
        public readonly List<RunRow> LatestIssues=new List<RunRow>();
        public readonly long ReadAt;
        public RunRow First,Last,LatestGood;
        public bool CounterProblem;
        public int Duplicates;
        public string Region;
        public long FreshUntil {
            get {
                long heartbeat=Last.Time+Last.Interval+Math.Max(60,Last.Interval/2);
                return Last.Good?Math.Min(heartbeat,Last.Observation.Expires):heartbeat;
            }
        }
        public bool Fresh(long now) {return now>=ReadAt-2 && now>=Last.Time-30 && now<FreshUntil;}
        public string OrderCount {get{return CounterProblem || Last.Attempts<0?L.T("未确认"):Last.Attempts.ToString("N0",Util.Inv);}}
        public string Decision(long now) {
            if(!Fresh(now))return L.T("报告过期，当前状态未知");
            if(CounterProblem)return L.T("登记计数异常，需核对");
            if(Last.Mode=="MONITORING_ONLY" && Last.Authorized==false)return L.T("仅监控，自动创建关闭");
            if(Last.Mode=="AUTO_CREATE_ARMED" && Last.Authorized==true)return L.T("上游允许创建，结果待核对");
            if(Last.Mode=="INSTANCE_RUNNING" && Last.Authorized==false)return L.T("上游报告已有运行实例");
            return L.T("上游创建状态未确认");
        }
        RunHistory(long now) {ReadAt=now;}
        static void Check(bool ok,string message) {if(!ok)throw new RunDataError(message);}
        static string Decode(byte[] buf,int n,bool first) {
            if(n>0 && buf[n-1]==13)--n;
            Check(n>0,L.T("日志含空记录，无法核对。"));
            string line=new UTF8Encoding(false,true).GetString(buf,0,n);
            if(first && line[0]=='\ufeff')line=line.Substring(1);
            return line;
        }
        static IEnumerable<string> ReadLines(Stream source,int bytes,CancellationToken stop) {
            byte[] part=new byte[65536], line=new byte[Limit];
            int count=0;bool first=true;
            while(bytes>0) {
                stop.ThrowIfCancellationRequested();
                int n=source.Read(part,0,Math.Min(bytes,part.Length));
                Check(n>0,L.T("巡检日志在读取时被截断，请刷新。"));
                bytes-=n;int start=0;
                while(start<n) {
                    int end=Array.IndexOf(part,(byte)10,start,n-start);
                    int len=(end<0?n:end)-start;
                    Check(count+len<=Limit,L.T("存在超过 1 MiB 的单条记录。"));
                    Buffer.BlockCopy(part,start,line,count,len); count+=len;
                    if(end<0)break;
                    yield return Decode(line,count,first);
                    first=false;count=0;start=end+1;
                }
            }
            if(count!=0)yield return Decode(line,count,first);
        }
        static void LocalFile(string path,string suffix) {
            Check(Util.LocalPath(path) && path.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)
                  && File.Exists(path) && (File.GetAttributes(path)&FileAttributes.Offline)==0,
                  L.T("请选择普通本机目录内的 ")+suffix+L.T(" 文件。网络、链接和占位文件不可用。"));
        }
        static string LogHash(string path,CancellationToken stop) {
            LocalFile(path,".jsonl");
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var h=SHA256.Create()) {
                Check(stream.Length>0 && stream.Length<=MaxBytes,L.T("巡检日志为空或超过 256 MiB。"));
                byte[] block=new byte[65536];int n;int limit=(int)stream.Length;
                while(limit>0) {
                    stop.ThrowIfCancellationRequested();n=stream.Read(block,0,Math.Min(limit,block.Length));
                    Check(n>0,L.T("日志已改变，请重新读取。"));limit-=n;
                    h.TransformBlock(block,0,n,null,0);
                }
                h.TransformFinalBlock(new byte[0],0,0);
                Check(stream.Position==stream.Length,L.T("日志已改变，请重新读取。"));
                return Convert.ToBase64String(h.Hash);
            }
        }
        internal static RunHistory FromRows(string state,IEnumerable<string> lines,long now,CancellationToken stop) {
            var current=RunRow.Parse(state,now);
            var h=new RunHistory(now){ Region=current.Region };
            string domain=current.Domain;
            long watermark=0;
            var records=new List<RunRow>();
            var seen=new Dictionary<string,RunRow>(StringComparer.Ordinal);
            int max=-1;
            foreach(string line in lines) {
                stop.ThrowIfCancellationRequested();
                Check(records.Count<MaxRows,L.T("记录超过 100,000 行，请使用较小的连续日志片段。"));
                var row=RunRow.Parse(line,now);
                Check(row.Scope==current.Scope,L.T("状态与日志的租户标记或区域不一致，已停止合并。"));
                if(row.Domain!=null) {
                    Check(domain==null || domain==row.Domain,L.T("发现不同的可用域，已停止合并。"));
                    domain=row.Domain;
                }
                if(h.Last!=null) {
                    Check(row.Ticks>h.Last.Ticks,L.T("检查时间重复或顺序异常，无法确认统计范围。"));
                    if(row.Time-h.Last.Time>2*h.Last.Interval) {
                        h.All.Gaps++;
                        if(row.Time>now-86400)h.Day.Gaps++;
                    }
                } else h.First=row;
                if(row.Attempts>=0) {
                    if(row.Attempts<max)h.CounterProblem=true;
                    max=Math.Max(max,row.Attempts);
                }
                if(row.Key!="") {
                    RunRow prior;
                    if(seen.TryGetValue(row.Key,out prior)) {
                        h.Duplicates++;
                        if(prior.Evidence!=row.Evidence) {
                            prior.Problem=row.Problem=L.T("同一标识有冲突");
                        } else row.Problem=L.T("重复报告");
                    } else {
                        seen.Add(row.Key,row);
                        if(row.Good) {
                            if(row.ReportTicks<=watermark)row.Problem=L.T("报告时间未推进");
                            else watermark=row.ReportTicks;
                        }
                    }
                }
                records.Add(row);h.Last=row;
            }
            Check(h.Last!=null && current.Fingerprint==h.Last.Fingerprint,
                  L.T("状态与日志末行尚未同步。请确认文件来源，稍后手动刷新。"));
            foreach(var row in records) {
                h.All.Add(row);
                if(row.Time>now-86400 && row.Time<=now+30) {
                    h.Day.Add(row);
                    h.Hours[23-(int)(Math.Max(0,now-row.Time)/3600)].Add(row);
                }
                if(row.Good)h.LatestGood=row;
                else {
                    int amount;h.Issues.TryGetValue(row.Problem,out amount);h.Issues[row.Problem]=amount+1;
                    h.LatestIssues.Add(row);
                    if(h.LatestIssues.Count>5)h.LatestIssues.RemoveAt(0);
                }
            }
            h.LatestIssues.Reverse();
            return h;
        }
        public static RunHistory Read(string state,string lines,long now,CancellationToken stop) {
            LocalFile(state,".json");LocalFile(lines,".jsonl");
            string snapshot=Util.ReadSmall(state,Limit),oldHash=LogHash(lines,stop);
            RunHistory result;
            LocalFile(lines,".jsonl");
            using(var stream=new FileStream(lines,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,FileOptions.SequentialScan))
            using(var digest=SHA256.Create()) {
                long length=stream.Length;
                Check(length>0 && length<=MaxBytes,L.T("巡检日志为空或超过 256 MiB。"));
                using(var copy=new CryptoStream(stream,digest,CryptoStreamMode.Read)) {
                    result=FromRows(snapshot,ReadLines(copy,(int)length,stop),now,stop);
                    Check(copy.ReadByte()==-1 && Convert.ToBase64String(digest.Hash)==oldHash,L.T("读取期间日志有变化，请刷新。"));
                }
            }
            LocalFile(state,".json");
            Check(snapshot==Util.ReadSmall(state,Limit) && oldHash==LogHash(lines,stop),L.T("文件更新中，稍后请刷新。"));
            return result;
        }
    }
}
