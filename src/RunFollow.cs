using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;

namespace CapacityWatch {
    // A hint for when to ask the full reader again, never an endorsement of old data.
    // No directory watcher, account, persisted state, launcher or notification surface.
    internal sealed class RunSignal {
        readonly string stateHash;
        internal readonly long Length;
        readonly long written;
        internal RunSignal(string text,string log) {
            var info=new FileInfo(log);
            Length=info.Length;written=info.LastWriteTimeUtc.Ticks;stateHash=Util.Digest(text);
            if(Length<1 || Length>RunHistory.MaxBytes)throw new InvalidDataException();
        }
        internal bool Same(RunSignal other) {
            return other!=null && other.Length==Length && other.written==written &&
                   String.Equals(other.stateHash,stateHash,StringComparison.Ordinal);
        }
        internal static RunSignal Probe(string state,string log) {
            RunHistory.LocalFile(state,".json");RunHistory.LocalFile(log,".jsonl");
            return new RunSignal(Util.ReadSmall(state,RunHistory.Limit),log);
        }
    }
    // Retain only the hash and byte count of a fully verified log, for this window.
    internal sealed class LogPin {
        internal readonly long Length;
        internal readonly string Digest;
        internal LogPin(long bytes,string hash){Length=bytes;Digest=hash;}
    }
    internal sealed class HistoryReplaced : Exception {}
    internal sealed class FollowClock {
        internal const int Period=15;
        internal const int FullInterval=300;
        static readonly int[] Delays={5,15,30};
        internal bool Enabled {get;private set;}
        internal int Failures {get;private set;}
        internal long Due {get;private set;}
        internal long FullDue {get;private set;}
        internal bool Waiting {get{return Enabled && Failures!=0;}}
        internal void Set(bool enabled,long now) {
            Enabled=enabled;Failures=0;Due=FullDue=now;
        }
        internal bool Ready(long tick,bool visible,bool busy) {
            return Enabled && visible && !busy && tick>=Due;
        }
        internal void Verified(long tick) {
            Failures=0;Due=tick+Period;FullDue=tick+FullInterval;
        }
        internal void Unchanged(long tick) {
            Due=Math.Min(FullDue,tick+Period); // No extension of evidence life.
        }
        internal void Failure(long tick,bool permanent) {
            if(!Enabled)return;
            if(permanent || Failures>=Delays.Length){Enabled=false;return;}
            Due=tick+Delays[Failures++];
        }
    }

