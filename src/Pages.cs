using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;

namespace MatePower
{
    public sealed partial class App
    {
        void Plans(){
            var bar=Row(body);
            bool personal=local!=null && local.Favor && Calibration.Candidate(s).Count>0;
            for(int i=0;i<(personal?5:4);i++){
                int dest=i;
                var b=Btn(i==4?"本机候选":Advisor.Modes[i],()=>{mode=dest;Render();},mode==i);
                b.IsEnabled=i==3||s.Mobile&&s.Battery==true;bar.Children.Add(b);
            }
            bool ac=mode==3;
            string id="ABCDT"[mode].ToString();
            string reason=s.Block(ac);
            if(!demo && tx.Pending)reason="请先处理未完成的事务";
            var result=ac?deepAC:deepDC;
            bool available=mode!=4 && (result!=null || (ac&&deepDC!=null)) && (demo || s.Block(ac)=="");
            bool custom=available && useDeep;
            var rows=custom?Personal(mode):mode==4?Calibration.Candidate(s):Advisor.Propose(s,id);
            var top=Box(body,(ac?"插电":"离电")+"    /    "+(custom?(result==null?"按能力推导 · 未测插电":demo?"模拟对照":"本机对照"):mode==4?"仅 EPP":s.Mapped?"参考参数":"通用建议"),
                custom?Decision(mode):mode==4?local.Summary:Advisor.Purpose[mode],true);
            if(demo||reason=="")top.Children.Add(Btn("高级自定义与我的配置",()=>EditProfile(ac,rows)));
            if(available)top.Children.Add(Btn(custom?"切换到内置参数":"切换到本机生成策略",()=>{useDeep=!useDeep;Render();}));
            if(custom)top.Children.Add(Text("整组应用才与对照条件一致。仅修改列表中的 CPU 项。其他策略保持当前值。",13));
            if(!custom && !s.Mapped && mode!=4)top.Children.Add(Text("仅列出支持的偏好、睿频或最小状态。保留现有 MHz、最大状态、散热、调度与显卡设置。",13));
            if(!custom && rows.Any(r=>!ac&&r.Source.Field.Key.StartsWith("Epp")&&r.Source.Value>r.Target))
                top.Children.Add(Text("当前 EPP 已更偏节能。调低数值可能增加功耗，默认未勾选。",13,"91551B"));
            if(reason!="")top.Children.Add(Text(reason,14,"91551B",true));
            if(rows.Count==0){Box(body,"没有可核对的参数","请先在设备诊断检查识别范围。");return;}
            var box=Box(body);
            var check=new Dictionary<Choice,CheckBox>();
            var apply=Btn("核对并应用",delegate{
                var chosen=check.Where(k=>k.Value.IsChecked==true).Select(k=>k.Key).ToList();
                if(chosen.Count==0)return;
                var list=String.Join("\n",chosen.Select(r=>Advisor.Label(s,r.Source.Field)+"    "+
                    r.Source.Field.Format(r.Source.Value)+" → "+r.Source.Field.Format(r.Target)));
                if(!Confirm("确认保存到当前计划的"+(ac?"插电":"离电")+"侧",list+
                    "\n\n会刷新当前计划并保存这一侧的撤销记录。可能影响性能、温度和耗电。继续吗？"))return;
                Reload(()=>tx.Apply(s,custom?(ac?"P":"Q"):id,chosen.Select(r=>r.Source.Id),false,custom?rows:null),"参数已保存并回读。实际调频仍由硬件与系统决定。");
            },true);
            Action update=()=>{
                int n=check.Count(k=>k.Value.IsChecked==true);
                apply.Content=n==0?"未选择差异":"核对并应用  ·  "+n+" 项";
                apply.IsEnabled=n>0 && reason=="";
            };
            foreach(var r in rows){
                var o=r.Source;var f=o.Field;
                var line=new DockPanel{Margin=new Thickness(0,6,0,6)};
                var ck=new CheckBox{Content=Advisor.Label(s,f),Width=175,VerticalAlignment=VerticalAlignment.Center,
                    IsChecked=reason==""&&r.Changed&&(custom||ac||!f.Key.StartsWith("Epp")||o.Value<r.Target),
                    IsEnabled=!custom&&reason==""&&r.Changed};
                check.Add(r,ck);ck.Click+=delegate{update();};line.Children.Add(ck);
                var v=Text(f.Format(o.Value)+(r.Changed?"  →  "+f.Format(r.Target):"  ·  一致"),14,r.Changed?"086B5D":"62797E",r.Changed);
                v.Width=161;line.Children.Add(v);
                line.Children.Add(Text((o.Layer==s.Plan?"基础":"覆盖")+"  /  "+r.Reason,12));
                box.Children.Add(line);
            }
            update();var controls=Row(body);controls.Children.Add(apply);
            controls.Children.Add(Btn("撤销与恢复",()=>Go(3)));
            body.Children.Add(Text("只对勾选的项目写入。EPP 越高越偏节能。修改后同一覆盖层下的其他计划也可能受影响。",13));
        }

