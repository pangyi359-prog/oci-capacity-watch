using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace CapacityWatch {
    // One inspector window, one previous successful pass. Only pre-aggregation values
    // are retained. No JSON text, persisted state, permissions or published results.
    internal sealed class RunRefresh {
        // Bound additional live rows even for a long, high-frequency local log.
        internal const int MaxEntries=16384;
        readonly object gate=new object();
        bool busy,closed;
        Batch previous;
        internal int Reused {get;private set;}
        internal int Retained {get{lock(gate)return previous==null?0:previous.Rows.Count;}}

        sealed class Entry {
            internal readonly string Digest;
            internal readonly RunRow Parsed;
            internal Entry(string digest,RunRow parsed){Digest=digest;Parsed=parsed;}
        }
        sealed class Batch {
            internal readonly List<Entry> Rows=new List<Entry>();
            readonly long observed;
            readonly bool english;
            readonly string state,log,culture;
            internal Batch(string state,string log,long now) {
                this.state=state;this.log=log;observed=now;
                english=L.English;culture=CultureInfo.CurrentCulture.Name;
            }
            internal bool SameContext(string state,string log,long now) {
                return now>=observed && now-observed<=3600 && english==L.English &&
                    culture==CultureInfo.CurrentCulture.Name && state==this.state && log==this.log;
            }
        }
        internal void Close() {
            lock(gate){closed=true;previous=null;Reused=0;}
        }
        internal RunHistory Read(string state,string log,long now,CancellationToken stop,Action<int> progress=null,LogPin pin=null) {
            Batch first;
            lock(gate) {
                if(closed)throw new ObjectDisposedException("RunRefresh");
                if(busy)throw new InvalidOperationException();
                busy=true;first=previous;previous=null;Reused=0;
            }
            try {
                stop.ThrowIfCancellationRequested();
                if(first!=null && !first.SameContext(state,log,now))first=null;
                var next=new Batch(state,log,now);
                int hits=0;
                Func<string,RunRow> parse=delegate(string line) {
                    int index=next.Rows.Count;
                    if(index>=MaxEntries)return RunRow.Parse(line,now);
                    // Strict UTF-8 decoding and line limits are always applied first.
                    // Match the exact input to the parser, never an ID or a file timestamp.
                    string key=Util.Digest(line);
                    var old=first!=null && index<first.Rows.Count?first.Rows[index]:null;
                    if(old!=null && old.Digest==key) {
                        ++hits;
                        next.Rows.Add(old);
                        return old.Parsed.CopyForDisplay();
                    }
                    var row=RunRow.Parse(line,now);
                    next.Rows.Add(row.StableAtRead?new Entry(key,row.CopyForDisplay()):null);
                    return row;
                };
                // The status is always parsed from scratch. Entire log, pairing, scope,
                // duplicate IDs, counters, order, rolling windows and age are rechecked.
                var data=RunHistory.ReadVerified(state,log,now,stop,progress,parse,pin);
                lock(gate) {
                    stop.ThrowIfCancellationRequested();
                    if(closed)throw new OperationCanceledException();
                    if(!next.SameContext(state,log,now))throw new RunDataError(L.S("显示语言已更改，请重新读取。","Language changed. Read the files again."));
                    previous=next;Reused=hits;
                }
                return data;
            } finally {
                lock(gate) busy=false;
            }
        }
    }
}
