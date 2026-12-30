using System;
using System.Windows;
using System.Windows.Controls;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    // A dry run has no account, permit, session, file or transport. Use the same preference
    // calculation as the monitor for each sample. Never return an executable action.
    internal static class Training {
        internal static string[] Cases() {
            return new[]{ L.S("两档都有货","Both ready"), L.S("只有 6 GB 有货","6 GB only"),
                L.S("6 GB 缺货，2 GB 有货","6 GB out, 2 GB ready"), L.S("两档都缺货","Both out"),
                L.S("首选未知，备选有货","6 GB unknown, 2 GB ready"), L.S("请求超时","Timeout"),
                L.S("请求限流","Rate limit"), L.S("备选未知，首选有货","2 GB unknown, 6 GB ready") };
        }
        internal static string[] Conditions() {
            return new[]{L.S("未核实两档费用","No price verification"),L.S("早期请求无终态","Prior request unresolved"),
                L.S("复查重复或过期","Repeat or stale report"),L.S("只比较库存逻辑","Compare inventory only")};
        }
        static int Pick(int variant,long now) {
            if(variant<0 || variant>=8)return 0;
            var s=Reports.Demo(new[]{2,2,1,0,5,4,3,2}[variant],now);
            if(variant==0)s.B=new Reading(Capacity.Available,1);
            if(variant==7)s.B=new Reading();
            return LaunchGate.Preferred(s);
        }
        internal static string Explain(int initial,int repeat,int condition) {
            if(initial<0 || initial>=8 || repeat<0 || repeat>=8 || condition<0 || condition>=4)
                return L.S("选择完整场景。","Select all inputs.");
            if(condition==0)return L.S("缺少零费用凭据。即使有货也要保持关闭。","Missing zero-cost evidence. Stay off even with capacity.");
            if(condition==1)return L.S("需查明旧请求结果。404 或空列表不能排除重复创建。","Check the prior request. A 404 or an empty list cannot rule out a duplicate.");
            long now=Util.Now;
            int a=Pick(initial,now), b=Pick(repeat,now);
            if(a==0)return initial==3?L.S("两档都缺货。等待下一份新报告。","Neither target is available. Wait for a new report."):
                L.S("初查不完整。未知不代表缺货，不能改用备选。","The first report is incomplete. An unknown result cannot justify a fallback.");
            if(condition==2)return L.S("必须有第二份独立且新鲜的报告。","A fresh, distinct second report is required.");
            if(b==0)return L.S("复查缺货或不完整。等待新一轮。","The repeat report is empty or incomplete. Wait for a new round.");
            if(a!=b)return L.S("复查时目标改变。放弃本轮，不能临时换档。","The selected target changed. Stop this round without switching.");
            return a==6?L.S("库存演练选 6 GB。两次都有首选，仍需核价和独立授权。","Simulation prefers 6 GB on both reads. Pricing and authorization are still required."):
                L.S("库存演练选 2 GB。两次首选均明确缺货，仍需核价和独立授权。","Simulation prefers 2 GB after two explicit 6 GB shortages. Pricing and authorization are still required.");
        }
    }
    internal sealed partial class Dashboard {
        void TrainingLabels() {
            Ui<Expander>("ProofHelp").Header=L.S("没有核价单怎么办？它和 Windows 签名有什么区别？","What if I have no cost review? How is this different from Windows signing?");
            Set("ProofGuide",L.S(
                "只看库存、收提醒，保持默认关闭即可。Windows 代码签名用于核对程序发布者，不核实你的云账单。"+
                "独立核价单用于复核本次创建方案。需要不同的四份材料，缺一项都应先等候。",
                "Monitoring and alerts need no permit. Windows code signing identifies the publisher. A separate cost review checks your cloud plan. Keep creation off when any of these four records is missing."));
            Set("ProofList",L.S(
                "1   账户与当月用量，确认主区域、免费套餐和超额保护。其他人使用也会占用共享额度。\n"+
                "2   首选 1 核 6 GB，核对计算、镜像、50 GB 盘、性能、备份、地址、网络和流量。\n"+
                "3   备选 1 核 2 GB，另取一份同条件明细，不能复用首选报价。\n"+
                "4   历史请求、任务和资源最终处置。核对没有其他创建者，没有未决请求。",
                "1   Account, home region, monthly usage, free plan and overage protection. Quotas are shared.\n"+
                "2   1 OCPU / 6 GB, including compute, image, 50 GB disk, performance, backups, IP, network and traffic.\n"+
                "3   A separate review of the 1 OCPU / 2 GB alternative with the same coverage.\n"+
                "4   Final outcomes for prior requests, jobs and resources. Confirm no other creator or pending request."));
            Set("ProofCaution",L.S(
                "请独立复核人按 docs/AUTO.md 检查原件。不要把截图改名为核价单。配额试算、离线演练和免费标签均不能替代核价。",
                "Ask an independent reviewer to follow docs/AUTO.md. Never rename screenshots as permits. Estimates, dry runs and free badges cannot authorize a launch."));
            Ui<Border>("RehearsalBg").Visibility=Visibility.Collapsed;
            Ui<StackPanel>("Practice").Children.Clear();
        }
        void BuildTraining() {
            var body=Ui<StackPanel>("Practice");body.Children.Clear();
            body.Children.Add(BodyLine(L.S("试着换两份模拟库存报告，看看为什么会等下一轮。","Change two simulated reports to see when the watch would wait.")));
            var columns=new Tiles{Columns=3,Rows=1,Margin=new Thickness(-4,5,-4,0)};
            var selectors=new ComboBox[3];
            var titles=new[]{L.S("第一次库存","First report"),L.S("独立复查","Repeat report"),L.S("核验条件","Review scenario")};
            for(int i=0;i<3;i++) {
                var panel=new StackPanel{Margin=new Thickness(4,0,4,0)};
                var box=new ComboBox{MinHeight=34,Name="Practice"+i,ItemsSource=i<2?Training.Cases():Training.Conditions(),SelectedIndex=0};
                Describe(box,titles[i]);selectors[i]=box;
                panel.Children.Add(T(titles[i],12,"#304563",true));panel.Children.Add(box);columns.Children.Add(panel);
            }
            body.Children.Add(columns);
            var result=BodyLine("","#173E64",14);result.Name="PracticeResult";
            body.Children.Add(result);
            Action update=delegate {
                result.Text=L.S("模拟  ·  ","Demo  ·  ")+Training.Explain(selectors[0].SelectedIndex,selectors[1].SelectedIndex,selectors[2].SelectedIndex);
            };
            foreach(var box in selectors)box.SelectionChanged+=delegate{update();};
            update();
        }
    }
}
