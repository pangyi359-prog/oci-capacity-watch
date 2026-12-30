using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CapacityWatch {
    internal sealed partial class Dashboard {
        CancellationTokenSource discoveryStop;
        Discovery found;
        Settings foundFor;
        string insertedDomain;
        long foundAt;
        readonly Stopwatch foundAge=new Stopwatch();

        internal static string DedicatedSdk(string local) {
            try {
                string root=Path.Combine(local,"OCI Capacity Watch","sdk-0.3.0");
                string exe=Path.Combine(root,"Scripts","python.exe"), marker=Path.Combine(root,".ocw-setup-complete");
                if(!Util.LocalPath(exe) || !File.Exists(exe) || !Util.LocalPath(marker))return null;
                string expected=Util.Digest(System.Text.Encoding.ASCII.GetString(Sources.Resource("dependencies")));
                return Util.ReadSmall(marker,64)==expected?exe:null;
            }catch{return null;}
        }
        void SetupDiscovery() {
            Ui<Button>("ReadDomains").Click+=async delegate {await ReadAccount(false);};
            Ui<Button>("HomeCheck").Click+=async delegate {await ReadAccount(true);};
            Ui<Button>("FindPython").Click+=delegate {
                if(discoveryStop!=null || testing)return;
                string exe=Directory.Exists(Portable.DirectoryName)?Portable.Interpreter:
                    DedicatedSdk(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                ClearDiscovery();
                if(exe!=null) {
                    Ui<TextBox>("PyInput").Text=exe;
                    Set("DiscoveryText",Portable.Matches(exe)?L.T("已选择内置环境。连接前会校验所有组件。"):L.T("已填入专用路径，尚未运行。请核对文件来源，再选择读取范围。"));
                } else {
                    Set("DiscoveryText",L.T("未找到内置环境。请完整解压便携包，或手动选择可信的 Python 3.12 环境。"));
                }
            };
            foreach(string name in new[]{"PyInput","Profile","RegionInput"})
                Ui<TextBox>(name).TextChanged+=delegate {
                    if(insertedDomain!=null && Input("Domain")==insertedDomain)Ui<TextBox>("Domain").Clear();
                    ClearDiscovery();RefreshDiscovery();
                };
            Ui<TextBox>("Domain").TextChanged+=delegate {insertedDomain=null;};
            Ui<Button>("StopRead").Click+=delegate {StopDiscovery();};
            Ui<ComboBox>("FoundDomains").SelectionChanged+=delegate {RefreshDiscovery();};
            Ui<Button>("UseDomain").Click+=delegate {
                int i=Ui<ComboBox>("FoundDomains").SelectedIndex;
                if(!CurrentDiscovery() || i<0 || i>=found.Domains.Length)return;
                Ui<TextBox>("Domain").Text=found.Domains[i];
                insertedDomain=found.Domains[i];
                Ui<TextBox>("Domain").BringIntoView();
                Set("DiscoveryText",wizard==2?L.S("已填入，请核对后点击「下一步」。尚未查询库存。",
                    "AD filled in. Check the value and click Next. Capacity has not been queried."):
                    L.T("已填入下方表单。请核对可用域和规格，再「保存并返回概览」。尚未查询库存。"));
            };
            ClearDiscovery();
        }
        void ClearDiscovery() {
            found=null;foundFor=null;foundAt=0;foundAge.Reset();
            Ui<ComboBox>("FoundDomains").Items.Clear();
            Ui<DockPanel>("DomainPick").Visibility=Visibility.Collapsed;
            Ui<Grid>("EvidenceGrid").Visibility=Visibility.Collapsed;
            Ui<StackPanel>("QuotaCompare").Children.Clear();
            Ui<StackPanel>("QuotaCompare").Visibility=Visibility.Collapsed;
            Ui<Border>("DiscoveryCard").Background=B("#F1F6FF");
            foreach(string key in new[]{"HomeEvidence","PlanEvidence","LimitsEvidence"})Set(key,"");
            Set("DiscoveryTitle",L.T("连接助手"));
            Set("DiscoveryMeta",L.T("按需读取  ·  不创建资源"));
            Set("DiscoveryText",L.S("只监控可点「读取可用域」。主区域初查会显示已订阅区域；匹配时再读订阅及已用和剩余配额。两项均可跳过。",
                "Use Read ADs for monitoring. Check home shows subscribed regions and checks the plan and quotas when eligible. Both are optional."));
        }
        bool SameAccount(Settings c) {
            return page==3 && editMode==2 && c!=null && Input("PyInput")==c.Python &&
                   Input("Profile")==c.Profile && Input("RegionInput")==c.Region;
        }
        bool CurrentDiscovery(){
            long age=Util.Now-foundAt;
            return found!=null && discoveryStop==null && SameAccount(foundFor) && age>=0 &&
                age<Discovery.Lifetime && foundAge.Elapsed.TotalSeconds<Discovery.Lifetime;
        }
        void RefreshDiscovery() {
            if(closing || page!=3)return;
            if(found!=null && !CurrentDiscovery()){
                ClearDiscovery();
                Set("DiscoveryText",L.T("上次的读取结果已过期。请按需要重新读取。"));
            }
            bool busy=discoveryStop!=null;
            bool ready=!BusyAction && !Run.Watching && !Run.Pending && !gate.Enabled && editMode==2;
            Ui<StackPanel>("AccountFields").IsEnabled=!busy;
            Ui<System.Windows.Controls.Primitives.UniformGrid>("ModeButtons").IsEnabled=!busy;
            foreach(string key in new[]{"ReadDomains","HomeCheck"})
                Ui<Button>(key).Visibility=busy?Visibility.Collapsed:Visibility.Visible;
            Ui<Button>("StopRead").Visibility=busy?Visibility.Visible:Visibility.Collapsed;
            Ui<Button>("ReadDomains").IsEnabled=ready;
            Ui<Button>("HomeCheck").IsEnabled=ready && Util.Region(Input("RegionInput"));
            Ui<Button>("HomeCheck").ToolTip=L.S("读取租户主区域及订阅，不会创建实例","Read home and subscriptions. No instance is created.");
            Ui<Button>("UseDomain").IsEnabled=CurrentDiscovery() && Ui<ComboBox>("FoundDomains").SelectedIndex>=0;
            Ui<Button>("CancelSettings").IsEnabled=!busy;
            if(!busy && found==null && editMode==2)
                Set("DiscoveryMeta",Run.Watching || Run.Pending?L.T("请先暂停当前监控或检查"):L.T("按需读取  ·  不创建资源"));
        }
        void StopDiscovery() {
            if(discoveryStop!=null)discoveryStop.Cancel();
        }
        internal void ShowDiscovery(Discovery result,Settings c) {
            ClearDiscovery();
            if(!SameAccount(c))return;
            if(result.Status!="read") {
                Set("DiscoveryTitle",result.Status=="cancelled"?L.T("检查已取消"):L.T("未取得完整结果"));
                Set("DiscoveryText",Discovery.Reason(result.Status));
                Ui<Border>("DiscoveryCard").Background=B("#FFF7ED");
                return;
            }
            found=result;foundFor=c.Clone();foundAt=Util.Now;foundAge.Restart();
            var box=Ui<ComboBox>("FoundDomains");
            foreach(string domain in result.Domains)box.Items.Add(domain);
            box.SelectedIndex=result.Domains.Length==1?0:-1;
            Set("DiscoveryTitle",L.T("已读取 ")+result.Domains.Length+L.T(" 个可用域"));
            Set("DiscoveryMeta",L.T("只读结果  ·  ")+Util.At(foundAt)+L.T("  ·  有效 5 分钟"));
            bool limited=result.Billing=="classic_term" || result.Billing=="classic" || result.Billing=="term";
            string guide=box.SelectedIndex<0?L.T("请选择可用域。不会自动保存。"):L.T("核对后点「填入可用域」。");
            Set("DiscoveryText",guide+(limited?L.T("本工具不能据此确认免费或付费。仍可监控，创建保持关闭。"):
                L.T("这项检查不会启动监控或授权创建。")));
            Ui<DockPanel>("DomainPick").Visibility=Visibility.Visible;
            if(result.Home!="skip") {
                string actual=String.IsNullOrEmpty(result.HomeRegion)?"":result.HomeRegion+"  ·  ";
                string regions=result.Subscribed.Length==0?"":"\n"+L.S("已订阅  ","Subscribed  ")+String.Join("  ·  ",result.Subscribed);
                Evidence("HomeEvidence",actual+Discovery.Reason(result.Home)+regions,result.Home=="match");
                Evidence("PlanEvidence",Discovery.Reason(result.Billing),result.Billing=="fields");
                Evidence("LimitsEvidence",result.QuotaLabel(),result.Quota=="measured" && result.Cores>=1 && result.Memory>=6);
                Ui<Grid>("EvidenceGrid").Visibility=Visibility.Visible;
                ShowQuotaComparison(result);
            }
            RefreshDiscovery();
            Ui<Border>("DiscoveryCard").BringIntoView();
        }
        void Evidence(string key,string message,bool matched) {
            Set(key,message);Ui<TextBlock>(key).Foreground=B(matched?"#086349":"#97500D");
        }

        async Task ReadAccount(bool extended) {
            if(page!=3 || editMode!=2 || Run.Pending || Run.Watching || BusyAction || gate.Enabled || closing)return;
            var c=new Settings{Mode=Modes.Cloud,Python=Input("PyInput"),Profile=Input("Profile"),Region=Input("RegionInput")};
            ClearDiscovery();
            string problem=Discovery.Validate(c,extended);
            if(problem!=null){Set("DiscoveryText",problem);return;}
            if(testing)return;
            string purpose=extended?L.T("读取可用域、主区域、订阅归属和分配、A1 核心与内存配额（已用和剩余量）。不查月度计费用量。"):L.T("仅读取当前区域可用域列表。");
            if(MessageBox.Show(Window,L.T("将运行下列可信解释器，用本机 OCI 配置联网。仅限本次操作。\n\n")+
                c.Python+L.T("\n配置名  ")+c.Profile+L.T("    区域  ")+c.Region+"\n\n"+purpose+
                L.T("\n不查询库存，不核价，不提交创建，也不保存账户结果。\n\n允许本次只读查询吗？"),
                L.T("确认读取 OCI"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            if(closing || BusyAction || gate.Enabled || Run.Watching || Run.Pending || !SameAccount(c))return;
            discoveryStop=new CancellationTokenSource();
            var token=discoveryStop.Token;
            Set("DiscoveryTitle",extended?L.S("正在核对主区域…","Checking home region…"):L.T("读取可用域…"));
            Set("DiscoveryMeta",L.T("本次只读  ·  最长约 90 秒"));Set("DiscoveryText",purpose);
            Draw();
            Discovery result;
            try { result=await Task.Run(()=>Discovery.Run(c,extended,token)).ConfigureAwait(false); }
            catch { result=new Discovery("invalid"); }
            await Window.Dispatcher.InvokeAsync(delegate {
                discoveryStop.Dispose();discoveryStop=null;
                if(!closing)ShowDiscovery(token.IsCancellationRequested?new Discovery("cancelled"):result,c);
                Draw();
            });
        }
    }
}
