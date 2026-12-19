using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Markup;

namespace MatePower
{
    public sealed partial class App
    {
        static readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MatePowerCommunity");
        static readonly string resultPath=Path.Combine(folder,"comparison.txt");
        readonly IStore store=new PowerStore();
        readonly Transaction tx;
        readonly bool demo;
        readonly Window w;
        readonly StackPanel body,nav;
        readonly Button scan,export;
        readonly TextBlock status;
        readonly string[] titles={"设备诊断","策略预览","本机校准","备份与恢复","电池与反馈","显示与切换","应用占用"};
        Snapshot s;
        int page,mode=1;
        bool busy,exit;
        CancellationTokenSource stop;
        Calibration.Result local;
        public App(bool simulate,bool welcome){
            demo=simulate;tx=new Transaction(store,folder);
            using(var stream=typeof(App).Assembly.GetManifestResourceStream("Shell.xaml"))w=(Window)XamlReader.Load(stream);
            if(welcome)page=2;
            w.MaxHeight=Math.Max(480,SystemParameters.WorkArea.Height);
            w.MaxWidth=Math.Max(770,SystemParameters.WorkArea.Width);
            body=Get<StackPanel>("Body");nav=Get<StackPanel>("Navigation");
            status=Get<TextBlock>("Status");scan=Get<Button>("Scan");export=Get<Button>("Export");
            scan.Click+=delegate{Reload();};
            export.Click+=delegate{Export();};
            w.ContentRendered+=delegate{if(s==null&&!busy)Reload();};
            w.StateChanged+=delegate{if(measuringApps&&w.WindowState==WindowState.Minimized&&stop!=null)stop.Cancel();};
            w.Closing+=(sender,args)=>{
                if(!busy)return;
                if(stop!=null){exit=true;Cancel();args.Cancel=true;}
                else if(changing){args.Cancel=true;status.Text="正在核对事务，请稍候。";}
            };
        }
        T Get<T>(string name) where T:class{return (T)w.FindName(name);}
        static Brush Ink(string color){return (Brush)new BrushConverter().ConvertFromString("#"+color);}
        static TextBlock Text(string text,double size=14,string color="506970",bool bold=false){
            return new TextBlock{Text=text,FontSize=size,Foreground=Ink(color),TextWrapping=TextWrapping.Wrap,
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,Margin=new Thickness(0,3,0,3)};
        }
        static Button Btn(string label,Action action,bool primary=false){
            var b=new Button{Content=label,Margin=new Thickness(0,4,8,4)};
            if(primary){b.Background=b.BorderBrush=Ink("067862");b.Foreground=Brushes.White;}
            b.Click+=delegate{action();};return b;
        }
        static StackPanel Box(Panel parent,string title="",string desc="",bool accent=false){
            var p=new StackPanel();
            parent.Children.Add(new Border{Child=p,Padding=new Thickness(17,12,17,12),CornerRadius=new CornerRadius(12),
                Background=Ink(accent?"E0F4EE":"FFFFFF"),BorderBrush=Ink(accent?"C6EAE0":"E0E9E9"),
                BorderThickness=new Thickness(1),Margin=new Thickness(0,0,0,11)});
            if(title!="")p.Children.Add(Text(title,16,accent?"065D50":"183940",true));
            if(desc!="")p.Children.Add(Text(desc));
            return p;
        }
        static WrapPanel Row(Panel p){var r=new WrapPanel();p.Children.Add(r);return r;}
        void Go(int index){page=index;Render();}
        bool Confirm(string title,string text){
            return MessageBox.Show(w,text,title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        bool changing;
        void Reload(Action work=null,string message="已完成只读识别。未自动应用设置。"){
            if(busy)return;
            busy=true;changing=work!=null;
            nav.IsEnabled=body.IsEnabled=scan.IsEnabled=export.IsEnabled=false;
            status.Text=changing?"正在执行并核对更改…":"正在读取本机信息…";
            ThreadPool.QueueUserWorkItem(delegate{
                string note=message;
                Snapshot next=null;
                try{if(work!=null)work();}catch(Exception ex){note=ex.Message;}
                try{next=demo?Example.Create():store.Scan();}catch(Exception ex){note+="  识别失败。"+ex.Message;}
                if(w.Dispatcher.HasShutdownStarted)return;
                w.Dispatcher.BeginInvoke(new Action(delegate{
                    busy=changing=false;
                    s=next;scan.IsEnabled=true;
                    body.IsEnabled=nav.IsEnabled=export.IsEnabled=s!=null;
                    if(s==null){body.Children.Clear();status.Text=note;return;}
                    local=demo?null:Calibration.Load(resultPath,s);
                    deepDC=demo?Example.Simulated(s):DeepTrial.Load(DeepTrial.FileName(folder,false),s,false);
                    deepAC=demo?null:DeepTrial.Load(DeepTrial.FileName(folder,true),s,true);
                    if(!demo&&tx.Pending){
                        page=3;note+="  有中断事务，恢复前暂停写入。";exit=false;
                    }
                    if(mode==4 && (local==null||!local.Favor))mode=1;
                    if(!s.Mobile || s.Battery!=true)mode=3;
                    status.Text=demo?"模拟设备  ·  无硬件访问和策略写入":note;
                    Render();if(exit)w.Close();
                }));
            });
        }
        void Render(){
            nav.Children.Clear();body.Children.Clear();
            for(int i=0;i<titles.Length;i++){
                int dest=i;
                var b=Btn("0"+(i+1)+"     "+titles[i],()=>Go(dest));
                b.HorizontalContentAlignment=HorizontalAlignment.Left;
                b.Background=b.BorderBrush=Ink(i==page?"20494E":"102D33");
                b.Foreground=Ink(i==page?"7BF2D2":"DEEDED");
                b.Margin=new Thickness(0,0,0,7);b.Padding=new Thickness(15,13,10,13);
                nav.Children.Add(b);
            }
            Get<TextBlock>("Heading").Text=titles[page];
            Get<TextBlock>("Subtitle").Text=(demo?"模拟设备   /   ":"")+new[]{
                "按需读取，识别结果仅保存在当前窗口",
                "先核对差异，再决定哪些参数交给 Windows 保存",
                "可跳过  ·  快速初筛约 2–5 分钟  ·  插电复核约 2 分钟",
                "初始值、多步撤销和未完成的事务",
                "按需查看容量、续航预算和可分享的兼容性报告",
                "单内屏  ·  保存偏好与立即切换分开操作",
                "手动短测  ·  不写入应用设置，不保存进程列表"
            }[page];
            if(page==0)Overview();else if(page==1)Plans();else if(page==2)Trial();else if(page==3)Recovery();else if(page==4)Health();else if(page==5)DisplayPage();else ActivityPage();
            Get<ScrollViewer>("Scroller").ScrollToTop();
        }
        static string Number(double? v,string unit){return v.HasValue?v.Value.ToString("0.##")+unit:"—";}
        static string Hz(int v){return v>1?v+" Hz":"—";}
        static string Layer(Guid? id){
            if(!id.HasValue)return "未识别";
            if(id==Guid.Empty)return "基础计划";
            if(id==new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a"))return "最佳能效";
            if(id==new Guid("ded574b5-45a0-4f42-8737-46345c09c238"))return "最佳性能";
            return "其他覆盖层";
        }
        string Values(bool ac,string key){
            var values=new List<string>();
            foreach(string suffix in s.Hybrid?new[]{"0","1"}:new[]{"0"}){
                Observation o;
                values.Add(s.Fields.TryGetValue((ac?"AC.":"DC.")+key+suffix,out o)?o.Field.Format(o.Value):"—");
            }
            return String.Join(" / ",values);
        }
        void Overview(){
            var intro=Box(body,(s.Maker+" "+s.Model).Trim()==""?"未识别机型":(s.Maker+" "+s.Model).Trim(),
                s.Cpu+"    ·    "+s.Cores+" 核 / "+s.Threads+" 线程    ·    "+s.Arch+"    ·    Windows "+s.Build,true);
            intro.Children.Add(Text(s.Gpu+"    ·    "+
                (s.Mapped?"参考机型匹配":s.Block(false)!=""&&s.Block(true)!=""?"仅预览":"通用策略"),13,"196957"));
            var actions=Row(intro);actions.Children.Add(Btn("查看建议参数",()=>Go(1),true));
            actions.Children.Add(Btn("校准向导",()=>Go(2)));
            actions.Children.Add(Btn("电池与反馈",()=>Go(4)));
            if(deepDC!=null || deepAC!=null)intro.Children.Add(Text(demo?"已载入模拟对照，四档数据均为虚构。":"已载入本机对照。策略预览可在本机组合和内置参数间切换。",13,"086B5D"));
            var metrics=new UniformGrid{Columns=3};body.Children.Add(metrics);
            Action<string,string,string> metric=(title,value,detail)=>{
                var tile=Box(metrics);tile.Children.Add(Text(title,13));tile.Children.Add(Text(value,21,"143B40",true));
                tile.Children.Add(Text(detail,12));};
            metric("电源",s.Online==true?"插电":s.Online==false?"电池供电":"未知",
                s.Battery==true&&s.Charge.HasValue?"电量 "+s.Charge+"%":"无可靠电量读数");
            metric("放电功率",Number(s.Watts," W"),"单次读数");
            metric("满充容量",Number(s.FullWh," Wh"),"设计 "+Number(s.DesignWh," Wh"));
            var cpu=Box(body,"处理器    /    当前模式  "+Layer(s.Effective));
            foreach(bool ac in new[]{false,true}){
                if(!ac && (!s.Mobile||s.Battery!=true))continue;
                cpu.Children.Add(Text((ac?"插电":"离电")+"  "+Layer(s.Mode(ac))+"     EPP  "+Values(ac,"Epp")+
                    "     上限  "+Values(ac,"MHz")+"     最大状态  "+Values(ac,"Max"),13));
            }
            cpu.Children.Add(Text((s.Hybrid?(s.Mapped?"顺序为 E / P。":"顺序为类别 0 / 1。"):"")+"所列为计划请求，实际频率受固件、温度和负载影响。",12));
            var panel=Box(body,"显示    /    "+(s.Display==""?"未读取":s.Display),
                "桌面逻辑  "+Hz(s.DesktopHz)+"     活动信号  "+Hz(s.SignalHz)+"     DRR  "+(s.Drr==null?"未知":s.Drr==true?"开":"关"));
            panel.Children.Add(Text("当前分辨率的驱动列表    "+(s.Rates.Count>0?String.Join(" · ",s.Rates)+" Hz":"未读取")+"    /    仅供参考",13));
            panel.Children.Add(Btn("显示与切换",()=>Go(5)));
            if(local!=null)Box(body,"本机最近一次有效对照",local.Summary,true);
            foreach(var rule in Advisor.Audit(s))Box(body,rule.Tag+"    /    "+rule.Title,rule.Description);
        }
        void Export(){
            var d=new Microsoft.Win32.SaveFileDialog{FileName="MatePower-summary.txt",Filter="文本文件|*.txt"};
            try{
                if(d.ShowDialog(w)==true){File.WriteAllText(d.FileName,(demo?"模拟数据\r\n":"")+Advisor.Report(s)+DeepReport(),Encoding.UTF8);
                    status.Text="摘要已保存。对外分享前请检查硬件特征。";}
            }catch(Exception ex){status.Text=ex.Message;}
        }
        [STAThread]
        static void Main(string[] args){
            if(args.Length==1&&args[0]=="--display-sync"){Environment.ExitCode=DisplayTask.Background();return;}
            try{
                using(var one=new SingleWindow()){
                    if(!one.First)return;
                    using(Edition.Lock()){
                        var application=new Application();
                        var app=new App(args.Contains("--demo"),args.Contains("--welcome"));
                        one.Bind(app.w);application.Run(app.w);
                    }
                }
            }catch(Exception ex){MessageBox.Show(ex.Message,"MatePower Community");}
        }
    }
}
