using System;
using System.Windows;
using System.Windows.Controls;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    internal sealed partial class Dashboard {
        int KitResult {get{return inspecting?-2:checkResult??-1;}}
        long kitChecked;
        internal Func<int> ProbeFixture {get;set;}
        internal bool CheckingKit {get{return inspecting;}}
        internal static string KitResultText(int status) {
            switch(status) {
                case -1:return L.S("不读取云账户。仅检查本机的内置环境、依赖和服务脚本。","Checks the bundled runtime, libraries and bridge files without using an account.");
                case -2:return L.S("正在逐项核对本机文件，请等待结果。","Checking local package files. Please wait.");
                case 0:return L.S("内置环境和服务脚本通过本机自检。云端权限、费用和容量仍需单独核实。","Bundled runtime and bridge passed locally. Access, cost and stock are unverified.");
                case 10:return L.S("未检测到内置环境。查看报告仍可用。需要直连时请完整解压便携包。","No bundled runtime. File viewing still works. Extract the full portable package for direct reads.");
                case 11:return L.S("无法确认文件完整性。保留现有资料，改用全新目录解压核对，不要覆盖原文件。","Files could not be verified. Keep existing files and extract a verified copy to an empty folder.");
                case 12:return L.S("内置环境未正常启动或依赖不完整。请完整解压，再查看便携说明。","Runtime or imports failed. Extract all files and see the portable notes.");
                case 13:return L.S("本机检查超时。稍后手动重试，不要启动多个副本。","Local check timed out. Retry later with one copy open.");
                case 14:return L.S("缺少 Windows x64 运行库。请查看便携说明中的微软官方安装指引。","Windows x64 runtime missing. See Microsoft's installer linked in the portable notes.");
                default:return L.S("自检没有得到确定结果。请保留原文件，核对便携说明。","Check inconclusive. Preserve files and see the portable notes.");
            }
        }
        bool KitAllowed {
            get{return !closing && !Run.Watching && !Run.Pending && !BusyAction &&
                !boardBusy && !sending && !inspecting && !gate.Enabled && gate.Review==null;}
        }
        async void CheckKit(){await CheckPackage();}
        FrameworkElement PackageCard() {
            var panel=new StackPanel();
            var head=new DockPanel();
            var button=Btn(inspecting?L.S("检查中…","Checking…"):L.S("检查程序包","Check package"),CheckKit);
            button.Name="CheckBundle";button.IsEnabled=KitAllowed;DockRight(head,button);
            head.Children.Add(T(L.S("离线自检","Local self-check"),16,"#193962",true));panel.Children.Add(head);
            string prefix=kitChecked>0?Util.At(kitChecked,"MM-dd HH:mm")+"    ·    ":"";
            var detail=BodyLine(prefix+KitResultText(KitResult),KitResult==0?"#007055":KitResult<0?"#48607D":"#975116");
            detail.Name="KitResult";panel.Children.Add(detail);
            if(!KitAllowed && !inspecting)panel.Children.Add(BodyLine(
                L.S("本机检查仅在此窗口空闲时可用。外部监控保持原样。","Available when this window is idle. External monitors are unaffected."),"#596D88",12));
            var card=PanelCard(panel);card.Margin=new Thickness(0,12,0,0);return card;
        }
        string RecoveryNote() {
            if(Run.Options.Mode!=Modes.Cloud)return "";
            if(Run.History.OpenRead && !Run.Pending)
                return L.S("上一轮未完成。恢复后的首份有效报告仅作观察。","Previous read incomplete. The first clean pair is for observation only.");
            if(Run.History.Recovery==1)
                return L.S("下一份完整的新报告只能用于观察和提醒，不会触发创建。","The next fresh complete pair is for observation and alerts only.");
            if(Run.History.Recovery==2)
                return L.S("已恢复读取，等待另一份新的双档报告。首份恢复报告不会触发创建。","Read restored. Waiting for a different fresh pair. The recovery sample cannot trigger creation.");
            return "";
        }
        FrameworkElement PulseCard(Reliability history) {
            var panel=new StackPanel();
            panel.Children.Add(T(L.S("直连记录  ·  滚动统计","Direct checks  ·  rolling windows"),16,"#16375D",true));
            var boxes=new Tiles{Rows=1,Columns=3,Margin=new Thickness(-4,10,-4,4)};
            foreach(var w in new[]{history.Day,history.Week,history.Month}) {
                var a=w.All;
                var p=new StackPanel();
                var unit=w.Days.Length==1?L.S("24 小时","24 hours"):w.Days.Length+L.S(" 天"," days");
                p.Children.Add(BodyLine(unit+"   ·   "+L.S("有效占比","valid"),"#445E7F"));
                p.Children.Add(BodyLine(a.Validity,"#164FBB",20));
                p.Children.Add(BodyLine(L.S("有效 / 记录  ","Valid / all  ")+a.Good+" / "+a.Count));
                p.Children.Add(BodyLine(L.S("可选 / 仅备选  ","Stock / fallback  ")+a.Selectable+" / "+a.Fallback,"#086950"));
                p.Children.Add(BodyLine(L.S("未确认 / 长间隔  ","Unknown / gaps  ")+a.Unknown+" / "+w.Gaps,"#955011"));
                var box=Plinth(p);box.Margin=new Thickness(4,0,4,0);boxes.Children.Add(box);
            }
            panel.Children.Add(boxes);
            var d=history.Day.All;
            Detail(panel,L.S("24 小时未确认","Unknown in 24 h"),
                L.S("身份或权限 ","Identity or access ")+d.Identity+L.S("   ·   限流 ","   ·   Rate limit ")+d.Limited+
                L.S("   ·   连接或超时 ","   ·   Network or timeout ")+d.Link+L.S("   ·   其他 ","   ·   Other ")+d.Other);
            var span=history.Month;
            panel.Children.Add(BodyLine(span.All.Count==0?
                L.S("等待本版本第一轮直连记录。","Waiting for the first direct check in this version."):
                L.S("已留存  ","Retained  ")+Util.At(span.FirstAt,"MM-dd HH:mm")+"  →  "+Util.At(span.LastAt,"MM-dd HH:mm")+
                L.S("    ·    末尾连续未确认  ","    ·    Trailing unknowns  ")+span.CurrentRun));
            panel.Children.Add(BodyLine(L.S("按已完成的直连请求统计。相邻记录超过上轮周期两倍计长间隔，含暂停与退避。","Completed direct checks only. Intervals over twice the prior period include pauses and cooldowns."),"#536985",12));
            var card=PanelCard(panel);card.Margin=new Thickness(0,12,0,0);return card;
        }
    }
}
