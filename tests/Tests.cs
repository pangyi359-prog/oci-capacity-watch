using System;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Controls.Primitives;

namespace CapacityWatch {
    internal static partial class Tests {
        static readonly List<string> passed=new List<string>();
        static string temp;
        static string TempDir(){
            string p=Path.Combine(temp,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(p);return p;
        }
        static void Expect(bool b,string key) {
            if(!b)throw new Exception("Not satisfied: "+key);
            if(passed.Contains(key))throw new Exception("duplicate check: "+key);
            passed.Add(key);Console.WriteLine("PASS  "+key);
        }
        static void Pump() {
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));
            Dispatcher.PushFrame(frame);
        }
        static void Snapshot(Window w,string path){
            w.UpdateLayout();Pump();
            var view=(FrameworkElement)w.Content;
            var pic=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),
                96,96,PixelFormats.Pbgra32);
            pic.Render(view);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(pic));
            using(var f=File.Create(path))enc.Save(f);
        }
        static Dashboard View(Settings c,Action<string,string,bool> observer=null) {
            var ui=new Dashboard(new LocalStore(TempDir()),c,false,true,observer);
            var w=ui.Window;
            w.WindowStartupLocation=WindowStartupLocation.Manual;
            w.ShowActivated=false;w.ShowInTaskbar=false;w.Left=-22000;w.Top=-20000;
            w.SizeToContent=SizeToContent.Manual;w.Width=1200;w.Height=812;
            w.Show();Pump();return ui;
        }
        static void ShotSet(string p) {
            Directory.CreateDirectory(p);
            var ui=View(new Settings());
            try {
                var w=ui.Window;
                for(int i=0;i<6;i++) {
                    ui.Page(i);
                    if(i==3)ui.SelectMode(2);
                    Snapshot(w,Path.Combine(p,"page-"+i+".png"));
                }
                ExampleAccount(ui);
                Snapshot(w,Path.Combine(p,"guide.png"));
                w.Width=956;w.Height=680;
                Snapshot(w,Path.Combine(p,"small-guide.png"));
                ui.Page(0);
                Snapshot(w,Path.Combine(p,"small.png"));
                ui.Page(5);Snapshot(w,Path.Combine(p,"small-action.png"));
                ui.Ui<Button>("TryOrder").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Snapshot(w,Path.Combine(p,"rehearsal.png"));
            }finally{ui.Window.Close();}
        }
        static void SeeLocal(string filename) {
            var c=new Settings{Mode=Modes.Local,LocalFile=filename};
            Expect(c.Validate()==null,"local source path");
            var s=Sources.Read(c,0,CancellationToken.None);
            Console.WriteLine("Local result={0} A={1} B={2} report={3}",s.Problem,s.A.Status,s.B.Status,s.Report);
            if(s.Problem==Issue.Invalid || s.Problem==Issue.Missing)throw new InvalidDataException();
            if(s.Problem==Issue.None)Expect(!String.IsNullOrWhiteSpace(s.OriginNote),"source timing visible");
        }
        [STAThread]
        public static int Main(string[] args){
            Console.OutputEncoding=new UTF8Encoding(false);
            temp=Path.Combine(Path.GetTempPath(),"ocw-tests-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try {
                if(args.Length==2 && args[0]=="--render"){ShotSet(args[1]);RenderInspector(args[1]);RenderPortable(args[1]);}
                else if(args.Length==2 && args[0]=="--v5-render"){RenderPortable(args[1]);}
                else if(args.Length==1 && args[0]=="--inspect-tests")CompleteRunChecks();
                else if(args.Length==1 && args[0]=="--v5-tests")V5Checks();
                else if(args.Length==1 && args[0]=="--bundle-checks"){BundleChecks();BetaBoardChecks();}
                else if(args.Length==1 && args[0]=="--beta-checks"){BetaChecks();BetaBoardChecks();}
                else if(args.Length==1 && args[0]=="--home-checks")HomeChecks();
                else if(args.Length==2 && args[0]=="--check-local")SeeLocal(args[1]);
                else if(args.Length==3 && args[0]=="--restart-fixture")RestartCase(args[1],args[2]);
                else {
                    if(args.Length!=0)throw new ArgumentException("unexpected arguments");
                    Core();
                    Gui();
                    if(passed.Count!=109)throw new Exception("Expected the complete 109-check desktop suite.");
                    int added=AutoChecks();
                    if(added!=53)throw new Exception("Missing creation checks.");
                    Console.WriteLine("AUTO_CHECKS "+added);
                    int guide=GuideChecks();
                    if(guide!=71)throw new Exception("Incomplete guide checks: "+guide);
                    Console.WriteLine("GUIDE_CHECKS "+guide);
                    CompleteRunChecks();
                    V5Checks();
                    BetaChecks();
                    HomeChecks();
                }
                Console.WriteLine(args.Length==0 ? "OK count="+passed.Count+" skipped=0":"OK "+args[0]+" completed");return 0;
            }catch(Exception e){
                Console.Error.WriteLine("FAILED after "+passed.Count+" checks");
                Console.Error.WriteLine(e.ToString());return 1;
            }finally{
                if(Directory.Exists(temp) && Path.GetDirectoryName(Path.GetFullPath(temp)).TrimEnd('\\')==
                    Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') && Path.GetFileName(temp).StartsWith("ocw-tests-"))
                    Directory.Delete(temp,true);
            }
        }
        static void CompleteRunChecks() {
            int run=RunChecks();
            if(run!=92)throw new Exception("Incomplete inspector checks: "+run);
            Console.WriteLine("INSPECTOR_CHECKS "+run);
            int previous=passed.Count;
            ReportIdentityChecks.Verify(Expect);
            int identity=passed.Count-previous;
            if(identity!=24)throw new Exception("Incomplete report identity checks: "+identity);
            Console.WriteLine("REPORT_IDENTITY_CHECKS "+identity);
        }
        // Core and Gui are required members of this test executable.
    }
}
