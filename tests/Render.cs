using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Render only the synthetic model. No native window, message pump, or power API.
static class Render
{
    [STAThread] static int Main(string[] args){
        try{
            var assembly=Assembly.LoadFrom(Path.GetFullPath(args[0]));
            var type=assembly.GetType("MatePower.App");
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var app=Activator.CreateInstance(type,new object[]{true,false});
            var w=(Window)type.GetField("w",flags).GetValue(app);
            object fake=assembly.GetType("MatePower.Example").GetMethod("Create").Invoke(null,null);
            type.GetField("s",flags).SetValue(app,fake);
            var synthetic=assembly.GetType("MatePower.Example").GetMethod("Simulated").Invoke(null,new[]{fake});
            type.GetField("deepDC",flags).SetValue(app,synthetic);
            ((TextBlock)w.FindName("Status")).Text="模拟设备   ·   虚构数据，未访问传感器或修改系统设置";
            Directory.CreateDirectory(args[1]);
            var content=(FrameworkElement)w.Content;
            content.SetValue(Panel.BackgroundProperty,w.Background);
            for(int i=0;i<8;i++){
                type.GetMethod("Go",flags).Invoke(app,new object[]{i==7?1:i});
                if(i==7){
                    var proposal=assembly.GetType("MatePower.Advisor").GetMethod("Propose").Invoke(null,new object[]{fake,"B"});
                    type.GetMethod("EditProfile",flags).Invoke(app,new object[]{false,proposal});
                }
                foreach(int width in new[]{800,1050}){
                    const int height=750;
                    content.Measure(new Size(width,height));
                    content.Arrange(new Rect(0,0,width,height));content.UpdateLayout();
                    if(content.ActualWidth>width+1)throw new Exception("Page too wide");
                    if(width==800)continue;
                    var target=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                    target.Render(content);
                    var encoder=new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(target));
                    using(var stream=File.Create(Path.Combine(args[1],"demo-"+i+".png")))encoder.Save(stream);
                }
            }
            Console.WriteLine("Rendered eight synthetic views");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex.GetBaseException().Message);return 1;}
    }
}