        void Trial(){
            DeepPage();
            string blocked=Calibration.Block(s);
            if(!demo && tx.Pending)blocked="请先处理未完成的事务";
            var options=Calibration.Candidate(s);
            var top=Box(body,"备选    /    仅 EPP 的轻负载对照",
                "如不希望执行短计算任务，可以单独选择原有的 12 分钟对照。仅比较 EPP，不生成四档。",true);
            var go=Row(top);go.Children.Add(Btn("跳过，查看策略",()=>Go(1)));go.Children.Add(Btn("查看设备诊断",()=>Go(0)));
            if(local!=null){
                var saved=Box(body,"与当前配置匹配的上次对照",local.Summary);
                if(local.Favor && options.Count>0)saved.Children.Add(Btn("预览本机候选",()=>{mode=4;Go(1);},true));
            }
            var detail=Box(body,"01    准备相近的阅读场景",
                "至少 30% 电量，保持离电、亮度和页面内容稳定。请避免下载、视频、合盖或重负载。不会阻止系统休眠。");
            detail.Children.Add(Text("02    四段对照，每段约 3 分钟",16,"183940",true));
            detail.Children.Add(Text("原设置   →   候选   →   候选   →   原设置\n每段先等待 30 秒，再每 10 秒读取一次电池放电功率。只临时写入下列离电 EPP，不切换显示模式。"));
            detail.Children.Add(Text("03    恢复并判断",16,"183940",true));
            detail.Children.Add(Text("完成或取消时尝试恢复。短时读数可能受后台活动影响，结果只作建议。比较结果保存在本机，不会自动套用。"));
            var action=Box(body,blocked==""?"当前可以开始":blocked,
                String.Join("    /    ",options.Select(r=>Advisor.Label(s,r.Source.Field)+"  "+r.Source.Value+" → "+r.Target)));
            var start=Btn("开始约 12 分钟的校准",Start,true);
            start.IsEnabled=blocked=="";action.Children.Add(start);
            action.Children.Add(Text("条件改变后点右上角重新识别。校准中可随时停止。强制结束后，请重新打开程序检查恢复记录。",13));
        }

        void Cancel(){
            if(stop==null)return;
            stop.Cancel();status.Text="正在停止并检查原设置，请等待回读。";
        }

        void Start(){
            if(busy || demo || tx.Pending || Calibration.Block(s)!="")return;
            if(!Confirm("临时修改离电 EPP 并进行对照？",
              String.Join("\n",Calibration.Candidate(s).Select(r=>Advisor.Label(s,r.Source.Field)+"    "+r.Source.Value+" → "+r.Target))+
              "\n\n约 12 分钟，可能降低响应速度，消耗电量。保持轻负载，关闭窗口会请求停止。强制中断可能需要下次手动恢复。开始吗？"))return;
            busy=true;nav.IsEnabled=scan.IsEnabled=export.IsEnabled=false;body.Children.Clear();
            stop=new CancellationTokenSource();var token=stop.Token;
            var box=Box(body,"本机对照进行中","每 10 秒更新进度。请保持电源、亮度与负载相近。",true);
            var progress=Text("正在复核基线…",20,"15705D",true);box.Children.Add(progress);
            box.Children.Add(Btn("停止并恢复",Cancel));status.Text="不会在结束时自动应用候选。";
            Get<ScrollViewer>("Scroller").ScrollToTop();
            ThreadPool.QueueUserWorkItem(delegate{
                string note;
                try{
                    var result=Calibration.Run(s,store,tx,resultPath,token,()=>{
                        var b=new Snapshot();WindowsProbe.Battery(b,true,s.NativeRate);return b;
                    },Calibration.Delay,n=>w.Dispatcher.BeginInvoke(new Action(delegate{
                        int phase=(n-1)/18+1;
                        progress.Text=String.Format("第 {0} / 4 段    {1}    ·    {2}%",phase,
                            phase==1||phase==4?"原设置":"候选",100*n/72);
                    })));
                    note="已回到原设置。"+result.Summary;
                }catch(OperationCanceledException){note="对照已取消。";}
                catch(Exception ex){note="对照已停止。"+ex.Message;}
                w.Dispatcher.BeginInvoke(new Action(delegate{
                    stop.Dispose();stop=null;busy=false;
                    if(tx.Pending)exit=false;
                    Reload(null,note);
                }));
            });
        }
        void Recovery(){
            if(!demo && tx.Pending){
                var interrupted=Box(body,"存在中断事务","恢复会核对计划、设备和原值。若其他程序已修改同一参数，请先检查，软件不会强行覆盖。",true);
                interrupted.Children.Add(Btn("恢复中断前的设置",()=>Undo(true,false),true));
            }
            var undo=Box(body,"逐次撤销","插电和离电分开记录，分别保留最近十次成功保存。临时校准不会占用历史。");
            var r=Row(undo);
            foreach(bool side in new[]{false,true}){
                bool ac=side;
                var b=Btn(ac?"撤销插电更改":"撤销离电更改",()=>Undo(false,ac));
                b.IsEnabled=!demo&&!tx.Pending&&tx.CanUndo(ac,s);r.Children.Add(b);
            }
            Backups();
            Box(body,"为什么没有统一的频率上限",
                "参考机固定工作量短测中，能效核请求由 1000 调至 1300 MHz，用时从 4.377 降至 3.107 秒。另一组计算档比阅读档快约 24%，十分钟整机耗电接近。不同平台不照搬绝对频率。");
            Box(body,"为什么显示只读",
                "参考机固定 60 Hz 与动态刷新率差异证据有限。不同面板时序和多屏布局不能共享同一份配置。请通过 Windows 高级显示设置管理刷新率。");
            Box(body,"独立恢复与卸载","退出社区版后重新运行安装包，或打开安装目录中的 MatePower.Recovery.exe。也可以从 Windows 已安装的应用进入卸载。卸载默认保留恢复工具和本机记录。删除记录会失去恢复能力。\n%LOCALAPPDATA%\\MatePowerCommunity");
        }
        void Undo(bool pending,bool ac){
            if(!demo && Confirm("确认恢复？","将按本地记录还原受影响的策略项，随后刷新同一计划。继续吗？"))
                Reload(()=>tx.Restore(pending,ac),"已恢复并核对记录中的参数。");
        }
    }
}
