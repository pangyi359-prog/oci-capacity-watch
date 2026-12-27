using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Shapes;
using Microsoft.Win32;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    // No LocalStore, notifier, SDK bridge, task control or background polling in this window.
    internal sealed class RunInspector {
        const string Ink="#122945", Quiet="#526984", Blue="#225DE4", Green="#008367", Gold="#A95B09";
        const string Lag="#EB9A31", Yes="#12B395", No="#7299E6";
        readonly string statusPath,logPath;
        readonly StackPanel body=new StackPanel {Margin=new Thickness(23,17,23,16)};
        readonly TextBlock capture=Text("",12,Quiet);
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        readonly Stopwatch elapsed=new Stopwatch();
        readonly bool demo;
        RunHistory result;
        CancellationTokenSource pending;
        bool closed,freshDrawn;
        public readonly Window Window;
        public readonly Button Refresh;
        public readonly Button Cancel;
        public bool Busy {get{return pending!=null;}}
        internal RunHistory Current {get{return result;}}

        static Brush B(string hex){return Paint.Color(hex);}
        static TextBlock Text(string value,double size=14,string color=Ink,bool bold=false) {
            return new TextBlock{Text=value,FontSize=size,Foreground=B(color),VerticalAlignment=VerticalAlignment.Center,
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal, TextWrapping=TextWrapping.Wrap};
        }
        static string N(int number){return number.ToString("N0",Util.Inv);}
        static Border Card(UIElement content,int padding=17) {
            return new Border{Child=content,CornerRadius=new CornerRadius(13),Background=Brushes.White,
                BorderBrush=B("#DFE7F0"),BorderThickness=new Thickness(1),Padding=new Thickness(padding,13,padding,13)};
        }
        static DockPanel Right(UIElement main,UIElement end) {
            var row=new DockPanel{LastChildFill=true};
            DockPanel.SetDock(end,Dock.Right);row.Children.Add(end);row.Children.Add(main);return row;
        }
        static StackPanel Inline(){return new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};}
        static Border Pill(string s,string color,string bg) {
            return new Border{Child=Text(s,12,color,true),Background=B(bg),Padding=new Thickness(9,4,9,4),
                VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left,
                CornerRadius=new CornerRadius(6)};
        }
        static void Add(Panel parent,FrameworkElement child,int left=0,int top=0,int right=0,int bottom=0) {
            child.Margin=new Thickness(left,top,right,bottom);parent.Children.Add(child);
        }
        static Button Command(string name,string title,bool primary) {
            var button=new Button{Name=name,Content=title,Cursor=System.Windows.Input.Cursors.Hand,MinWidth=88,Height=34,
                FontSize=14,Padding=new Thickness(14,4,14,4),BorderThickness=new Thickness(1),
                Foreground=primary?Brushes.White:B(Ink),BorderBrush=B(primary?Blue:"#CDD8E8"),
                Background=primary?B(Blue):Brushes.White};
            var template=new ControlTemplate(typeof(Button));
            var frame=new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
            frame.SetBinding(Border.BackgroundProperty,Parent("Background"));
            frame.SetBinding(Border.BorderBrushProperty,Parent("BorderBrush"));
            frame.SetValue(Border.BorderThicknessProperty,new Thickness(1));
            var content=new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            frame.AppendChild(content);template.VisualTree=frame;
            var trigger=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};
            trigger.Setters.Add(new Setter(Control.BackgroundProperty,B(primary?"#1849B9":"#EEF5FF")));
            template.Triggers.Add(trigger);button.Template=template;
            System.Windows.Automation.AutomationProperties.SetName(button,title);
            return button;
        }
        static System.Windows.Data.Binding Parent(string property) {
            return new System.Windows.Data.Binding(property){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent};
        }
        public RunInspector(string state,string log,bool preview=false) {
            statusPath=state;logPath=log;demo=preview;
            var work=SystemParameters.WorkArea;
            Window=new Window{Title=L.T("巡检核对   ·   OCI Capacity Watch"),Width=Math.Min(1040,work.Width-12),
                Height=Math.Min(790,work.Height-12),MinWidth=Math.Min(790,work.Width-12),MinHeight=Math.Min(520,work.Height-12),
                WindowStartupLocation=WindowStartupLocation.CenterScreen,UseLayoutRounding=true,
                Background=B("#F2F6FB"),FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14};
            var shell=new DockPanel{Background=Window.Background};
            Refresh=Command("ReloadLocal",L.T("重新读取"),true);
            Cancel=Command("CancelRead",L.T("取消读取"),false);
            Refresh.Click+=async delegate {await Reload();};
            Cancel.Click+=delegate {if(pending!=null)pending.Cancel();};
            Cancel.Visibility=Visibility.Collapsed;
            var brand=Inline();
            Add(brand,new Border{Background=B(Blue),Child=Paint.Icon(Paint.NavArt[1],"#FFFFFF",20),
                Padding=new Thickness(9),CornerRadius=new CornerRadius(10)});
            Add(brand,Text(L.T("巡检核对"),20,Ink,true),11);
            Add(brand,Pill(preview?L.T("模拟数据"):L.T("仅本机读取"),preview?Gold:Blue,preview?"#FFF1D8":"#E8F0FF"),12);
            var actions=Inline();Add(actions,capture,0,0,15);Add(actions,Refresh);Add(actions,Cancel);
            var head=new Border{Child=Right(brand,actions),Padding=new Thickness(24,13,24,13),
                Background=Brushes.White,BorderBrush=B("#D9E2EF"),BorderThickness=new Thickness(0,0,0,1)};
            DockPanel.SetDock(head,Dock.Top);shell.Children.Add(head);
            var view=new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            view.SizeChanged+=delegate {
                var scroll=view.ActualWidth<748?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
                if(view.HorizontalScrollBarVisibility!=scroll)view.HorizontalScrollBarVisibility=scroll;
            };
            body.MinWidth=685;
            shell.Children.Add(view);Window.Content=shell;
            if(!demo)Window.ContentRendered+=Start;
            else Refresh.IsEnabled=false;
            Window.PreviewKeyDown+=async delegate(object sender,System.Windows.Input.KeyEventArgs e) {
                if(e.Key==System.Windows.Input.Key.F5) {
                    e.Handled=true;if(!e.IsRepeat)await Reload();
                }else if(e.Key==System.Windows.Input.Key.Escape && pending!=null) {
                    e.Handled=true;pending.Cancel();
                }
            };
            timer.Tick+=delegate {
                if(result!=null && freshDrawn && !IsFresh(Util.Now)) Draw(result,Util.Now);
            };
            Window.Closed+=delegate {
                closed=true;timer.Stop();Window.ContentRendered-=Start;
                if(pending!=null)pending.Cancel();
            };
        }
        async void Start(object sender,EventArgs args) {Window.ContentRendered-=Start;await Reload();}
        void Message(string headline,string detail,bool progress) {
            body.Children.Clear();capture.Text="";
            var box=new StackPanel{Margin=new Thickness(8)};
            Add(box,Text(headline,18,progress?Ink:Gold,true));
            Add(box,Text(detail,14,Quiet),0,9);
            if(progress)Add(box,new ProgressBar{IsIndeterminate=true,Height=5,Foreground=B(Blue)},0,18);
            Add(body,Card(box));
        }
        internal async Task Reload() {
            if(Busy || closed || demo)return;
            timer.Stop();result=null;freshDrawn=false;
            Message(L.T("正在核对本机巡检记录"),L.T("正在比较状态与日志，统计期间不会查询云端。"),true);
            Refresh.Visibility=Visibility.Collapsed;Cancel.Visibility=Visibility.Visible;
            var src=new CancellationTokenSource();
            pending=src;
            try {
                long observed=Util.Now;
                elapsed.Restart();
                var data=await Task.Run(()=>RunHistory.Read(statusPath,logPath,observed,src.Token),src.Token);
                src.Token.ThrowIfCancellationRequested();
                if(closed)return;
                result=data;Draw(data,Util.Now);timer.Start();
            } catch(OperationCanceledException) {
                if(!closed)Message(L.T("已取消读取"),L.T("没有更改源文件。可随时重新读取。"),false);
            } catch(RunDataError ex) {
                if(!closed)Message(L.T("未能核对本轮数据"),ex.Message,false);
            } catch {
                if(!closed)Message(L.T("无法读取完整记录"),L.T("请检查文件是否可读、格式是否为 UTF-8，以及状态与日志是否来自同一来源。"),false);
            } finally {
                pending=null;src.Dispose();Refresh.Visibility=Visibility.Visible;Cancel.Visibility=Visibility.Collapsed;
            }
        }
        bool IsFresh(long now) {
            return result!=null && result.Fresh(now) && (demo || Math.Abs(now-result.ReadAt-elapsed.Elapsed.TotalSeconds)<4);
        }
        static string When(long t){return Util.At(t,"MM-dd HH:mm:ss");}
        static FrameworkElement Metric(string label,string value,string caption,string ink) {
            var b=new StackPanel();
            Add(b,Text(label,13,Quiet));
            var figure=Text(value,27,ink,true);
            figure.FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");Add(b,figure,0,2,0,2);
            Add(b,Text(caption,12,Quiet));
            return Card(b,15);
        }
        static FrameworkElement Target(string title,string value,bool available) {
            return new Border{Background=B("#26FFFFFF"),BorderBrush=B("#3DFFFFFF"),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(8),Padding=new Thickness(12,8,12,8),MinWidth=221,
                Child=Right(Text(title,13,"#EDF5FF"),Text(value,13,available?"#9EFFDF":"#FFFFFF",true))};
        }
        static void Key(Panel legend,string title,string fill) {
            Add(legend,new Border{Width=9,Height=9,Background=B(fill),CornerRadius=new CornerRadius(3)},13);
            Add(legend,Text(title,12,Quiet),5);
        }
        static FrameworkElement Lines(RunHistory data) {
            var panel=new StackPanel();
            var legend=Inline();
            Key(legend,L.T("两档缺货"),No);Key(legend,L.T("有货可选"),Yes);Key(legend,L.T("未确认"),Lag);Key(legend,L.T("无记录"),"#DDE5F2");
            Add(panel,Right(Text(L.T("过去 24 小时"),16,Ink,true),legend));
            var chart=new Tiles{Rows=1,Columns=24,Height=73};
            int max=Math.Max(1,data.Hours.Max(h=>h.Total));
            for(int i=0;i<24;i++) {
                RunTotals h=data.Hours[i];
                long begin=data.ReadAt-(24-i)*3600;
                var bar=new StackPanel{VerticalAlignment=VerticalAlignment.Bottom};
                if(h.Total>0) {
                    double unit=66.0/max;
                    if(h.Unknown>0)bar.Children.Add(new Border{Background=B(Lag),Height=Math.Max(3,unit*h.Unknown)});
                    if(h.Available>0)bar.Children.Add(new Border{Background=B(Yes),Height=Math.Max(3,unit*h.Available)});
                    if(h.BothEmpty>0)bar.Children.Add(new Border{Background=B(No),Height=Math.Max(3,unit*h.BothEmpty)});
                } else bar.Children.Add(new Border{Background=B("#DDE5F2"),Height=3});
                string hint=Util.At(begin,"MM-dd HH:mm")+" – "+Util.At(begin+3600,"HH:mm")+
                    L.T("\n巡检 ")+h.Total+L.T(" 次    缺货 ")+h.BothEmpty+L.T(" 次\n首选 ")+h.Preferred+L.T(" 次    备选 ")+h.Fallback+L.T(" 次    未确认 ")+h.Unknown+L.S(" 次","");
                var tile=new Border{Child=bar,Background=Brushes.Transparent,ToolTip=hint};
                System.Windows.Automation.AutomationProperties.SetName(tile,hint);Add(chart,tile,2,0,2);
            }
            Add(panel,chart,0,9);
            var marks=new Grid();
            for(int i=0;i<=4;i++){
                var t=Text(i==4?L.T("核对时"):i==0?L.T("24 小时前"):(24-i*6)+L.T(" 小时前"),11,Quiet);
                t.HorizontalAlignment=i==4?HorizontalAlignment.Right:i==0?HorizontalAlignment.Left:HorizontalAlignment.Center;
                marks.ColumnDefinitions.Add(new ColumnDefinition{Width=i==0||i==4?new GridLength(.5,GridUnitType.Star):new GridLength(1,GridUnitType.Star)});
                if(i==0 || i==4)t.Width=65;
                if(i==4)t.TextAlignment=TextAlignment.Right;
                Grid.SetColumn(t,i);marks.Children.Add(t);
            }
            Add(panel,marks,0,4);
            var d=data.Day;
            Add(panel,Text(L.T("巡检 ")+N(d.Total)+L.T(" 次      有效 ")+N(d.Good)+L.T(" 次      首选可用 ")+N(d.Preferred)+
                L.T(" 次      备选可用 ")+N(d.Fallback)+L.T(" 次      未确认 ")+N(d.Unknown)+L.S(" 次",""),13,Ink),0,10);
            return Card(panel);
        }
        static FrameworkElement Notes(RunHistory data,bool fresh) {
            var p=new StackPanel();var last=data.Last;
            Add(p,Text(L.T("如何判断当前状态"),16,Ink,true));
            Add(p,Text(fresh?L.T("末行关键字段一致。请看下轮时间是否更新，以判断监控是否持续。"):
                L.T("这份快照已过期或时钟改变。请重新读取，不要依据旧结果操作。"),13,fresh?Quiet:Gold),0,10);
            Add(p,Text(last.QuoteMissing?L.T("至少一档缺少费用凭据，无法确认整机免费。"):L.T("此页不核价，容量和配额无法证明零费用。"),13,Gold),0,8);
            Add(p,Text(last.PriorUnresolved?L.T("早期请求未取得最终状态，请先核对历史记录。"):L.T("登记一次不代表实例已创建。结果未知时请先对账。"),13,Quiet),0,8);
            Add(p,Text(L.T("记录间隔超过两倍周期 ")+N(data.All.Gaps)+L.T(" 次，重复标识 ")+N(data.Duplicates)+L.T(" 次。"),12,Quiet),0,10);
            return Card(p);
        }
        static FrameworkElement Errors(RunHistory data) {
            var panel=new StackPanel();
            Add(panel,Right(Text(L.T("最近未确认的巡检"),16,Ink,true),Pill(N(data.All.Unknown)+L.S(" 次",""),Gold,"#FFF3E0")));
            if(data.LatestIssues.Count==0)Add(panel,Text(L.T("这段记录里没有未确认的巡检。"),13,Quiet),0,16);
            foreach(RunRow row in data.LatestIssues.Take(4)) {
                Add(panel,Right(Text(When(row.Time),13,Quiet),Text(row.Problem,13,Gold)),0,8);
            }
            return Card(panel);
        }
        internal void Draw(RunHistory data,long now) {
            result=data;
            body.Children.Clear();
            var last=data.Last;
            freshDrawn=IsFresh(now);
            bool show=freshDrawn && last.Good;
            capture.Text=L.T("本机时间  ")+When(data.ReadAt);
            var left=new StackPanel();
            var meta=Inline();Add(meta,Paint.Icon(Paint.NavArt[5],"#BFD6FF",16));
            Add(meta,Text(data.Region+"    /    "+(demo?L.T("演示快照"):freshDrawn?L.T("最近一次上游报告"):L.T("历史快照")),13,"#DEE9FF",true),8);
            Add(left,meta);
            Add(left,Text(freshDrawn?data.Decision(now):L.T("报告过期，当前状态未知"),23,"#FFFFFF",true),0,7);
            Add(left,Text(L.T("上游检查  ")+Util.At(last.Time,"yyyy-MM-dd HH:mm:ss")+L.T("     ·     周期 ")+last.Interval+L.T(" 秒"),13,"#E7EFFF"),0,6);
            Add(left,Text(L.T("当轮报告  ")+(last.Good?When(last.Observation.Report):L.T("未确认"))+"     ·     "+
                (freshDrawn?last.Outcome:L.T("已隐藏当轮库存")),13,"#DAEBFF"),0,3);
            var choices=new StackPanel();var observation=last.Observation;
            Add(choices,Target(L.T("首选 · 1 核 6 GB"),show?observation.A.Summary():L.T("待确认"),show && observation.Winner()==1));
            Add(choices,Target(L.T("备选 · 1 核 2 GB"),show?observation.B.Summary():L.T("待确认"),show && observation.Winner()==2),0,8);
            var hero=Card(Right(left,choices),22);
            hero.Padding=new Thickness(22,17,22,17);hero.BorderThickness=new Thickness(0);
            hero.Background=new LinearGradientBrush(Paint.Color("#142E5B").Color,Paint.Color("#235FDB").Color,12);
            Add(body,hero);
            var m=new Tiles{Rows=1,Columns=4};
            Add(m,Metric(L.T("留存巡检"),N(data.All.Total),Util.At(data.First.Time,"yyyy-MM-dd")+L.T(" 起"),Ink),0,0,5);
            Add(m,Metric(L.T("有效报告"),N(data.All.Good),L.T("双档缺货 ")+N(data.All.BothEmpty)+L.S(" 次",""),Blue),5,0,5);
            Add(m,Metric(L.T("有货可选"),N(data.All.Available),L.T("未确认 ")+N(data.All.Unknown)+L.S(" 次",""),data.All.Available>0?Green:Ink),5,0,5);
            Add(m,Metric(L.T("登记创建尝试"),data.OrderCount,L.T("末次读数，非成功台数"),data.OrderCount=="0"?Ink:Gold),5);
            Add(body,m,0,12);
            Add(body,Lines(data),0,12);
            var lower=new Tiles{Rows=1,Columns=2};
            Add(lower,Errors(data),0,0,6);Add(lower,Notes(data,freshDrawn),6);
            Add(body,lower,0,12);
            Add(body,Text(L.T("本页仅读取指定文件，不会查询云端、发送提醒或创建实例。数据不会自动更新，可按 F5 重新读取。"),13,Quiet),1,11);
        }
    }
    internal sealed partial class Dashboard {
        void InspectHistory() {
            if(Run.Options.Mode!=Modes.Local || closing || BusyAction)return;
            string state=Run.Options.LocalFile;
            var picker=new OpenFileDialog {Title=L.T("选择同一来源的巡检日志（只读）"),Filter=L.T("JSON Lines 日志|*.jsonl"),
                CheckFileExists=true,Multiselect=false,RestoreDirectory=true,DereferenceLinks=false};
            if(picker.ShowDialog(Window)!=true || closing || BusyAction || Run.Options.Mode!=Modes.Local ||
               Run.Options.LocalFile!=state)return;
            var view=new RunInspector(state,picker.FileName);
            view.Window.Owner=Window;view.Window.Show();
        }
    }
}
