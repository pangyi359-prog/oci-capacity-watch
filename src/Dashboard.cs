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
        readonly string[] titles={"监控概览","巡检记录","库存提醒","连接设置","使用指南","自动创建"};
        readonly Button[] nav=new Button[6];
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
            Rect work=SystemParameters.WorkArea;
            Window.MinWidth=Math.Min(Window.MinWidth,work.Width);
            Window.MinHeight=Math.Min(Window.MinHeight,work.Height);
            Window.Width=Math.Min(Window.Width,work.Width-14);
            Window.Height=Math.Min(Window.Height,work.Height-16);
            Window.SizeChanged+=delegate {
                Ui<ColumnDefinition>("SideColumn").Width=new GridLength(Window.ActualWidth<1050?181:196);
                Ui<Canvas>("Sky").Opacity=Window.ActualWidth<1050?.72:1;
            };
            Run=new Session(s,options);
            for(int i=0;i<titles.Length;i++) {
                int index=i;
                var n=new Button{Style=StyleOf("Nav"),Name="Nav"+i};
                n.Click+=delegate {Page(index);};nav[i]=n;Ui<StackPanel>("Navigation").Children.Add(n);
            }
            var menu=Ui<StackPanel>("Navigation").Children;
            menu.Remove(nav[5]);menu.Insert(4,nav[5]);
            SetupAuto();
            foreach(string key in new[]{"Once","Toggle","GoHistory","CloseToast","Save","SaveTop","CancelSettings","PickLocal","PickPython"})
                Ui<Button>(key).Click+=Click;
            Ui<ComboBox>("Scenario").SelectionChanged+=async delegate {
                if(suppress || Run.Pending || Run.Options.Mode!=Modes.Demo)return;
                Run.Scenario=Ui<ComboBox>("Scenario").SelectedIndex;
                await Run.Check();
            };
            SetupEditor();SetupDiscovery();
            string[] legends={"可选","无货","未确认"};
            for(int i=0;i<3;i++){
                var holder=H();holder.Margin=new Thickness(14,0,0,0);
                Dot(holder,new[]{"#12B891","#789ADF","#F6AF42"}[i]);
                holder.Children.Add(T(legends[i],12,"#64758A"));Ui<StackPanel>("Legend").Children.Add(holder);
            }
            Run.Changed+=Draw;
            Run.Alerted+=Alert;
            timer.Tick+=async delegate {await Pulse();};
            Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
                closing=true; timer.Stop();StopDiscovery();CancelGrant(null);Run.Stop();
                if(Run.Pending || BusyAction) {
                    e.Cancel=true;
                    Window.IsEnabled=false;
                    Window.Title="OCI Capacity Watch · 正在停止检查";
                }
            };
            Window.Closed+=delegate {delivery.Dispose();};
            Window.Loaded+=async delegate {
                if(!testing)timer.Start();
                if(startFile && Run.Options.Mode==Modes.Local && !Run.WriteBlocked){Run.SetWatching(true);await Run.Check();}
            };
            Page(0);
            if(Run.WriteBlocked)Notify("历史记录无法验证","原数据已保留，已暂停本来源。请在使用指南中查看恢复方法。");
        }
        public void Page(int next) {
            if(discoveryStop!=null){Notify("正在读取","请先取消连接助手的检查。");return;}
            if(page==3 && next!=3)ClearDiscovery();
            if(next==3 && (BusyAction || gate.Enabled)) {
                Notify("请先停用自动创建","正在核验或已获得授权时不能更换配置。");return;
            }
            if(next==3 && gate.Review!=null)CancelGrant(null);
            page=next;
            Ui<ScrollViewer>("Scroll").ScrollToHome();
            Set("PageTitle",titles[page]);
            for(int i=0;i<nav.Length;i++) {
                bool active=page==i;
                nav[i].Background=B(active?"#215BE0":"#0010213C");
                string ink=active?"#FFFFFF":"#C1CEE4";
                var line=H();
                var icon=Paint.Icon(Paint.NavArt[i],ink,17);icon.Margin=new Thickness(0,0,13,0);
                line.Children.Add(icon);line.Children.Add(T(titles[i],14,ink,active));
                nav[i].Content=line;
                System.Windows.Automation.AutomationProperties.SetName(nav[i],titles[i]);
            }
            Ui<StackPanel>("Overview").Visibility=page==0?Visibility.Visible:Visibility.Collapsed;
            Ui<StackPanel>("SettingsPage").Visibility=page==3?Visibility.Visible:Visibility.Collapsed;
            Ui<StackPanel>("AutoPage").Visibility=page==5?Visibility.Visible:Visibility.Collapsed;
            Ui<StackPanel>("SecondaryPage").Visibility=page!=3 && page!=0 && page!=5?Visibility.Visible:Visibility.Collapsed;
            if(page==3)FillForm();
            if(page==1 || page==2){listPage=0;filter=0;}
            Draw();
        }
        bool Confirm() {
            if(Run.Options.Mode!=Modes.Cloud || approved)return true;
            var c=Run.Options;
            if(c.Validate()!=null) {
                Notify("需要检查配置",c.Validate());return false;
            }
            if(testing)return false;
            if(MessageBox.Show(Window,"将使用下列本机解释器及 OCI API 配置读取容量报告。\n\n"+
                c.Python+"\n配置名  "+c.Profile+"\n区域  "+c.Region+"   ·   "+c.Domain+"\n\n请仅使用可信的 Python 安装和你有权使用的配置。本次连接确认只允许查询。自动创建需要另行核价并确认。容量信息不保证免费或预留库存。\n\n允许本次会话联网查询吗？",
                "确认 OCI 直连",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
            approved=true;return true;
        }
        async void Click(object sender,RoutedEventArgs args) {
            switch(((Button)sender).Name){
                case "Once":
                    if(!BusyAction && !Run.Pending && !Run.Cooling(Util.Now) && Confirm())await Run.Check();
                    break;
                case "Toggle":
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
            var target=Run.Options.Targets()[s.Alert-1];
            string text=target.Label()+"  "+target.Spec()+"  ·  "+s.Region+"\n容量可能变化，请在控制台复核。";
            string title=(Run.Options.Mode==Modes.Demo?"模拟提醒 · ":"")+s.Headline();
            Arrival(s,title,text);
            if(Run.Options.Mode==Modes.Demo)return;
            if(testing){if(notificationObserver!=null)notificationObserver(title,text,Run.Options.Sound);return;}
            if(!delivery.Send(title,text,Run.Options.Sound))
                Arrival(s,"系统通知未能发出",text);
        }
        async Task Pulse() {
            if(closing)return;
            long now=Util.Now;
            if(toastUntil!=0 && now>=toastUntil)HideToast();
            RefreshOrder();
            if(!BusyAction && Run.Watching && !Run.Pending && now>=Run.Due && !Run.Cooling(now)) {
                await Run.Check();
                return;
            }
            if(Run.Latest!=null && Run.Latest.Display(now).Problem!=drawnProblem)Draw();
            else RefreshLabels(now);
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
            Ui<Button>("Once").IsEnabled=!inactive && !loading && !waiting && page!=3 && !BusyAction;
            Ui<Button>("Save").IsEnabled=Ui<Button>("SaveTop").IsEnabled=!loading && !BusyAction && !gate.Enabled;
            Ui<Button>("SaveTop").Visibility=page==3?Visibility.Visible:Visibility.Collapsed;
            Ui<Button>("Once").Visibility=page==3?Visibility.Collapsed:Visibility.Visible;
            button.Visibility=page==3 && !running && !loading?Visibility.Collapsed:Visibility.Visible;
            Ui<Button>("Once").ToolTip=waiting ? "保护间隔内不能重复请求":null;
            Set("OnceLabel", loading ? "检查中…" : (waiting?"请稍候":"立即检查"));
            Set("ToggleLabel",running?"暂停监控":loading?"取消检查":"开始监控");
            Ui<System.Windows.Shapes.Path>("ToggleGlyph").Data=Geometry.Parse(running || loading?
                "M1 1 H5 V14 H1 Z M9 1 H13 V14 H9 Z":"M1 1 L13 8 L1 15 Z");
            string state=submitting?"下单前复查":gate.Enabled?"监控中 · 已授权":inactive?"存储异常":loading?(mode==Modes.Cloud?"请求中":"读取中")+" · "+Math.Max(0,now-Run.Started)+" s":
                (running && waiting && Run.History.Failures>0?"退避等待":running?(mode==Modes.Local?"本地监听中":"监控中"):mode==Modes.Demo?"演示预览":"监控已暂停");
            Set("RunningLabel",state);
            var led=B(running && !inactive?"#75F2CF":loading?"#A1CBFF":"#FFCE7A");
            Ui<Ellipse>("RunningDot").Fill=led;
            Ui<Ellipse>("SourceLed").Fill=led;
            Set("NextTitle",mode==Modes.Local?"本地复读":waiting && !running?"可再查询":"下次检查");
            long due=waiting?Run.History.NextCloud:Run.Due;
            Set("NextTime",loading?"正在检查":running || waiting?Util.Span(Math.Max(0,due-now)):"已暂停");
            Set("SourceTitle",Modes.Title(mode));
            Set("SourceCaption",mode==Modes.Demo?"模拟数据 · 不联网":mode==Modes.Local?
                (running?"每 10 秒读取本机文件":"仅访问选定文件"): (running?"检查间隔 "+Run.Cadence()+" 秒":"未启动定时查询"));
        }
        void Draw() {
            if(closing){if(!Run.Pending && !BusyAction)Window.Dispatcher.BeginInvoke(new Action(Window.Close));return;}
            long now=Util.Now;
            var s=Run.Latest==null?null:Run.Latest.Display(now);
            drawnProblem=s==null?(Issue?)null:s.Problem;
            // Arrival banners belong to one live observation, unlike configuration notices.
            if(arrivalId!=null && (s==null || s.Id!=arrivalId || s.Winner()!=arrivalChoice))
                HideToast();
            bool demo=Run.Options.Mode==Modes.Demo,local=Run.Options.Mode==Modes.Local;
            Set("ModeTag",page==3?(discoveryStop!=null?"只读联网":"已保存 · "+Modes.Title(Run.Options.Mode)):Modes.Title(Run.Options.Mode));
            Ui<Border>("ModeBg").Background=B(demo?"#FFF1D7":local?"#E0F6F0":"#E3EDFF");
            Ui<TextBlock>("ModeTag").Foreground=B(demo?"#925708":local?"#087A64":"#164FBD");
            RefreshLabels(now);
            if(page==3 || page==5)return;
            if(page!=0){RenderOther();return;}
            string region=s!=null && !String.IsNullOrEmpty(s.Region)?s.Region:
                demo?"ap-osaka-1":local?Run.History.CurrentRegion:Run.Options.Region;
            if(region==null)region="";
            if(paintedRegion!=region) {Paint.Landscape(Ui<Canvas>("Sky"),region=="ap-osaka-1");paintedRegion=region;}
            Set("Location",region=="ap-osaka-1"?"日本 · 大阪":region=="ap-tokyo-1"?"日本 · 东京":
                region=="ap-singapore-1"?"新加坡":region==""?"等待区域信息":"OCI 区域");
            Set("Region",region);
            Ui<Border>("SampleMark").Visibility=demo?Visibility.Visible:Visibility.Collapsed;
            Set("Headline",s==null?"等待首次检查":s.Headline());
            string note="点击「立即检查」获取当前报告，或开始持续监控。";
            if(s!=null) {
                if(s.Problem!=Issue.None)note=Labels.Detail(s.Problem);
                else if(s.Winner()!=0){
                    var target=Run.Options.Targets()[s.Winner()-1];
                    note=target.Shape+"   ·   "+target.Spec()+"   ·   报告可用 "+(s.Winner()==1?s.A.Count:s.B.Count)+" 台";
                } else note=s.Negative()?"两档规格本次均无容量，库存变化时可提醒。":"请核对当前区域和所选硬件是否兼容。";
            }
            Set("HeadlineNote",note);
            Ui<TextBlock>("HeadlineNote").ToolTip=note;
            Set("StartTime",Util.At(s==null?0:s.Checked));
            Set("ReportTime",Util.At(s==null?0:s.Report));
            Ui<TextBlock>("ReportTime").ToolTip=Util.At(s==null?0:s.Report,"yyyy-MM-dd HH:mm:ss");
            Ui<TextBlock>("StartTime").ToolTip=Util.At(s==null?0:s.Checked,"yyyy-MM-dd HH:mm:ss");
            suppress=true;
            Ui<ComboBox>("Scenario").SelectedIndex=Run.Scenario;
            Ui<ComboBox>("Scenario").Visibility=Ui<TextBlock>("DemoHint").Visibility=demo?Visibility.Visible:Visibility.Collapsed;
            Ui<ComboBox>("Scenario").IsEnabled=!Run.Pending;
            suppress=false;
            Set("TargetsInfo",demo?"":Run.Options.Alerts?"到货提醒已开启":"到货提醒已关闭");
            var boxes=Ui<UniformGridEx>("Targets");
            boxes.Children.Clear();
            boxes.Children.Add(TargetCard(0,s==null?new Reading():s.A));
            boxes.Children.Add(TargetCard(1,s==null?new Reading():s.B));
            DrawHistorySummary();
            string foot=demo?"仅展示模拟数据。切换至「连接设置」选择本地报告或 OCI 直连。":
                local?"仅查看本地报告，不触发上游查询。":gate.Enabled?"本次自动创建已启用，最多提交一次。":"当前仅查询容量。自动创建未启用。";
            if(local && s!=null && s.Checked>0 && s.Period>0 && now>=s.Checked+s.Period)
                foot="已到上游计划时间，等待新报告。"+foot;
            string origin=local && s!=null?s.OriginNote:null;
            Ui<TextBlock>("Origin").Visibility=String.IsNullOrEmpty(origin)?Visibility.Collapsed:Visibility.Visible;
            Set("Origin",origin??"");
            Set("Foot",foot+"  库存不代表免费资格。");
        }
    }
}
