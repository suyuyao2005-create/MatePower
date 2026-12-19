using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MatePower
{
    public sealed partial class App
    {
        static void Plot(Panel parent,DeepResult result){
            if(result.Points==null||result.Points.Length<2)return;
            var points=result.Points;
            var graph=new Canvas{Width=660,Height=174,Background=Ink("F6FAF9"),ClipToBounds=true};
            Action<UIElement,double,double> at=(v,x,y)=>{Canvas.SetLeft(v,x);Canvas.SetTop(v,y);graph.Children.Add(v);};
            double min=Math.Max(0,Math.Floor(points.Min(x=>x.Power)-.4));
            double max=Math.Max(min+2,Math.Ceiling(points.Max(x=>x.Power)+.4));
            double peak=Math.Max(120,Math.Ceiling(points.Max(x=>x.Throughput)/20)*20);
            at(Text("相对吞吐",12,"315A5C",true),12,1);
            for(int i=0;i<=4;i++){
                double y=137-i*26;
                at(new Border{Background=Ink("D9E7E3"),Height=1,Width=548},69,y);
                at(Text((peak*i/4).ToString("0")+"%",11),18,y-11);
                at(Text((min+(max-min)*i/4).ToString("0.#")+" W",11),55+137*i,142);
            }
            string[] colors={"355B71","087D66","93610B","6C54AC"};
            foreach(var p in points){
                var dot=new System.Windows.Shapes.Ellipse{Width=14,Height=14,Stroke=Ink(colors[p.Level]),
                    StrokeThickness=2.5,Fill=p.Reliable?Ink(colors[p.Level]):Brushes.White,
                    ToolTip=DeepPolicy.Names[p.Level]+"   "+p.Power.ToString("0.00")+" W    "+p.Throughput.ToString("0.0")+"%"};
                at(dot,62+548*(p.Power-min)/(max-min),130-104*p.Throughput/peak);
            }
            parent.Children.Add(new Viewbox{Child=graph,MaxHeight=186,Margin=new Thickness(0,8,0,4)});
            var legend=Row(parent);
            foreach(var p in points)legend.Children.Add(Text((p.Reliable?"● ":"○ ")+DeepPolicy.Names[p.Level]+"    ",13,colors[p.Level],true));
            parent.Children.Add(Text("横轴为整机放电功率。原设置吞吐为 100%，双类按 40% / 60% 加权。空心点表示证据不足。",12));
        }
        void Backups(){
            var intro=Box(body,"初始设置    /    仅限本机和当前计划",
                "安装时记录可管理的参数。便携版在首次写入对应侧前记录。恢复只处理本软件保存过且未被外部改动的项，其他项保持原样。",true);
            if(demo){intro.Children.Add(Text("演示模式不读取本地恢复记录。"));return;}
            var create=Btn("补齐当前计划的备份",()=>{
                if(Confirm("记录可用的初始值？","只补充从未记录的字段，不覆盖已保存的初始值。不会修改电源设置。"))
                    Reload(()=>tx.Capture(store.Scan()),"已检查本机可管理参数。");
            });
            create.IsEnabled=!tx.Pending && (s.Block(false)==""||s.Block(true)=="");intro.Children.Add(create);
            foreach(bool side in new[]{false,true}){
                bool ac=side;
                try{
                    if(s.Block(ac)!=""){Box(body,RecoveryBook.Side(ac)+"    /    只读",s.Block(ac));continue;}
                    var book=tx.Book(s,ac);
                    if(!book.Exists){Box(body,RecoveryBook.Side(ac)+"    /    尚未记录","首次保存前自动建立当前侧的备份。");continue;}
                    var box=Box(body,RecoveryBook.Side(ac)+"    /    已备份 "+book.Fields+" 项",
                        "可撤销 "+book.Depth+" 步    ·    恢复初始设置会清空本侧撤销历史。");
                    var changes=book.Preview(s);
                    if(changes.Count==0){box.Children.Add(Text("没有需要恢复的已管理参数。",13,"096A56"));continue;}
                    var summary=RecoveryBook.Summary(s,changes);
                    box.Children.Add(Text(summary,13));
                    var b=Btn("恢复"+RecoveryBook.Side(ac)+"初始值",()=>{
                        if(Confirm("还原 "+changes.Count+" 项？",summary+"\n\n请核对上方目标值。本侧撤销历史将清空。"))
                            Reload(()=>tx.Reset(s,ac),"已恢复初始设置并逐项回读。");
                    });
                    b.IsEnabled=!tx.Pending;box.Children.Add(b);
                }catch(Exception ex){Box(body,RecoveryBook.Side(ac)+"    /    恢复保护",ex.Message);}
            }
        }

        void Health(){
            var top=Box(body,"电池与续航预算",
                !s.FullWh.HasValue?"容量数据不完整时跳过估算。":"剩余 "+Number(s.RemainingWh," Wh")+"    /    满充 "+Number(s.FullWh," Wh")+
                "    /    设计 "+Number(s.DesignWh," Wh"),true);
            if(s.FullWh>0 && s.DesignWh>0){
                double ratio=s.FullWh.Value/s.DesignWh.Value;
                top.Children.Add(Text("满充 / 设计容量    "+ratio.ToString("P1")+"    ·    单次报告无法确诊健康状态。",13));
            }
            if(s.RemainingWh>0 && s.FullWh>0){
                double[] use={5,7,10,15};
                var box=Box(body,"不同平均负载下还能用多久","按当前剩余容量预留满充容量的 10%。恒定负载假设，未运行测试。");
                foreach(double watts in use){
                    var row=new DockPanel{Margin=new Thickness(0,6,0,6)};
                    var label=Text(watts+" W",13);label.Width=60;row.Children.Add(label);
                    var time=Text(Compatibility.Hours(s.RemainingWh,s.FullWh,watts),14,"095A4B",true);
                    time.Width=102;DockPanel.SetDock(time,Dock.Right);row.Children.Add(time);
                    var track=new Grid{Height=8,Margin=new Thickness(0,0,15,0)};
                    double hours=Math.Max(0,s.RemainingWh.Value-.1*s.FullWh.Value)/watts;
                    double fraction=hours==0?0:5.0/watts;
                    track.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(fraction,GridUnitType.Star)});
                    track.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1-fraction,GridUnitType.Star)});
                    track.Children.Add(new Border{Background=Ink("119577"),CornerRadius=new CornerRadius(4)});
                    row.Children.Add(track);box.Children.Add(row);
                }
            }
            var report=Box(body,"兼容性反馈    /    分享前请核对",
                "只列出系统大类、处理器厂商类别、接口可用性和参数所在层。不包含机型、序列号、具体数值、应用、账户、路径或校准结果。硬件组合仍可能具有辨识度。");
            var json=Compatibility.Json(s);
            var view=new TextBox{Text=json,IsReadOnly=true,FontFamily=new FontFamily("Consolas"),
                FontSize=13,Height=164,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(10),
                BorderBrush=Ink("DCE6E7"),Margin=new Thickness(0,8,0,8)};
            report.Children.Add(view);
            report.Children.Add(Btn("保存当前预览为 JSON",()=>{
                var file=new Microsoft.Win32.SaveFileDialog{FileName="MatePower-compatibility.json",Filter="JSON 文件|*.json"};
                try{if(file.ShowDialog(w)==true){
                    File.WriteAllText(file.FileName,json,new UTF8Encoding(false));
                    status.Text="已在本机保存兼容性报告，未上传。";
                }}catch(Exception ex){status.Text=ex.Message;}
            },true));
        }
    }
}
