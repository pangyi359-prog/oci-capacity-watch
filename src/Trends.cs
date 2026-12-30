using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    internal sealed class PeriodCount {
        public int Primary,Secondary,Empty,Unknown;
        public int Comparable {get{return Primary+Secondary+Empty;}}
        public int Total {get{return Comparable+Unknown;}}
        public string Observed {
            get {return Comparable==0?"—":((Primary+Secondary)*100.0/Comparable).ToString("0.#",Util.Inv)+"%";}
        }
        public void Add(Sample s) {
            if(s.Problem==Issue.None && s.A.Status==Capacity.Available && s.A.Count>0)Primary++;
            else if(s.Problem==Issue.None && s.A.Status==Capacity.Empty && s.B.Status==Capacity.Available && s.B.Count>0)Secondary++;
            else if(s.Negative())Empty++;
            else Unknown++;
        }
    }
    internal sealed class Trend {
        public readonly PeriodCount Total=new PeriodCount();
        public readonly PeriodCount[] Bins=Enumerable.Range(0,12).Select(i=>new PeriodCount()).ToArray();
        public readonly long Start,Width;
        public Trend(IEnumerable<Sample> rows,long now,int hours) {
            if(hours!=1 && hours!=6 && hours!=24 && hours!=168)throw new ArgumentException();
            Width=hours*3600/12;Start=now-12*Width;
            foreach(var s in rows) {
                if(s==null || s.Checked<=Start || s.Checked>now || s.Checked<=0)continue;
                int bin=(int)((s.Checked-Start-1)/Width);
                Bins[bin].Add(s);Total.Add(s);
            }
        }
    }
    internal sealed partial class Dashboard {
        int rangeHours=1;
        void Trends(Panel holder) {
            var content=new StackPanel();
            var header=new DockPanel();
            var periods=H();DockRight(header,periods);
            foreach(int period in new[]{1,6,24,168}) {
                int duration=period;
                var btn=Btn(period==168?"7 d":period+" h",delegate {rangeHours=duration;RenderOther();},period==rangeHours);
                btn.Padding=new Thickness(10,4,10,4);btn.MinHeight=29;periods.Children.Add(btn);
            }
            header.Children.Add(T(L.S("库存观察","Availability history"),16,"#152F56",true));
            content.Children.Add(header);
            long now=Util.Now;
            var trend=new Trend(Run.History.Rows,now,rangeHours);
            var total=trend.Total;
            var metrics=new Tiles{Columns=4,Margin=new Thickness(0,10,0,0)};
            string[] names={L.S("观测有货占比","Observed share"),L.S("首选可用","Primary"),L.S("备选可用","Fallback"),L.S("未确认 / 不支持","Excluded")};
            string[] numbers={total.Observed,total.Primary.ToString(),total.Secondary.ToString(),total.Unknown.ToString()};
            for(int i=0;i<4;i++) {
                var item=new StackPanel();item.Children.Add(T(names[i],12,"#5B708C"));
                item.Children.Add(T(numbers[i],19,i==0?"#087E67":"#1B3457",true));metrics.Children.Add(item);
            }
            content.Children.Add(metrics);
            var bar=new Tiles{Columns=12,Margin=new Thickness(-2,12,-2,6)};
            for(int i=0;i<12;i++) {
                var row=trend.Bins[i];
                var stack=new Grid{Height=37,Margin=new Thickness(2,0,2,0)};
                if(row.Total==0)stack.Children.Add(new Border{CornerRadius=new CornerRadius(3),Background=B("#F0F4FA")});
                else {
                    var data=new[]{row.Unknown,row.Empty,row.Secondary,row.Primary};
                    for(int k=0;k<data.Length;k++) {
                        stack.RowDefinitions.Add(new RowDefinition{Height=new GridLength(data[k],GridUnitType.Star)});
                        var bg=new Border{Background=B(new[]{"#F4B64F","#ADC6F5","#4C76E3","#10B493"}[k])};
                        Grid.SetRow(bg,k);stack.Children.Add(bg);
                    }
                }
                long begin=trend.Start+i*trend.Width;
                stack.ToolTip=Util.At(begin,"MM-dd HH:mm")+" – "+Util.At(begin+trend.Width,"MM-dd HH:mm")+
                    "\n"+names[1]+"  "+row.Primary+"    "+names[2]+"  "+row.Secondary+
                    "\n"+L.S("两档无货","Empty")+"  "+row.Empty+"    "+names[3]+"  "+row.Unknown;
                bar.Children.Add(stack);
            }
            content.Children.Add(bar);
            var bottom=new DockPanel();
            DockRight(bottom,T(Util.At(trend.Start,"MM-dd HH:mm")+"  →  "+Util.At(now,"MM-dd HH:mm"),11,"#5B708C"));
            var legend=H();
            int idx=0;
            foreach(string label in new[]{L.S("首选","Primary"),L.S("备选","Fallback"),L.S("无货","Empty"),L.S("未确认","Excluded"),L.S("无记录","No data")}) {
                Dot(legend,new[]{"#10B493","#4C76E3","#ADC6F5","#F4B64F","#DFE8F6"}[idx++]);
                var text=T(label,11,"#536986");text.Margin=new Thickness(0,0,11,0);legend.Children.Add(text);
            }
            bottom.Children.Add(legend);content.Children.Add(bottom);
            var desc=Para(L.S("可选报告 ","Available reports ")+(total.Primary+total.Secondary)+" / "+total.Comparable+
                L.S(" 份可判定记录。按检查时间统计，最多 180 条。空白区间无样本，不能推算下一次到货。"," comparable checks. Up to 180 saved rows. Gaps have no samples. No forecasts."));
            desc.LineHeight=18;desc.FontSize=12;content.Children.Add(desc);
            var card=PanelCard(content);card.Margin=new Thickness(0,0,0,15);holder.Children.Add(card);
        }
    }
}