    internal sealed partial class RunInspector {
        readonly FollowClock follow=new FollowClock();
        readonly Stopwatch monotonic=Stopwatch.StartNew();
        readonly TextBlock followName=Text("",13,Blue,true),followInfo=Text("",13,Quiet);
        readonly Button followButton=Command("ToggleFollowing","",false);
        LogPin pin;
        bool hasFollowControls,probing;
        internal long NextProbe {get{return follow.Due;}}
        long generation;
        long Tick {get{return (long)monotonic.Elapsed.TotalSeconds;}}
        internal bool Following {get{return follow.Enabled;}}
        internal bool Probing {get{return probing;}}
        internal int Failures {get{return follow.Failures;}}
        internal Button FollowButton {get{return followButton;}}
        void AddFollowStrip(DockPanel shell,bool enabled) {
            if(demo || !enabled)return;
            follow.Set(true,Tick);hasFollowControls=true;
            followButton.Click+=async delegate {
                if(closed)return;
                if(follow.Enabled){Pause();return;}
                if(Busy)return;
                follow.Set(true,Tick);UpdateStrip();
                await Reload();
            };
            followName.Name="FollowState";followInfo.Name="FollowHint";
            var notes=new DockPanel{LastChildFill=true,Margin=new Thickness(0,0,12,0)};
            followName.Margin=new Thickness(0,0,14,0);
            DockPanel.SetDock(followName,Dock.Left);notes.Children.Add(followName);notes.Children.Add(followInfo);
            var line=new Border{Name="FollowStrip",Child=Right(notes,followButton),Background=B("#F4F8FF"),
                Padding=new Thickness(24,6,24,6),BorderThickness=new Thickness(0,0,0,1),BorderBrush=B("#DEE8F7")};
            DockPanel.SetDock(line,Dock.Top);shell.Children.Add(line);
            UpdateStrip();
        }
        void Pause() {
            generation++;follow.Set(false,Tick);
            if(pending!=null)pending.Cancel();
            if(result==null)timer.Stop();
            UpdateStrip();
        }
        void UpdateStrip() {
            if(!hasFollowControls || closed)return;
            string title=follow.Enabled?L.S("暂停跟随","Pause"):L.S("跟随更新","Follow");
            if(!Object.Equals(followButton.Content,title)) {
                followButton.Content=title;AutomationProperties.SetName(followButton,title);
            }
            followButton.IsEnabled=follow.Enabled || !Busy;
            followName.Text=follow.Enabled?(follow.Waiting?L.S("等待重读","Retrying"):L.S("跟随本机","Following")):
                L.S("手动读取","Manual");
            followName.Foreground=B(follow.Waiting?Gold:follow.Enabled?Blue:Quiet);
            var last=result==null?null:result.Last;
            string hint;
            if(!follow.Enabled && follow.Failures>=3)
                hint=L.S("已停止自动重读。请检查原程序与两份文件，再手动刷新。","Retries stopped. Check both files and the monitor before refreshing.");
            else if(!follow.Enabled)
                hint=L.S("按 F5 重新读取。仅影响此窗口，不改变原监控。","F5 to read again. This window does not control the monitor.");
            else if(Busy)
                hint=L.S("正在核对这两份文件，核对结束后才会显示结果。","Verifying both local files before showing results.");
            else if(follow.Waiting)
                hint=L.S("文件尚未核对成功，约 ","Files not verified. Retry in ")+Math.Max(0,follow.Due-Tick)+L.S(" 秒后重读。"," s.");
            else if(last==null)
                hint=L.S("仅读取本机文件，不连接云端。","Reads local files only. No cloud requests.");
            else if(!IsFresh(Util.Now))
                hint=L.S("上次报告已过期或本机时钟改变，等待原监控写入新结果。","No fresh result. Waiting for a new report from the monitor.");
            else if(Util.Now>=last.Time+last.Interval)
                hint=L.S("等待新一轮写入。查看器不会替原程序查询或抢机。","Waiting for a new check. No cloud requests or launches here.");
            else
                hint=L.S("预计 ","Next check around ")+Util.At(last.Time+last.Interval)+
                    L.S(" 开始下轮巡检。每 15 秒查看文件变化，不查云端。"," · Local changes every 15 s. No cloud calls.");
            if(followInfo.Text!=hint)followInfo.Text=hint;
        }
        async void TickInspector(object sender,EventArgs args) {
            if(closed)return;
            if(result!=null && freshDrawn && !IsFresh(Util.Now))Draw(result,Util.Now);
            if(!hasFollowControls)return;
            if(follow.Enabled)UpdateStrip();
            await FollowIfDue(Tick);
        }
        internal async Task FollowIfDue(long tick) {
            if(closed || demo || !follow.Ready(tick,Window.IsVisible && Window.WindowState!=WindowState.Minimized,Busy || probing))return;
            if(result!=null && !follow.Waiting && tick<follow.FullDue) {
                var token=generation;RunSignal signal=null;
                probing=true;
                try {
                    signal=await Task.Run(()=>RunSignal.Probe(statusPath,logPath));
                } catch { // The normal reader must hide the old result, validate and bound retries.
                } finally {probing=false;}
                if(closed || token!=generation || !follow.Enabled || Busy)return;
                if(signal!=null && signal.Same(result.ChangeSignal)){
                    follow.Unchanged(Tick);return;
                }
            }
            if(!closed && Window.IsVisible && Window.WindowState!=WindowState.Minimized && follow.Enabled)await Reload();
        }
    }
}
