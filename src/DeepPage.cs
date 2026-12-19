using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;

namespace MatePower
{
    public sealed partial class App
    {
        DeepResult deepDC,deepAC;
        bool useDeep=true;
        List<Choice> Personal(int role){
            var result=role==3?deepAC:deepDC;
            if(result!=null)return result.For(s,role);
            if(role!=3)return new List<Choice>();
            return DeepPolicy.Profile(s,true,4);
        }
        string Decision(int role){
            var result=role==3?deepAC:deepDC;
            if(result==null)return "插电性能按可读 CPU 项推导，未验证插电吞吐。可能增加发热和风扇噪声。";
            int i=role==3?0:role;
            return "选用"+DeepPolicy.Names[result.Picks[i]]+"组合。"+result.Reasons[i]+
                " 仅代表校准时的短计算场景。";
        }
        string DeepReport(){
            if(deepDC==null && deepAC==null)return "";
            var sb=new StringBuilder("\r\n\r\n本机多参数校准    /    上方为内置预设，下方为独立的本机候选。\r\n");
            foreach(var result in new[]{deepDC,deepAC})if(result!=null)
                sb.AppendLine((result.AC?"插电":"离电")+"相对吞吐"+(s.Hybrid?"（类别 0 / 类别 1）":"")).AppendLine(result.Summary);
            for(int i=0;i<4;i++){
                if(i<3 && deepDC==null)continue;
                if(!demo && s.Block(i==3)!="")continue;
                sb.AppendLine(Advisor.Modes[i]+"    "+Decision(i)).AppendLine(DeepPolicy.Explain(s,Personal(i)));
            }
            return sb.ToString();
        }
        string Table(bool ac){
            return String.Join("\n",DeepPolicy.Steps(ac).Distinct().Select(level=>DeepPolicy.Names[level]+"    "+
                DeepPolicy.Explain(s,DeepPolicy.Profile(s,ac,level))));
        }
        void DeepPage(){
            bool ac=s.Online==true;
            int phases=DeepTrial.Sequence(s,ac,!ac).Length;
            string estimate=String.Format("{0} 分 {1:00} 秒",phases*35/60,phases*35%60);
            var top=Box(body,"多参数校准    /    "+(ac?"插电性能复核":"生成本机四档"),
                ac?"插电时可用约 2 分钟比较当前设置和性能候选。离电时可生成 A、B、C 与推导的 D 档。":
                "快速初筛将相同设置合并。本机共 "+phases+" 段，约 "+estimate+"，另计识别与恢复时间。D 档按本机能力推导，插电时可单独复核。",true);
            var links=Row(top);
            links.Children.Add(Btn("跳过，查看策略",()=>Go(1)));
            links.Children.Add(Btn("设备诊断",()=>Go(0)));
            if(deepDC!=null||deepAC!=null){
                var saved=Box(body,(demo?"模拟结果 · 虚构数据":"本机结果")+"    /    "+(s.Hybrid?(s.Mapped?"E / P 吞吐":"类别 0 / 1 吞吐"):"单类吞吐"),
                    "100% 为各自原设置。两轮对照均达标才换组合，多个用途可能选中同一组。结果只适用于校准时的环境。");
                foreach(var result in new[]{deepDC,deepAC})if(result!=null){
                    saved.Children.Add(Text(result.AC?"插电 · 未测功耗":"离电 · 整机放电功率",14,"106A59",true));
                    if(!result.AC)Plot(saved,result);
                    saved.Children.Add(Text(result.Summary,13));
                }
                for(int i=0;i<4;i++){
                    if(i<3 && deepDC==null)continue;
                    int role=i;
                    saved.Children.Add(Btn(Advisor.Modes[role]+"     查看参数",()=>{mode=role;useDeep=true;Go(1);}));
                    saved.Children.Add(Text(demo||s.Block(role==3)==""?Decision(role):s.Block(role==3),13));
                }
            }
            var detail=Box(body,"将临时调整以下组合",
                "只测系统能识别的项目。频率是请求值。组合间的差异无法单独归因给某一个参数。");
            foreach(var line in Table(ac).Split('\n'))detail.Children.Add(Text(line,13,"234F56"));
            detail.Children.Add(Text("单个测试线程按核心类别依次计算，每 10 秒工作约 4.7 秒。请暂停大任务，保持显示设置稳定。可能升温、耗电或影响前台响应。",13));
            if(!ac)detail.Children.Add(Text("电量至少 30%。快速初筛每段 35 秒，正反各一轮。读数更新慢或有干扰时会保留原值。完整对照每段 90 秒。",13));
            string blocked=DeepPolicy.Block(s,ac);
            if(!demo&&tx.Pending)blocked="请先恢复中断事务";
            if(blocked!="")detail.Children.Add(Text(blocked,14,"935014",true));
            var start=Btn(ac?"开始插电复核  ·  约 2 分钟":"快速初筛  ·  "+estimate,()=>StartDeep(ac,!ac),true);
            start.IsEnabled=blocked=="";
            detail.Children.Add(start);
            if(!ac){
                var full=Btn("完整对照  ·  约 12 分钟",()=>StartDeep(false,false));
                full.IsEnabled=blocked=="";
                detail.Children.Add(full);
            }
            detail.Children.Add(Text("可随时停止。恢复后只保存结果，不自动应用。强制退出后请重新打开并检查恢复记录。",12));
        }
        void StartDeep(bool ac,bool quick){
            if(busy||demo||tx.Pending||DeepPolicy.Block(s,ac)!="")return;
            var sequence=DeepTrial.Sequence(s,ac,quick);
            string duration=ac?"约 2 分钟":quick?"约 "+(sequence.Length*35)+" 秒":"约 12 分钟";
            if(!Confirm(ac?"确认临时修改插电参数并测量？":"确认临时修改离电参数并测量？",
                Table(ac)+"\n\n"+duration+"。会反复修改可用的 EPP、频率上限、最大状态和睿频，部分阶段会解除 Windows 限制。运行间歇单线程计算，可能增加温度和功耗。请保持当前供电，勿同时调参。完成或取消时尝试恢复，强制中断可能需要手动恢复。继续吗？"))return;
            busy=true;nav.IsEnabled=scan.IsEnabled=export.IsEnabled=false;
            body.Children.Clear();stop=new CancellationTokenSource();
            var token=stop.Token;
            var card=Box(body,"正在做短任务对照","只调整本次预览中的 CPU 项。停止时请等待恢复和回读。",true);
            var progress=Text("正在核对启动条件…",18,"076853",true);
            card.Children.Add(progress);card.Children.Add(Btn("停止并恢复",Cancel));
            Get<System.Windows.Controls.ScrollViewer>("Scroller").ScrollToTop();
            status.Text="保持当前供电。系统响应慢时会提前结束，恢复可能需要额外时间。";
            var worker=new Thread(new ThreadStart(delegate{
                string note;
                try{
                    var verified=DeepTrial.ConfirmBaseline(s,store.Scan(),ac);
                    var pulse=new Pulse(verified,ac);
                    IStore backend=quick?new SessionStore(verified):store;
                    var journal=quick?new Transaction(backend,folder):tx;
                    DeepTrial.Run(verified,ac,backend,journal,DeepTrial.FileName(folder,ac),token,pulse.Tick,
                        (phase,tick)=>w.Dispatcher.BeginInvoke(new Action(delegate{
                            int n=quick?3:DeepTrial.Ticks(ac);
                            int seconds=(sequence.Length-phase-1)*(quick?35:n*10)+(n-tick)*10;
                            progress.Text=String.Format("第 {0} / {1} 段    {2}    ·    {3}%    {4}",phase+1,sequence.Length,
                                DeepPolicy.Names[sequence[phase]],(phase*n+tick)*100/(n*sequence.Length),
                                seconds==0?"正在核对原值":"剩约 "+seconds+" 秒");
                        })),quick,pulse.Settle,store.Scan);
                    note=ac?"插电对照完成，已恢复。请查看 D 档。":"离电对照完成，已恢复。请查看生成的策略。";
                }catch(OperationCanceledException){note="对照已取消，没有保存本轮结果。";}
                catch(Exception ex){note="校准停止。"+ex.Message;}
                w.Dispatcher.BeginInvoke(new Action(delegate{
                    stop.Dispose();stop=null;busy=false;useDeep=true;
                    if(tx.Pending)exit=false;
                    Reload(null,note);
                }));
            }));
            worker.Priority=ThreadPriority.BelowNormal;
            worker.Start();
        }
    }
}
