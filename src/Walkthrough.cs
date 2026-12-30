using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    internal sealed partial class Dashboard {
        int wizard;
        static Visibility Shown(bool show) {return show?Visibility.Visible:Visibility.Collapsed;}
        static void Describe(DependencyObject obj,string text) {AutomationProperties.SetName(obj,text);}
        void NameButton(string key,string value) {
            var button=Ui<Button>(key);button.Content=value;Describe(button,value);
        }
        void PrepareSteps() {
            foreach(string key in new[]{"PyInput","Profile","RegionInput","Domain","FileInput",
                    "Name1","Name2","Cpu1","Cpu2","Ram1","Ram2","IntervalInput"})
                Ui<TextBox>(key).TextChanged+=delegate {if(page==3)Set("SetError","");};
            Ui<ComboBox>("Fault").SelectionChanged+=delegate {if(page==3)Set("SetError","");};
            Ui<Button>("SetupSteps").Click+=delegate {StartWalkthrough();};
            Ui<Button>("ExitSteps").Click+=delegate {
                if(page!=3 || BusyAction || wizard==0)return;
                wizard=0;PaintWizard(true);Draw();
            };
            Ui<Button>("StepBack").Click+=delegate {Step(-1);};
            Ui<Button>("StepNext").Click+=delegate {Step(1);};
            Ui<Button>("RestorePair").Click+=delegate {
                if(page!=3 || editMode!=2 || BusyAction || (wizard!=0 && wizard!=3))return;
                for(int n=1;n<=2;n++){
                    Ui<TextBox>("Name"+n).Text="VM.Standard.A1.Flex";
                    Ui<TextBox>("Cpu"+n).Text="1";
                    Ui<TextBox>("Ram"+n).Text=n==1?"6":"2";
                }
                Set("SetError","");
                Set("ShapeHint",L.S("已填入，尚未保存。","Preset applied. Not saved."));
            };
        }
        void StartWalkthrough() {
            if(page!=3 || editMode!=2 || Run.Watching || Run.Pending || BusyAction || gate.Enabled || wizard!=0)return;
            wizard=1;
            Set("SetError","");
            PaintWizard(true);Draw();
        }
        internal int GuideStep {get{return wizard;}}
        void Step(int delta) {
            if(page!=3 || editMode!=2 || BusyAction || Run.Watching || Run.Pending || gate.Enabled ||
               wizard<1 || wizard>4 || Math.Abs(delta)!=1 || wizard+delta<1 || wizard+delta>4)return;
            var d=Draft();
            string error=null;
            if(delta>0){
                error=Discovery.Validate(d,false);
                if(error==null && wizard>=2) {
                    if(!HomeRegions.Domain(d.Region,d.Domain,false))
                        error=L.S("填入这个区域的完整可用域，包含冒号前的前缀。","Enter the full AD for this region, including its prefix.");
                    else if(CurrentDiscovery() && !found.Domains.Contains(d.Domain))
                        error=L.S("请核对当前读取的可用域，选择后点「填入可用域」。","Select a domain from this read and click Use AD.");
                }
                if(error==null && wizard==3)error=d.Validate();
            }
            if(error!=null) {
                Set("SetError",error);Ui<TextBlock>("SetError").BringIntoView();return;
            }
            wizard+=delta;Set("SetError","");
            PaintWizard(true);RefreshLabels(Util.Now);
        }
        // This field chooser only filters the bundled public catalog. No profiles, files or cloud calls.
        void DrawPlaces() {
            var host=Ui<StackPanel>("RegionDirectory");
            host.Children.Clear();
            var y=new Expander{Header=L.S("从 "+HomeRegions.Names().Length+" 个区域中查找代号","Find a code in "+HomeRegions.Names().Length+" regions"),
                Foreground=B("#1D54BC"),Margin=new Thickness(0,10,0,0),IsExpanded=wizard==1};
            var body=new StackPanel{Margin=new Thickness(0,6,0,0)};
            body.Children.Add(BodyLine(L.S("按城市、代号或区域标识搜索。选择不会改变 OCI 主区域，请与配置文件核对。",
                "Search by city, code or ID. Use the region in your profile. Selecting it will not change your home region.")));
            var row=new DockPanel{Margin=new Thickness(0,7,0,0)};
            var search=new TextBox{Width=135,MaxLength=40,VerticalContentAlignment=VerticalAlignment.Center,Name="CitySearch"};
            var label=L.S("搜索城市或代码","Find a city or code");
            Describe(search,label);search.ToolTip=label;
            var choices=new ComboBox{MinHeight=34,Margin=new Thickness(8,0,8,0),Name="CityOptions",MaxDropDownHeight=238};
            Describe(choices,L.S("区域列表","Region directory"));
            var pick=Btn(L.S("填入区域","Use region"),delegate{
                if(page!=3 || editMode!=2 || BusyAction || (wizard!=0 && wizard!=1))return;
                var selected=choices.SelectedItem as ComboBoxItem;
                var id=selected==null?null:selected.Tag as string;
                if(String.IsNullOrEmpty(HomeRegions.Key(id)))return;
                if(Input("RegionInput")!=id)Ui<TextBox>("Domain").Clear();
                Ui<TextBox>("RegionInput").Text=id;
                Set("SetError","");
                y.IsExpanded=false;
                Ui<TextBox>("RegionInput").Focus();
            });
            pick.Name="PickCity";pick.Margin=new Thickness(0);pick.IsEnabled=false;
            DockRight(row,pick);DockPanel.SetDock(search,Dock.Left);row.Children.Add(search);row.Children.Add(choices);
            var hint=BodyLine("");hint.Margin=new Thickness(0,4,0,0);hint.FontSize=12;
            Action filterList=delegate {
                choices.Items.Clear();
                foreach(string id in Places.Find(search.Text)) {
                    var labelItem=Places.City(id)+"   ·   "+id+"   ("+HomeRegions.Key(id)+")";
                    choices.Items.Add(new ComboBoxItem{Content=labelItem,Tag=id,ToolTip=labelItem});
                    if(id==Input("RegionInput"))choices.SelectedIndex=choices.Items.Count-1;
                }
                if(choices.Items.Count==1)choices.SelectedIndex=0;
                hint.Text=choices.Items.Count==0?L.S("无匹配项。可在上方手动填写，未核实的区域只允许监控。","No match. Enter an ID above. Unknown regions are monitor-only."):
                    L.S("匹配 "+choices.Items.Count+" 项 · 选择后点击「填入区域」","Matches: "+choices.Items.Count+" · Select a row, then use the region.");
            };
            choices.SelectionChanged+=delegate {pick.IsEnabled=choices.SelectedIndex>=0;};
            search.TextChanged+=delegate {filterList();};
            filterList();body.Children.Add(row);body.Children.Add(hint);y.Content=body;host.Children.Add(y);
        }
        void PaintWizard(bool move) {
            bool guide=wizard!=0;
            Ui<TextBlock>("AccountIndex").Visibility=Ui<TextBlock>("RangeIndex").Visibility=Shown(!guide);
            Set("RangeTitle",guide?L.S("核对可用域和故障域","Check the availability and fault domains"):L.T("选择可用域和两档规格"));
            Ui<FrameworkElement>("SourcePickerHead").Visibility=Ui<Tiles>("ModeButtons").Visibility=Shown(!guide);
            Ui<Button>("SetupSteps").Visibility=Shown(editMode==2 && !guide);
            Ui<FrameworkElement>("StepsBar").Visibility=Shown(guide);
            Ui<StackPanel>("ConnectGroup").Visibility=Shown(!guide || wizard==1);
            Ui<Border>("DiscoveryCard").Visibility=Ui<StackPanel>("DomainGroup").Visibility=Shown(!guide || wizard==2);
            Ui<StackPanel>("ShapeGroup").Visibility=Ui<Border>("ReminderGroup").Visibility=Shown(!guide || wizard==3);
            Ui<StackPanel>("ReviewFields").Visibility=Shown(wizard==4);
            Ui<Button>("StepBack").Visibility=Shown(wizard>1);
            Ui<Button>("StepNext").Visibility=Shown(guide && wizard<4);
            Ui<Button>("Save").Visibility=Shown(!guide || wizard==4);
            Ui<TextBlock>("SaveTip").Visibility=Shown(!guide);
            NameButton("SetupSteps",L.S("分步设置  →","Guided setup  →"));
            NameButton("ExitSteps",L.S("切回完整表单","Show all fields"));
            NameButton("StepNext",L.S("下一步  →","Next  →"));
            NameButton("StepBack",L.S("上一步","Back"));
            NameButton("RestorePair",L.S("填入 A1 首选和备选","Use both A1 presets"));
            Set("ShapeHint",L.S("只监控可以自选规格。","Custom shapes work for monitoring."));
            if(editMode==2 && (!guide || wizard==1))DrawPlaces();
            if(guide) {
                string[] titles={L.S("个人配置","Profile"),L.S("可用域","Domain"),
                    L.S("规格与提醒","Targets & alerts"),L.S("确认保存","Review")};
                string[] headers={L.S("连接自己的 OCI","Connect your OCI profile"),L.S("选择实际可用域","Choose an availability domain"),
                    L.S("设置两档库存提醒","Set two targets and alerts"),L.S("核对本机监控设置","Review local monitoring settings")};
                Set("StepHead",wizard+" / 4     "+headers[wizard-1]);
                var bar=Ui<Tiles>("StepMarks");bar.Children.Clear();
                for(int i=0;i<titles.Length;i++){
                    bool active=i+1==wizard,done=i+1<wizard;
                    var label=T((i+1)+"   "+titles[i],13,active?"#FFFFFF":done?"#075F52":"#45617F",true);
                    label.HorizontalAlignment=HorizontalAlignment.Center;
                    bar.Children.Add(new Border{CornerRadius=new CornerRadius(8),Margin=new Thickness(3,0,3,0),
                        Background=B(active?"#225DE0":done?"#D9F6EE":"#E4EBF5"),Padding=new Thickness(3,10,3,10),Child=label});
                }
                if(wizard==4)ReviewDraft();
            }
            if(move)Ui<ScrollViewer>("Scroll").ScrollToHome();
        }
        // Pure comparison of two fixed alternatives against a single, fresh quota response.
        // This does not estimate price, take a reservation, or inspect monthly consumption.
        void ShowQuotaComparison(Discovery d) {
            var panel=Ui<StackPanel>("QuotaCompare");
            if(d.Home!="match" || (d.Quota!="measured" && d.Quota!="used") ||
               d.Cores<0 || d.Memory<0 || !CurrentDiscovery())return;
            var cards=new Tiles{Rows=1,Columns=2,Margin=new Thickness(-3,0,-3,0)};
            foreach(int gb in new[]{6,2}) {
                bool fits=d.Cores>=1 && d.Memory>=gb;
                string label=fits?L.S("配额够用","Fits quota"):L.S("配额不足","Insufficient quota");
                var line=BodyLine("A1   ·   1 OCPU / "+gb+" GB   ·   "+label,fits?"#095F59":"#854500");
                line.Margin=new Thickness(9,6,8,6);
                cards.Children.Add(new Border{CornerRadius=new CornerRadius(7),Background=B(fits?"#DBF5ED":"#FFEACA"),
                    Child=line,Margin=new Thickness(3,0,3,0)});
            }
            panel.Children.Add(cards);
            panel.Children.Add(BodyLine(L.S("仅比较两种单台方案的计算配额。库存、磁盘与免费资格尚未核实。",
                "One A1 at a time. Compute quota only. Capacity, storage and free eligibility are unverified."),"#515F77",12));
            panel.Visibility=Visibility.Visible;
        }
        void ReviewDraft() {
            var p=Ui<StackPanel>("ReviewFields");p.Children.Clear();
            var d=Draft();
            p.Children.Add(T(L.S("只保存设置，不联网或创建","Save only. No connection or creation."),17,"#152D50",true));
            p.Children.Add(BodyLine(L.S("配置名和可用域只在本机显示，请勿公开本页。保存后仍需手动开始。","This screen shows local profile details. Keep it private. Start monitoring separately.")));
            Detail(p,L.S("查询环境","Runtime"),Portable.Matches(d.Python)?L.S("内置","Bundled"):L.S("自选 · 仅监控","Custom · monitor-only"));
            Detail(p,L.S("配置名","Profile"),d.Profile);
            Detail(p,L.S("区域","Region"),Places.City(d.Region)+"  ·  "+d.Region);
            Detail(p,L.S("可用域","AD"),d.Domain+"   /   "+(d.Fault==""?L.S("不指定故障域","Any FD"):d.Fault));
            Detail(p,L.S("首选","Primary"),d.Primary.Shape+"   ·   "+d.Primary.Spec());
            Detail(p,L.S("备选","Fallback"),d.Secondary.Shape+"   ·   "+d.Secondary.Spec());
            Detail(p,L.S("巡检与提醒","Checks & alerts"),d.Interval+" s   ·   "+(d.Alerts?(d.Sound?L.S("桌面与声音","Desktop + sound"):L.S("桌面提醒","Desktop alerts")):L.S("关闭","Off")));
            p.Children.Add(BodyLine(L.S("保存不会授权创建。需要创建时仍要核实主区域、费用和历史请求。","Saving cannot grant launch permission. Home region, pricing and prior requests must still be verified.")));
        }
    }
}
