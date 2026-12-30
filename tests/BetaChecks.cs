using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace CapacityWatch {
    internal static partial class Tests {
        static void BetaChecks() {
            int first=passed.Count;
            var fixture=TempDir();
            var vc=Path.Combine(fixture,"vcruntime140.dll");
            var vc1=Path.Combine(fixture,"vcruntime140_1.dll");
            Expect(!Portable.HasSystemRuntime(fixture),"beta missing runtime pair");
            File.WriteAllText(vc,"marker only");
            Expect(!Portable.HasSystemRuntime(fixture),"beta base DLL alone insufficient");
            File.WriteAllText(vc1,"marker only");
            Expect(Portable.HasSystemRuntime(fixture),"beta both file markers present");
            File.Delete(vc);
            Expect(!Portable.HasSystemRuntime(fixture),"beta extension DLL alone insufficient");
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"CapacityWatch.exe");
            // Keep the two historic check IDs. Require the target product version and file build.
            var version=FileVersionInfo.GetVersionInfo(file);
            Expect(version.ProductVersion=="0.8.0" && version.FileVersion=="0.8.0.8","beta executable identity");
            var demo=View(new Settings());
            try {
                Expect(demo.Window.Title=="OCI Capacity Watch · 0.8.0","beta visible in window title");
            } finally {demo.Window.Close();}
            foreach (var region in new[]{"ap-tokyo-1","ap-singapore-1","ap-seoul-1"}) {
                var c=Bundled(region);
                var gate=new LaunchGate();
                Expect(LaunchGate.Supported(c) && !gate.Enabled && !gate.Enable(c,"","",true,true) &&
                    !gate.Valid(c,"","",Util.Now),"beta unverified home cannot arm "+region);
            }
            if(passed.Count-first!=9)throw new Exception("Incomplete beta desktop checks");
            Console.WriteLine("BETA_DESKTOP 9");
        }

        static void BetaBoardChecks() {
            int first=passed.Count;
            var store=new LocalStore(TempDir());
            var current=new Session(store,new Settings());
            var calls=new List<string>();var alerts=new List<string>();int observed=0;
            var regions=new[]{"ap-tokyo-1","ap-singapore-1","ap-seoul-1","ap-osaka-1"};
            Func<Settings,int,CancellationToken,Sample> offline=delegate(Settings c,int index,CancellationToken token) {
                calls.Add(c.Region);
                var s=Live(2,Util.Now);s.Region=c.Region;
                return s;
            };
            var board=new RegionBoard(store,current,(c,s)=>alerts.Add(c.Region+"="+s.Region),offline);
            foreach(var region in regions) {
                var c=Bundled(region);c.Alerts=true;
                Expect(c.Validate()==null && board.Add(c),"beta add live-style scope "+region);
                board.Rows.Last().Run.Observed+=s=>observed++;
            }
            Expect(!board.Add(Bundled("ap-mumbai-1")),"beta board fifth scope refused");
            Wait(board.Check(()=>{}));
            Expect(calls.SequenceEqual(regions),"beta serial board checks");
            Expect(alerts.SequenceEqual(regions.Select(x=>x+"="+x)),"beta per-region alert identity");
            Expect(observed==0 && !current.Watching,"beta board availability never authorizes creation");
            Wait(board.Check(()=>{}));
            Expect(calls.Count==4 && alerts.Count==4 && observed==0,"beta cooling avoids duplicate alerts");
            if(passed.Count-first!=9)throw new Exception("Incomplete beta board checks");
            Console.WriteLine("BETA_BOARD 9");
        }
    }
}
