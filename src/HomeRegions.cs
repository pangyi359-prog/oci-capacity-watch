using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CapacityWatch {
    // Public OC1 snapshot only. It never makes an account eligible without OCI and signed evidence.
    internal static class HomeRegions {
        internal const string Catalog="fd2a12b5d02d62819edb1775a09b32abbfdaba18488dfd8cb6d34b228589743e";
        sealed class Entry {
            internal string Key;
            internal int Count;
            internal bool Candidate;
        }
        static readonly Dictionary<string,Entry> records=Load();
        internal static string[] Names() {return records.Keys.OrderBy(k=>k,StringComparer.Ordinal).ToArray();}
        static Dictionary<string,Entry> Load() {
            var table=new Dictionary<string,Entry>(StringComparer.Ordinal);
            var raw=Encoding.ASCII.GetString(Sources.Resource("home-regions"));
            if(Util.Digest(raw)!=Catalog)throw new InvalidDataException();
            var keys=new HashSet<string>(StringComparer.Ordinal);
            foreach(var line in raw.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries)) {
                string[] row=line.Split('\t');
                if(row.Length!=4 || !Util.Region(row[0]) || !Regex.IsMatch(row[1],@"\A[A-Z]{3}\z") ||
                   !keys.Add(row[1]) || (row[2]!="1" && row[2]!="3") ||
                   (row[3]!="review" && row[3]!="monitor"))throw new InvalidDataException();
                table.Add(row[0],new Entry{Key=row[1],Count=row[2]=="1"?1:3,
                    Candidate=row[3]=="review" && row[0]!="ap-chuncheon-1"});
            }
            return table;
        }
        public static bool EligibleRegion(string region) {
            Entry e;return region!=null && records.TryGetValue(region,out e) && e.Candidate;
        }
        public static string Key(string region) {
            Entry e;return region!=null && records.TryGetValue(region,out e)?e.Key:"";
        }
        public static int Count(string region) {
            Entry e;return region!=null && records.TryGetValue(region,out e)?e.Count:0;
        }
        static Match Parts(string name) {
            return Regex.Match(name??"",@"\A([A-Za-z0-9]+):([A-Z0-9-]+)-AD-([1-9][0-9]?)\z");
        }
        public static bool Domain(string region,string name,bool ordering) {
            if(!Util.Region(region) || name==null || name.Length>84)return false;
            var m=Parts(name);
            if(!m.Success)return false;
            string prefix=m.Groups[2].Value;
            if(prefix!=region.ToUpperInvariant() && prefix!=Key(region) &&
               !(region=="us-ashburn-1" && prefix=="US-ASHBURN"))return false;
            return !ordering || (EligibleRegion(region) && Int32.Parse(m.Groups[3].Value)<=Count(region));
        }
        public static bool Complete(string region,string[] domains) {
            if(!EligibleRegion(region) || domains==null || domains.Length!=Count(region) ||
               !domains.All(ad=>Domain(region,ad,true)))return false;
            var parts=domains.Select(Parts).ToArray();
            return parts.Select(m=>m.Groups[1].Value+":"+m.Groups[2].Value).Distinct().Count()==1 &&
                   parts.Select(m=>m.Groups[3].Value).Distinct().Count()==domains.Length;
        }
    }
}
