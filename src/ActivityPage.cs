using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace MatePower
{
    public sealed partial class App
    {
        bool measuringApps;
        void ActivityPage(){
            var intro=Box(body,"应用占用    /    手动采样",
                "只查看当前会话。对比开始和结束时的处理器时间，并读取约 6 秒 GPU 引擎计数器。采样结束后立即停止。",true);
            var actions=Row(intro);
            var start=Btn("开始 6 秒采样",MeasureApps,true);
            start.IsEnabled=!demo;actions.Children.Add(start);
            Box(body,"如何判断","按名称汇总，展示较活跃的前 12 组。「未见前台」只代表采样时没有观察到它在前台。GPU 列显示该组最忙的引擎，缺少计数器时显示 —。占用率不等同于瓦数。");
        }
        void MeasureApps(){
            if(demo||busy||w.WindowState==WindowState.Minimized)return;
            busy=measuringApps=true;
            nav.IsEnabled=scan.IsEnabled=export.IsEnabled=false;
            body.Children.Clear();
            stop=new CancellationTokenSource();var token=stop.Token;
            var p=Box(body,"正在采样","最小化或关闭窗口也会停止。");
            p.Children.Add(Btn("停止采样",()=>{if(stop!=null)stop.Cancel();}));
            status.Text="只读采样中…";
            ThreadPool.QueueUserWorkItem(delegate{
                List<LoadItem> results=null;
                string note="采样已结束。离开本页即清空结果。";
                try{
                    using(var probe=new AppProbe()){
                        token.ThrowIfCancellationRequested();
                        results=probe.Scan(()=>token.IsCancellationRequested);
                    }
                }catch(Exception ex){note=ex.Message;}
                w.Dispatcher.BeginInvoke(new Action(delegate{
                    bool cancelled=token.IsCancellationRequested;
                    stop.Dispose();stop=null;busy=measuringApps=false;
                    nav.IsEnabled=scan.IsEnabled=export.IsEnabled=true;
                    if(exit){w.Close();return;}
                    Render();status.Text=cancelled?"已停止采样。":note;
                    if(cancelled||results==null)return;
                    var list=Box(body,"本次结果    /    "+results.Count+" 组有活动");
                    foreach(var item in results.Take(12))list.Children.Add(Text(item.Summary+"     "+item.Status+
                        "     CPU "+item.Ctext+"     GPU "+item.Gtext+"   "+item.Engines,14,"183940"));
                }));
            });
        }
    }
}
