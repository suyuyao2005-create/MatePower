using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace MatePower
{
    public sealed partial class App
    {
        static ComboBox ListBoxFor(Panel p,string title,string[] options,int index){
            var col=new StackPanel{Margin=new Thickness(0,0,14,4)};
            p.Children.Add(col);col.Children.Add(Text(title,13));
            var c=new ComboBox{ItemsSource=options,SelectedIndex=index,MinWidth=172,Padding=new Thickness(8,6,8,6)};
            col.Children.Add(c);return c;
        }
        void DisplayPage(){
            string state="未开启",notice="";
            DisplayPlan plan=null;
            bool registered=false;
            int[] rates=new int[0];
            bool installed=!demo&&DisplayTask.Installed;
            if(!demo){
                try{
                    plan=DisplayTask.Load();
                    if(installed)registered=DisplayTask.Active();
                    state=!installed?"便携版":plan!=null&&plan.Auto?(registered?"自动切换已开启":"事件任务缺失"):"自动切换已关闭";
                }catch(Exception e){state="状态待核对";notice=e.Message;}
            }
            var banner=Box(body,"显示状态    /    "+state,
                s.Display+"    ·    桌面逻辑 "+Hz(s.DesktopHz)+"    ·    活动信号 "+Hz(s.SignalHz)+"    ·    DRR "+(s.Drr==true?"开":s.Drr==false?"关":"未知"),true);
            banner.Children.Add(Text("逻辑刷新率与面板信号可能不同。切换物理时序可能短暂黑屏，相同模式将跳过。",13));
            if(notice!="")banner.Children.Add(Text(notice,13,"925315"));
            if(installed && plan!=null && plan.Auto){
                var pause=Btn("暂停自动切换",()=>{
                    var off=new DisplayPlan(false,plan==null?0:plan.DC,plan==null?144:plan.AC);
                    Reload(()=>DisplayTask.Save(off),"已暂停。保留偏好，不改变当前显示。");
                });banner.Children.Add(pause);
            }
            try{
                if(demo)rates=DisplayPlan.Options(s.Rates,true);
                else{
                    if(!s.Mobile||s.Battery!=true||s.Virtual||s.Build<22000||s.Arch!="x64")throw new IOException("需要 Windows 11 x64 单内屏笔记本。");
                    InternalPanel.Power();
                    rates=new InternalPanel().Options();
                }
                if(rates.Length==0)throw new IOException("驱动未列出可用模式。");
            }catch(Exception ex){Box(body,"仅查看",ex.Message+"  未改变当前显示。");return;}
            var defaults=DisplayPlan.Default(rates);
            if(plan==null)plan=defaults;
            var labels=rates.Select(DisplayPlan.Label).ToArray();
            var prefs=Box(body,"按供电切换","仅在插拔电源、登录或唤醒时运行一次。关闭窗口后仍有效，无常驻进程。");
            var line=Row(prefs);
            var dc=ListBoxFor(line,"离电",labels,Array.IndexOf(rates,plan.DC));
            var ac=ListBoxFor(line,"插电",labels,Array.IndexOf(rates,plan.AC));
            var on=new CheckBox{Content="启用事件驱动的自动切换",IsChecked=plan.Auto&&registered,Margin=new Thickness(0,9,0,6)};
            prefs.Children.Add(on);
            var controls=Row(prefs);
            var save=Btn("保存显示偏好",()=>{
                if(dc.SelectedIndex<0||ac.SelectedIndex<0){status.Text="请重新选择驱动支持的两侧模式。";return;}
                var target=new DisplayPlan(on.IsChecked==true,rates[dc.SelectedIndex],rates[ac.SelectedIndex]);
                if(target.Auto&&!registered&&!Confirm("启用自动切换","将创建或启用当前账户的显示事件任务，仅调用已安装的社区版。保存时不会切换屏幕。继续吗？"))return;
                Reload(()=>DisplayTask.Save(target),"已保存，当前屏幕保持不变。");
            },true);
            controls.Children.Add(save);
            controls.Children.Add(Btn("载入推荐",()=>{dc.SelectedIndex=Array.IndexOf(rates,defaults.DC);ac.SelectedIndex=Array.IndexOf(rates,defaults.AC);}));
            bool allow=installed&&!tx.Pending;
            save.IsEnabled=on.IsEnabled=allow;
            if(!installed)prefs.Children.Add(Text("自动切换需从已安装的社区版启用。",13));
            var manual=Box(body,"临时切换","使用当前分辨率下的原生模式。手动切换不修改两侧偏好，下一次电源事件可重新同步。");
            var group=Row(manual);
            var choice=ListBoxFor(group,"目标刷新率",labels,Array.IndexOf(rates,s.Drr==true?0:s.DesktopHz));
            var button=Btn("切换一次",()=>{
                int index=choice.SelectedIndex;
                if(index<0){status.Text="请选择目标刷新率。";return;}
                if(!Confirm("手动切换","切换至 "+labels[index]+" 可能闪屏。继续吗？"))return;
                Reload(()=>DisplayTask.Execute(rates[index]),"显示已核对。");
            });
            button.VerticalAlignment=VerticalAlignment.Bottom;
            button.IsEnabled=!demo&&!tx.Pending;group.Children.Add(button);
            manual.Children.Add(Text(rates.Contains(0)?"DRR 使用 60 Hz 逻辑刷新和 120 Hz 信号。若希望减少物理切换，可尝试插电 120 Hz。":"仅已验证的内屏开放 DRR 60 / 120 Hz。其他面板使用驱动提供的固定刷新率。",13));
        }
    }
}
