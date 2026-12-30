using System;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using System.IO;
using System.Reflection;
using Forms=System.Windows.Forms;

[assembly:AssemblyTitle("OCI Capacity Watch")]
[assembly:AssemblyProduct("OCI Capacity Watch")]
[assembly:AssemblyCopyright("OCI Capacity Watch contributors")]
[assembly:AssemblyVersion("0.8.0.0")]
[assembly:AssemblyFileVersion("0.8.0.8")]
[assembly:AssemblyInformationalVersion("0.8.0")]

namespace CapacityWatch {
    internal static class Program {
        [STAThread]
        public static int Main(string[] args) {
            if(args.Length==1 && args[0]=="--self-check")return Portable.Inspect();
            try {
                string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "OCI Capacity Watch","v2");
                L.Initialize(path);
                if(args.Length==3 && (args[0]=="--inspect" || args[0]=="--inspect-live")) {
                    var inspectorApp=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                    var inspector=new RunInspector(args[1],args[2],false,args[0]=="--inspect-live");
                    return inspectorApp.Run(inspector.Window);
                }
                if(args.Length!=0 && (args.Length!=2 || args[0]!="--report")) {
                    MessageBox.Show(L.T("使用 --report 状态.json 或 --inspect 状态.json 巡检.jsonl。请选择本机文件。"),"OCI Capacity Watch");
                    return 2;
                }
                var storage=new LocalStore(path);
                FileStream lease;
                try {lease=storage.Lease();}
                catch(IOException) {
                    MessageBox.Show(L.T("本用户已有查看窗口打开，或本地数据目录暂时不可用。"),"OCI Capacity Watch");
                    return 2;
                }
                using(lease) {
                    string message=null;Settings c;
                    try {c=storage.SettingsOrDemo();}
                    catch {c=new Settings();message=L.T("偏好文件无法读取，已切换至离线演示。原文件保留。");}
                    bool report=args.Length==2;
                    if(report) {
                        c.Mode=Modes.Local;c.LocalFile=args[1];
                        if(c.Validate()!=null) {
                            MessageBox.Show(L.T("找不到有效的本地报告。请选择普通本机目录内的 JSON 文件。"),"OCI Capacity Watch");
                            return 2;
                        }
                    }
                    var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                    var ui=new Dashboard(storage,c,report,false);
                    if(message!=null)ui.Notify(L.T("配置提示"),message);
                    return app.Run(ui.Window);
                }
            }catch {
                MessageBox.Show(L.T("无法打开查看器。请核对本机目录权限、应用文件及 .NET Framework 4.8。"),"OCI Capacity Watch");
                return 1;
            }
        }
    }
    internal sealed class Delivery : IDisposable {
        Forms.NotifyIcon tray;
        public bool Send(string title,string body,bool sound) {
            try {
                if(tray==null) {
                    tray=new Forms.NotifyIcon();
                    tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
                    tray.Text="OCI Capacity Watch";
                    tray.DoubleClick+=delegate {
                        var w=Application.Current.MainWindow;
                        if(w.WindowState==WindowState.Minimized)w.WindowState=WindowState.Normal;
                        w.Activate();
                    };
                    tray.Visible=true;
                }
                tray.ShowBalloonTip(8000,title,body,Forms.ToolTipIcon.Info);
                if(sound)System.Media.SystemSounds.Asterisk.Play();
                return true;
            }catch {return false;}
        }
        public void Dispose(){if(tray!=null){tray.Visible=false;tray.Dispose();tray=null;}}
    }
}
