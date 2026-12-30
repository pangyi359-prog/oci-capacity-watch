using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Shapes;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    internal sealed partial class RunInspector {
        readonly RadioButton[] switches=new RadioButton[4];
        Border rail;
        ScrollViewer viewport;
        int pane;
        void BuildRanges(DockPanel shell) {
            var tabs=new Tiles{Rows=1,Columns=4,MaxWidth=550,HorizontalAlignment=HorizontalAlignment.Left};
            var labels=new[]{L.S("运行概览","Overview"),L.S("24 小时","24 hours"),L.S("7 天","7 days"),L.S("30 天","30 days")};
            for(int i=0;i<labels.Length;i++) {
                int index=i;
                var label=Text(labels[i],14,Ink,true);
                label.HorizontalAlignment=HorizontalAlignment.Center;
                var fill=new Border{Child=label,CornerRadius=new CornerRadius(7),Padding=new Thickness(17,6,17,6)};
                var option=new RadioButton{Name="Range"+index,Content=fill,Cursor=System.Windows.Input.Cursors.Hand,
                    HorizontalContentAlignment=HorizontalAlignment.Stretch,MinWidth=112,MinHeight=32};
                option.Template=new ControlTemplate(typeof(RadioButton)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))};
                AutomationProperties.SetName(option,labels[i]);
                Action color=delegate {
                    bool on=option.IsChecked==true;
                    label.Foreground=B(on?"#FFFFFF":option.IsMouseOver?Blue:Quiet);
                    fill.Background=B(on?Blue:option.IsMouseOver?"#F1F6FF":"#FFFFFF");
                    fill.BorderBrush=B(option.IsKeyboardFocused?"#092458":"#00FFFFFF");
                    fill.BorderThickness=new Thickness(1);
                };
                option.GotKeyboardFocus+=delegate {color();};
                option.LostKeyboardFocus+=delegate {color();};
                option.MouseEnter+=delegate {color();};option.MouseLeave+=delegate {color();};
                option.Unchecked+=delegate {color();};
                option.Checked+=delegate {
                    color();pane=index;
                    if(result!=null && !closed){Draw(result,Util.Now);viewport.ScrollToTop();}
                };
                tabs.Children.Add(option);switches[index]=option;color();
            }
            switches[0].IsChecked=true;
            var menu=new Border{Child=tabs,CornerRadius=new CornerRadius(9),Background=Brushes.White,
                BorderThickness=new Thickness(1),Padding=new Thickness(3),BorderBrush=B("#D8E2EF")};
            rail=new Border{Child=Right(menu,Text(L.S("选择统计范围","History window"),12,Quiet)),
                Margin=new Thickness(24,10,24,0),Visibility=Visibility.Collapsed};
            menu.HorizontalAlignment=HorizontalAlignment.Left;
            DockPanel.SetDock(rail,Dock.Top);shell.Children.Add(rail);
        }

        static string CountOf(Tally t) {
            return N(t.Good)+" / "+N(t.Count);
        }
        static string Seen(long stamp) {
            return stamp==0?L.S("尚未观测到","Not observed"):
                L.S("最近 ","Last ")+Util.At(stamp,"MM-dd HH:mm");
        }
        static FrameworkElement Chart(Coverage w) {
            var box=new StackPanel();
            var legend=Inline();
            Key(legend,L.S("双档可判读","Valid"),No);
            Key(legend,L.S("未确认","Unknown"),Lag);
            Key(legend,L.S("有货记录","Stock seen"),Yes);
            var bins=w.Days.Length==1?w.Hours:w.Days;
            string step=bins.Length==24?L.S("每格 1 小时","1 hour / bar"):L.S("每格 24 小时","24 hours / bar");
            Add(box,Right(Text(L.S("保留记录分布","Retained checks")+"    ·    "+step,15,Ink,true),legend));
            var graph=new Tiles{Rows=1,Columns=bins.Length};
            int max=Math.Max(1,bins.Max(x=>x.Count));
            for(int i=0;i<bins.Length;i++) {
                var a=bins[i];
                var col=new StackPanel();
                bool wide=bins.Length==7;
                var cap=Text(a.Count==0?"·":a.Selectable>0?(wide?"●  "+N(a.Count):"●"):wide?N(a.Count):"",12,a.Selectable>0?Green:Quiet,true);
                cap.Height=18;cap.TextAlignment=TextAlignment.Center;cap.HorizontalAlignment=HorizontalAlignment.Stretch;
                Add(col,cap);
                var track=new Grid{Height=58,Background=B("#EFF4FB")};
                var bar=new StackPanel{VerticalAlignment=VerticalAlignment.Bottom};
                double height=a.Count==0?0:Math.Max(3,58.0*a.Count/max);
                double lost=a.Count==0?0:a.Good==0?height:a.Unknown==0?0:Math.Min(height-1,Math.Max(2,height*a.Unknown/a.Count));
                if(lost>0)bar.Children.Add(new Rectangle{Height=lost,Fill=B(Lag)});
                if(height>lost)bar.Children.Add(new Rectangle{Height=height-lost,Fill=B(No)});
                track.Children.Add(bar);
                Add(col,track,wide?9:2,1,wide?9:2);
                long end=w.AsOf-(bins.Length-1-i)*(bins.Length==24?3600L:86400L);
                string detail=Util.At(end,"MM-dd HH:mm")+L.S(" 截止"," ending")+"\n"+
                    L.S("有效 / 记录   ","Valid / checks   ")+CountOf(a)+"\n"+
                    L.S("首选   ","Primary   ")+N(a.First)+L.S("    备选   ","    Secondary   ")+N(a.Second)+
                    L.S("    仅备选   ","    Fallback only   ")+N(a.Fallback);
                col.ToolTip=detail;AutomationProperties.SetName(col,detail);
                if(wide) {
                    var t=Text(Util.At(end,"MM-dd"),12,Quiet);
                    t.HorizontalAlignment=HorizontalAlignment.Center;Add(col,t,0,3);
                }
                graph.Children.Add(col);
            }
            Add(box,graph,0,6);
            var status=Text(L.S("空格表示无记录。小比例色块放大显示，悬停看次数。","Blank means no data. Small bars enlarged. Hover for counts."),12,Quiet);
            var extent=Text(Util.At(w.AsOf-86400L*w.Days.Length,"MM-dd HH:mm")+"   →   "+Util.At(w.AsOf,"MM-dd HH:mm"),12,Quiet);
            Add(box,Right(status,extent),0,6);
            return Card(box);
        }

        static void Stat(Panel box,string caption,string value,string ink=Ink) {
            var left=Text(caption,13,Quiet);
            var right=Text(value,13,ink,true);
            right.Margin=new Thickness(8,0,0,0);
            Add(box,Right(left,right),0,8);
        }
        static FrameworkElement ResultsBySize(Coverage w) {
            var a=w.All;
            var p=new StackPanel();
            Add(p,Text(L.S("两档分别观测","Observed per target"),16,Ink,true));
            Stat(p,L.S("首选 6 GB","Primary 6 GB"),N(a.First)+"     "+Seen(w.LastPrimary),a.First>0?Green:Ink);
            Stat(p,L.S("备选 2 GB","Secondary 2 GB"),N(a.Second)+"     "+Seen(w.LastSecondary),a.Second>0?Green:Ink);
            Stat(p,L.S("两档同时有货","Both available"),N(a.Both));
            Stat(p,L.S("明确 6 GB 缺货且 2 GB 有货","Only 2 GB available"),N(a.Fallback));
            Stat(p,L.S("两档均缺货","Both empty"),N(a.Empty));
            Add(p,Text(L.S("同时有货只选 6 GB。每次巡检只计一次可选。","Prefer 6 GB. Each selectable check counts once."),12,Quiet),0,10);
            return Card(p);
        }
        static FrameworkElement Interruptions(Coverage w) {
            var a=w.All;
            var p=new StackPanel();
            Add(p,Text(L.S("容量查询与恢复","Capacity & recovery"),16,Ink,true));
            Stat(p,L.S("身份 / 权限    ·    限流","Identity / access    ·    Rate limit"),N(a.Identity)+"    /    "+N(a.Limited),Gold);
            Stat(p,L.S("连接 / 超时    ·    其余未确认","Connection / timeout    ·    Other"),N(a.Link)+"    /    "+N(a.Other),Gold);
            Stat(p,L.S("末尾连续异常    ·    最长连续异常","Trailing    ·    Longest unknown streak"),N(w.CurrentRun)+"    /    "+N(w.LongestRun));
            Stat(p,L.S("异常后重新读到有效报告","Recovered streaks"),N(w.Recovered));
            Stat(p,L.S("最长相邻间隔","Longest spacing"),a.Count<2?"—":Util.Span(w.LongestSpacing));
            Add(p,Text(L.S("间隔超过上轮周期两倍即分段，不推算缺失轮次。","A gap over twice the prior interval breaks a streak."),12,Quiet),0,10);
            return Card(p);
        }
        static FrameworkElement RelatedReads(Coverage w) {
            var p=new StackPanel();
            string counts=N(w.InventoryFailures)+"    /    "+N(w.UsageFailures);
            Add(p,Right(Text(L.S("资源清单与用量","Inventory & usage"),15,Ink,true),
                Text(L.S("两类读数独立统计，同一轮可重叠","Counts overlap within a check"),12,Quiet)));
            var pair=new Tiles{Rows=1,Columns=2};
            var left=new StackPanel();var right=new StackPanel();
            Stat(left,L.S("明确失败    ·    清单 / 用量","Reported failure    ·    Inventory / usage"),counts,
                w.InventoryFailures+w.UsageFailures==0?Quiet:Gold);
            Stat(left,L.S("未确认    ·    清单 / 用量","Unknown    ·    Inventory / usage"),N(w.InventoryUnknown)+"    /    "+N(w.UsageUnknown));
            Stat(right,L.S("容量有效且至少一项失败","Valid capacity with a failed query"),N(w.MixedReads),w.MixedReads>0?Gold:Ink);
            Stat(right,L.S("最近一次同时发生","Most recent overlap"),w.LastMixed==0?"—":Util.At(w.LastMixed,"MM-dd HH:mm"));
            Add(pair,left,0,0,18);Add(pair,right,18);Add(p,pair);
            Add(p,Text(L.S("缺少记录或前置条件时列为未确认。这里不核定费用，报告有效仅指容量可判读。",
                "Missing or incomplete evidence is unknown. A valid capacity report does not certify price."),12,Quiet),0,9);
            return Card(p);
        }
        static FrameworkElement LocalHours(Coverage w) {
            var p=new StackPanel();
            Add(p,Text(L.S("本机时段   ·   有货可选 / 有效报告","Local time   ·   Selectable / valid reports"),15,Ink,true));
            var blocks=new Tiles{Rows=1,Columns=4};
            for(int i=0;i<4;i++) {
                var a=w.Segments[i];
                var sub=new StackPanel();
                Add(sub,Text((i*6).ToString("00",Util.Inv)+":00 – "+(6*i+5).ToString("00",Util.Inv)+":59",12,Quiet));
                Add(sub,Text(a.Good==0?"—":N(a.Selectable)+" / "+N(a.Good),18,a.Selectable==0?Ink:Green,true),0,2);
                Add(sub,Text(L.S("未确认 ","Unknown ")+N(a.Unknown),12,Quiet));
                Add(blocks,new Border{Child=sub,CornerRadius=new CornerRadius(7),Background=B("#F2F6FC"),Padding=new Thickness(12,8,12,8)},3,8,3);
            }
            Add(p,blocks);
            Add(p,Text(L.S("以上为实际抽样，不能预测补货时刻或创建成功率。","Past samples cannot predict stock or a successful launch."),12,Quiet),0,8);
            return Card(p);
        }
        void DrawQuality(RunHistory history) {
            var stats=history.Quality;
            var w=pane==1?stats.Day:pane==2?stats.Week:stats.Month;
            var a=w.All;
            var lead=new StackPanel();
            string title=a.Count==0?L.S("此窗口没有留存记录","No retained checks in this window"):
                a.Good==0?L.S("这段时间没有可判读的双档报告","No usable pair of results"):
                a.Selectable==0?L.S("有效报告中尚未看到可选库存","No selectable stock observed"):
                L.S("曾出现可选库存","Selectable stock was observed");
            string extent=a.Count==0?"—":Util.At(w.FirstAt,"MM-dd HH:mm")+"   →   "+Util.At(w.LastAt,"MM-dd HH:mm");
            Add(lead,Right(Text(title,20,Ink,true),Pill(!freshDrawn?L.S("旧快照","Stale snapshot"):L.S("历史统计","History"),freshDrawn?Blue:Gold,freshDrawn?"#E5EFFF":"#FFF1D8")));
            Add(lead,Text(history.Region+"     ·     "+L.S("实际留存  ","Retained  ")+extent+L.S("     ·     有记录的天数  ","     ·     Nonempty bins  ")+w.DaysObserved+" / "+w.Days.Length,12,Quiet),0,5);
            Add(body,lead,2,0,2,1);
            var cards=new Tiles{Rows=1,Columns=4};
            Add(cards,Metric(L.S("有效占比","Valid checks"),a.Validity,CountOf(a),Blue),0,0,6);
            Add(cards,Metric(L.S("有货可选","Selectable"),N(a.Selectable),L.S("首选优先，去重计数","Primary first"),a.Selectable>0?Green:Ink),3,0,4);
            Add(cards,Metric(L.S("未确认","Unknown"),N(a.Unknown),L.S("不计作缺货","Excluded from empty"),a.Unknown>0?Gold:Ink),4,0,3);
            Add(cards,Metric(L.S("长间隔","Long gaps"),N(w.Gaps),L.S("含退避、暂停等","Includes pauses"),Ink),6);
            Add(body,cards,0,11);
            Add(body,Chart(w),0,11);
            var pair=new Tiles{Rows=1,Columns=2};
            Add(pair,ResultsBySize(w),0,0,5);Add(pair,Interruptions(w),5);
            Add(body,pair,0,11);Add(body,RelatedReads(w),0,11);Add(body,LocalHours(w),0,11);
            if(stats.Ahead!=0)Add(body,Text(L.S("晚于核对时间的记录已排除  ","Rows later than this review excluded  ")+stats.Ahead,13,Gold),0,9);
            if(w.Deferred!=0)Add(body,Text(L.S("仅作观测的恢复轮次  ","Observation-only recovery rounds  ")+w.Deferred,13,Quiet),0,9);
            var plain=new TextBox{Name="TrendPreview",IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,
                Text="OCI Capacity Watch / "+(demo?"DEMO":"PAIRED FILES")+" / UTC "+
                DateTimeOffset.FromUnixTimeSeconds(stats.Day.AsOf).UtcDateTime.ToString("yyyy-MM-dd HH:mm",Util.Inv)+"\r\n"+stats.Plain()+
                    "\r\nHOURS | INVENTORY_FAILED USAGE_FAILED | INVENTORY_UNKNOWN USAGE_UNKNOWN | VALID_WITH_FAILURE\r\n"+
                    String.Join("\r\n",new[]{stats.Day.FileCounts(),stats.Week.FileCounts(),stats.Month.FileCounts()}),
                FontFamily=new FontFamily("Consolas"),FontSize=13,Padding=new Thickness(9)};
            var box=new Expander{Name="TrendEvidence",Header=L.S("脱敏汇总   ·   展开后可选择复制","Redacted counts   ·   Expand to select and copy"),Content=plain};
            Add(body,Card(box),0,11);
        }
    }
}
