using System;
using System.Windows;
using System.Windows.Controls;
using Tiles=System.Windows.Controls.Primitives.UniformGrid;

namespace CapacityWatch {
    internal sealed partial class RunInspector {
        static FrameworkElement FocusCell(string name,string label,string detail,bool attention,bool split) {
            var box=new StackPanel{Name=name};
            Add(box,Text(label,12,Quiet));
            Add(box,Text(detail,14,attention?Gold:Ink,true),0,3);
            System.Windows.Automation.AutomationProperties.SetName(box,label+" "+detail);
            return new Border{Child=box,BorderBrush=B("#E3EAF3"),BorderThickness=new Thickness(split?1:0,0,0,0),
                              Padding=new Thickness(14,1,12,1)};
        }
        static FrameworkElement Checks(RunHistory history,bool fresh) {
            RunRow last=history.Last;
            var review=last.Review;
            bool unknown=review.UnknownScope || last.Inventory!=Lookup.Recorded || last.Usage!=Lookup.Recorded ||
                         !last.IdentityReported || last.IdentityError;
            string reads=
                last.ReadHold?L.S("读取暂停，需人工核对","Read hold · review"):
                !fresh?L.S("快照过期，请按 F5","Stale · press F5"):
                review.Expired?L.S("整轮超时，等待新数据","Expired · wait for a new round"):
                review.Scan==InventoryScan.Inconsistent?L.S("清单记录不一致","Inconsistent inventory"):
                review.Scan==InventoryScan.Incomplete?L.S("清单读取未完成","Incomplete inventory"):
                last.Inventory==Lookup.Failed?L.S("清单查询失败","Inventory read failed"):
                last.IdentityError?L.S("身份查询失败","Identity read failed"):
                last.Usage==Lookup.Failed?L.S("用量查询失败","Usage read failed"):
                review.InventoryRetry?L.S("清单已重试，等下一轮","Inventory retry · wait one round"):
                review.IdentityRetry?L.S("身份已重试，等下一轮","Identity retry · wait one round"):
                last.ObservationOnly?L.S("恢复观察，等下一轮","Recovery · wait one round"):
                last.Slow?L.S("整轮超过 90 秒，建议复核","Slow check · over 90 s"):
                unknown?L.S("部分数据未确认","Some inputs unknown"):
                review.Pages>0?L.S("清单共 ","Inventory · ")+N(review.Pages)+L.S(" 页，已记录用量"," pages and usage"):
                    L.S("清单和用量有记录","Inventory and usage recorded");
            bool primary=last.PrimaryQuote==QuoteObservation.Missing,alt=last.AlternateQuote==QuoteObservation.Missing;
            string fee=primary&&alt?L.S("6 GB 和 2 GB 均缺凭据","Both price proofs missing"):
                primary?L.S("缺 6 GB 凭据，另一档待核","6 GB missing · check 2 GB"):
                alt?L.S("缺 2 GB 凭据，另一档待核","2 GB missing · check 6 GB"):
                last.PrimaryQuote==QuoteObservation.Absent || last.AlternateQuote==QuoteObservation.Absent?
                    L.S("双档费用记录不全","Incomplete price records"):
                    L.S("已有记录，仍需核价","Records only · check prices");
            string prior=last.IntentReported?L.S("有提交意图，禁止重发","Intent recorded · do not resend"):
                history.CounterProblem?L.S("尝试次数异常，先核对","Check the attempt count"):
                last.Attempts>0?L.S("有创建记录，勿重复提交","Attempt recorded · no replay"):
                review.ExistingWork?L.S("存在工作请求，先核对","Work requests recorded"):
                review.HasResources?L.S("存在资源记录，先核对","Check existing resources"):
                last.PriorUnresolved?L.S("旧请求未取得终态","Old request unresolved"):
                L.S("需核对云端记录","Check the cloud records");
            var strip=new Tiles{Name="RunChecksStrip",Rows=1,Columns=3};
            Add(strip,FocusCell("InputNote",L.S("本轮读取","Input checks"),reads,
                !fresh || last.ReadHold || last.Slow || unknown || last.ObservationOnly,false));
            Add(strip,FocusCell("FeeNote",L.S("零费用核对","Zero-cost evidence"),fee,true,true));
            Add(strip,FocusCell("OldNote",L.S("重复创建风险","Prior activity"),prior,
                history.CounterProblem || last.IntentReported || last.PriorUnresolved || last.Attempts>0 ||
                    review.ExistingWork || review.HasResources,true));
            var card=Card(strip,1);
            card.Padding=new Thickness(1,9,1,9);
            return card;
        }
    }
}
