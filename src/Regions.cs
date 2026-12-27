using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    // A pin stores only the chosen source and display preferences. Never carry
    // an interpreter path, a live session, launch permissions or relay secrets.
    internal sealed class RegionPin {
        public string Mode {get;set;}
        public string LocalFile {get;set;}
        public string Profile {get;set;}
        public string Region {get;set;}
        public string Domain {get;set;}
        public string Fault {get;set;}
        public Target Primary {get;set;}
        public Target Secondary {get;set;}
        public int Interval {get;set;}
        public bool Alerts {get;set;}
        public bool Sound {get;set;}
        public static RegionPin Create(Settings c) {
            if(c==null || c.Mode==Modes.Demo || c.Validate()!=null ||
                (c.Mode==Modes.Cloud && !Portable.Matches(c.Python)))throw new InvalidDataException();
            var pin=new RegionPin{Mode=c.Mode,Alerts=c.Alerts,Sound=c.Sound};
            if(c.Mode==Modes.Local)pin.LocalFile=c.LocalFile;
            else {
                var copy=c.Clone();
                pin.Profile=c.Profile;pin.Region=c.Region;pin.Domain=c.Domain;pin.Fault=c.Fault;
                pin.Primary=copy.Primary;pin.Secondary=copy.Secondary;pin.Interval=c.Interval;
            }
            return pin;
        }
        public Settings Options() {
            if(Mode==Modes.Local && !String.IsNullOrWhiteSpace(LocalFile))
                return new Settings{Mode=Mode,LocalFile=LocalFile,Alerts=Alerts,Sound=Sound};
            if(Mode!=Modes.Cloud || Primary==null || Secondary==null)throw new InvalidDataException();
            return new Settings{Mode=Mode,Profile=Profile,Region=Region,Domain=Domain,Fault=Fault,Primary=Primary,
                Secondary=Secondary,Python=Portable.Interpreter,UsePortable=true,Interval=Interval,Alerts=Alerts,Sound=Sound};
        }
    }
    internal sealed class RegionBoard {
        public const int Limit=4;
        public sealed class Tile {
            public Session Run;
            public Settings Options;
            public long Due;
            public bool Paused;
            public string Error;
            public Sample Visible(long now) {
                return Run==null || Run.Latest==null?null:Run.Latest.Display(now);
            }
        }
        readonly LocalStore store;
        readonly Session current;
        readonly Func<Settings,int,CancellationToken,Sample> reader;
        readonly Action<Settings,Sample> notify;
        List<RegionPin> pins=new List<RegionPin>();
        public readonly List<Tile> Rows=new List<Tile>();
        public bool Blocked {get;private set;}
        public bool Busy {get;private set;}
        bool stop;
        public RegionBoard(LocalStore store,Session current,Action<Settings,Sample> alert,
            Func<Settings,int,CancellationToken,Sample> read=null) {
            this.store=store;this.current=current;notify=alert;reader=read;
            string path=Path.Combine(store.DirectoryPath,"regions.json");
            try {
                if(!File.Exists(path))return;
                if(!Util.LocalPath(path))throw new InvalidDataException();
                var env=JsonInput.Parse<LocalStore.FieldsEnvelope>(Util.ReadSmall(path,65536));
                if(env==null || env.Payload==null || env.Checksum!=Util.Digest(env.Payload))throw new InvalidDataException();
                pins=JsonInput.Parse<List<RegionPin>>(env.Payload);
                if(pins==null || pins.Count>Limit || pins.Any(x=>x==null) ||
                    pins.Select(x=>x.Options().Scope()).Distinct().Count()!=pins.Count)throw new InvalidDataException();
                foreach(var item in pins)Rows.Add(Bind(item));
            }catch {Blocked=true;Rows.Clear();}
        }
        Tile Bind(RegionPin pin) {
            var c=pin.Options();
            var tile=new Tile{Options=c,Error=c.Validate()};
            if(tile.Error!=null){tile.Paused=true;return tile;}
            if(current.Options.Scope()==c.Scope()) {
                if(c.Mode==Modes.Cloud && !Portable.Matches(current.Options.Python)) {
                    tile.Error=L.S("请为当前查询选择内置环境。","Select the bundled runtime for this source.");
                    tile.Paused=true;return tile;
                }
                // Only one live copy of a saved scope may reserve or commit checks.
                tile.Run=current;tile.Options=current.Options.Clone();
                tile.Options.Alerts=tile.Options.Alerts && c.Alerts;
                tile.Options.Sound=tile.Options.Sound && c.Sound;
            } else {
                tile.Run=new Session(store,c,reader);
                tile.Run.Alerted+=delegate(Sample s){if(notify!=null)notify(c,s);};
            }
            tile.Paused=tile.Run.WriteBlocked;
            tile.Due=c.Mode==Modes.Cloud?tile.Run.History.NextCloud:0;
            return tile;
        }
        void Persist(List<RegionPin> next) {
            string raw=Util.Json().Serialize(next);
            store.Remember("regions.json",Util.Json().Serialize(new LocalStore.FieldsEnvelope{Payload=raw,Checksum=Util.Digest(raw)}));
            pins=next;
        }
        public bool Add(Settings c) {
            if(Blocked || Busy || Rows.Count>=Limit || c==null || c.Mode==Modes.Demo)return false;
            var item=RegionPin.Create(c);
            if(Rows.Any(r=>r.Options.Scope()==c.Scope()))return false;
            var tile=Bind(item);
            var next=pins.ToList();next.Add(item);Persist(next);
            Rows.Add(tile);return true;
        }
        public void Remove(int index) {
            if(Blocked || Busy)throw new InvalidOperationException();
            var next=pins.ToList();next.RemoveAt(index);Persist(next);Rows.RemoveAt(index);
        }
        public bool Ready(long now) {
            return !Blocked && !Busy && Rows.Any(r=>r.Run!=null && !r.Paused && r.Due<=now && !r.Run.Cooling(now));
        }
        public async Task Check(Action paint) {
            if(Blocked || Busy || current.Pending || current.Watching)return;
            stop=false;Busy=true;
            try {
                foreach(var tile in Rows) {
                    if(stop)break;
                    var s=tile.Run;
                    if(tile.Paused || s==null || s.Pending || s.Watching || tile.Due>Util.Now || s.Cooling(Util.Now))continue;
                    var active=s.Check(tile.Options.Alerts);
                    paint();
                    await active;
                    if(stop)break;
                    var result=s.Latest;
                    tile.Paused=s.WriteBlocked || result==null || Book.MustPause(result.Problem);
                    tile.Due=s.Options.Mode==Modes.Cloud?Math.Max(s.History.NextCloud,Util.Now+1):Util.Now+s.Cadence();
                    paint();
                }
            }finally{Busy=false;}
        }
        public void Stop() {
            stop=true;
            foreach(var tile in Rows)if(tile.Run!=null && tile.Run.Pending)tile.Run.Stop();
        }
    }

    internal sealed partial class Dashboard {
        RegionBoard board;
        bool boardWatching,boardBusy;
        long boardPainted;
        internal RegionBoard Board {get{return board;}}
        void BoardStopHint() {
            Notify(L.S("看板仍在检查","Board is active"),L.S("先在看板暂停，再切换页面。","Pause the board before leaving this page."));
        }
        void StopBoard() {
            boardWatching=false;
            if(board!=null)board.Stop();
        }
        async Task BoardPulse(long now) {
            if(board==null || boardBusy || closing)return;
            if(boardWatching && board.Ready(now))await BoardCycle();
            else if(now!=boardPainted) {
                // Expired rows must stop displaying availability, even while paused.
                bool expired=board.Rows.Any(x=>x.Run!=null && x.Run.Latest!=null &&
                    x.Run.Latest.Display(now).Problem!=x.Run.Latest.Display(boardPainted).Problem);
                if(expired || (!boardWatching && board.Ready(now)!=board.Ready(boardPainted)))DrawBoard();
            }
        }
        async Task BoardCycle() {
            if(page!=6 || closing || boardBusy || gate.Enabled || Run.Watching || BusyAction)return;
            boardBusy=true;
            try{
                await board.Check(delegate{if(!closing)DrawBoard();});
                if(board.Rows.All(x=>x.Paused))boardWatching=false;
            }catch {
                StopBoard();Notify(L.S("已暂停看板","Board paused"),L.S("未能完成本轮检查，请核对来源。","Check the selected sources before trying again."));
            }finally {boardBusy=false;Draw();}
        }
        async Task StartBoard(bool continuous) {
            if(page!=6 || boardBusy || board.Blocked || closing || gate.Enabled || BusyAction || Run.Watching || Run.Pending)return;
            if(boardWatching){StopBoard();Draw();return;}
            var live=board.Rows.Where(x=>!x.Paused && x.Run!=null).Select(x=>x.Options).ToList();
            if(live.Count==0 || testing)return;
            string detail=String.Join("\n",live.Select(x=>(x.Alerts?L.S("[提醒开启] ","[Alerts on] "):L.S("[静音] ","[Silent] "))+(x.Mode==Modes.Cloud?
                x.Profile+"  ·  "+x.Region+"  ·  "+x.Domain+"  "+x.Fault+"   /  "+x.Interval+"s\n"+
                x.Primary.Label()+" "+x.Primary.Spec()+"    "+x.Secondary.Label()+" "+x.Secondary.Spec():x.LocalFile)));
            if(MessageBox.Show(Window,(continuous?L.S("按各自间隔持续读取","Repeat at each source's interval"):
                L.S("读取一次","Read once"))+"\n\n"+detail+"\n\n"+
                L.S("仅直连来源会联网。按来源设置显示 Windows 提醒。看板不会自动创建或转发消息。是否继续？",
                    "Only OCI sources use the network. Each source can show desktop alerts. No creation or forwarding. Continue?"),
                L.S("核对看板来源","Confirm sources"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            boardWatching=continuous;await BoardCycle();
        }
        void AddRegion(Settings c) {
            if(boardBusy || boardWatching || page!=6)return;
            try {
                if(!board.Add(c))Notify(L.S("未添加","Source not added"),L.S("请先设置真实来源。最多四个，不能重复。","Choose a saved source. Up to four distinct sources are supported."));
                else DrawBoard();
            }catch {Notify(L.S("无法添加来源","Could not add source"),L.S("请选择有效报告，或使用内置环境并保存连接设置。","Use a valid file or save an OCI connection with the bundled SDK."));}
        }
        void AddLocal() {
            if(testing)return;
            var dlg=new OpenFileDialog{Filter="JSON|*.json",CheckFileExists=true};
            if(dlg.ShowDialog(Window)==true)AddRegion(new Settings{Mode=Modes.Local,LocalFile=dlg.FileName,Alerts=false});
        }
        void BoardAlert(Settings c,Sample s) {
            if(!boardWatching && !boardBusy || !c.Alerts || closing || page!=6 || s.Alert<1 || s.Alert>2)return;
            string text=c.Targets()[s.Alert-1].Spec()+"  ·  "+s.Region;
            Arrival(s,s.Headline(),text);
            if(testing){if(notificationObserver!=null)notificationObserver(s.Headline(),text,c.Sound);return;}
            delivery.Send(s.Headline(),text,c.Sound);
        }
        void DrawBoard() {
            if(board==null)board=new RegionBoard(store,Run,BoardAlert);
            var holder=Ui<StackPanel>("SecondaryPage");holder.Children.Clear();
            boardPainted=Util.Now;
            if(board.Blocked) {
                Info(holder,L.S("看板文件无法验证","Invalid board file"),L.S("已停止读取并保留 regions.json。请先备份，再检查本地偏好。","Reading stopped. Back up regions.json before reviewing local preferences."));return;
            }
            bool busy=boardBusy || boardWatching;
            var body=new StackPanel();
            var line=new DockPanel();var tools=H();
            var toggle=Btn(busy?L.S("暂停看板","Pause board"):L.S("监控看板","Watch board"),async delegate{
                if(boardBusy || boardWatching){StopBoard();DrawBoard();}else await StartBoard(true);
            },true);
            toggle.IsEnabled=busy || board.Rows.Any(x=>!x.Paused);
            var once=Btn(L.S("检查一次","Refresh"),async delegate{await StartBoard(false);});
            once.IsEnabled=!busy && board.Ready(Util.Now);
            tools.Children.Add(once);tools.Children.Add(toggle);DockRight(line,tools);
            line.Children.Add(T((boardBusy?L.S("正在逐项检查","Checking sources"):boardWatching?L.S("看板监控中","Board active"):
                L.S("我的来源","Saved sources"))+"  ·  "+board.Rows.Count+" / 4",17,"#122C54",true));
            body.Children.Add(line);
            body.Children.Add(Para(L.S("先在连接设置中保存一个区域，再到这里添加。也可直接选择本地报告。看板按顺序检查，离开前请暂停。",
                "Save each region in Connection, then add it here. You can also add a JSON file. Checks run one at a time. Pause before leaving.")));
            var buttons=H();buttons.Margin=new Thickness(0,12,0,0);
            var pin=Btn(L.S("添加当前来源","Add current source"),()=>AddRegion(Run.Options));
            pin.IsEnabled=Run.Options.Mode!=Modes.Demo && board.Rows.Count<4 && !board.Rows.Any(x=>x.Options.Scope()==Run.Options.Scope());
            var file=Btn(L.S("添加本地报告","Add report"),AddLocal);file.IsEnabled=board.Rows.Count<4;
            buttons.Children.Add(pin);buttons.Children.Add(file);
            buttons.Children.Add(Btn(L.S("连接设置","Connection"),()=>Page(3)));buttons.IsEnabled=!busy;
            body.Children.Add(buttons);holder.Children.Add(PanelCard(body));
            if(board.Rows.Count==0) {
                var label=T(L.S("示例预览  ·  三个区域均为模拟数据","Preview  ·  All three regions are simulated"),13,"#915C14",true);
                label.Margin=new Thickness(0,16,0,0);holder.Children.Add(label);
                int index=0;
                foreach(string region in new[]{"ap-osaka-1","ap-tokyo-1","ap-singapore-1"}) {
                    var s=Reports.Demo(new[]{0,1,4}[index++],Util.Now);
                    s.Region=region;
                    holder.Children.Add(RegionRow(null,s,-1));
                }
            }else{
                for(int k=0;k<board.Rows.Count;k++)holder.Children.Add(RegionRow(board.Rows[k],board.Rows[k].Visible(Util.Now),k));
            }
            holder.Children.Add(Para(L.S("看板不创建实例，不向外部转发提醒。直接添加的本地文件默认静音。保存的来源单独保留，移除不删除历史。",
                "No launch or forwarding from this view. Local files added here are silent. Removing a saved source keeps its history.")));
        }
        Border RegionRow(RegionBoard.Tile tile,Sample s,int index) {
            bool sample=tile==null;
            var c=sample?new Settings():tile.Options;
            bool pending=!sample && tile.Run!=null && tile.Run.Pending;
            if(pending)s=null;
            string region=s!=null && Util.Region(s.Region)?s.Region:c.Mode==Modes.Local?L.S("本地报告","Local report"):c.Region;
            string source=sample?L.S("模拟","Demo"):c.Mode==Modes.Local?System.IO.Path.GetFileName(c.LocalFile):c.Profile+"  /  "+c.Domain+"  "+c.Fault;
            var body=new StackPanel();
            var head=new DockPanel();
            if(!sample) {
                var remove=Btn(L.S("移除","Remove"),delegate{
                    if(boardWatching || boardBusy)return;
                    try{board.Remove(index);DrawBoard();}
                    catch{Notify(L.S("未移除","Not removed"),L.S("未能保存来源清单。","Could not save the source list."));}
                });
                remove.IsEnabled=!boardBusy && !boardWatching;remove.Style=StyleOf("Link");DockRight(head,remove);
            }
            var loc=T(region+"   ·   "+source,14,"#152D50",true);
            loc.TextTrimming=TextTrimming.CharacterEllipsis;loc.ToolTip=loc.Text;head.Children.Add(loc);body.Children.Add(head);
            string state=pending?L.S("检查中…","Checking…"):s!=null?s.Headline():
                tile!=null && tile.Error!=null?tile.Error:L.S("等待本次检查","No check yet");
            if(!sample && tile.Paused)state=L.S("已暂停 · ","Paused · ")+state;
            string when=s!=null && s.Report>0?Util.At(s.Report,"MM-dd HH:mm:ss"):
                !sample && tile.Due>Util.Now?L.S("下次可查 ","Next eligible ")+Util.At(tile.Due):"—";
            var line=new DockPanel{Margin=new Thickness(0,5,0,0)};
            DockRight(line,T(when,12,"#5D7493"));
            var headline=T(state,15,s!=null && s.Winner()!=0?"#067A57":"#2B4F7A",true);
            headline.TextWrapping=TextWrapping.Wrap;line.Children.Add(headline);body.Children.Add(line);
            var specs=new Tiles{Columns=2,Margin=new Thickness(0,9,0,0)};
            var targets=c.Targets();
            for(int k=0;k<2;k++) {
                var reading=s==null?new Reading():k==0?s.A:s.B;
                var t=T(targets[k].Label()+"   "+targets[k].Spec()+"   ·   "+reading.Summary(),12,"#53708F");
                t.TextWrapping=TextWrapping.Wrap;specs.Children.Add(t);
            }
            body.Children.Add(specs);
            var card=PanelCard(body);card.Margin=new Thickness(0,11,0,0);card.Padding=new Thickness(17,12,17,14);return card;
        }
    }
}
