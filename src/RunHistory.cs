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
        internal readonly bool PendingPair;
        public RunDataError(string reason,bool pendingPair=false) : base(reason) {PendingPair=pendingPair;}
    }
    internal enum Lookup { Unknown, Recorded, Failed }
    internal enum QuoteObservation { Absent, Missing, Unverified }
    internal sealed class RunRow {
        public long Time, Ticks, ReportTicks;
        public int Interval, Attempts;
        public string Scope, Domain, Region, Key, Mode, Problem, Fingerprint, Evidence;
        public bool? Authorized;
        public Sample Observation;
        public QuoteObservation PrimaryQuote,AlternateQuote;
        public RunReview Review;
        public long? RoundTicks;
        public bool Slow {get{return RoundTicks.HasValue && RoundTicks.Value>90*TimeSpan.TicksPerSecond;}}
        public Lookup Inventory,Usage;
        public bool UsageUnverified;
        public bool QuoteMissing {get{return PrimaryQuote==QuoteObservation.Missing || AlternateQuote==QuoteObservation.Missing;}}
        public bool PriorUnresolved,IdentityError,IdentityReported,IntentReported,ReadHold,ObservationOnly;
        public bool Good {get{return Problem==null;}}
        internal bool StableAtRead {get;private set;}

        // Aggregation can revise Problem when a later row conflicts. Never give
        // the UI or the duplicate checker the stored parse object itself.
        internal RunRow CopyForDisplay() {
            var row=(RunRow)MemberwiseClone();
            var s=Observation;
            row.Observation=new Sample {
                Checked=s.Checked,Report=s.Report,Expires=s.Expires,Received=s.Received,RetryAfter=s.RetryAfter,
                Id=s.Id,Region=s.Region,Period=s.Period,Problem=s.Problem,Alert=s.Alert,Origin=s.Origin,
                A=new Reading(s.A.Status,s.A.Count),B=new Reading(s.B.Status,s.B.Count)
            };
            // RunReview and ReportOrigin contain only readonly, immutable values.
            return row;
        }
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
                // Keep the exact ordinal representation. Avoid a LINQ sorting pipeline
                // and temporary key arrays for the many empty and one-key objects.
                if(map.Count==1) {
                    foreach(var entry in map) {
                        Atom(b,entry.Key);Canonical(b,entry.Value);
                    }
                } else if(map.Count>1) {
                    var keys=new string[map.Count];
                    map.Keys.CopyTo(keys,0);
                    Array.Sort(keys,StringComparer.Ordinal);
                    foreach(string key in keys) {
                        Atom(b,key);Canonical(b,map[key]);
                    }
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
            var b=new StringBuilder(480);
            Canonical(b,Reports.Get(cap,"request_id"));
            if(generated==DateTimeOffset.MinValue)Canonical(b,Reports.Get(cap,"generated_at"));
            else Canonical(b,generated.UtcTicks);
            Canonical(b,Reports.Get(cap,"rows"));
            return Util.Digest(b.ToString());
        }
        internal static DateTimeOffset Timestamp(string value) {
            DateTimeOffset time;
            if(!Regex.IsMatch(value??"",@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z")
                || !DateTimeOffset.TryParse(value,Util.Inv,DateTimeStyles.None,out time))return DateTimeOffset.MinValue;
            return time;
        }
        const string NoPrice="EXACT_OSAKA_PRICE_EVIDENCE_MISSING";
        static bool Reason(Fields e,string reason) {
            return Reports.Str(e,"reason")==reason || Reports.Str(Reports.Obj(e,"pricing"),"reason")==reason;
        }
        static bool Counter(object v) {
            if(!(v is int || v is long || v is decimal || v is double))return false;
            double n=Convert.ToDouble(v,Util.Inv);
            return n>=0 && !Double.IsInfinity(n);
        }
        static bool HasInventory(Fields inv) {
            foreach(string item in new[]{"instances","boot_volumes","block_volumes"}) {
                var list=Reports.Get(inv,item) as System.Collections.IList;
                if(list==null || !list.Cast<object>().All(x=>x is Fields))return false;
            }
            return true;
        }
        static bool HasUsage(Fields use) {
            return new[]{"metered_cpu_hours_utc_month","metered_ram_gb_hours_utc_month","volume_gb","remaining_month_hours"}
                .All(item=>Counter(Reports.Get(use,item)));
        }
        // Independent evidence about a retained row. Even a full set of fields is
        // descriptive only. It cannot certify a price, a free tier, or a grant.
        static void CrossChecks(RunRow row,Fields round,Fields errors) {
            var prior=Reports.Obj(round,"r1_reconciliation");
            row.PriorUnresolved=row.Review.PriorPending || Reports.Str(prior,"state")=="EXPIRED_NO_LIVE_RESOURCE" ||
                (errors!=null && (errors.ContainsKey("r1") || errors.ContainsKey("r1_audit"))) ||
                Reports.Str(prior,"last_successful_status")=="ACCEPTED" ||
                Reports.Str(prior,"last_successful_status")=="IN_PROGRESS";
            var prices=Reports.Obj(round,"estimates");
            row.UsageUnverified=new[]{"FORMAL","TEMP"}.Any(k=>Reason(Reports.Obj(prices,k),"LIVE_FREE_USAGE_UNVERIFIED"));
            if(errors==null)return;
            bool scope=errors.ContainsKey("compartments");
            bool traceOk=row.Review.Scan!=InventoryScan.Incomplete && row.Review.Scan!=InventoryScan.Inconsistent;
            row.Inventory=errors.ContainsKey("inventory")?Lookup.Failed:
                !scope && traceOk && HasInventory(Reports.Obj(round,"inventory"))?Lookup.Recorded:Lookup.Unknown;
            row.Usage=errors.ContainsKey("usage")?Lookup.Failed:
                !scope && row.Inventory==Lookup.Recorded && !row.UsageUnverified && HasUsage(Reports.Obj(round,"usage"))?
                Lookup.Recorded:Lookup.Unknown;
        }
        static QuoteObservation Quote(Fields e,string role) {
            var data=Reports.Obj(e,role);
            if(data==null || data.Count==0)return QuoteObservation.Absent;
            return Reason(data,NoPrice)?
                QuoteObservation.Missing:QuoteObservation.Unverified;
        }
        static string ReviewSignature(Fields o,Fields round) {
            // Bind both alternatives individually, including the actual price fields. Only the
            // digest enters the comparison. The viewer has no trust root or pricing authority.
            var b=new StringBuilder(2048);
            Canonical(b,Reports.Get(round,"estimates"));
            Canonical(b,Reports.Get(round,"errors"));
            Canonical(b,Reports.Get(round,"identity"));
            Canonical(b,Reports.Get(round,"read_quality"));
            Canonical(b,Reports.Get(round,"read_stages"));
            Canonical(b,Reports.Get(round,"identity_reads"));
            // Include presence. A missing trace is a legacy record, not an explicit null trace.
            foreach(string key in new[]{"inventory_reads","r1"}) {
                Canonical(b,round.ContainsKey(key));
                Canonical(b,Reports.Get(round,key));
            }
            Canonical(b,Reports.Get(o,"state"));
            Canonical(b,Reports.Get(Reports.Obj(o,"transition"),"reason"));
            Canonical(b,Reports.Get(Reports.Obj(o,"transition"),"at_utc"));
            Canonical(b,Reports.Get(Reports.Obj(o,"transition"),"state"));
            Canonical(b,Reports.Get(o,"polling_mode"));
            Canonical(b,Reports.Get(o,"next_check_utc"));
            Canonical(b,Reports.Get(o,"read_control"));
            Canonical(b,Reports.Get(o,"read_hold"));
            foreach(string name in new[]{"inventory","usage","compartments","work_requests","r1_reconciliation","r1_audit"}) {
                Canonical(b,round.ContainsKey(name));
                Canonical(b,Reports.Get(round,name));
            }
            Canonical(b,Reports.Get(o,"intent"));
            return Util.Digest(b.ToString());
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
            var errors=Reports.Obj(round,"errors");
            var mode=Reports.Str(o,"mode");
            if(mode!="MONITORING_ONLY" && mode!="AUTO_CREATE_ARMED" && mode!="INSTANCE_RUNNING")mode="unknown";
            var review=new RunReview(o,round,errors);
            var ended=Timestamp(Reports.Str(Reports.Obj(o,"transition"),"at_utc"));
            var duration=ended.UtcTicks-ts.UtcTicks;
            bool validDuration=ended.ToUnixTimeSeconds()<=now+30 && duration>=0 && duration<3600*TimeSpan.TicksPerSecond;
            var row=new RunRow {
                Scope=Util.Digest(region+"|"+tenant),Time=ts.ToUnixTimeSeconds(),Ticks=ts.UtcTicks,
                Domain=ad==null?null:Util.Digest(ad),Region=region,
                Evidence=Signature(cap,when),
                ReportTicks=when.UtcTicks,Interval=interval,Attempts=order,Authorized=authorization,Mode=mode,
                Key=hasId?Util.Digest(rid.Split('/')[0].ToLowerInvariant()):"",
                PrimaryQuote=Quote(Reports.Obj(round,"estimates"),"FORMAL"),
                AlternateQuote=Quote(Reports.Obj(round,"estimates"),"TEMP"),
                IdentityError=errors!=null && errors.ContainsKey("identity"),
                ReadHold=o.ContainsKey("read_hold") && !Object.Equals(Reports.Get(o,"read_hold"),false),
                ObservationOnly=review.Recheck,Review=review,
                RoundTicks=validDuration?(long?)duration:null,
                // Never reuse a classification which may change when a future time arrives.
                StableAtRead=ts.ToUnixTimeSeconds()<=now && reported<=now && ended.ToUnixTimeSeconds()<=now,
                IdentityReported=ad!=null && Reports.Str(identity,"region")==region,
                IntentReported=Reports.Get(o,"intent")!=null
            };
            CrossChecks(row,round,errors);
            // Classify historical reports at observation time. Never recycle a historical result as current inventory.
            var s=Reports.LocalParsed(o,Math.Max(row.Time,reported));
            row.Observation=s;
            if(reported>now+30)row.Problem=L.T("时间异常");
            else if(!Observations.KnownPair(Observations.Of(s,true,row.IdentityError)))row.Problem=ErrorText(round,s.Problem);
            else if(!hasId)row.Problem=L.T("标识未确认");
            else if(reported>row.Time+3600)row.Problem=L.T("报告延迟异常");
            row.Fingerprint=Util.Digest(String.Join("|",row.Scope,row.Domain,row.Evidence,row.Ticks,row.ReportTicks,interval,order,mode,authorization,
                row.Key,s.Id,s.Problem,s.A.Status,s.A.Count,s.B.Status,s.B.Count,row.Problem,row.PrimaryQuote,row.AlternateQuote,
                row.PriorUnresolved,row.IdentityError,row.IdentityReported,row.IntentReported,row.Inventory,row.Usage,row.UsageUnverified,ReviewSignature(o,round)));
            return row;
        }
    }
    internal sealed class RunTotals {
        public int Total,Good,Preferred,Fallback,BothEmpty,Gaps,IdentityErrors,Timed,Slow;
        public int Unknown {get{return Total-Good;}}
        public int Available {get{return Preferred+Fallback;}}
        public void Add(RunRow row) {
            ++Total;
            if(row.IdentityError)++IdentityErrors;
            if(row.RoundTicks.HasValue)++Timed;
            if(row.Slow)++Slow;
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
        public readonly Reliability Quality;
        public readonly RunTotals[] Hours=Enumerable.Range(0,24).Select(_=>new RunTotals()).ToArray();
        public readonly Dictionary<string,int> Issues=new Dictionary<string,int>();
        public readonly List<RunRow> LatestIssues=new List<RunRow>();
        public readonly long ReadAt;
        internal RunSignal ChangeSignal {get;private set;}
        internal LogPin Seal {get;private set;}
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
            if(Last.ReadHold)return L.S("检查暂停，需要人工核对","Check held for review");
            if(CounterProblem)return L.T("登记计数异常，需核对");
            if(Last.Mode=="MONITORING_ONLY" && Last.Authorized==false)return L.T("仅监控，自动创建关闭");
            if(Last.Slow)return L.S("本轮耗时较长，待核对","Slow round · check required");
            if(Last.ObservationOnly)return L.S("本轮仅供观察，待核对","Observation only · check required");
            if(Last.Mode=="AUTO_CREATE_ARMED" && Last.Authorized==true)
                return L.S("上游标记已开启，仍待核对","Marked enabled upstream · verify");
            if(Last.Mode=="INSTANCE_RUNNING" && Last.Authorized==false)return L.T("上游报告已有运行实例");
            return L.T("上游创建状态未确认");
        }
        RunHistory(long now) {ReadAt=now;Quality=new Reliability(now);}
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
        internal static void LocalFile(string path,string suffix) {
            Check(Util.LocalPath(path) && path.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)
                  && File.Exists(path) && (File.GetAttributes(path)&FileAttributes.Offline)==0,
                  L.T("请选择普通本机目录内的 ")+suffix+L.T(" 文件。网络、链接和占位文件不可用。"));
        }
        static string LogHash(string path,CancellationToken stop,LogPin pin=null) {
            LocalFile(path,".jsonl");
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var h=SHA256.Create())
            using(var prefix=pin==null?null:SHA256.Create()) {
                if(pin!=null && stream.Length<pin.Length)throw new HistoryReplaced();
                Check(stream.Length>0 && stream.Length<=MaxBytes,L.T("巡检日志为空或超过 256 MiB。"));
                byte[] block=new byte[65536];int n;int limit=(int)stream.Length;
                while(limit>0) {
                    stop.ThrowIfCancellationRequested();n=stream.Read(block,0,Math.Min(limit,block.Length));
                    Check(n>0,L.T("日志已改变，请重新读取。"));limit-=n;
                    h.TransformBlock(block,0,n,null,0);
                    if(pin!=null) {
                        long left=pin.Length-(stream.Position-n);
                        if(left>0)prefix.TransformBlock(block,0,(int)Math.Min(n,left),null,0);
                    }
                }
                if(pin!=null) {
                    prefix.TransformFinalBlock(new byte[0],0,0);
                    if(pin.Digest!=Convert.ToBase64String(prefix.Hash))throw new HistoryReplaced();
                }
                h.TransformFinalBlock(new byte[0],0,0);
                Check(stream.Position==stream.Length,L.T("日志已改变，请重新读取。"));
                return Convert.ToBase64String(h.Hash);
            }
        }
        internal static RunHistory FromRows(string state,IEnumerable<string> lines,long now,CancellationToken stop,Action<int> progress=null) {
            return Aggregate(state,lines,now,stop,progress,null);
        }
        static RunHistory Aggregate(string state,IEnumerable<string> lines,long now,CancellationToken stop,
                Action<int> progress,Func<string,RunRow> parse) {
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
                var row=parse==null?RunRow.Parse(line,now):parse(line);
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
                // Publish progress only. No partial observation is released.
                if(progress!=null && (records.Count&255)==0)progress(records.Count);
            }
            stop.ThrowIfCancellationRequested();
            if(h.Last==null || current.Fingerprint!=h.Last.Fingerprint)
                throw new RunDataError(L.T("状态与日志末行尚未同步。请确认文件来源，稍后手动刷新。"),true);
            foreach(var row in records) {
                stop.ThrowIfCancellationRequested();
                h.Quality.Add(row.Time,row.Interval,Observations.Of(row.Observation,row.Good,row.IdentityError),row.ObservationOnly,row);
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
            return ReadWithProgress(state,lines,now,stop,null);
        }
        internal static RunHistory ReadWithProgress(string state,string lines,long now,CancellationToken stop,Action<int> progress) {
            return ReadVerified(state,lines,now,stop,progress,null);
        }
        internal static RunHistory ReadVerified(string state,string lines,long now,CancellationToken stop,
                Action<int> progress,Func<string,RunRow> parse,LogPin pin=null) {
            LocalFile(state,".json");LocalFile(lines,".jsonl");
            string snapshot=Util.ReadSmall(state,Limit),oldHash=LogHash(lines,stop,pin);
            var signal=new RunSignal(snapshot,lines);
            RunHistory result;
            LocalFile(lines,".jsonl");
            using(var stream=new FileStream(lines,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,FileOptions.SequentialScan))
            using(var digest=SHA256.Create()) {
                long length=stream.Length;
                Check(length==signal.Length,L.T("日志已改变，请重新读取。"));
                Check(length>0 && length<=MaxBytes,L.T("巡检日志为空或超过 256 MiB。"));
                using(var copy=new CryptoStream(stream,digest,CryptoStreamMode.Read)) {
                    result=Aggregate(snapshot,ReadLines(copy,(int)length,stop),now,stop,progress,parse);
                    Check(copy.ReadByte()==-1 && Convert.ToBase64String(digest.Hash)==oldHash,L.T("读取期间日志有变化，请刷新。"));
                }
            }
            LocalFile(state,".json");
            Check(snapshot==Util.ReadSmall(state,Limit) && oldHash==LogHash(lines,stop),L.T("文件更新中，稍后请刷新。"));
            stop.ThrowIfCancellationRequested();
            result.ChangeSignal=signal;
            result.Seal=new LogPin(signal.Length,oldHash);
            return result;
        }
    }
}
