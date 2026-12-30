using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using UniformGridEx=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    internal sealed partial class Dashboard {
        public readonly Window Window;
        public readonly Session Run;
        readonly LocalStore store;
        readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
        readonly Delivery delivery=new Delivery();
        readonly bool testing;
        readonly Action<string,string,bool> notificationObserver;
        string[] Titles {get{return new[]{L.T("监控概览"),L.T("巡检记录"),L.T("库存提醒"),L.T("连接设置"),L.T("使用指南"),L.T("自动创建"),
            L.S("多区域看板","Regions"),L.S("快速开始","Quick start"),L.S("转发提醒","Forward alerts"),
            L.S("状态诊断","Diagnostics"),L.S("额度试算","Usage planner")};}}
        readonly Button[] nav=new Button[7];
        readonly Action refreshLanguage;
        readonly Button[] modeButtons=new Button[3];
        readonly string[] modes={Modes.Demo,Modes.Local,Modes.Cloud};
        int page,editMode;bool suppress,approved,closing;
        long toastUntil;Issue? drawnProblem;string paintedRegion;
        string arrivalId;
        int arrivalChoice;
        public T Ui<T>(string name) where T:class {return (T)Window.FindName(name);}
        void Set(string key,string value) {Ui<TextBlock>(key).Text=value;}
        Style StyleOf(string key) {return (Style)Window.FindResource(key);}
        static Brush B(string color) {return Paint.Color(color);}
        static StackPanel H() {return new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};}
        static TextBlock T(string text,double size=14,string ink="#22344D",bool bold=false) {
            return new TextBlock{Text=text,FontSize=size,Foreground=B(ink),VerticalAlignment=VerticalAlignment.Center,
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal};
        }
        static Border Badge(string text,string fill,string ink) {
            return new Border{CornerRadius=new CornerRadius(6),Background=B(fill),Padding=new Thickness(9,4,9,4),
                VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left,Child=T(text,12,ink,true)};
        }
        static UIElement DockRight(DockPanel row,UIElement element) {
            DockPanel.SetDock(element,Dock.Right);row.Children.Add(element);return element;
        }
        static void Dot(Panel row,string color,int size=7) {
            row.Children.Add(new Ellipse{Fill=B(color),Height=size,Width=size,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)});
        }
        public Dashboard(LocalStore s,Settings options,bool startFile,bool testing,Action<string,string,bool> notificationObserver=null) {
            this.notificationObserver=notificationObserver;
            this.testing=testing;store=s;
            using(var mem=new MemoryStream(Sources.Resource("shell.xaml")))
                Window=(Window)XamlReader.Load(mem);
            refreshLanguage=L.Bind(Window);
            Rect work=SystemParameters.WorkArea;
            Window.MinWidth=Math.Min(Window.MinWidth,work.Width);
            Window.MinHeight=Math.Min(Window.MinHeight,work.Height);
            Window.Width=Math.Min(Window.Width,work.Width-14);
            Window.Height=Math.Min(Window.Height,work.Height-16);
            Window.SizeChanged+=delegate {
                // Keep the complete control surface reachable at 150–200% DPI.
                var root=(FrameworkElement)Window.Content;
                double width=Window.ActualWidth;
                double scale=Math.Min(1,Math.Max(.5,(width-17)/930));
                if(Math.Abs(root.LayoutTransform.Value.M11-scale)>.002)
                    root.LayoutTransform=scale==1?Transform.Identity:new ScaleTransform(scale,scale);
                Ui<ColumnDefinition>("SideColumn").Width=new GridLength(Window.ActualWidth<1050?181:196);
                Ui<Canvas>("Sky").Opacity=Window.ActualWidth<1050?.72:1;
            };
            Run=new Session(s,options);
            for(int i=0;i<nav.Length;i++) {
                int index=i;
                var n=new Button{Style=StyleOf("Nav"),Name="Nav"+i};
                n.Click+=delegate {Page(index);};nav[i]=n;Ui<StackPanel>("Navigation").Children.Add(n);
            }
            var menu=Ui<StackPanel>("Navigation").Children;
            menu.Remove(nav[5]);menu.Insert(4,nav[5]);
            menu.Remove(nav[6]);menu.Insert(1,nav[6]);
            Ui<Button>("WelcomeButton").Click+=delegate {Page(7);};
            Ui<Button>("LanguageButton").Click+=delegate {SwitchLanguage();};
            SetupAuto();
            foreach(string key in new[]{"Once","Toggle","GoHistory","CloseToast","Save","SaveTop","CancelSettings","PickLocal","PickPython"})
                Ui<Button>(key).Click+=Click;
            Ui<ComboBox>("Scenario").SelectionChanged+=async delegate {
                if(suppress || Run.Pending || Run.Options.Mode!=Modes.Demo)return;
                Run.Scenario=Ui<ComboBox>("Scenario").SelectedIndex;
                await Run.Check();
            };
            SetupEditor();SetupDiscovery();SetupLocalTools();
            SetupHelp();
            DrawLegend();
            Run.Changed+=Draw;
            Run.Stopped+=delegate {
                StopForwarding();
                if(!closing && page==8)Page(2);
            };
            Run.Alerted+=Alert;
            timer.Tick+=async delegate {await Pulse();};
            Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
                LeavePlanner();
                closing=true; timer.Stop();StopBoard();StopDiscovery();CancelGrant(null);Run.Stop();
                if(Run.Pending || BusyAction || boardBusy || sending || inspecting) {
                    e.Cancel=true;
                    Window.IsEnabled=false;
                    Window.Title=L.T("OCI Capacity Watch · 正在停止检查");
                }
            };
            Window.Closed+=delegate {delivery.Dispose();};
            Window.Loaded+=async delegate {
                if(!testing)timer.Start();
                if(startFile && Run.Options.Mode==Modes.Local && !Run.WriteBlocked){Run.SetWatching(true);await Run.Check();}
            };
            Page(!testing && !startFile && FirstVisit()?7:0);
            if(Run.WriteBlocked)Notify(L.T("历史记录无法验证"),L.T("原数据已保留，已暂停本来源。请在使用指南中查看恢复方法。"));
        }
        void DrawLegend() {
            Ui<Button>("LanguageButton").Content=L.S("English",L.T("中文"));
            Ui<StackPanel>("Legend").Children.Clear();
            string[] legends={L.T("可选"),L.T("无货"),L.T("未确认")};
            for(int i=0;i<3;i++){
                var holder=H();holder.Margin=new Thickness(14,0,0,0);
                Dot(holder,new[]{"#12B891","#789ADF","#F6AF42"}[i]);
                holder.Children.Add(T(legends[i],12,"#64758A"));Ui<StackPanel>("Legend").Children.Add(holder);
            }
        }
        public void Page(int next) {
            if(next<0 || next>=Titles.Length)return;
            if(page==6 && next!=6 && (boardBusy || boardWatching)){BoardStopHint();return;}
            if((next==6 || next==7) && (gate.Enabled || BusyAction || Run.Pending || Run.Watching)) {
                Notify(L.S("请先暂停监控","Pause monitoring first"),L.S("结束当前检查或授权后再切换工作区。","Finish the active check or approval before changing workspaces."));return;
            }
            if(page==8 && next!=8)ClearDeliveryForm();
            if(page==6 && next!=6)board=null;
            if(next==6 || next==7)CancelGrant(null);
            if(discoveryStop!=null){Notify(L.T("正在读取"),L.T("请先取消连接助手的检查。"));return;}
            if(page==3 && next!=3){ClearDiscovery();wizard=0;}
            if(next==3 && (BusyAction || gate.Enabled)) {
                Notify(L.T("请先停用自动创建"),L.T("正在核验或已获得授权时不能更换配置。"));return;
            }
            if(next==3 && gate.Review!=null)CancelGrant(null);
            if(page==10 && next!=10)LeavePlanner();
            if(page==9 && next!=9)showReport=false;
            if(page>=9 && next!=page)Ui<StackPanel>("SecondaryPage").Children.Clear();
            page=next;
            activeTools=null;
            Ui<ScrollViewer>("Scroll").ScrollToHome();
            NavigationLabels();
            Ui<StackPanel>("Overview").Visibility=page==0?Visibility.Visible:Visibility.Collapsed;
            Ui<StackPanel>("SettingsPage").Visibility=page==3?Visibility.Visible:Visibility.Collapsed;
            Ui<StackPanel>("AutoPage").Visibility=page==5?Visibility.Visible:Visibility.Collapsed;
            Ui<StackPanel>("SecondaryPage").Visibility=page!=3 && page!=0 && page!=5?Visibility.Visible:Visibility.Collapsed;
            if(page==3)FillForm();
            if(page==1 || page==2){listPage=0;filter=0;}
            if(page==8)DrawDeliveryForm();
            Draw();
        }
        void NavigationLabels() {
            var titles=Titles;
            LocalToolLabels(titles);
            Set("PageTitle",titles[page]);
            for(int i=0;i<nav.Length;i++) {
                bool active=page==i || (page==8 && i==2);
                nav[i].Background=B(active?"#215BE0":"#0010213C");
                string ink=active?"#FFFFFF":"#C1CEE4";
                var line=H();
                var icon=Paint.Icon(Paint.NavArt[i],ink,17);icon.Margin=new Thickness(0,0,13,0);
                line.Children.Add(icon);line.Children.Add(T(titles[i],14,ink,active));
                nav[i].Content=line;
                System.Windows.Automation.AutomationProperties.SetName(nav[i],titles[i]);
            }
        }
        bool Confirm() {
            if(Run.Options.Mode!=Modes.Cloud || approved)return true;
            var c=Run.Options;
            if(c.Validate()!=null) {
                Notify(L.T("需要检查配置"),c.Validate());return false;
            }
            if(testing)return false;
            if(MessageBox.Show(Window,L.T("将使用下列本机解释器及 OCI API 配置读取容量报告。\n\n")+
                c.Python+L.T("\n配置名  ")+c.Profile+L.T("\n区域  ")+c.Region+"   ·   "+c.Domain+L.T("\n\n请仅使用可信的 Python 安装和你有权使用的配置。本次连接确认只允许查询。自动创建需要另行核价并确认。容量信息不保证免费或预留库存。\n\n允许本次会话联网查询吗？"),
                L.T("确认 OCI 直连"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
            approved=true;return true;
        }
        async void Click(object sender,RoutedEventArgs args) {
            switch(((Button)sender).Name){
                case "Once":
                    if(closing || page==3 || page==6 || page==7 || page>=9 || Run.Watching || Run.WriteBlocked)return;
                    if(!BusyAction && !Run.Pending && !Run.Cooling(Util.Now) && Confirm())await Run.Check();
                    break;
                case "Toggle":
                    if(page==6 || page==7 || (page>=9 && !Run.Watching && !Run.Pending))return;
                    if(Run.Watching || Run.Pending || BusyAction){CancelGrant(null);Run.Stop();Draw();}
                    else if(Confirm()){ Run.SetWatching(true); if(!Run.Cooling(Util.Now))await Run.Check(); }
                    break;
                case "GoHistory":Page(1);break;
                case "CloseToast":HideToast();break;
                case "SaveTop":case "Save":Save();break;
                case "CancelSettings":Page(0);break;
                case "PickLocal":Browse(false);break;
                case "PickPython":Browse(true);break;
            }
        }
        public void Notify(string title,string body) {
            if(closing)return;
            arrivalId=null;arrivalChoice=0;
            Set("ToastTitle",title);Set("ToastBody",body);
            Ui<Border>("Toast").Visibility=Visibility.Visible;
            toastUntil=Util.Now+7;
        }
        public void HideToast() {
            Ui<Border>("Toast").Visibility=Visibility.Collapsed;toastUntil=0;
            arrivalId=null;arrivalChoice=0;
        }
        void Arrival(Sample s,string title,string body) {
            Notify(title,body);
            arrivalId=s.Id;arrivalChoice=s.Alert;
        }
        void Alert(Sample s) {
            if(closing || s.Alert<1 || s.Alert>2)return;
            if(page==6) {
                var source=board==null?null:board.Rows.FirstOrDefault(t=>ReferenceEquals(t.Run,Run));
                if(source!=null)BoardAlert(source.Options,s);
                return;
            }
            var target=Run.Options.Targets()[s.Alert-1];
            string text=target.Label()+"  "+target.Spec()+"  ·  "+s.Region+L.T("\n容量可能变化，请在控制台复核。");
            string title=(Run.Options.Mode==Modes.Demo?L.T("模拟提醒 · "):"")+s.Headline();
            Arrival(s,title,text);
            if(Run.Options.Mode==Modes.Demo)return;
            if(Run.Options.Mode==Modes.Cloud && page!=6)Forward(s);
            if(testing){if(notificationObserver!=null)notificationObserver(title,text,Run.Options.Sound);return;}
            if(!delivery.Send(title,text,Run.Options.Sound))
                Arrival(s,L.T("系统通知未能发出"),text);
        }
        async Task Pulse() {
            if(closing)return;
            long now=Util.Now;
            if(toastUntil!=0 && now>=toastUntil)HideToast();
            if(page==6){await BoardPulse(now);return;}
            RefreshOrder();
            if(!BusyAction && Run.Watching && !Run.Pending && now>=Run.Due && !Run.Cooling(now)) {
                await Run.Check();
                return;
            }
            if(Run.Latest!=null && Run.Latest.Display(now).Problem!=drawnProblem)Draw();
            else RefreshLabels(now);
        }
        void HeadlineNote(string text) {
            var line=Ui<TextBlock>("HeadlineNote");
            line.Text=text;
            line.ToolTip=text;
        }
        void RefreshLabels(long now) {
            if(page==3)RefreshDiscovery();
            RefreshOrder();
            bool waiting=Run.Cooling(now);
            bool loading=Run.Pending;
            bool running=Run.Watching;
            bool inactive=Run.WriteBlocked;
            string mode=Run.Options.Mode;
            var button=Ui<Button>("Toggle");
            button.IsEnabled=!inactive && (page!=3 || running || loading) && (!BusyAction || running);
            var once=Ui<Button>("Once");
            once.IsEnabled=!running && !inactive && !loading && !waiting && page!=3 && !BusyAction;
            string hint=running?L.S("监控期间会定时检查，暂停后可手动检查。","Pause scheduled monitoring to check manually."):null;
            string cooldown=L.T("保护间隔内不能重复请求");
            if(waiting)hint=running?hint+"\n"+cooldown:cooldown;
            once.ToolTip=hint;
            System.Windows.Automation.AutomationProperties.SetHelpText(once,hint??"");
            ToolTipService.SetShowOnDisabled(once,true);
            // The first permitted check can change on a timer tick without a new report.
            if(page==0 && Run.Latest==null) {
                Set("Headline",loading?L.S("正在读取报告","Reading report"):
                    running?L.S("等待自动检查","Waiting for scheduled check"):
                    waiting?L.S("稍后可再检查","Check available later"):
                    once.IsEnabled?L.T("等待首次检查"):L.T("等待首次报告"));
                HeadlineNote(loading?L.S("正在检查库存，请稍候。","Checking capacity…"):
                    running?L.S("监控已开启，正在等待首次自动检查。","Monitoring is on. Waiting for the first scheduled check."):
                    waiting?cooldown:once.IsEnabled?L.T("点击「立即检查」获取当前报告，或开始持续监控。"):
                    L.S("请等待当前操作完成。","Wait for the current operation to finish."));
            }
            Ui<Button>("Save").IsEnabled=Ui<Button>("SaveTop").IsEnabled=!loading && !BusyAction && !gate.Enabled;
            Ui<Button>("SaveTop").Visibility=page==3 && wizard==0?Visibility.Visible:Visibility.Collapsed;
            Ui<Button>("Once").Visibility=page==3 || page==6 || page==7 || page>=9?Visibility.Collapsed:Visibility.Visible;
            button.Visibility=((page==3 || page>=9) && !running && !loading) || page==6 || page==7?Visibility.Collapsed:Visibility.Visible;
            Set("OnceLabel", loading ? L.T("检查中…") : (waiting?L.T("请稍候"):L.T("立即检查")));
            Set("ToggleLabel",running?L.T("暂停监控"):loading?L.T("取消检查"):L.T("开始监控"));
            Ui<System.Windows.Shapes.Path>("ToggleGlyph").Data=Geometry.Parse(running || loading?
                "M1 1 H5 V14 H1 Z M9 1 H13 V14 H9 Z":"M1 1 L13 8 L1 15 Z");
            string state=submitting?L.T("下单前复查"):gate.Enabled?L.T("监控中 · 已授权"):inactive?L.T("存储异常"):loading?(mode==Modes.Cloud?L.T("请求中"):L.T("读取中"))+" · "+Math.Max(0,now-Run.Started)+" s":
                (running && waiting && Run.History.Failures>0?L.T("退避等待"):running?(mode==Modes.Local?L.T("本地监听中"):L.T("监控中")):mode==Modes.Demo?L.T("演示预览"):L.T("监控已暂停"));
            Set("RunningLabel",state);
            var led=B(running && !inactive?"#75F2CF":loading?"#A1CBFF":"#FFCE7A");
            Ui<Ellipse>("RunningDot").Fill=led;
            Ui<Ellipse>("SourceLed").Fill=led;
            Set("NextTitle",mode==Modes.Local?L.T("本地复读"):waiting && !running?L.T("可再查询"):L.T("下次检查"));
            long due=waiting?Run.NextRead(now):Run.Due;
            Set("NextTime",loading?L.T("正在检查"):running || waiting?Util.Span(Math.Max(0,due-now)):L.T("已暂停"));
            Set("SourceTitle",Modes.Title(mode));
            RefreshLocalTools(now);
            Set("SourceCaption",mode==Modes.Demo?L.T("模拟数据 · 不联网"):mode==Modes.Local?
                (running?L.T("每 10 秒读取本机文件"):L.T("仅访问选定文件")): (running?L.T("检查间隔 ")+Run.Cadence()+L.T(" 秒"):L.T("未启动定时查询")));
        }
        void Draw() {
            if(closing){if(!Run.Pending && !BusyAction && !boardBusy && !sending && !inspecting)Window.Dispatcher.BeginInvoke(new Action(Window.Close));return;}
            long now=Util.Now;
            var s=Run.Latest==null?null:Run.Latest.Display(now);
            drawnProblem=s==null?(Issue?)null:s.Problem;
            // Arrival banners belong to one live observation, unlike configuration notices.
            if(arrivalId!=null && (s==null || s.Id!=arrivalId || s.Winner()!=arrivalChoice))
                HideToast();
            bool demo=Run.Options.Mode==Modes.Demo,local=Run.Options.Mode==Modes.Local;
            Set("ModeTag",page==3?(discoveryStop!=null?L.T("只读联网"):
                wizard!=0?L.S("草稿 · 未保存","Draft · not saved"):L.T("已保存 · ")+Modes.Title(Run.Options.Mode)):Modes.Title(Run.Options.Mode));
            Ui<Border>("ModeBg").Visibility=page==6 || page==7 || page==10?Visibility.Collapsed:Visibility.Visible;
            Ui<Border>("ModeBg").Background=B(demo?"#FFF1D7":local?"#E0F6F0":"#E3EDFF");
            Ui<TextBlock>("ModeTag").Foreground=B(demo?"#925708":local?"#087A64":"#164FBD");
            RefreshLabels(now);
            if(page==3 || page==5 || page==8)return;
            if(page>=9)return;
            if(page==6){DrawBoard();return;}
            if(page==7){DrawWelcome();return;}
            if(page!=0){RenderOther();return;}
            string region=s!=null && !String.IsNullOrEmpty(s.Region)?s.Region:
                demo?"ap-osaka-1":local?Run.History.CurrentRegion:Run.Options.Region;
            if(region==null)region="";
            if(paintedRegion!=region) {Paint.Landscape(Ui<Canvas>("Sky"),region=="ap-osaka-1");paintedRegion=region;}
            Set("Location",region=="ap-osaka-1"?L.T("日本 · 大阪"):region=="ap-tokyo-1"?L.T("日本 · 东京"):
                region=="ap-singapore-1"?L.T("新加坡"):region==""?L.T("等待区域信息"):Places.City(region));
            Set("Region",region);
            Ui<Border>("SampleMark").Visibility=demo?Visibility.Visible:Visibility.Collapsed;
            if(s!=null) {
                Set("Headline",s.Headline());
                string note;
                if(s.Problem!=Issue.None)note=Labels.Detail(s.Problem);
                else if(s.Winner()!=0){
                    var target=Run.Options.Targets()[s.Winner()-1];
                    note=target.Shape+"   ·   "+target.Spec()+L.T("   ·   报告可用 ")+(s.Winner()==1?s.A.Count:s.B.Count)+L.T(" 台");
                } else note=s.Negative()?L.T("两档规格本次均无容量，库存变化时可提醒。"):L.T("请核对当前区域和所选硬件是否兼容。");
                HeadlineNote(note);
            }
            Set("StartTime",Util.At(s==null?0:s.Checked));
            Set("ReportTime",Util.At(s==null?0:s.Report));
            Ui<TextBlock>("ReportTime").ToolTip=Util.At(s==null?0:s.Report,"yyyy-MM-dd HH:mm:ss");
            Ui<TextBlock>("StartTime").ToolTip=Util.At(s==null?0:s.Checked,"yyyy-MM-dd HH:mm:ss");
            suppress=true;
            Ui<ComboBox>("Scenario").SelectedIndex=Run.Scenario;
            Ui<ComboBox>("Scenario").Visibility=Ui<TextBlock>("DemoHint").Visibility=demo?Visibility.Visible:Visibility.Collapsed;
            Ui<ComboBox>("Scenario").IsEnabled=!Run.Pending;
            suppress=false;
            Set("TargetsInfo",demo?"":Run.Options.Alerts?L.T("到货提醒已开启"):L.T("到货提醒已关闭"));
            var boxes=Ui<UniformGridEx>("Targets");
            boxes.Children.Clear();
            boxes.Children.Add(TargetCard(0,s==null?new Reading():s.A));
            boxes.Children.Add(TargetCard(1,s==null?new Reading():s.B));
            DrawHistorySummary();
            string foot=demo?L.T("仅展示模拟数据。切换至「连接设置」选择本地报告或 OCI 直连。"):
                local?L.T("仅查看本地报告，不触发上游查询。"):gate.Enabled?L.T("本次自动创建已启用，最多提交一次。"):L.T("当前仅查询容量。自动创建未启用。");
            if(local && s!=null && s.Checked>0 && s.Period>0 && now>=s.Checked+s.Period)
                foot=L.T("已到上游计划时间，等待新报告。")+foot;
            string origin=local && s!=null?s.OriginNote:null;
            Ui<TextBlock>("Origin").Visibility=String.IsNullOrEmpty(origin)?Visibility.Collapsed:Visibility.Visible;
            Set("Origin",origin??"");
            Set("Foot",foot+L.T("  库存不代表免费资格。"));
        }
    }
}
