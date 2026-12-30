using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Fields=System.Collections.Generic.Dictionary<string,object>;

namespace CapacityWatch {
    // The framework deserializer otherwise accepts duplicate properties. Validate before projecting.
    internal sealed class JsonInput {
        readonly string text;
        int pos;
        static readonly Regex Number=new Regex(@"\G-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[Ee][+-]?[0-9]+)?");
        JsonInput(string s) {text=s;}
        void Space(){while(pos<text.Length && " \t\r\n".IndexOf(text[pos])>=0)pos++;}
        bool Take(char c){ Space();if(pos==text.Length || text[pos]!=c)return false;pos++;return true; }
        void Require(bool v){if(!v)throw new InvalidDataException();}
        string Quoted(bool key) {
            Require(Take('"'));int start=pos-1;
            while(pos<text.Length) {
                char c=text[pos++]; Require(c>=(char)32);
                if(c=='"') {
                    if(!key)return "";
                    int len=pos-start-2;
                    if(text.IndexOf('\\',start+1,len)<0)return text.Substring(start+1,len);
                    return Util.Json().Deserialize<string>(text.Substring(start,pos-start));
                }
                if(c!='\\')continue;
                Require(pos<text.Length);
                char e=text[pos++];
                if(e=='u') {
                    for(int n=0;n<4;n++)Require(pos<text.Length && Uri.IsHexDigit(text[pos++]));
                }else Require("\"\\/bfnrt".IndexOf(e)>=0);
            }
            throw new InvalidDataException();
        }
        void Node(int depth) {
            Require(depth<32);Space();Require(pos<text.Length);
            if(Take('{')) {
                var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if(Take('}'))return;
                do {
                    string k=Quoted(true);
                    Require(!String.Equals(k,"__type",StringComparison.OrdinalIgnoreCase) && keys.Add(k));
                    Require(Take(':'));Node(depth+1);
                }while(Take(','));
                Require(Take('}'));return;
            }
            if(Take('[')) {
                if(Take(']'))return;
                do {Node(depth+1);}while(Take(','));
                Require(Take(']'));return;
            }
            if(text[pos]=='"'){Quoted(false);return;}
            foreach(var literal in new[]{"true","false","null"}) {
                if(String.CompareOrdinal(text,pos,literal,0,literal.Length)==0){pos+=literal.Length;return;}
            }
            var m=Number.Match(text,pos); Require(m.Success && m.Length<=60);pos+=m.Length;
        }
        public static T Parse<T>(string text) {
            if(String.IsNullOrEmpty(text) || text.Length>1048576)throw new InvalidDataException();
            var p=new JsonInput(text);p.Node(0);p.Space();p.Require(p.pos==text.Length);
            return Util.Json().Deserialize<T>(text);
        }
    }
    internal static class Reports {
        public static object Get(Fields f,string name) {
            object x;return f!=null && f.TryGetValue(name,out x) ? x : null;
        }
        public static Fields Obj(Fields f,string name) {return Get(f,name) as Fields;}
        public static string Str(Fields f,string name) {return Get(f,name) as string;}
        public static int Num(Fields f,string name,int fallback=-1) {
            object v=Get(f,name);return v is int ? (int)v:fallback;
        }
        static long Stamp(string text) {
            DateTimeOffset t;
            if(!Regex.IsMatch(text??"",@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(Z|[+-][0-9]{2}:[0-9]{2})\z") ||
               !DateTimeOffset.TryParse(text,Util.Inv,DateTimeStyles.None,out t))return 0;
            return t.ToUnixTimeSeconds();
        }
        static Issue ApiError(Fields e) {
            switch(Num(e,"http")) {
                case 401:return Issue.Auth;
                case 403:return Issue.Forbidden;
                case 429:return Issue.Throttled;
                case 408:case 504:return Issue.Timeout;
            }
            switch(Str(e,"code")) {
                case "InvalidConfig":case "ProfileNotFound":return Issue.Configuration;
                case "ReadTimeout":case "ConnectTimeout":case "Timeout":return Issue.Timeout;
                case "RequestException":case "ConnectionError":return Issue.Connection;
                case "TooManyRequests":return Issue.Throttled;
                case "NotAuthenticated":return Issue.Auth;
                default:return Issue.Service;
            }
        }
        static Reading ReadOne(Fields rows,string key,string requestedFd) {
            var list=Get(rows,key) as System.Collections.IList;
            if(list==null || list.Count==0 || list.Count>3)return new Reading();
            var seen=new HashSet<string>();int best=-1,unsupported=0;
            foreach(var x in list) {
                var row=x as Fields;
                // Null explicitly means one aggregate result. A missing scope cannot prove shortage.
                if(row==null || !row.ContainsKey("fault_domain"))return new Reading();
                string fd=Str(row,"fault_domain")??"";
                if(Get(row,"fault_domain")!=null && String.IsNullOrEmpty(fd))return new Reading();
                if(fd!="" && !Regex.IsMatch(fd,@"\AFAULT-DOMAIN-[123]\z"))return new Reading();
                if(requestedFd!=null && requestedFd!=fd)return new Reading();
                if(!seen.Add(fd) || (list.Count>1 && fd==""))return new Reading();
                int count=Num(row,"available_count");
                if(Get(row,"available_count")!=null && count<0)return new Reading();
                switch(Str(row,"status")) {
                    case "AVAILABLE":
                        if(count<=0)return new Reading();
                        best=Math.Max(best,count);break;
                    case "OUT_OF_HOST_CAPACITY":if(count>0)return new Reading(); break;
                    case "HARDWARE_NOT_SUPPORTED":if(count>0)return new Reading(); unsupported++;break;
                    default:return new Reading();
                }
            }
            if(requestedFd==null && !seen.Contains("") && seen.Count<3 && best<0)return new Reading();
            if(unsupported==list.Count)return new Reading(Capacity.Unsupported);
            if(unsupported!=0)return new Reading();
            if(best>0)return new Reading(Capacity.Available,best);
            return new Reading(Capacity.Empty,0);
        }
        static Sample Project(Fields cap,string region,long start,long now,int interval,string fd) {
            long report=Stamp(Str(cap,"generated_at"));
            var id=Str(cap,"request_id");
            if(start<=0 || report<=0 || String.IsNullOrWhiteSpace(id) || id.Length>300 ||
               interval<1 || interval>3600)return Sample.Bad(Issue.Invalid,now,region);
            if(start>now+30 || report>now+30 || report<start-60)return Sample.Bad(Issue.Clock,now,region);
            if(fd!=null) {
                // Same family rule as the independent Python recheck. Different suffixes
                // or letter casing cannot establish a new direct observation.
                if(!Regex.IsMatch(id,@"\A[A-Za-z0-9_.:-]+(?:/[A-Za-z0-9_.:-]+)*\z"))
                    return Sample.Bad(Issue.Protocol,now,region);
                id=id.Split('/')[0].ToLowerInvariant();
            }
            var rows=Obj(cap,"rows");
            var s=new Sample{Checked=start,Received=now,Report=report,Period=interval,
                Expires=Math.Max(start+interval+Math.Max(60,interval/2),report+60),
                Region=region,Id=Util.Digest("report|"+id),A=ReadOne(rows,"FORMAL",fd),B=ReadOne(rows,"TEMP",fd)};
            if(s.A.Status==Capacity.Unknown || s.B.Status==Capacity.Unknown)s.Problem=Issue.Partial;
            return s.Display(now);
        }
        public static Sample Local(string json,long now) {
            try {return LocalParsed(JsonInput.Parse<Fields>(json),now);}
            catch {return Sample.Bad(Issue.Invalid,now);}
        }
        internal static Sample LocalParsed(Fields o,long now) {
            try {
                long start=Stamp(Str(o,"checked_at_utc"));
                var region=Str(o,"region");
                if(!Util.Region(region) || start<=0)return Sample.Bad(Issue.Invalid,now);
                var r=Obj(o,"round");var errors=Obj(r,"errors");
                var ident=Obj(r,"identity");
                if(r==null || (Get(r,"errors")!=null && errors==null))return Sample.Bad(Issue.Invalid,now,region);
                if(Get(ident,"region")!=null && Str(ident,"region")!=region)return Sample.Bad(Issue.Scope,now,region);
                int interval=Num(o,"interval_seconds");
                if(interval<15 || interval>3600)return Sample.Bad(Issue.Invalid,now,region);
                if(o.ContainsKey("read_hold") && !Object.Equals(Get(o,"read_hold"),false))
                    return Sample.Bad(Issue.Service,now,region);
                foreach(var category in new[]{"identity","capacity","initialization","coordinator","read_control"}) {
                    if(errors!=null && errors.ContainsKey(category)) {
                        var bad=Sample.Bad(ApiError(Obj(errors,category)),now,region);
                        bad.Checked=start;bad.Id=Util.Digest("error|"+start+"|"+bad.Problem);
                        return bad;
                    }
                }
                if(Obj(r,"capacity")==null)return Sample.Bad(Issue.Missing,now,region);
                Sample sample=Project(Obj(r,"capacity"),region,start,now,interval,null);
                sample.Origin=new ReportOrigin(Get(o,"auto_create_allowed") as bool?,
                    Num(o,"launch_attempts"),interval,sample.Report-start);
                return sample;
            }catch {return Sample.Bad(Issue.Invalid,now);}
        }
        public static Sample Bridge(string json,Settings cfg,long start,long now,string nonce) {
            try {
                var o=JsonInput.Parse<Fields>(json);
                if(Num(o,"version")!=1 || Str(o,"nonce")!=nonce)return Sample.Bad(Issue.Protocol,now,cfg.Region);
                string error=Str(o,"error");
                if(o.ContainsKey("error")) {
                    Issue kind;
                    switch(error) {
                        case "auth":kind=Issue.Auth;break;
                        case "forbidden":kind=Issue.Forbidden;break;
                        case "throttle":kind=Issue.Throttled;break;
                        case "timeout":kind=Issue.Timeout;break;
                        case "connection":kind=Issue.Connection;break;
                        case "configuration":kind=Issue.Configuration;break;
                        case "dependency":kind=Issue.Dependency;break;
                        case "invalid":kind=Issue.Protocol;break;
                        case "scope":kind=Issue.Scope;break;
                        default:kind=Issue.Service;break;
                    }
                    var bad=Sample.Bad(kind,now,cfg.Region);
                    int delay=o.ContainsKey("retry_after")?Num(o,"retry_after"):0;
                    if(delay<0)return Sample.Bad(Issue.Protocol,now,cfg.Region);
                    if(delay>0)bad.RetryAfter=now+delay;
                    bad.Checked=start;return bad;
                }
                if(Str(o,"region")!=cfg.Region || Str(o,"domain")!=cfg.Domain || Str(o,"fd")!=cfg.Fault ||
                   Str(o,"primary")!=cfg.Primary.Key() || Str(o,"secondary")!=cfg.Secondary.Key())
                    return Sample.Bad(Issue.Scope,now,cfg.Region);
                return Project(Obj(o,"capacity"),cfg.Region,start,now,cfg.Interval,cfg.Fault);
            }catch {return Sample.Bad(Issue.Protocol,now,cfg.Region);}
        }
        public static Sample Demo(int variant,long now) {
            var s=new Sample{Checked=now-3,Report=now-1,Received=now,Expires=now+120,Period=30,Region="ap-osaka-1",
                Id=Util.Digest("demo-"+Guid.NewGuid().ToString("N")),A=new Reading(Capacity.Empty,0),B=new Reading(Capacity.Empty,0)};
            if(variant==1)s.B=new Reading(Capacity.Available,2);
            if(variant==2)s.A=new Reading(Capacity.Available,1);
            if(variant==3 || variant==4) {
                s.Problem=variant==3?Issue.Throttled:Issue.Timeout;
                s.Report=0;s.A=new Reading();s.B=new Reading();
            }
            if(variant==5) {s.Problem=Issue.Partial;s.A=new Reading();s.B=new Reading(Capacity.Available,1);}
            return s;
        }
    }
}
