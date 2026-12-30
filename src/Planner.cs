using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    internal sealed partial class Dashboard {
        // Planner data is private to this screen and never touches Settings, a quote, or an approval.
        int plannerMonth,seenHours;
        ComboBox horizon;
        TextBox[] amounts;
        TextBlock amountHint;
        StackPanel estimates;
        bool clearing;
        void LeavePlanner() {
            if(amounts!=null)ClearUsage(true);
            horizon=null;amounts=null;estimates=null;amountHint=null;
            plannerMonth=seenHours=0;
        }
        static string Number(decimal value) {return value.ToString("#,0.######",Util.Inv);}
        static int PeriodKey(DateTimeOffset clock) {return clock.UtcDateTime.Year*100+clock.UtcDateTime.Month;}
        void DrawPlanner(long now) {
            string[] saved=null;int selected=0;
            if(amounts!=null && PeriodKey(DateTimeOffset.FromUnixTimeSeconds(now))==plannerMonth) {
                saved=Array.ConvertAll(amounts,t=>t.Text);selected=horizon.SelectedIndex;
            }
            var panel=Ui<StackPanel>("SecondaryPage");panel.Children.Clear();
            var clock=DateTimeOffset.FromUnixTimeSeconds(now);
            plannerMonth=PeriodKey(clock);seenHours=Allowance.HoursLeft(clock);
            var intro=new StackPanel();
            var line=new DockPanel();
            DockRight(line,Badge(L.S("本地试算  ·  不授权创建","Local only · cannot grant access"),"#C7F4E9","#105B4C"));
            line.Children.Add(BodyLine(L.S("单台 A1 的月度用量","Monthly usage for one A1"),"#FFFFFF",20));intro.Children.Add(line);
            intro.Children.Add(BodyLine(L.S("两种方案只选其一。每台 1 OCPU，含 50 GB 启动盘。这里只比对用量，查不到你的账单。",
                "Compare mutually exclusive options. Each includes 1 OCPU and a 50 GB boot volume. This tool cannot see your bill."),"#E5EEFF"));
            var hero=Plinth(intro,"#153F85");hero.Padding=new Thickness(20,13,20,16);panel.Children.Add(hero);

            var grid=new StackPanel();
            var top=new DockPanel();
            horizon=new ComboBox{Width=183,Name="PlannerHorizon",MinHeight=34};
            Describe(horizon,L.S("试算周期","Estimation period"));
            horizon.Items.Add(L.S("按完整 31 天","Full 31 days"));
            horizon.Items.Add(L.S("本月剩余 · UTC","Remaining UTC month"));
            horizon.SelectedIndex=selected;
            var erase=Btn(L.S("清空","Clear"),delegate{ClearUsage(false);});
            erase.Name="ClearUsage";erase.Style=StyleOf("Link");DockRight(top,erase);DockRight(top,horizon);
            top.Children.Add(T(L.S("其他资源占用","Other resource usage"),16,"#153050",true));
            grid.Children.Add(top);
            grid.Children.Add(BodyLine(L.S("填入本月其他 A1 已用及预计用量、同时使用的卷。确认没有才填 0。留空时总量未知，橙色条仅显示新增用量。",
                "Include other A1 use this month, including planned usage, and all concurrent volumes. Enter 0 only if confirmed. Blank means unknown. Amber bars show only the new VM.")));
            var cells=new Tiles{Rows=1,Columns=3,Margin=new Thickness(-5,9,-5,0)};
            string[] names={L.S("CPU  ·  OCPU 小时","CPU · OCPU hours"),L.S("内存  ·  GB 小时","RAM · GB hours"),L.S("卷总量  ·  GB","Volumes · GB")};
            amounts=new TextBox[3];
            for(int i=0;i<3;i++) {
                var item=new StackPanel{Margin=new Thickness(5,0,5,0)};
                item.Children.Add(T(names[i],12,"#526783",true));
                var atom=new TextBox{MaxLength=64,Name="Usage"+i,Margin=new Thickness(0,5,0,0),IsUndoEnabled=false};
                if(saved!=null)atom.Text=saved[i];
                Describe(atom,names[i]);amounts[i]=atom;
                atom.TextChanged+=delegate {if(!clearing && page==10) UpdatePlanner(Util.Now);};
                item.Children.Add(atom);cells.Children.Add(item);
            }
            grid.Children.Add(cells);amountHint=BodyLine("");amountHint.Name="UsageHint";grid.Children.Add(amountHint);
            var form=PanelCard(grid);form.Margin=new Thickness(0,12,0,12);form.Padding=new Thickness(17,12,17,13);panel.Children.Add(form);
            estimates=new StackPanel{Name="UsageCases"};panel.Children.Add(estimates);
            horizon.SelectionChanged+=delegate {if(page==10 && !clearing) UpdatePlanner(Util.Now);};
            UpdatePlanner(now);
            var report=new StackPanel();
            report.Children.Add(BodyLine(L.S("费用仍需核实","Separate checks required"),"#152D50",16));
            report.Children.Add(BodyLine(L.S("参考上限来自 Oracle Always Free 文档，2026-12-29 核对。只适用符合条件的主区域资源。盘容量含启动盘及块卷，流量、备份、VPU、镜像授权和地址费用未计。",
                "Reference limits from Oracle Always Free, checked 2026-12-29. Eligible home resources only. Storage includes boot and block volumes. Traffic, backups, VPUs, licensing and address charges are outside this estimate.")));
            report.Children.Add(BodyLine(L.S("主区域初查可读取剩余配额。它不能代替月度计量、独立核价和实际账单。没有免费证明时请只监控。",
                "Check home can show remaining quota. Metered usage, an independent cost review and the actual bill are separate. If unsure, monitor only."),"#8A4B13"));
            var note=PanelCard(report);note.Margin=new Thickness(0,12,0,0);note.Padding=new Thickness(17,10,17,14);
            panel.Children.Add(note);
        }
        void RefreshHorizon(long now) {
            if(horizon==null)return;
            var clock=DateTimeOffset.FromUnixTimeSeconds(now);
            if(plannerMonth!=PeriodKey(clock) || Allowance.HoursLeft(clock)!=seenHours)UpdatePlanner(now);
        }
        void ClearUsage(bool rollover) {
            clearing=true;
            try { foreach(var a in amounts)a.Clear(); }
            finally{clearing=false;}
            if(!rollover)UpdatePlanner(Util.Now);
        }
        void UpdatePlanner(long now) {
            var clock=DateTimeOffset.FromUnixTimeSeconds(now);
            int month=PeriodKey(clock);
            bool stale=plannerMonth!=month;
            if(stale)ClearUsage(true);
            plannerMonth=month;seenHours=Allowance.HoursLeft(clock);
            int hours=horizon.SelectedIndex==1?seenHours:744;
            var set=new Tiles{Rows=1,Columns=2,Margin=new Thickness(-6,0,-6,0)};
            bool invalid=false;
            foreach(int memory in new[]{6,2}){
                var m=new Allowance(hours,memory,amounts[0].Text,amounts[1].Text,amounts[2].Text);
                invalid|=m.Invalid;
                set.Children.Add(OptionBox(m));
            }
            estimates.Children.Clear();estimates.Children.Add(set);
            amountHint.Text=stale?L.S("UTC 月份已变化，上月输入已清空。","UTC month changed. Previous entries cleared."):
                invalid?L.S("请输入非负数，最多 7 位整数和 6 位小数，使用小数点，不加逗号或前导零。","Use up to 7 digits and 6 decimal places. No signs, commas or extra leading zeros."):
                (horizon.SelectedIndex==1?clock.UtcDateTime.ToString("yyyy-MM",Util.Inv)+L.S(" · UTC 剩余时间向上取整"," · UTC hours rounded up"):
                    L.S("按 31 天满月测算","31-day projection"))+"   ·   "+hours+L.S(" 小时。离开本页即清空。"," h. Entries clear on leaving this page.");
            amountHint.Foreground=B(stale || invalid?"#A44222":"#526783");
        }
        Border OptionBox(Allowance p) {
            var grid=new StackPanel();
            bool over=p.Invalid || p.Over;
            var head=new DockPanel();
            var badge=Badge(p.Summary,over?"#FFE5DC":p.Incomplete?"#FFF0D1":"#DCF4EC",over?"#A6330C":p.Incomplete?"#844802":"#086253");
            badge.Name=p.Memory==6?"PrimaryUsage":"FallbackUsage";
            DockRight(head,badge);
            head.Children.Add(T(p.Memory==6?L.S("首选  ·  6 GB","Primary · 6 GB"):L.S("备选  ·  2 GB","Fallback · 2 GB"),15,"#162E53",true));
            grid.Children.Add(head);
            LineFor(grid,"OCPU",p.Hours,p.CpuTotal,Allowance.CpuHours);
            LineFor(grid,L.S("内存","RAM"),p.Memory*p.Hours,p.RamTotal,Allowance.RamHours);
            LineFor(grid,L.S("存储","Disk"),Allowance.BootGb,p.StorageTotal,Allowance.StorageGb);
            var box=PanelCard(grid);box.Margin=new Thickness(6,0,6,0);box.Padding=new Thickness(17,14,17,14);return box;
        }
        static void LineFor(StackPanel panel,string name,int increase,decimal? total,int maximum) {
            var row=new DockPanel{Margin=new Thickness(0,11,0,4)};
            string unit=maximum==Allowance.CpuHours?" h":maximum==Allowance.StorageGb?" GB":" GB·h";
            string value=(total.HasValue?Number(total.Value):"?")+" / "+Number(maximum);
            bool exceeded=total.HasValue && total.Value>maximum;
            DockRight(row,T(value,12,exceeded?"#9D341A":"#294673",true));
            row.Children.Add(BodyLine(name+"   +"+Number(increase)+unit,"#445F7D",12));
            panel.Children.Add(row);
            // Amber is a lower bound (the new machine only), not an estimate of the missing usage.
            var fill=new Grid{Height=6,ClipToBounds=true};
            double ratio=Math.Min(1.0,(double)(total??increase)/maximum);
            fill.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(ratio,GridUnitType.Star)});
            fill.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1-ratio,GridUnitType.Star)});
            var bar=new Border{CornerRadius=new CornerRadius(3),Background=B(exceeded?"#D75D3A":total.HasValue?"#157F78":"#CD862A")};
            fill.Children.Add(bar);
            var track=new Border{Background=B("#EAF0F7"),CornerRadius=new CornerRadius(3),Child=fill};
            string hint=total.HasValue?L.S("合计 / 参考上限","Total / reference limit"):L.S("仅显示新增用量。合计未知。","New machine only. Total unknown.");
            track.ToolTip=hint;Describe(track,name+" "+value+" "+hint);
            panel.Children.Add(track);
        }
    }
}
