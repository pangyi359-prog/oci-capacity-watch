using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CapacityWatch {
    internal sealed class ForwardChannel : IDisposable {
        readonly string kind,recipient,scope;
        readonly SecureString secret;
        long last;
        public string Provider {get{return kind=="email"?"Email":"Telegram";}}
        internal static bool Valid(string channel,string destination,string key) {
            if(destination==null || key==null)return false;
            if(channel=="telegram")return Regex.IsMatch(destination,@"\A-?[1-9][0-9]{0,18}\z") &&
                Regex.IsMatch(key,@"\A[0-9]{5,16}:[A-Za-z0-9_-]{30,120}\z");
            return channel=="email" &&
                Regex.IsMatch(destination,@"\A[a-zA-Z0-9_+-][a-zA-Z0-9_.+-]{0,63}@(gmail\.com|qq\.com|163\.com)\z") &&
                !destination.Contains("..") && !destination.Contains(".@") && Regex.IsMatch(key,@"\A[!-~]{8,128}\z");
        }
        internal ForwardChannel(Settings options,string channel,string destination,SecureString key) {
            if(options.Mode!=Modes.Cloud || !options.Alerts || !Portable.Matches(options.Python) ||
               key==null || key.Length==0 || (channel!="telegram" && channel!="email"))throw new ArgumentException();
            kind=channel;recipient=destination;scope=options.Scope();secret=key.Copy();secret.MakeReadOnly();
        }
        internal bool Claim(Settings c,Sample s,long now) {
            if(c.Mode!=Modes.Cloud || !c.Alerts || !Portable.Matches(c.Python) || c.Scope()!=scope ||
               s==null || s.Problem!=Issue.None || !String.Equals(s.Region,c.Region,StringComparison.Ordinal) ||
               s.Alert<1 || s.Alert>2 || s.Alert!=s.Winner() || s.IsExpired(now) ||
               s.Report<=last || s.Report<=now-300 || (s.Alert==1?s.A.Count:s.B.Count)<1)return false;
            last=s.Report;return true;
        }
        internal byte[] Packet(Settings c,Sample s) {
            var target=c.Targets()[s.Alert-1];
            IntPtr ptr=Marshal.SecureStringToBSTR(secret);
            try {
                string token=Marshal.PtrToStringBSTR(ptr);
                if(!Valid(kind,recipient,token))throw new InvalidDataException();
                return Encoding.UTF8.GetBytes(Util.Json().Serialize(new{
                    channel=kind,destination=recipient,secret=token,region=c.Region,
                    shape=target.Shape,cpu=target.Cpu,memory=target.Ram,report=s.Report,expires=s.Expires
                }));
            }finally{Marshal.ZeroFreeBSTR(ptr);}
        }
        public void Dispose(){secret.Dispose();}
        internal static string Dispatch(byte[] data,CancellationToken stop) {
            bool began=false;
            try {
                if(stop.IsCancellationRequested)return "blocked";
                string dir=AppDomain.CurrentDomain.BaseDirectory;
                string script=Path.Combine(dir,"bridge","notify.py");
                if(!Util.LocalPath(script))return "blocked";
                using(var bundle=Portable.Open(Portable.DirectoryName))
                using(var file=new FileStream(script,FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var p=new Process()) {
                    var expected=Sources.Resource("notify.py");
                    if(file.Length!=expected.Length)return "blocked";
                    using(var copy=new MemoryStream()){
                        file.CopyTo(copy);if(!expected.SequenceEqual(copy.ToArray()))return "blocked";
                    }
                    if(stop.IsCancellationRequested)return "blocked";
                    p.StartInfo=Sources.IsolatedPython(new Settings{Python=Portable.Interpreter},dir,script);
                    p.Start();
                    try {
                        var output=Sources.Drain(p.StandardOutput,32);
                        var errors=Sources.Drain(p.StandardError,0);
                        var timer=Stopwatch.StartNew();
                        if(stop.IsCancellationRequested)return "blocked";
                        using(var input=p.StandardInput.BaseStream) {
                            began=true;input.Write(data,0,data.Length);
                        }
                        while(!p.WaitForExit(100))
                            if(timer.ElapsedMilliseconds>30000 || stop.IsCancellationRequested)return "unknown";
                        if(p.ExitCode!=0 || !Task.WaitAll(new Task[]{output,errors},1500))return "unknown";
                        string reply=(output.Result??"").Trim();
                        return reply=="accepted" || reply=="blocked"?reply:"unknown";
                    }finally {if(!p.HasExited){p.Kill();p.WaitForExit(2000);}}
                }
            }catch {return began?"unknown":"blocked";}
            finally {Array.Clear(data,0,data.Length);}
        }
    }

    internal sealed partial class Dashboard {
        ForwardChannel forwarding;
        CancellationTokenSource relayStop;
        string lastForward;
        bool sending {get{return relayStop!=null;}}
        PasswordBox relayPassword;
        TextBox relayTo;
        void StopForwarding() {
            if(relayStop!=null)relayStop.Cancel();
            if(forwarding!=null){forwarding.Dispose();forwarding=null;}
            ClearDeliveryForm();lastForward=null;
        }
        void ClearDeliveryForm() {
            if(relayPassword!=null)relayPassword.Clear();
            if(relayTo!=null)relayTo.Clear();
            relayPassword=null;relayTo=null;
            if(page==8)Ui<StackPanel>("SecondaryPage").Children.Clear();
        }
        string RelayLabel() {
            if(sending)return L.S("正在发送，结果待确认","Sending · awaiting confirmation");
            if(lastForward=="unknown")return L.S("结果未知，已停用，未重试。","Outcome unknown. Disabled without retry.");
            if(lastForward=="blocked")return L.S("未发送，请检查便携包或配置。","Not sent. Check package and settings.");
            if(lastForward=="accepted")return L.S("服务端已接受，收件情况未验证。","Accepted by provider. Delivery unverified.");
            return L.S("只转发新出现的可选库存。","Only new availability alerts are forwarded.");
        }
        bool CanForward {
            get{return Run.Options.Mode==Modes.Cloud && Run.Options.Alerts && Portable.Matches(Run.Options.Python)
                && !Run.WriteBlocked && !gate.Enabled && !BusyAction && !sending;}
        }
        void DrawForwardingCard(Panel parent) {
            var content=new StackPanel();
            var header=new DockPanel();
            var edit=Btn(forwarding==null?L.S("设置转发","Set up"):L.S("停止转发","Disable"),delegate {
                if(forwarding!=null){StopForwarding();Draw();}
                else if(!sending)Page(8);
            });
            edit.IsEnabled=forwarding!=null || !sending;DockRight(header,edit);
            header.Children.Add(T(L.S("外部提醒","Forwarding")+"  ·  "+(forwarding==null?
                L.S("已关闭","Off"):forwarding.Provider+L.S("（本次会话）"," · session only")),16,"#142A4D",true));
            content.Children.Add(header);
            content.Children.Add(Para((forwarding==null && lastForward==null && !sending)?
                L.S("可选 Telegram 或邮件。仅限内置环境的单区域 OCI 持续监控。默认不发送。","Optional Telegram or email for a single monitored OCI source with bundled SDK. Off by default."):RelayLabel()));
            var card=PanelCard(content);card.Margin=new Thickness(0,0,0,13);parent.Children.Add(card);
        }
        void DrawDeliveryForm() {
            ClearDeliveryForm();
            var parent=Ui<StackPanel>("SecondaryPage");
            Info(parent,L.S("只在本次会话启用","This session only"),
                L.S("转发内容仅含区域、规格和报告时间。收件账号、令牌或应用密码仅在本窗口使用，不保存到磁盘。关闭窗口、改换来源或停用后失效。结果不明时停止转发，不补发。",
                "Alerts contain only the region, shape and report time. This window keeps the destination and secret in memory until you disable, change source or exit. Unknown outcomes stop forwarding without a resend."));
            if(!CanForward || forwarding!=null) {
                Info(parent,L.S("先完成连接设置","Set up your connection first"),
                    L.S("请选择内置环境并保存 OCI 直连配置，打开到货提醒。演示和本地报告均不转发。自动创建授权期间不可更改转发设置。","Save an OCI source using the bundled environment and enable alerts. Demo and local data stay local. Configure forwarding before authorizing any launch."));
                parent.Children.Add(Btn(L.S("返回提醒","Back to alerts"),()=>Page(2),true));return;
            }
            var content=new StackPanel();
            var choices=new ComboBox{ItemsSource=new[]{"Telegram",L.S("邮件 · 发送给自己","Email · to yourself")},SelectedIndex=0,
                Width=238,HorizontalAlignment=HorizontalAlignment.Left};
            AutomationProperties.SetName(choices,L.S("提醒渠道","Alert service"));
            content.Children.Add(choices);
            var desc=Para("");desc.Margin=new Thickness(0,10,0,10);content.Children.Add(desc);
            var target=T("",13);content.Children.Add(target);
            var address=relayTo=new TextBox{MaxLength=96,Margin=new Thickness(0,6,0,13)};
            content.Children.Add(address);
            var key=T("",13);content.Children.Add(key);
            var pw=relayPassword=new PasswordBox{MaxLength=160,Padding=new Thickness(9,7,9,7),Margin=new Thickness(0,6,0,12)};
            content.Children.Add(pw);
            var agree=new CheckBox{Content=L.S("允许向所选服务发送库存提醒","Allow sending capacity alerts to the selected provider")};
            content.Children.Add(agree);
            Action refresh=delegate{
                bool email=choices.SelectedIndex==1;
                desc.Text=email?L.S("支持 Gmail、QQ 和 163 个人邮箱。使用邮箱提供的应用专用密码或授权码，使用 TLS 端口 465。","Gmail, QQ or 163 personal mailbox. Use an app password or authorization code over TLS port 465."):
                    L.S("先在 Telegram 给自己的机器人发消息，再填写目标聊天的数字 ID。","Message your own Telegram bot first. Enter the numeric ID of the intended chat.");
                target.Text=email?L.S("邮箱地址","Email address"):L.S("聊天 ID","Chat ID");
                key.Text=email?L.S("应用密码或授权码","App password"):L.S("机器人令牌","Bot token");
                AutomationProperties.SetName(pw,key.Text);AutomationProperties.SetName(address,target.Text);
                address.Clear();pw.Clear();agree.IsChecked=false;
            };
            choices.SelectionChanged+=delegate{refresh();};refresh();
            var buttons=H();buttons.Margin=new Thickness(0,12,0,0);
            var enable=Btn(L.S("仅本次启用","Enable for session"),delegate{
                if(page!=8 || !CanForward || agree.IsChecked!=true || testing)return;
                string kind=choices.SelectedIndex==1?"email":"telegram";
                string to=address.Text.Trim();
                if(!ForwardChannel.Valid(kind,to,pw.Password)) {
                    Notify(L.S("请核对填写内容","Check the fields"),L.S("收件地址或口令格式不正确。未发送。","Invalid destination or credential format. Nothing sent."));return;
                }
                if(MessageBox.Show(Window,L.S("将向以下目标转发单区域 OCI 监控提醒。","Forward alerts from this OCI source to the following destination.")+
                    "\n\n"+Run.Options.Region+"  →  "+to+"\n\n"+L.S("现在不发送测试消息。","No test message will be sent."),
                    L.S("确认外部提醒","Confirm forwarding"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                if(!CanForward || closing || page!=8)return;
                using(var secret=pw.SecurePassword)forwarding=new ForwardChannel(Run.Options,kind,to,secret);
                lastForward=null;Page(2);
            },true);
            enable.IsEnabled=false;
            agree.Checked+=delegate{enable.IsEnabled=true;};agree.Unchecked+=delegate{enable.IsEnabled=false;};
            buttons.Children.Add(enable);buttons.Children.Add(Btn(L.S("取消","Cancel"),()=>Page(2)));
            content.Children.Add(buttons);parent.Children.Add(PanelCard(content));
        }
        async void Forward(Sample s) {
            if(testing || closing || forwarding==null || sending || !approved || !Run.Watching ||
               boardBusy || boardWatching || Run.WriteBlocked || !ReferenceEquals(Run.Latest,s) ||
               Run.History.Rows.Count==0 || !ReferenceEquals(Run.History.Rows[0],s) ||
               !forwarding.Claim(Run.Options,s,Util.Now))return;
            var owner=forwarding;
            var cts=relayStop=new CancellationTokenSource();
            string result="blocked";
            try {
                byte[] packet=owner.Packet(Run.Options,s);
                result=await Task.Run(()=>ForwardChannel.Dispatch(packet,cts.Token));
            }catch{result="unknown";}
            finally {
                if(ReferenceEquals(owner,forwarding)) {
                    if(result!="accepted"){owner.Dispose();forwarding=null;}
                    lastForward=result;
                }
                relayStop=null;cts.Dispose();
                if(closing || page==2)Draw();
            }
        }
    }
}
