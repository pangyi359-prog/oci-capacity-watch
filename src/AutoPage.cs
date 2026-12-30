using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;
using Microsoft.Win32;

namespace CapacityWatch {
    internal sealed partial class Dashboard {
        readonly LaunchGate gate=new LaunchGate();
        CancellationTokenSource actionStop;
        bool submitting,terminal;
        string autoMessage;
        bool BusyAction {get {return actionStop!=null || discoveryStop!=null;}}
        string Ticket {get{return Input("PermitInput");}}
        string Pin {get{return Input("PinInput").ToLowerInvariant();}}
        bool Consent {get{return Ui<CheckBox>("OneConsent").IsChecked==true;}}
        bool CanConfigure {get{return LaunchGate.Supported(Run.Options) && Run.Options.Validate()==null;}}
        bool Locked {get{return OrderBridge.Held(Path.GetDirectoryName(store.DirectoryPath));}}
        static string Why(string code) {
            switch(code) {
            case "cost":return L.T("核价证据缺失或配置可能产生费用。");
            case "scope":return L.T("账户、配置名、主区域、规格或可用域与核价单不一致。");
            case "reviewer":case "signature":return L.T("复核指纹或签名不匹配，请用独立渠道核实。");
            case "expired":return L.T("核价已过期、跨月或时钟有误，需重新核价。");
            case "invalid":case "file":return L.T("核价单格式或路径无效。");
            case "configuration":case "dependency":return L.T("请核对解释器、程序文件和 OCI 配置。");
            case "network":case "publickey":return L.T("子网、安全组、地址或 SSH 公钥不符合计划。");
            case "image":return L.T("镜像来源或 A1 兼容性未经确认。");
            case "billing":return L.T("订阅可能收费，已过期或无法核实。仅有剩余额度无法放行。");
            case "quota":case "meter":return L.T("配额不足、已有用量或计量不完整。");
            case "auth":case "forbidden":return L.T("认证失败或查询权限不足，不要为了创建而开放管理权限。");
            case "pending":return L.T("仍有创建或待定任务，请先完成历史核对。");
            case "existing":return L.T("发现已有实例或云盘，已停止创建。");
            case "incomplete":case "stale":return L.T("第二次库存复查或云端清单不完整、重复或过期。");
            case "throttle":case "timeout":return L.T("云端限流或超时，请稍后重新检查。");
            case "storage":return L.T("不能持久保存本机请求记录，请检查存储并核对曾提交的请求。");
            case "cancelled":return L.T("操作已取消。");
            case "held":case "unknown":return L.T("存在提交记录或结果不确定。请核对 OCI 实例、云盘和工作请求。不会再次提交。");
            default:return L.T("未能完成复核。请核对权限、网络与核价资料。");
            }
        }
        void SetupAuto() {
            TrainingLabels();
            if(Locked){terminal=true;autoMessage=Why("held");}
            Ui<Button>("AutoSettings").Click+=delegate {
                Page(3);
                if(page==3){ SelectMode(2);Ui<Border>("DiscoveryCard").BringIntoView(); }
            };
            Ui<Button>("PickPermit").Click+=delegate {
                var picker=new OpenFileDialog{Filter="OCI Capacity Watch|*.ocw",CheckFileExists=true,Multiselect=false};
                if(picker.ShowDialog(Window)==true)Ui<TextBox>("PermitInput").Text=picker.FileName;
            };
            foreach(string name in new[]{"PermitInput","PinInput"})
                Ui<TextBox>(name).TextChanged+=delegate {
                    if(terminal)return;
                    CancelGrant(null);RefreshOrder();
                };
            Ui<CheckBox>("OneConsent").Checked+=delegate {RefreshOrder();};
            Ui<CheckBox>("OneConsent").Unchecked+=delegate {
                if(gate.Enabled)CancelGrant(L.T("已撤销本次授权。"));
                RefreshOrder();
            };
            Ui<Button>("DisableAuto").Click+=delegate {
                CancelGrant(L.T("已停用自动创建。如需继续，可单独开启监控。"));Run.Stop();Draw();
            };
            Ui<Button>("VerifyPermit").Click+=async delegate {
                if(page!=5 || testing || BusyAction || Run.Watching || Run.Pending || terminal || Locked || !CanConfigure)return;
                if(!Portable.Matches(Run.Options.Python)) {
                    CancelGrant(L.S("自动创建只使用完整便携包的内置环境，请在连接设置中选择它。","Select the built-in portable runtime before submitting a cost review."));
                    RefreshOrder();return;
                }
                if(!Confirm())return;
                if(MessageBox.Show(Window,L.T("将额外查询主区域、区间、订阅、用量、限额、实例、卷、网络、镜像和工作请求。将核对核价单，暂不创建资源。允许本次预检吗？"),
                    L.T("确认核价与资源查询"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                CancelGrant(null);
                await Execute(null,0);
            };
            Ui<Button>("EnableAuto").Click+=async delegate {
                if(page!=5 || testing || !Consent || terminal || Locked || BusyAction || Run.Pending || Run.Watching ||
                    !approved || gate.Enabled || !CurrentReview())return;
                var d=gate.Review;
                string details=L.S("仅在下列主区域的根区间创建一台 A1。首选 1 核 6 GB，仅明确缺货时用 1 核 2 GB。",
                    "Launch one A1 in the verified home region and root compartment. Prefer 1 OCPU / 6 GB, then 1 OCPU / 2 GB only after confirmed shortage.")+
                    "\n\n"+d.Summary()+L.T("\n50 GB 平衡引导卷，不修改网络规则。")+
                    L.T("\n有效计划 SHA-256（请与复核人逐项核对）\n")+d.Plan+
                    L.T("\n\n此操作可真实分配云资源。核价和额度检查无法代替 Oracle 最终账单。若有任何费用疑问请选择“否”。")+
                    L.T("启用后不再逐次询问，提交结果不明也不会自动重试。\n\n确认本次启用吗？");
                bool ok=MessageBox.Show(Window,details,L.T("最后确认 · 允许一次真实创建"),MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
                if(closing || Locked || Run.Pending || Run.Watching || !CanConfigure ||
                    !gate.Enable(Run.Options,Ticket,Pin,Consent,ok))return;
                autoMessage=null;Run.SetWatching(true);
                if(!Run.Cooling(Util.Now))await Run.Check();
            };
            Ui<Button>("TryOrder").Click+=delegate {
                if(gate.Enabled || BusyAction)return;
                var lines=new System.Collections.Generic.List<string>();
                long now=Util.Now;
                foreach(int i in new[]{2,1,0,5}) {
                    int ram=LaunchGate.Preferred(Reports.Demo(i,now));
                    lines.Add(ram>0?L.T("选 ")+ram+" GB":L.T("等待"));
                }
                Set("Rehearsal",L.T("两档模拟结果  ·  首选有货 → ")+lines[0]+L.T("    仅备选有货 → ")+lines[1]+
                    L.T("\n两档无货 → ")+lines[2]+L.T("    首选未知 → ")+lines[3]+L.T("    联网 0 次  ·  提交 0 次"));
                BuildTraining();
                Ui<Border>("RehearsalBg").Visibility=Visibility.Visible;
                Ui<Border>("RehearsalBg").BringIntoView();
            };
            Run.Observed+=async delegate(Sample sample) {
                if(testing || closing || BusyAction || terminal || !gate.Enabled || !approved)return;
                int ram=gate.Candidate(Run.Options,Ticket,Pin,sample,Run.Watching,Util.Now);
                if(ram>0)await Execute(sample,ram);
            };
        }
        bool CurrentReview(){return gate.Valid(Run.Options,Ticket,Pin,Util.Now);}
        void CancelGrant(string message) {
            gate.Reset();
            if(actionStop!=null)actionStop.Cancel();
            if(!terminal)autoMessage=message;
            Ui<CheckBox>("OneConsent").IsChecked=false;
        }
        void RefreshOrder() {
            if(closing)return;
            if(gate.Review!=null && (!CurrentReview() || (gate.Enabled && (!Run.Watching || Run.WriteBlocked))))
                CancelGrant(L.T("授权已到期或监控已暂停，自动创建已停用。"));
            bool busy=BusyAction, armed=gate.Enabled;
            Set("ArmLabel",busy && submitting?L.T("创建复查中"):armed?L.T("自动创建已启用"):terminal?L.T("创建已锁定"):L.T("仅监控"));
            Ui<TextBlock>("ArmLabel").Foreground=B(armed||submitting?"#FFE08A":terminal?"#FBC5AE":"#9EB2D2");
            if(page!=5) {
                Ui<Button>("EnableAuto").IsEnabled=false;
                Ui<Button>("VerifyPermit").IsEnabled=false;
                Ui<CheckBox>("OneConsent").IsEnabled=false;
                return;
            }
            bool reviewed=CurrentReview(), direct=CanConfigure;
            Set("AutoState",busy?(submitting?L.T("复查与提交中"):L.T("正在核对")):terminal?L.T("已锁定"):
                armed?L.T("已启用 · 仅本次"):reviewed?L.T("待手动启用"):L.T("默认关闭"));
            Ui<Border>("AutoBadge").Background=B(armed?"#107B66":terminal?"#944123":"#2A4979");
            string info=busy?(submitting?L.T("正在复查云端清单与最新库存。提交后不自动重试。"):L.T("验证签名并读取账户、用量、资源与权限。本步骤不创建。")):
                terminal?autoMessage:armed?L.T("本次授权已生效，符合条件时将尝试一次真实创建。\n")+gate.Review.Summary():
                autoMessage??(reviewed?L.T("预检通过，尚未启用。\n")+gate.Review.Summary():
                !direct?(Run.Options.Mode==Modes.Cloud && !HomeRegions.EligibleRegion(Run.Options.Region)?
                    L.S("当前区域仅可监控。春川及未核实区域不开放自动创建。","Monitoring only. No provisioning in Chuncheon or unverified regions."):
                    L.S("尚未就绪。请保存主区域直连配置，选择 A1 1 核 6 GB 和 1 核 2 GB。演示、本地报告和看板均不创建。",
                        "Save a direct home profile with A1 1 OCPU / 6 GB and 2 GB. Demo, local reports and the board cannot create instances.")):
                !Portable.Matches(Run.Options.Python)?L.S("自选 Python 仅供监控。核价前请在连接设置中选择便携包内置环境。","Custom Python is monitor-only. Select the bundled runtime for cost review."):
                Run.Watching?L.T("请先暂停监控，再选择复核人签发的核价单。"):L.T("选取核价单并核对独立复核指纹，然后进行云端预检。第一步不会创建实例。"));
            if(!terminal && !busy && RecoveryNote()!="")info+="\n"+RecoveryNote();
            Set("AutoNote",info);
            Ui<Border>("AutoNoteBg").Background=B(terminal?"#FFF4E8":armed?"#E7FAF3":"#EEF4FF");
            bool editable=direct && !armed && !terminal && !busy && !Run.Pending && !Run.Watching && !Run.WriteBlocked;
            Ui<Button>("AutoSettings").IsEnabled=!busy && !armed;
            Ui<Button>("PickPermit").IsEnabled=editable;
            Ui<TextBox>("PinInput").IsEnabled=editable;
            Ui<Button>("VerifyPermit").IsEnabled=editable && Ticket!="" && Decision.HashText(Pin);
            Ui<Button>("EnableAuto").IsEnabled=editable && reviewed && Consent;
            Ui<Button>("DisableAuto").IsEnabled=armed || reviewed || busy;
            Ui<CheckBox>("OneConsent").IsEnabled=editable && reviewed;
            Ui<Button>("TryOrder").IsEnabled=!busy && !armed;
            if(busy || armed)Ui<Border>("RehearsalBg").Visibility=Visibility.Collapsed;
        }
        async Task Execute(Sample sample,int ram) {
            if(testing || closing || BusyAction || terminal || Run.Pending || Locked)return;
            if(ram!=0 && (!Consent || gate.Candidate(Run.Options,Ticket,Pin,sample,Run.Watching,Util.Now)!=ram))return;
            var selected=Run.Options.Clone();
            string path=Ticket,pin=Pin,hash=ram==0?"":gate.Review.Hash,trigger=ram==0?"":sample.Id;
            string profileBinding=ram==0?"":gate.Review.ProfileBinding;
            long deadline=ram==0?0:gate.Review.Expires;
            submitting=ram!=0;
            actionStop=new CancellationTokenSource();
            var cancelled=actionStop.Token;
            Draw();
            Decision result;
            try {
                result=await Task.Run(()=>OrderBridge.Invoke(selected,path,pin,hash,profileBinding,ram,trigger,deadline,cancelled))
                                 .ConfigureAwait(false);
            }catch{result=new Decision(ram==0?"unverified":"unknown");}
            await Window.Dispatcher.InvokeAsync(()=>FinishOrder(result,selected,path,pin,ram,cancelled));
        }
        void FinishOrder(Decision result,Settings selected,string path,string pin,int ram,CancellationToken cancelled) {
            actionStop.Dispose();actionStop=null;submitting=false;
            if(closing){Draw();return;}
            if(result.Code=="accepted" || result.Code=="unknown" || result.Code=="held" || Locked) {
                CancelGrant(null);Run.Stop();terminal=true;
                bool accepted=result.Code=="accepted";
                autoMessage=accepted?L.T("OCI 已受理 1 核 ")+result.Ram+L.T(" GB 的请求，实例摘要 ")+result.Resource+L.T("。请在控制台确认运行状态。不会再提交。"):Why("unknown");
                Notify(accepted?L.T("创建请求已受理"):L.T("需要人工核对"),autoMessage);
                if(!testing && Run.Options.Alerts) {
                    try {delivery.Send(accepted?L.T("OCI 已受理一次请求"):L.T("请核对 OCI 请求"),accepted?
                        L.T("请在 OCI 控制台确认实例状态。自动创建已关闭。"):L.T("没有确认结果，已锁定，程序不会重复提交。"),Run.Options.Sound);}
                    catch { /* The visible locked state is independent of system notification delivery. */ }
                }
                Page(5);return;
            }
            if(cancelled.IsCancellationRequested){CancelGrant(L.T("已停止，本次授权已撤销。"));Draw();return;}
            if(ram==0 && path==Ticket && pin==Pin && result.Code=="ready") {
                gate.SetReview(selected,path,pin,result);
                if(!CurrentReview())CancelGrant(L.T("预检资料已变化，请重新核对。"));
                else autoMessage=null;
            }else if(ram!=0 && result.Code=="changed" && gate.Enabled) {
                Notify(L.T("库存已变化"),L.T("本轮没有提交，等待下一次完整检查。"));
            }else{
                CancelGrant(Why(result.Code));
                if(ram!=0){Run.Stop();Notify(L.T("自动创建已停用"),autoMessage);}
            }
            Draw();
        }
    }
}
