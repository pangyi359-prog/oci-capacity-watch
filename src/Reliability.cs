using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CapacityWatch {
    // A compact, non-authoritative observation. There is deliberately no path from a
    // rollup, stored sample or recovery flag to a launch grant.
    internal enum Signal {
        Empty=0, First=1, Second=2, Both=3, Identity=4, Limit=5, Link=6, Other=7
    }

    internal static class Observations {
        internal const int MaxCount=43200;
        internal const long Month=30*86400L;
        static bool Known(Reading r) {
            return r!=null && ((r.Status==Capacity.Empty && r.Count==0) ||
                               (r.Status==Capacity.Available && r.Count>0));
        }
        internal static Signal Of(Sample s,bool accepted,bool identity) {
            if(identity)return Signal.Identity;
            if(s==null)return Signal.Other;
            if(s.Problem==Issue.Throttled)return Signal.Limit;
            if(s.Problem==Issue.Timeout || s.Problem==Issue.Connection)return Signal.Link;
            if(s.Problem==Issue.Auth || s.Problem==Issue.Forbidden)return Signal.Identity;
            if(!accepted || s.Problem!=Issue.None || !Known(s.A) || !Known(s.B))return Signal.Other;
            if(s.A.Status==Capacity.Available)return s.B.Status==Capacity.Available?Signal.Both:Signal.First;
            return s.B.Status==Capacity.Available?Signal.Second:Signal.Empty;
        }
        internal static bool KnownPair(Signal signal) {return (int)signal<=(int)Signal.Both;}
        // 16 low bits carry the nominal interval (12) and a non-sensitive result code (4).
        // The time is when this request finished. There are no tenant, request or host IDs.
        internal static long Pack(long time,int period,Signal kind) {
            if(time<=0 || time>253402214400L || period<60 || period>3600 || (uint)kind>7)
                throw new InvalidDataException();
            return (time<<16) | ((long)period<<4) | (uint)kind;
        }
        internal static long At(long value){return value>>16;}
        internal static int Period(long value){return (int)((value>>4)&4095);}
        internal static Signal Kind(long value){return (Signal)(value&15);}
        internal static bool Valid(List<long> entries) {
            if(entries==null || entries.Count>MaxCount)return false;
            long last=0;
            foreach(long value in entries) {
                if(At(value)<=last || At(value)>253402214400L || Period(value)<60 ||
                    Period(value)>3600 || (int)Kind(value)>7)return false;
                last=At(value);
            }
            return last==0 || last-At(entries[0])<Month;
        }
        internal static void Append(List<long> entries,long time,int period,Signal kind) {
            if(entries.Count!=0 && At(entries[entries.Count-1])>=time)throw new InvalidDataException();
            long stamp=Pack(time,period,kind);
            int n=0;
            while(n<entries.Count && At(entries[n])<=time-Month)n++;
            if(n>0)entries.RemoveRange(0,n);
            if(entries.Count>=MaxCount)throw new InvalidDataException();
            entries.Add(stamp);
        }
    }

    // Keep a per-session monotonic lower bound as well as the persisted UTC deadline.
    // Changing source and returning cannot shorten an active delay in the same session.
    internal sealed class RequestClock {
        readonly Dictionary<string,double> minimum=new Dictionary<string,double>(StringComparer.Ordinal);
        readonly Func<double> elapsed;
        internal RequestClock(Func<double> clock=null) {
            var origin=System.Diagnostics.Stopwatch.StartNew();
            elapsed=clock??new Func<double>(()=>origin.Elapsed.TotalSeconds);
        }
        internal static bool Skewed(long start,long end,double interval) {
            return end<start || interval<0 || Double.IsNaN(interval) || Math.Abs(end-start-interval)>5;
        }
        internal void Remember(Book b,long now) {
            double current=elapsed();
            foreach(var key in minimum.Where(x=>x.Value<=current).Select(x=>x.Key).ToArray())minimum.Remove(key);
            double old;
            minimum.TryGetValue(b.ScopeKey,out old);
            minimum[b.ScopeKey]=Math.Max(old,current+Math.Max(0,b.NextCloud-now));
        }
        internal long Earliest(Book b,long now) {
            double until;
            if(!minimum.TryGetValue(b.ScopeKey,out until))return b.NextCloud;
            return Math.Max(b.NextCloud,now+(long)Math.Ceiling(Math.Max(0,until-elapsed())));
        }
    }

    internal sealed class Tally {
        public int Count,Good,First,Second,Both,Identity,Limited,Link,Other;
        public int Unknown {get{return Count-Good;}}
        public int Empty {get{return Good-First-Second+Both;}}
        public int Selectable {get{return First+Second-Both;}}
        public int Fallback {get{return Second-Both;}}
        public string Validity {
            get {
                if(Count==0)return "—";
                if(Unknown>0 && Good*1000L>Count*999L)return ">99.9%";
                if(Good>0 && Good*1000L<Count)return "<0.1%";
                return (100.0*Good/Count).ToString("0.0",Util.Inv)+"%";
            }
        }
        public void Add(Signal kind) {
            Count++;
            if(Observations.KnownPair(kind))Good++;
            switch(kind) {
                case Signal.First:First++;break;
                case Signal.Second:Second++;break;
                case Signal.Both:First++;Second++;Both++;break;
                case Signal.Identity:Identity++;break;
                case Signal.Limit:Limited++;break;
                case Signal.Link:Link++;break;
                case Signal.Other:Other++;break;
            }
        }
    }

    internal sealed class Coverage {
        internal readonly Tally All=new Tally();
        internal readonly Tally[] Days,Segments,Hours;
        internal readonly long AsOf;
        internal long FirstAt,LastAt,LastPrimary,LastSecondary,LongestSpacing,LastUnknown,LastRecovery;
        internal int Gaps,LongestRun,CurrentRun,Recovered,Deferred,Interrupted;
        // These counts exist only for paired files. They can overlap, unlike the
        // mutually exclusive outcome categories for the two capacity targets.
        internal int InventoryFailures,UsageFailures,InventoryUnknown,UsageUnknown,MixedReads;
        internal long LastMixed;
        internal string FileCounts() {
            return String.Format(Util.Inv,"{0} | {1} {2} | {3} {4} | {5}",Days.Length*24,
                InventoryFailures,UsageFailures,InventoryUnknown,UsageUnknown,MixedReads);
        }
        internal int DaysObserved {get{return Days.Count(x=>x.Count>0);}}
        int priorInterval;
        internal Coverage(int days,long now) {
            if(days!=1 && days!=7 && days!=30)throw new ArgumentOutOfRangeException();
            Days=Enumerable.Range(0,days).Select(_=>new Tally()).ToArray();
            Segments=Enumerable.Range(0,4).Select(_=>new Tally()).ToArray();
            Hours=Enumerable.Range(0,days==1?24:0).Select(_=>new Tally()).ToArray();
            AsOf=now;
        }
        internal void Record(long time,int interval,Signal kind,bool deferred,RunRow fileRow) {
            long age=AsOf-time;
            if(time<=0 || age<0 || age>=Days.Length*86400L)return;
            int bucket=Days.Length-1-(int)(age/86400L);
            Days[bucket].Add(kind);
            if(Hours.Length!=0)Hours[23-(int)(age/3600)].Add(kind);
            Segments[DateTimeOffset.FromUnixTimeSeconds(time).ToLocalTime().Hour/6].Add(kind);
            bool gap=All.Count!=0 && time-LastAt>2L*priorInterval;
            if(All.Count==0)FirstAt=time;
            else LongestSpacing=Math.Max(LongestSpacing,time-LastAt);
            if(gap) {
                Gaps++;
                if(CurrentRun!=0)Interrupted++;
                CurrentRun=0;
            }
            LastAt=time;priorInterval=interval;All.Add(kind);
            if(deferred)Deferred++;
            if(fileRow!=null) {
                if(fileRow.Inventory==Lookup.Failed)InventoryFailures++;
                if(fileRow.Usage==Lookup.Failed)UsageFailures++;
                if(fileRow.Inventory==Lookup.Unknown)InventoryUnknown++;
                if(fileRow.Usage==Lookup.Unknown)UsageUnknown++;
                if(Observations.KnownPair(kind) && (fileRow.Inventory==Lookup.Failed || fileRow.Usage==Lookup.Failed)) {
                    MixedReads++;LastMixed=time;
                }
            }
            if(!Observations.KnownPair(kind)) {
                LastUnknown=time;CurrentRun++;LongestRun=Math.Max(LongestRun,CurrentRun);
            } else {
                if(CurrentRun>0){Recovered++;LastRecovery=time;}
                CurrentRun=0;
                if(kind==Signal.First || kind==Signal.Both)LastPrimary=time;
                if(kind==Signal.Second || kind==Signal.Both)LastSecondary=time;
            }
        }
    }
    internal sealed class Reliability {
        internal readonly Coverage Day,Week,Month;
        internal int Ahead;
        internal Reliability(long now) {
            Day=new Coverage(1,now);Week=new Coverage(7,now);Month=new Coverage(30,now);
        }
        internal void Add(long time,int interval,Signal kind,bool deferred=false,RunRow fileRow=null) {
            if(time>Day.AsOf){Ahead++;return;}
            if(time<=Day.AsOf-Observations.Month)return;
            Day.Record(time,interval,kind,deferred,fileRow);
            Week.Record(time,interval,kind,deferred,fileRow);
            Month.Record(time,interval,kind,deferred,fileRow);
        }
        internal static Reliability Direct(Book book,long now) {
            var r=new Reliability(now);
            foreach(long value in book.Pulses)
                r.Add(Observations.At(value),Observations.Period(value),Observations.Kind(value));
            return r;
        }
        internal string Plain() {
            var lines=new List<string>{"WINDOW HOURS | ROWS VALID UNKNOWN | PRIMARY SECONDARY BOTH FALLBACK EMPTY | IDENTITY RATE LINK OTHER | LONG_GAPS"};
            foreach(var w in new[]{Day,Week,Month}) {
                var a=w.All;
                lines.Add(String.Format(Util.Inv,"{0} | {1} {2} {3} | {4} {5} {6} {7} {8} | {9} {10} {11} {12} | {13}",
                    w.Days.Length*24,a.Count,a.Good,a.Unknown,a.First,a.Second,a.Both,a.Fallback,a.Empty,a.Identity,a.Limited,a.Link,a.Other,w.Gaps));
            }
            lines.Add("FUTURE_ROWS_EXCLUDED="+Ahead.ToString(Util.Inv));
            return String.Join("\r\n",lines);
        }
    }
}
