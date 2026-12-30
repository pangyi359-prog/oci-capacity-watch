using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace CapacityWatch {
    // Executable -> embedded catalog digest -> exact set of runtime files.
    // The catalog does not authenticate the parent EXE. Verify the download
    // independently. File leases last until the child has exited.
    internal sealed class Portable : IDisposable {
        internal const string Folder="ocw-runtime";
        readonly List<FileStream> leases=new List<FileStream>();
        internal static string DirectoryName {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Folder);}}
        internal static string Interpreter {get{return Path.Combine(DirectoryName,"python.exe");}}
        internal static bool HasSystemRuntime(string directory) {
            return !String.IsNullOrEmpty(directory) &&
                   File.Exists(Path.Combine(directory,"vcruntime140.dll")) &&
                   File.Exists(Path.Combine(directory,"vcruntime140_1.dll"));
        }
        internal static bool IsBundle(string python) {
            if(String.IsNullOrEmpty(python))return false;
            return python.IndexOf("\\"+Folder+"\\",StringComparison.OrdinalIgnoreCase)>=0;
        }
        internal static bool Matches(string path) {
            return String.Equals(Interpreter,path,StringComparison.OrdinalIgnoreCase);
        }
        internal static IDisposable For(Settings settings) {
            if(!IsBundle(settings.Python) && !settings.UsePortable)return null;
            if(!Matches(settings.Python))throw new InvalidDataException();
            return Open(DirectoryName);
        }
        internal static Portable Open(string root) {
            var instance=new Portable();
            try {
                instance.Verify(root);
                return instance;
            }catch {instance.Dispose();throw;}
        }
        public void Dispose() {
            foreach(var s in leases)s.Dispose();
            leases.Clear();
        }
        FileStream Hold(string path) {
            var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
            leases.Add(stream);
            return stream;
        }
        static string Hash(SHA256 h,FileStream stream) {
            if(stream.Length>65000000)throw new InvalidDataException();
            return BitConverter.ToString(h.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        void Verify(string root) {
            string index=Path.Combine(root,"index.sha256");
            if(!Util.LocalPath(index))throw new InvalidDataException();
            using(var hash=SHA256.Create()) {
                var catalog=Hold(index);
                if(catalog.Length>262144 || Hash(hash,catalog)!=Encoding.ASCII.GetString(Sources.Resource("runtime-root")).Trim())
                    throw new InvalidDataException();
                catalog.Position=0;
                var expected=new Dictionary<string,string>(StringComparer.Ordinal);
                using(var reader=new StreamReader(catalog,Encoding.ASCII,false,4096,true)) {
                    string line;
                    while((line=reader.ReadLine())!=null)
                        expected.Add(Path.Combine(root,line.Substring(66).Replace('/','\\')),line.Substring(0,64));
                }
                var dirs=new HashSet<string>(StringComparer.Ordinal);
                foreach(string key in expected.Keys) {
                    for(string k=Path.GetDirectoryName(key);k!=root;k=Path.GetDirectoryName(k)) {
                        if(String.IsNullOrEmpty(k))throw new InvalidDataException();
                        dirs.Add(k);
                    }
                }
                var pending=new Stack<string>();pending.Push(root);
                while(pending.Count>0) {
                    foreach(string path in Directory.EnumerateFileSystemEntries(pending.Pop())) {
                        if(path==index)continue;
                        FileAttributes attr=File.GetAttributes(path);
                        if((attr&FileAttributes.ReparsePoint)!=0 || path.Length>245)throw new InvalidDataException();
                        if((attr&FileAttributes.Directory)!=0) {
                            if(!dirs.Remove(path))throw new InvalidDataException();
                            pending.Push(path);
                        } else {
                            string digest;
                            if(!expected.TryGetValue(path,out digest) || Hash(hash,Hold(path))!=digest)
                                throw new InvalidDataException();
                            expected.Remove(path);
                        }
                    }
                }
                if(expected.Count!=0 || dirs.Count!=0)throw new InvalidDataException();
            }
        }
        // Exit codes are intentionally stable and contain no paths or account details.
        internal static int Inspect() {
            try {
                if(!Directory.Exists(DirectoryName))return 10;
                if(!HasSystemRuntime(Environment.SystemDirectory))return 14;
                using(var lease=Open(DirectoryName)) {
                    string dir=AppDomain.CurrentDomain.BaseDirectory;
                    using(var p=new Process()) {
                        foreach(string name in new[]{"probe.py","diagnose.py","grant.py","readiness.py","one_shot.py",
                            "notify.py","review.py","home_regions.tsv"}) {
                            string file=Path.Combine(dir,"bridge",name);
                            byte[] expected=Sources.Resource(name=="home_regions.tsv"?"home-regions":name);
                            if(!Util.LocalPath(file))return 11;
                            var f=lease.Hold(file);
                            if(f.Length!=expected.Length)return 11;
                            using(var buffer=new MemoryStream()) {
                                f.CopyTo(buffer);
                                if(!expected.SequenceEqual(buffer.ToArray()))return 11;
                            }
                        }
                        var info=Sources.IsolatedPython(new Settings{Python=Interpreter},DirectoryName,"");
                        info.Arguments="-I -B -X utf8 -";
                        p.StartInfo=info;p.Start();
                        try {
                            var output=Sources.Drain(p.StandardOutput,64);
                            var errors=Sources.Drain(p.StandardError,0);
                            byte[] probe=Sources.Resource("runtime-probe");
                            using(var input=p.StandardInput.BaseStream)input.Write(probe,0,probe.Length);
                            if(!p.WaitForExit(45000))return 13;
                            return p.ExitCode==0 && Task.WaitAll(new Task[]{output,errors},2000) &&
                                (output.Result??"").Trim()=="OCW_LOCAL_OK" ? 0:12;
                        }finally {
                            if(!p.HasExited){p.Kill();p.WaitForExit(2000);}
                        }
                    }
                }
            }catch{return 11;}
        }
    }
}
