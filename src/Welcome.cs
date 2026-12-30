using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    internal sealed partial class Dashboard {
        bool inspecting;
        int? checkResult;
        internal bool FirstVisit() {
            return !File.Exists(Path.Combine(store.DirectoryPath,"preferences.json")) &&
                   !File.Exists(Path.Combine(store.DirectoryPath,"welcome.txt"));
        }
        internal void SwitchLanguage() {
            if(BusyAction || gate.Enabled || gate.Review!=null || boardBusy || page==8) {
                Notify(L.S("切换语言","Switch language"),L.S("请先退出当前编辑器或结束核验。","Finish the current check or close the alert editor first."));
                return;
            }
            L.English=!L.English;
            HideToast();refreshLanguage();NavigationLabels();DrawLegend();SetupHelp();TrainingLabels();
            for(int i=0;i<3;i++)modeButtons[i].Content=Modes.Title(modes[i]);
            if(page==3){ClearDiscovery();PaintWizard(false);}
            activeTools=null;
            Draw();
            try {store.Remember("language.txt",L.English?"en":"zh");}
            catch {Notify(L.S("未记住语言","Preference not saved"),L.S("切换只对当前窗口有效。","The language applies to this window only."));}
        }
        internal void ChooseStart(int mode) {
            if(page!=7 || Run.Watching || Run.Pending || BusyAction || gate.Enabled ||
               mode<0 || mode>2)return;
            if(mode==0) {
                if(Run.Options.Mode!=Modes.Demo) {
                    approved=false;Run.Apply(new Settings());
                }
                Page(0);
            } else {
                Page(3);SelectMode(mode);
                if(mode==1 && !testing)Browse(false);
                if(mode==2 && Directory.Exists(Portable.DirectoryName))
                    Ui<TextBox>("PyInput").Text=Portable.Interpreter;
            }
            try {store.Remember("welcome.txt","1");}
            catch {Notify(L.S("偏好未保存","Preference not saved"),L.S("下次启动仍会显示快速开始。","Quick start may appear again."));}
        }
        Border FirstCard(int index,string title,string subtitle,string action) {
            var body=new DockPanel();
            var launch=Btn(action,delegate {
                ChooseStart(index);
                if(index==2 && page==3 && editMode==2) {
                    // A fresh demo's sample region says nothing about the user's home.
                    if(Run.Options.Mode==Modes.Demo && String.IsNullOrEmpty(Run.Options.Domain) &&
                        String.IsNullOrEmpty(Run.Options.Python))Ui<TextBox>("RegionInput").Clear();
                    StartWalkthrough();
                }
            },index==0);
            launch.Margin=new Thickness(0,15,0,0);
            launch.Name="ChooseStart"+index;
            launch.HorizontalAlignment=HorizontalAlignment.Stretch;
            DockPanel.SetDock(launch,Dock.Bottom);body.Children.Add(launch);
            var desc=new StackPanel();
            var glyph=Paint.Icon(Paint.NavArt[new[]{0,4,6}[index]],index==1?"#12776F":"#215BE0",20);
            var tile=new Border{
                Width=38,Height=38,CornerRadius=new CornerRadius(10),HorizontalAlignment=HorizontalAlignment.Left,
                Child=glyph,Background=B(index==1?"#DBF6EE":"#E7EFFF"),Margin=new Thickness(0,0,0,12)};
            desc.Children.Add(tile);
            desc.Children.Add(T(title,17,"#142B4E",true));
            var help=Para(subtitle);help.LineHeight=21;
            desc.Children.Add(help);body.Children.Add(desc);
            var card=PanelCard(body);
            card.Margin=new Thickness(6,0,6,0);card.Padding=new Thickness(17,16,17,17);
            return card;
        }
        void DrawWelcome() {
            var holder=Ui<StackPanel>("SecondaryPage");
            holder.Children.Clear();
            var stage=new Grid();
            var sky=new Canvas{Width=465,Height=218,ClipToBounds=true};
            Paint.Landscape(sky,true);
            stage.Children.Add(new Viewbox{Child=sky,Height=173,HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false});
            var copy=new StackPanel{Margin=new Thickness(24,21,16,18),MaxWidth=396,HorizontalAlignment=HorizontalAlignment.Left};
            copy.Children.Add(Badge("0.8.0  /  Windows x64","#214FA7","#CBE3FF"));
            var title=T(L.S("从哪里开始监控？","Where would you like to start?"),L.English?24:27,"#FFFFFF",true);
            title.Margin=new Thickness(0,11,0,6);copy.Children.Add(title);
            var note=T(L.S("随时切换数据来源。默认关闭自动创建。\n只有你明确确认后，应用才会连接 OCI。",
                "Start offline and change sources later. Auto-create is off.\nOCI queries always need your permission."),13,"#E3EFFF");
            note.TextWrapping=TextWrapping.Wrap;note.LineHeight=21;
            copy.Children.Add(note);stage.Children.Add(copy);
            var hero=new Border{Child=stage,Background=Ui<Border>("Hero").Background,
                CornerRadius=new CornerRadius(16),MinHeight=173,Margin=new Thickness(0,0,0,16)};
            holder.Children.Add(hero);
            var options=new Tiles{Columns=3,Rows=1,Margin=new Thickness(-6,0,-6,16)};
            options.Children.Add(FirstCard(0,L.S("先看演示","Explore the demo"),
                L.S("用模拟库存试试切换规格、查看趋势和提醒。无需账号。","Try sample reports, trends and alerts. No account needed."),
                L.S("打开演示","Open demo")));
            options.Children.Add(FirstCard(1,L.S("读取本地报告","Use a local report"),
                L.S("选取已有的 JSON 报告，只读查看。支持核对配套的巡检日志。","View an existing JSON report and check its matching log without changing either file."),
                L.S("选择报告","Set up a report")));
            options.Children.Add(FirstCard(2,L.S("查询我的 OCI","Connect to OCI"),
                Directory.Exists(Portable.DirectoryName)?
                    L.S("使用个人 OCI API 配置。已含查询组件，无需安装 Python。","Use your own OCI profile. Python and the SDK are included."):
                    L.S("使用个人配置和可信的 Python 环境，或下载完整便携包。","Use a trusted Python environment or get the full portable ZIP."),
                L.S("分步设置连接","Guided setup")));
            holder.Children.Add(options);
            var detail=new DockPanel();
            var verify=Btn(inspecting?L.S("正在检查…","Checking…"):L.S("离线自检","Check package"),async delegate{await CheckPackage();});
            verify.Name="WelcomeCheck";verify.IsEnabled=KitAllowed;
            verify.Margin=new Thickness(16,0,0,0);verify.VerticalAlignment=VerticalAlignment.Center;
            DockRight(detail,verify);
            var status=new StackPanel();
            bool supplied=Directory.Exists(Portable.DirectoryName);
            string caption=inspecting?L.S("正在核对文件和依赖","Checking files and dependencies"):
                checkResult==0?L.S("自检通过 · 可以设置 OCI","Package verified · Ready for setup"):
                checkResult.HasValue && checkResult!=10?L.S("便携包自检未通过","Package check failed"):
                supplied?L.S("内置查询组件 · 待自检","Bundled SDK · Not checked yet"):
                L.S("当前使用基础版","Viewer build");
            status.Children.Add(T(caption,15,checkResult==0?"#08795A":checkResult>10?"#B54718":"#193657",true));
            status.Children.Add(Para(CheckHelp(supplied)));
            detail.Children.Add(status);holder.Children.Add(PanelCard(detail));
            WelcomeTools(holder);
        }
        void SetupHelp() {
            bool bundled=Directory.Exists(Portable.DirectoryName);
            Set("ConnectionNote",bundled?
                L.T("便携版已含查询组件。请准备个人 OCI 配置文件 ~/.oci/config。连接需单独确认，请勿粘贴密钥或令牌。"):
                L.S("请完整解压便携包，或手动选择可信的 Python 3.12 环境。请勿粘贴密钥。",
                    "Extract the full portable ZIP or select a trusted Python 3.12 environment. Never paste keys here."));
            Ui<Button>("FindPython").Content=bundled?L.S("使用内置环境","Use bundled"):L.S("查找专用环境","Find SDK");
            Ui<Expander>("ConnectHelp").Header=L.S("第一次连接？查看三步说明","First connection? Show three steps");
            var steps=Ui<StackPanel>("HelpSteps");steps.Children.Clear();
            steps.Children.Add(Para(L.S(@"1. 在 Oracle Cloud 个人资料的 API 密钥页面查看配置预览。使用有查询权限的个人配置，保存在 %USERPROFILE%\.oci\config，文件名不带 .txt。",
                @"1. In your Oracle Cloud profile, open API Keys and view the configuration preview. Save your authorized profile in %USERPROFILE%\.oci\config without a .txt extension.")));
            steps.Children.Add(Para(L.S(@"2. 在该配置的 key_file 填入个人私钥的本机路径。这里仅填写方括号内的配置名和相同的区域。请勿上传私钥或给应用管理员权限。",
                "2. In that file, set key_file to your local private key path. Here, enter only the profile name without brackets and the matching region. Never upload your private key or grant admin access.")));
            steps.Children.Add(Para(L.S("3. 选择「读取可用域」并确认，选中后点「填入可用域」。检查两档规格，保存并返回概览，再点「立即检查」。仅监控无需核价单。",
                "3. Confirm Read ADs and select Use AD. Review both shapes, save, then click Check now. Monitoring needs no launch approval.")));
        }
        string CheckHelp(bool supplied) {
            if(inspecting)return L.S("首次启动可能稍慢。仍可体验演示或读取本地报告。","First launch can take a moment. Demo and local reports remain available.");
            if(checkResult==0)return L.S("文件与 SDK 加载正常。未读取账号，未检查权限或真实库存。","SDK loads locally. Credentials, account permissions and live capacity are untested.");
            if(checkResult==14)return L.S("缺少系统组件 Visual C++ v14 x64。演示和本地报告仍可使用。请查看 START-HERE.txt。","Visual C++ v14 x64 is missing. Demo and local reports still work. See START-HERE.txt.");
            if(checkResult==13)return L.S("本地组件启动超时。请稍后重试，或将完整程序包解压至本机短路径。","Startup timed out. Retry or extract the complete ZIP to a short local path.");
            if(checkResult==11 || checkResult==12)return L.S("请重新解压整个原始 ZIP 至一个空的短路径目录，不要混入其他文件。错误码 ","Extract the original ZIP into an empty folder with a short path. Code ")+checkResult;
            if(checkResult==99)return KitResultText(99);
            if(!supplied || checkResult==10)return L.S("可直接使用演示和本地报告。若需内置 OCI 组件，请完整解压便携版。","Demo and local reports work now. Extract the full portable ZIP for bundled OCI support.");
            return L.S("自检只验证随包文件和加载能力，不访问账号或云端。","Check files and load the SDK offline. No account or cloud access.");
        }
        async Task CheckPackage() {
            if((page!=7 && page!=9) || !KitAllowed || (testing && ProbeFixture==null))return;
            inspecting=true;kitChecked=0;activeTools=null;
            Draw();
            try {
                Func<int> evaluate=testing?ProbeFixture:new Func<int>(Portable.Inspect);
                int code=await Task.Run(evaluate);
                checkResult=(code==0 || (code>=10 && code<=14))?code:99;
            }catch {checkResult=99;}
            finally {
                inspecting=false;kitChecked=Util.Now;activeTools=null;Draw();
            }
        }
    }
}
