using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace CapacityWatch {
    // Only translate known UI literals. Account names, input, IDs, enum values,
    // protocol messages and imported evidence never go through string replacement.
    internal static class L {
        internal static bool English;
        internal static string S(string zh,string en) {return English?en:zh;}
        static readonly Dictionary<string,string> labels=Catalog();
        static Dictionary<string,string> Catalog() {
            var entries=new Dictionary<string,string>(StringComparer.Ordinal);
            var content=new UTF8Encoding(false,true).GetString(Sources.Resource("english"));
            foreach(string row in content.Replace("\r","").Split('\n')) {
                if(row.Length==0 || row.StartsWith("#"))continue;
                var pair=row.Split('\t');
                if(pair.Length!=2 || pair[1]=="")throw new InvalidDataException();
                entries.Add(pair[0].Replace(@"\n","\n"),pair[1].Replace(@"\n","\n").Replace(@"\s"," "));
            }
            return entries;
        }
        public static string T(string value) {
            string en;
            return English && value!=null && labels.TryGetValue(value,out en)?en:value;
        }
        public static void Initialize(string dir) {
            English=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName!="zh";
            try{
                string file=Path.Combine(dir,"language.txt");
                if(!Util.LocalPath(file))return;
                string text=Util.ReadSmall(file,8);
                if(text=="zh" || text=="en")English=text=="en";
            }catch{}
        }
        // Capture pristine XAML once, before filling any input or reading a report.
        public static Action Bind(Window window) {
            var bindings=new List<Action>();
            bindings.Add(delegate {window.FontFamily=new FontFamily(English?"Segoe UI, Microsoft YaHei UI":"Microsoft YaHei UI, Segoe UI");});
            Capture(window,bindings);
            Action update=delegate {foreach(var apply in bindings)apply();};
            update();return update;
        }
        static void Capture(DependencyObject node,List<Action> bindings) {
            var t=node as TextBlock;
            if(t!=null && labels.ContainsKey(t.Text)) {
                string zh=t.Text;bindings.Add(delegate {t.Text=T(zh);});
            }
            var c=node as ContentControl;
            if(c!=null && c.Content is string && labels.ContainsKey((string)c.Content)) {
                string zh=(string)c.Content;bindings.Add(delegate {c.Content=T(zh);});
            }
            string name=AutomationProperties.GetName(node);
            if(!String.IsNullOrEmpty(name) && labels.ContainsKey(name))
                bindings.Add(delegate {AutomationProperties.SetName(node,T(name));});
            var el=node as FrameworkElement;
            if(el!=null && el.ToolTip is string && labels.ContainsKey((string)el.ToolTip)) {
                string tip=(string)el.ToolTip;bindings.Add(delegate {el.ToolTip=T(tip);});
            }
            foreach(object child in LogicalTreeHelper.GetChildren(node))
                if(child is DependencyObject)Capture((DependencyObject)child,bindings);
        }
    }
}
