using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;
namespace CapacityWatch {
    internal sealed partial class Dashboard {
        int listPage,filter;
        Border PanelCard(FrameworkElement content) {
            return new Border {Style=StyleOf("Card"),Child=content};
        }
        Border TargetCard(int i,Reading r) {
            var body=new StackPanel();
            var target=Run.Options.Targets()[i];
            var heading=new DockPanel();
            var label=Badge(Labels.State(r.Status),
                r.Status==Capacity.Available?"#DAF7ED":r.Status==Capacity.Empty?"#EAF0F9":"#FFF2D9",
                r.Status==Capacity.Available?"#04795D":r.Status==Capacity.Empty?"#49627F":"#986211");
            DockRight(heading,label);
            var name=H();
            var tag=Badge(i==0?L.T("首选"):L.T("备选"),i==0?"#E7EEFF":"#EDF1F8",i==0?"#1B57D9":"#4E688B");
            tag.Margin=new Thickness(0,0,10,0);
            name.Children.Add(tag);
            var shape=T(target.Label(),17,"#142946",true);
            shape.TextTrimming=TextTrimming.CharacterEllipsis;shape.MaxWidth=142;shape.ToolTip=target.Shape;
            name.Children.Add(shape);heading.Children.Add(name);
            body.Children.Add(heading);
            var specs=H();specs.Margin=new Thickness(0,19,0,0);
            specs.Children.Add(Paint.Icon(Paint.Cpu,"#617998",17));
            var cpu=T(target.Cpu+" OCPU",15,"#203958",true);
            cpu.Margin=new Thickness(9,0,0,0);specs.Children.Add(cpu);
            specs.Children.Add(new Border{Width=1,Height=16,Background=B("#D7E1EC"),Margin=new Thickness(18,0,18,0)});
            specs.Children.Add(Paint.Icon(Paint.Ram,"#617998",18));
            var ram=T(target.Ram+" GB",15,"#203958",true);
            ram.Margin=new Thickness(9,0,0,0);specs.Children.Add(ram);
            body.Children.Add(specs);
            var card=PanelCard(body);
            card.Margin=new Thickness(i==1?8:0,0,i==0?8:0,0);
            if(r.Status==Capacity.Available)card.BorderBrush=B("#79DDBD");
            return card;
        }
        static string SampleColor(Sample s) {
            if(s.Winner()!=0)return "#12B891";
            return s.Negative()?"#789ADF":"#F6AF42";
        }
        void DrawHistorySummary() {
            var rows=Run.History.Rows;
            var series=rows.Take(36).Reverse().ToList();
            Set("ChartCount",series.Count==0?L.T("暂无已记录的结果"):
                L.S("最近 "+series.Count+" 条",series.Count==1?"1 check":"Last "+series.Count+" checks"));
            var bars=Ui<Tiles>("Bars");bars.Children.Clear();bars.Columns=36;
            for(int i=0;i<36;i++){
                var sample=i<36-series.Count?null:series[i-36+series.Count];
                var b=new Border{Margin=new Thickness(2,0,2,0),CornerRadius=new CornerRadius(3),
                    Background=B(sample==null?"#EAF0F8":SampleColor(sample))};
                if(sample!=null)b.ToolTip=Util.At(sample.Checked,"MM-dd HH:mm:ss")+"   "+sample.Headline();
                bars.Children.Add(b);
            }
            Set("RangeText",series.Count==0?L.T("新报告将在这里出现"):
                Util.At(series[0].Checked,"MM-dd HH:mm")+"    —    "+Util.At(series.Last().Checked,"MM-dd HH:mm"));
            var m=Ui<Tiles>("Metrics");m.Children.Clear();
            var counts=new[]{rows.Count.ToString(), rows.Count(x=>x.Problem==Issue.None).ToString(),
                rows.Count(x=>x.Winner()!=0).ToString(),Util.At(Run.History.LatestGood)};
            string[] keys={L.T("保留记录"),L.T("完整报告"),L.T("可选报告"),L.T("上次完整报告")};
            for(int i=0;i<4;i++) {
                var box=new StackPanel{Margin=new Thickness(i==0?0:14,0,0,0)};
                var val=T(counts[i],19,i==2?"#078568":"#142C4E",true);val.FontFamily=new FontFamily("Segoe UI");
                box.Children.Add(T(keys[i],12,"#637793"));box.Children.Add(val);
                m.Children.Add(new Border{Child=box,BorderThickness=new Thickness(i==0?0:1,0,0,0),BorderBrush=B("#E2EAF4")});
            }
        }
        static TextBlock Para(string text) {
            var p=T(text,13,"#516884");
            p.TextWrapping=TextWrapping.Wrap;p.LineHeight=24;p.Margin=new Thickness(0,8,0,0);return p;
        }
        Button Btn(string name,Action action,bool primary=false) {
            var btn=new Button{Content=name,Margin=new Thickness(0,0,8,0)};
            if(primary)btn.Style=StyleOf("Blue");
            btn.Click+=delegate {action();};return btn;
        }
        void Info(Panel holder,string title,string text) {
            var body=new StackPanel();
            body.Children.Add(T(title,16,"#193657",true));body.Children.Add(Para(text));
            var border=PanelCard(body);border.Margin=new Thickness(0,0,0,13);holder.Children.Add(border);
        }
        void RenderOther() {
            var holder=Ui<StackPanel>("SecondaryPage");holder.Children.Clear();
            bool demo=Run.Options.Mode==Modes.Demo;
            if(page==4) {
                Info(holder,L.T("01   选择来源"),L.T("离线演示只使用合成数据。切换到「连接设置」可选择本地文件或使用个人的 OCI 配置。保存不会自动查询云端。普通启动需要手动点击「开始监控」，关闭窗口即停止。"));
                Info(holder,L.T("02   查看已有报告"),L.T("本地模式只读用户选定的 UTF-8 JSON 文件，每 10 秒复读。FORMAL 固定代表 A1 1 OCPU / 6 GB，TEMP 固定代表 A1 1 OCPU / 2 GB。只使用确认符合该约定的报告。具体格式参见 docs/REPORT.md。"));
                Info(holder,L.T("03   直连 Oracle Cloud"),L.T("便携版内置查询环境。准备好本机 API 配置后，选择「连接设置 → OCI 直连 → 使用内置环境」。可手动填写完整可用域，或确认后读取列表。主区域初查另读订阅和配额，仍需单独核价。详见 docs/CONNECT.md。"));
                Info(holder,L.T("04   读懂库存和提醒"),L.T("报告表示一个时间点的容量，不保证免费或预留。首选明确无货时才提示可用备选。选择改变后提醒一次，报告重复、旧数据、暂时失败和短暂断网不会重新触发。同一来源最多保留 180 条记录，所有时间按系统本地时区显示。"));
                Info(holder,L.T("05   记录与故障处理"),L.T("监控数据存于 %LOCALAPPDATA%\\OCI Capacity Watch\\v2。记录异常时暂停该来源，先备份并核对。一次提交记录单独保存在同级 once 目录。切勿删除、回滚或覆盖该目录。"));
                Info(holder,L.T("06   可选自动创建"),L.T("默认关闭。仅限核实后的主区域 A1，须有新版零费用核价单和本次授权。预检只查资料，启用后有货可提交一次真实创建。若已有请求或结果不明，先到控制台核对，不要移除 once 记录。详见 docs/AUTO.md。"));
                Info(holder,L.T("07   核对原有程序的巡检"),L.T("本地报告模式下进入「巡检记录」，选择「核对上游日志」并打开与状态文件配套的 JSONL。新窗口单独统计巡检、有效报告和登记创建尝试次数，不接管原有程序。"));
                Info(holder,L.S("08   多区域与转发","08   Comparing regions and forwarding"),
                    L.S("每次保存一个来源后，到「多区域看板」添加当前配置。看板不会创建实例或向外部转发提醒。单区域直连可从「库存提醒」开启本次会话转发。","Save one source at a time, then add it on Regions. The board never creates instances or forwards alerts. A single OCI connection can opt in to session-only forwarding in Alerts."));
                Info(holder,L.T("关于此应用"),L.T("OCI Capacity Watch  ·  v0.8.0    请核对发布者签名和时间戳。社区项目，无费用担保或后台服务。开源许可证见分发包根目录 LICENSE。"));
                return;
            }
            bool alerts=page==2;
            if(alerts) {
                DrawForwardingCard(holder);
                var box=new StackPanel();
                var head=new DockPanel();DockRight(head,Btn(L.T("提醒设置"),()=>Page(3)));
                head.Children.Add(T(Run.Options.Alerts?L.T("到货提醒已开启"):L.T("到货提醒已关闭"),17,"#173958",true));
                box.Children.Add(head);box.Children.Add(Para(demo?L.T("演示记录仅在内存中显示，不投递到 Windows。"):
                    L.T("同一库存状态只提醒一次。记录表示应用已生成提醒，不表示系统一定显示了横幅。窗口关闭后不再监控。")));
                var info=PanelCard(box);info.Margin=new Thickness(0,0,0,16);holder.Children.Add(info);
            }else {
                Trends(holder);
                var top=H();top.Margin=new Thickness(0,0,0,14);
                string[] names={L.T("全部记录"),L.T("有库存"),L.T("两档无货"),L.T("未确认 / 不支持")};
                for(int i=0;i<names.Length;i++){
                    int ix=i;top.Children.Add(Btn(names[i],delegate {filter=ix;listPage=0;RenderOther();},filter==i));
                }
                if(Run.Options.Mode==Modes.Local) {
                    var readers=new WrapPanel {Margin=new Thickness(0,0,0,12)};
                    var one=Btn(L.T("核对上游日志"),delegate{InspectHistory(false);});
                    var live=Btn(L.S("跟随日志更新","Follow log changes"),delegate{InspectHistory(true);});
                    one.Name="ReadUpstreamOnce";live.Name="ReadUpstreamLive";
                    one.ToolTip=L.S("选择同一来源的日志，按 F5 刷新。","Choose the matching log. Press F5 to refresh.");
                    live.ToolTip=L.S("在打开的窗口检查本机文件变化，不查询云端。","Check file changes in the open window. No cloud requests.");
                    readers.Children.Add(one);readers.Children.Add(live);
                    var localHint=T(L.S("仅读取本机文件，不接管监控","Local files only. Your monitor stays separate."),13,"#516884");
                    localHint.VerticalAlignment=VerticalAlignment.Center;
                    localHint.Margin=new Thickness(3,5,0,5);readers.Children.Add(localHint);
                    holder.Children.Add(readers);
                }
                holder.Children.Add(top);
            }
            IEnumerable<Sample> rows=Run.History.Rows;
            if(alerts)rows=rows.Where(x=>x.Alert!=0);
            else if(filter==1)rows=rows.Where(x=>x.Winner()!=0);
            else if(filter==2)rows=rows.Where(x=>x.Negative());
            else if(filter==3)rows=rows.Where(x=>x.Winner()==0 && !x.Negative());
            var all=rows.ToList();
            const int size=10;
            int pages=Math.Max(1,(all.Count+size-1)/size);
            listPage=Math.Min(listPage,pages-1);
            var table=new StackPanel();
            string count=all.Count+L.S(alerts?" 条提醒":" 条记录",
                (alerts?" alert":" record")+(all.Count==1?"":"s"));
            var note=Para((demo?L.T("模拟数据  ·  "):"")+count+L.T("   ·   本机时间   ·   最近 180 条记录范围内"));
            note.Margin=new Thickness(0,0,0,10);table.Children.Add(note);
            table.Children.Add(Columns(true,L.T("检查时间"),L.T("首选"),L.T("备选"),L.T("结果"),L.T("报告时差")));
            foreach(var row in all.Skip(listPage*size).Take(size)) {
                var grid=Columns(false,Util.At(row.Checked,"MM-dd HH:mm:ss"),row.A.Summary(),row.B.Summary(),
                    row.Headline(),row.Report>=row.Checked && row.Checked>0 ? (row.Report-row.Checked)+L.T(" 秒"):"—");
                grid.ToolTip=Labels.Error(row.Problem)+L.T("   ·   报告时间 ")+Util.At(row.Report,"yyyy-MM-dd HH:mm:ss");
                table.Children.Add(grid);
            }
            if(all.Count==0){
                var none=Para(alerts?L.T("尚未产生到货提醒。可在离线演示中切换库存状态体验。"):L.T("这里尚无匹配记录。请检查来源或调整筛选条件。"));
                none.Margin=new Thickness(12,28,12,28);table.Children.Add(none);
            }
            if(pages>1){
                var pager=H();pager.HorizontalAlignment=HorizontalAlignment.Right;pager.Margin=new Thickness(0,14,0,0);
                var back=Btn(L.T("上一页"),delegate {listPage--;RenderOther();});
                var forward=Btn(L.T("下一页"),delegate {listPage++;RenderOther();});
                back.IsEnabled=listPage>0;forward.IsEnabled=listPage+1<pages;
                pager.Children.Add(back);var pos=T((listPage+1)+" / "+pages,13);pos.Margin=new Thickness(5,0,14,0);
                pager.Children.Add(pos);pager.Children.Add(forward);table.Children.Add(pager);
            }
            holder.Children.Add(PanelCard(table));
        }
        Border Columns(bool head,params string[] labels) {
            var grid=new Grid();
            foreach(double w in new[]{1.58,1.12,1.12,1.92,1.02})
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(w,GridUnitType.Star)});
            for(int i=0;i<labels.Length;i++) {
                string color=head?"#536985":labels[i].StartsWith(L.T("有货"))?"#07805C":"#203956";
                var cell=T(labels[i],13,color,head);cell.TextTrimming=TextTrimming.CharacterEllipsis;
                cell.Margin=new Thickness(9,11,4,11);cell.ToolTip=labels[i];
                Grid.SetColumn(cell,i);grid.Children.Add(cell);
            }
            return new Border{Background=B(head?"#EDF3FC":"#FFFFFF"),BorderThickness=new Thickness(0,0,0,1),BorderBrush=B("#E9EFF5"),Child=grid};
        }
        void SetupEditor() {
            var modeGrid=Ui<Tiles>("ModeButtons");
            for(int i=0;i<3;i++) {
                int k=i;var b=new Button{Margin=new Thickness(5,0,5,0),Padding=new Thickness(15,12,15,12),
                    Content=Modes.Title(modes[i])};
                b.Click+=delegate {SelectMode(k);};modeButtons[i]=b;modeGrid.Children.Add(b);
            }
            Ui<CheckBox>("AlertBox").Checked+=delegate {Ui<CheckBox>("SoundBox").IsEnabled=true;};
            Ui<CheckBox>("AlertBox").Unchecked+=delegate {Ui<CheckBox>("SoundBox").IsEnabled=false;};
        }
        public void SelectMode(int index){
            if(discoveryStop!=null || index<0 || index>=modes.Length)return;
            wizard=0;
            ClearDiscovery();
            editMode=index;
            for(int i=0;i<3;i++){
                modeButtons[i].Background=B(i==index?"#E9F1FF":"#FFFFFF");
                modeButtons[i].BorderBrush=B(i==index?"#3475F5":"#D5DEEA");
                modeButtons[i].Foreground=B(i==index?"#1253CF":"#45607B");
                Ui<StackPanel>(new[]{"DemoForm","LocalForm","CloudForm"}[i]).Visibility=i==index?Visibility.Visible:Visibility.Collapsed;
            }
            Set("SetError","");
            PaintWizard(false);
            RefreshDiscovery();
        }
        void FillForm() {
            Settings o=Run.Options;
            SelectMode(Array.IndexOf(modes,o.Mode));
            Ui<TextBox>("FileInput").Text=o.LocalFile;
            Ui<TextBox>("PyInput").Text=(o.UsePortable || String.IsNullOrEmpty(o.Python)) && File.Exists(Portable.Interpreter)?Portable.Interpreter:o.Python;
            Ui<TextBox>("RegionInput").Text=o.Region;
            Ui<TextBox>("Domain").Text=o.Domain;
            Ui<TextBox>("Profile").Text=o.Profile;
            if(editMode==2)DrawPlaces();
            Ui<ComboBox>("Fault").SelectedIndex=Array.IndexOf(new[]{"","FAULT-DOMAIN-1","FAULT-DOMAIN-2","FAULT-DOMAIN-3"},o.Fault);
            Ui<TextBox>("IntervalInput").Text=o.Interval.ToString();
            Ui<CheckBox>("AlertBox").IsChecked=o.Alerts;
            Ui<CheckBox>("SoundBox").IsChecked=o.Sound;
            Ui<CheckBox>("SoundBox").IsEnabled=o.Alerts;
            for(int i=1;i<=2;i++){
                var t=i==1?o.Primary:o.Secondary;
                Ui<TextBox>("Name"+i).Text=t.Shape;
                Ui<TextBox>("Cpu"+i).Text=t.Cpu.ToString();
                Ui<TextBox>("Ram"+i).Text=t.Ram.ToString();
            }
        }
        void Browse(bool python){
            var dlg=new OpenFileDialog{Filter=python?"Python|python.exe":"JSON|*.json",CheckFileExists=true,Multiselect=false};
            if(dlg.ShowDialog(Window)==true)Ui<TextBox>(python?"PyInput":"FileInput").Text=dlg.FileName;
        }
        string Input(string key) {return Ui<TextBox>(key).Text.Trim();}
        int ReadInt(string key){int v;return int.TryParse(Input(key),out v)?v:0;}
        Target ReadTarget(int i){return new Target(Input("Name"+i),ReadInt("Cpu"+i),ReadInt("Ram"+i));}
        Settings Draft() {
            var c=Run.Options.Clone();c.Mode=modes[editMode];
            c.Alerts=Ui<CheckBox>("AlertBox").IsChecked==true;
            c.Sound=Ui<CheckBox>("SoundBox").IsChecked==true;
            if(c.Mode==Modes.Local)c.LocalFile=Input("FileInput");
            if(c.Mode==Modes.Cloud){
                c.Python=Input("PyInput");c.Profile=Input("Profile");c.Region=Input("RegionInput");
                c.UsePortable=Portable.Matches(c.Python);
                c.Domain=Input("Domain");c.Interval=ReadInt("IntervalInput");
                int fd=Ui<ComboBox>("Fault").SelectedIndex;
                c.Fault=fd<=0?"":"FAULT-DOMAIN-"+fd;
                c.Primary=ReadTarget(1);c.Secondary=ReadTarget(2);
            }
            return c;
        }
        public void Save() {
            if(page!=3 || Run.Pending || BusyAction || gate.Enabled || (wizard!=0 && (wizard!=4 || Run.Watching)))return;
            CancelGrant(null);
            var c=Draft();
            string error=c.Validate();
            if(error!=null){Set("SetError",error);Notify(L.T("未保存"),error);return;}
            try{
                store.SaveSettings(c);approved=false;
                Run.Apply(c);Page(0);
                if(Run.WriteBlocked)Notify(L.T("无法读取历史"),L.T("历史验证失败，已停止此来源。"));
                else Notify(L.T("设置已保存"),c.Mode==Modes.Demo?L.T("请选择模拟场景预览效果。"):L.T("请点击「立即检查」或「开始监控」。"));
            }catch {Set("SetError",L.T("未能保存配置，请检查本机目录权限。"));}
        }
    }
}
