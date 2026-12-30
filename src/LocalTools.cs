using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    internal sealed partial class Dashboard {
        string activeTools;
        bool showReport;
        readonly Button[] helpers=new Button[2];
        static TextBlock BodyLine(string s,string ink="#516784",double size=13) {
            var label=T(s,size,ink);
            label.TextWrapping=TextWrapping.Wrap;label.LineHeight=Math.Ceiling(size*1.56);
            label.Margin=new Thickness(0,4,0,0);return label;
        }
        static void Detail(Panel panel,string label,string value,string color="#1D3858") {
            var row=new DockPanel{Margin=new Thickness(0,9,0,0)};
            var left=T(label,13,"#536888");left.Width=137;left.VerticalAlignment=VerticalAlignment.Top;
            left.Margin=new Thickness(0,1,5,0);DockPanel.SetDock(left,Dock.Left);row.Children.Add(left);
            var data=BodyLine(value,color);data.Margin=new Thickness(0);row.Children.Add(data);
            panel.Children.Add(row);
        }
        void SetupLocalTools() {
            for(int i=0;i<2;i++){
                int num=i;
                var btn=new Button{Style=StyleOf("Nav"),Name="Tool"+(i+9)};
                helpers[i]=btn;
                btn.Click+=delegate {Page(9+num);};
                Ui<StackPanel>("LocalTools").Children.Add(btn);
            }
            Ui<Button>("OpenHealth").Click+=delegate {Page(9);};
            PrepareSteps();
        }
        void LocalToolLabels(string[] labels) {
            NameButton("OpenHealth",L.S("查看诊断  ›","Diagnostics  ›"));
            for(int i=0;i<2;i++){
                var btn=helpers[i];
                bool current=page==9+i;
                string ink=current?"#FFFFFF":"#C1CEE4";
                btn.Background=B(current?"#215BE0":"#0010213C");
                var row=H();
                var glyph=Paint.Icon(i==0?"M2 12 H6 L10 3 L14 20 L18 12 H22":"M3 2 H20 V22 H3 Z M6 6 H17 M7 11 H8 M12 11 H13 M16 11 H17 M7 16 H8 M12 16 H13 M16 16 H17",ink,17);
                glyph.Margin=new Thickness(0,0,13,0);
                row.Children.Add(glyph);row.Children.Add(T(labels[9+i],14,ink,current));
                btn.Content=row;Describe(btn,labels[i+9]);
            }
        }
        void WelcomeTools(Panel holder) {
            var line=new WrapPanel{Margin=new Thickness(0,12,0,0)};
            var calc=Btn(L.S("试算一台 A1 的用量","Estimate one A1"),delegate{Page(10);});
            var health=Btn(L.S("查看状态诊断","Check status"),delegate{Page(9);});
            foreach(var b in new[]{calc,health}) { b.Style=StyleOf("Link");line.Children.Add(b); }
            line.Children.Add(BodyLine(L.S("两项都不联网，不需要签名或账号。","Both tools work offline. No account required.")));
            holder.Children.Add(line);
        }
        string Recommendation(Sample s) {
            if(Run.WriteBlocked)return LocalSummary.Next(Issue.Disk);
            if(Run.Pending)return LocalSummary.Next(Issue.Busy);
            if(s!=null && s.Problem!=Issue.None)return LocalSummary.Next(s.Problem);
            if(RecoveryNote()!="")return RecoveryNote();
            if(Run.Options.Mode==Modes.Demo)return L.S("模拟数据。要查看真实库存，请在快速开始中选择报告或设置 OCI。","Sample data. Choose a file or set up OCI in Quick start to see real results.");
            if(s==null)return Run.Watching?L.S("等待本次监控的第一份报告。","Waiting for a new report."):
                L.S("还没有新结果。点击「立即检查」仅读取一次。","No new result. Use Check now for a single read.");
            if(s.Winner()!=0)return L.S("库存可能随时变化。可用数量不代表免费资格或预留成功。","Reported capacity can change. It does not prove free usage or a reservation.");
            if(!s.Negative())return L.S("当前组合不受支持。请核对区域、可用域和规格。","Check the region, AD and shapes. This combination is not supported.");
            if(Run.Options.Mode==Modes.Local)return L.S("两档明确缺货。更新由原程序负责，这里不会向云端重发。","Both shapes are out. Updates come from the source app. No cloud retries here.");
            return Run.Watching?L.S("两档明确缺货。等待下一轮，不需要重复刷新。","Both targets are out. Wait for the next scheduled check."):
                L.S("两档明确缺货。选择「开始监控」可以持续查看。","Both targets are out. Click Start monitoring for periodic checks.");
        }
        void RefreshLocalTools(long now) {
            if(page==3) {
                bool busy=Run.Pending || BusyAction || Run.Watching || gate.Enabled;
                foreach(var key in new[]{"SetupSteps","StepNext","StepBack","ExitSteps"})Ui<Button>(key).IsEnabled=!busy;
                return;
            }
            if(page==10) {
                if(activeTools==null) {activeTools="planner";DrawPlanner(now);}
                else RefreshHorizon(now);
                return;
            }
            if(page!=0 && page!=9)return;
            Sample s=Run.Latest==null?null:Run.Latest.Display(now);
            if(page==0) {
                bool amber=Run.WriteBlocked || (s!=null && s.Problem!=Issue.None);
                Set("LiveTip",Recommendation(s));
                Ui<TextBlock>("LiveTip").Foreground=B(amber?"#87470C":"#244778");
                Ui<Border>("ActionRibbon").Background=B(amber?"#FFF0D8":"#E7EFFF");
                return;
            }
            bool held=terminal || Locked;
            var a=new ActivitySummary(Run.History,now);
            // Never print this key. It is an in-memory repaint marker, not evidence.
            string stamp=String.Join("|",new object[]{
                L.English, Run.Pending,Run.Watching,Run.WriteBlocked,Run.Cooling(now),Run.History.Rows.Count,
                Run.History.Failures,Run.Options.Mode,gate.Enabled,gate.Review!=null,BusyAction,held,submitting,
                s==null?"-":s.Problem.ToString(),s==null?0:s.Checked,s==null?0:s.Winner(),
                Run.History.OpenRead,Run.History.Recovery,Run.History.Pulses.Count,
                inspecting,KitResult,KitAllowed,page==9 && Run.Options.Mode==Modes.Cloud?now/60:0,
                a.Total,a.Primary,a.Fallback,a.Empty,a.Other,a.Truncated});
            if(stamp!=activeTools){activeTools=stamp;DrawDiagnostics(now,s,held,a);}
        }
        string Blocker(bool held) {
            var c=Run.Options;
            if(submitting)return L.S("正在复查或提交。不要重复操作。","Checking or submitting. Do not repeat.");
            if(held)return L.S("已锁定。请核对已有请求和云端资源，保留本机记录。","Locked. Check earlier requests and resources. Preserve local records.");
            if(Run.WriteBlocked)return LocalSummary.Next(Issue.Disk);
            if(gate.Enabled)return L.S("仅本次已授权。暂停监控将撤销授权，已提交的请求无法撤回。","Enabled this session. Pausing revokes permission. Sent requests cannot be recalled.");
            if(BusyAction)return L.S("检查进行中。等待明确结果。","A check is in progress. Wait for a result.");
            if(c.Mode!=Modes.Cloud)return L.S("只有 OCI 直连可进入核验。演示和本地报告不能创建。","Only a direct OCI connection can start review. Demo and files never create resources.");
            if(!HomeRegions.EligibleRegion(c.Region))return L.S("当前区域只支持监控。","This region supports monitoring only.");
            if(!LaunchGate.Supported(c))return L.S("请使用本区域的可用域，并按 1 核 6 GB、1 核 2 GB 顺序设置 A1。","Choose an AD in this region and set A1 targets in order: 1 OCPU with 6 GB, then 2 GB.");
            if(!Portable.Matches(c.Python))return L.S("自选 Python 只用于监控。创建预检需要内置环境。","Custom Python is monitor-only. Cost review requires the bundled environment.");
            if(CurrentReview())return L.S("本次预检已通过，仍需本人确认。","Preflight complete. Your confirmation is still required.");
            return L.S("未获得有效的独立核价与云端预检结果。查询和提醒不需要这两项。","No current cost review and cloud preflight. Neither is required for monitoring.");
        }
        static Border Plinth(FrameworkElement child,string tint="#F0F5FF") {
            return new Border{CornerRadius=new CornerRadius(10),Padding=new Thickness(15,12,15,13),Background=B(tint),Child=child};
        }
        void DrawDiagnostics(long now,Sample s,bool held,ActivitySummary a) {
            var panel=Ui<StackPanel>("SecondaryPage");panel.Children.Clear();
            var group=new StackPanel();
            var head=new DockPanel();
            var marker=Badge(L.S("本机检查 · 无额外请求","Local · no extra requests"),"#E0F6F0","#076050");
            DockRight(head,marker);
            bool warn=Run.WriteBlocked || s!=null && s.Problem!=Issue.None;
            string heading=Run.WriteBlocked?Labels.Error(Issue.Disk):Run.Pending?Labels.Error(Issue.Busy):
                s==null?L.S("等待本次报告","No current report"):s.Headline();
            if(Run.Options.Mode==Modes.Demo)heading=L.S("演示  ·  ","Demo  ·  ")+heading;
            head.Children.Add(BodyLine(heading,warn?"#975116":"#143865",19));
            group.Children.Add(head);group.Children.Add(BodyLine(Recommendation(s)));
            if(Run.Options.Mode!=Modes.Cloud) {
                var cards=new Tiles{Rows=1,Columns=4,Margin=new Thickness(-4,16,-4,6)};
                var labels=new[]{L.S("保留记录","Retained"),L.S("两档无货","Both empty"),L.S("出现可选档","Selectable"),L.S("其他 / 未知","Other / unknown")};
                int[] counts={a.Total,a.Empty,a.Primary+a.Fallback,a.Other};
                for(int k=0;k<4;k++) {
                    var cell=new StackPanel();
                    cell.Children.Add(T(labels[k],12,"#445E7F"));
                    var value=T(counts[k].ToString(Util.Inv),22,k==2?"#00735C":k==3?"#9B5614":"#173E7A",true);
                    value.Margin=new Thickness(0,4,0,0);cell.Children.Add(value);
                    var box=Plinth(cell,k==2?"#E5F8F1":k==3?"#FFF5E6":"#F0F5FF");
                    box.Margin=new Thickness(4,0,4,0);cards.Children.Add(box);
                }
                group.Children.Add(cards);
                group.Children.Add(BodyLine((a.Truncated?L.S("记录已达上限，可能不足 24 小时。","Retention limit reached. Less than 24 h may be shown. "):"")+
                    L.S("仅统计近 24 小时保留的观测，最多 180 条。有货记录数不是创建次数。","Retained observations in 24 h (up to 180). Counts are not launches."),"#546781",12));
            }
            panel.Children.Add(PanelCard(group));
            panel.Children.Add(PackageCard());
            if(Run.Options.Mode==Modes.Cloud)panel.Children.Add(PulseCard(Reliability.Direct(Run.History,now)));
            var details=new StackPanel();
            details.Children.Add(T(L.S("检查结果与下一步","Results & next steps"),17,"#16375D",true));
            var c=Run.Options;
            bool demo=c.Mode==Modes.Demo,local=c.Mode==Modes.Local;
            Detail(details,L.S("数据来源","Source"),Modes.Title(c.Mode)+"   ·   "+
                (demo?L.S("仅模拟，无云端读取","Simulation only"):local?L.S("只读本地报告","Local reads only"):
                    c.Region+"   ·   "+(HomeRegions.EligibleRegion(c.Region)?L.S("主区域与账户资格需另查","Check home and account separately"):L.S("仅监控","Monitor only"))));
            Detail(details,L.S("监控状态","Monitoring"),(Run.WriteBlocked?L.S("写入受阻","Storage blocked"):
                Run.Watching?L.S("正在监控","Monitoring"):L.S("已暂停","Paused"))+"   ·   "+Run.Cadence()+" s"+
                (Run.Cooling(now)?L.S("   ·   保护间隔至 ","   ·   Cooldown until ")+Util.At(Run.NextRead(now)):""));
            Detail(details,L.S("提醒","Alerts"),demo?L.S("仅在软件内模拟，不发系统通知。","In-app preview only. No system notification."):
                c.Alerts?(c.Sound?L.S("桌面和声音，实际取决于系统设置。","Desktop + sound, subject to system settings."):L.S("桌面提醒，实际取决于系统设置。","Desktop alerts, subject to system settings.")):L.S("本来源未开启提醒。","Off for this source."));
            Detail(details,L.S("自动创建","Auto-create"),Blocker(held),"#87470C");
            if(RecoveryNote()!="")Detail(details,L.S("恢复保护","Recovery hold"),RecoveryNote(),"#87470C");
            Detail(details,L.S("费用","Charges"),L.S("此页没有计费数据。配额、库存和试算均不能证明免费。","No bill here. Quota, capacity and estimates cannot prove zero cost."));
            var actions=new WrapPanel{Margin=new Thickness(0,15,0,0)};
            actions.Children.Add(Btn(L.S("监控概览","Overview"),delegate {Page(0);},true));
            var settings=Btn(L.T("连接设置"),delegate {Page(3);});
            settings.IsEnabled=!BusyAction && !gate.Enabled && !Run.Pending && !Run.Watching && gate.Review==null;
            actions.Children.Add(settings);
            actions.Children.Add(Btn(L.S("试算用量","Estimate usage"),delegate {Page(10);}));
            actions.Children.Add(Btn(L.S("巡检记录","History"),delegate {Page(1);}));
            details.Children.Add(actions);
            var container=PanelCard(details);container.Margin=new Thickness(0,13,0,13);panel.Children.Add(container);
            var body=new StackPanel();
            body.Children.Add(BodyLine(L.S("只含版本、UTC 时间、状态和汇总次数。无区域、配置名、路径、标识或日志正文。只在点击保存时写入本机。","Contains version, UTC time, status and counts. No region, profile, path, identifiers or raw logs. Save writes a local copy only.")));
            string report=LocalSummary.Report(Run,now,held,gate.Enabled,submitting);
            var text=new TextBox{Text=report,FontFamily=new FontFamily("Consolas"),FontSize=13,IsReadOnly=true,
                Margin=new Thickness(0,8,0,10),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Name="HealthPreview"};
            Describe(text,L.S("脱敏预览","Redacted preview"));body.Children.Add(text);
            var save=Btn(L.S("保存这份摘要","Save this summary"),delegate {
                if(testing || closing || page!=9 || activeTools==null)return;
                try {
                    string path=SaveLocalSummary(store.DirectoryPath,report);
                    Notify(L.S("已保存至本机","Saved locally"),@"%LOCALAPPDATA%\OCI Capacity Watch\v2\"+Path.GetFileName(path));
                }catch{Notify(L.S("未保存","Not saved"),L.S("请检查本地权限或选择文本手动复制。","Check permissions or select and copy the text."));}
            });
            save.Name="SaveHealth";save.HorizontalAlignment=HorizontalAlignment.Left;body.Children.Add(save);
            var expand=new Expander{Header=L.S("预览和保存脱敏诊断摘要","Preview & save a redacted summary"),Content=body,Foreground=B("#2152AF"),Name="HealthDetails"};
            expand.IsExpanded=showReport;
            expand.Expanded+=delegate {showReport=true;};
            expand.Collapsed+=delegate {showReport=false;};
            panel.Children.Add(PanelCard(expand));
        }
        internal static string SaveLocalSummary(string folder,string report) {
            if(!Util.LocalPath(folder) || !Directory.Exists(folder))throw new IOException();
            string p=Path.Combine(folder,"diagnosis-"+Guid.NewGuid().ToString("N").Substring(0,12)+".txt");
            byte[] data=Encoding.UTF8.GetBytes(report+"\r\n");
            using(var f=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                f.Write(data,0,data.Length);f.Flush(true);
            }
            return p;
        }
    }
}
