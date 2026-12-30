using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace CapacityWatch {
    internal static partial class Tests {
        static void RenderPortable(string folder) {
            Directory.CreateDirectory(folder);
            var ui=View(new Settings());
            try {
                foreach(string lang in new[]{"zh","en"}) {
                    if(L.English!=(lang=="en"))ui.SwitchLanguage();
                    var w=ui.Window;
                    w.Width=1200;w.Height=812;Pump();
                    foreach(var i in new[]{7,0,6,1,2,3,5,4}){
                        ui.Page(i);
                        if(i==3) {
                            ui.SelectMode(2);
                            // No account names, file paths or local metadata in public images.
                            ui.Ui<TextBox>("PyInput").Text=@"C:\Apps\CapacityWatch\ocw-runtime\python.exe";
                            ui.Ui<TextBox>("Profile").Text="EXAMPLE";
                        }
                        Pump();
                        Snapshot(w,Path.Combine(folder,lang+i+".png"));
                    }
                    w.Width=952;w.Height=650;Pump();
                    foreach(var i in new[]{7,0,1,3,5,6}){
                        ui.Page(i);
                        if(i==3) {
                            ui.SelectMode(2);
                            ui.Ui<TextBox>("PyInput").Text=@"C:\Apps\CapacityWatch\ocw-runtime\python.exe";
                        }
                        Pump();
                        Snapshot(w,Path.Combine(folder,lang+"-small-"+i+".png"));
                    }
                    w.MinWidth=640;w.MinHeight=420;
                    w.Width=752;w.Height=520;ui.Page(7);Pump();
                    Snapshot(w,Path.Combine(folder,lang+"-scaled.png"));
                }
                var cloud=new Settings{Mode=Modes.Cloud,UsePortable=true,Python=Portable.Interpreter,
                    Profile="EXAMPLE",Domain="TEST:AP-OSAKA-1-AD-1"};
                var draft=View(cloud);
                try {
                    draft.Page(8);
                    Snapshot(draft.Window,Path.Combine(folder,"en-alert.png"));
                }finally{draft.Window.Close();}
            }finally{ui.Window.Close();L.English=false;}
        }
    }
}
