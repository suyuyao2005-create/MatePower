using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace MatePower
{
    public sealed partial class App
    {
        void EditProfile(bool ac,List<Choice> proposed){
            if(!demo&&(tx.Pending||s.Block(ac)!=""))return;
            Profiles library;
            try{library=demo?null:new Profiles(folder,s,ac);}
            catch(Exception e){status.Text="无法读取自定义配置。"+e.Message;return;}
            var rows=ManualPolicy.Options(s,ac);
            if(rows.Count==0){status.Text="当前没有可编辑项。";return;}
            body.Children.Clear();Get<ScrollViewer>("Scroller").ScrollToTop();
            var top=Box(body,(ac?"插电":"离电")+"    /    高级自定义",
                "以当前值为起点。载入、编辑和另存不会写入电源计划。显示偏好请在「显示与切换」单独设置。",true);
            var navs=Row(top);
            navs.Children.Add(Btn("返回策略",()=>Render()));
            var fields=Box(body,"可用参数","频率 0 表示不限，其余按 MHz 填写。状态和 EPP 取值不超过 100。");
            var set=new Dictionary<string,Action<int>>();
            var read=new Dictionary<string,Func<int>>();
            foreach(var r in rows){
                var o=r.Source;var f=o.Field;
                var line=new DockPanel{Margin=new Thickness(0,5,0,5)};
                fields.Children.Add(line);
                var label=Text(Advisor.Label(s,f),14,"193D43",true);label.Width=173;line.Children.Add(label);
                if(f.Max<=6){
                    var c=new ComboBox{ItemsSource=Enumerable.Range(f.Min,f.Max-f.Min+1).Select(f.Format).ToArray(),SelectedIndex=o.Value-f.Min,Width=145,Padding=new Thickness(6)};
                    read[f.Key]=()=>c.SelectedIndex+f.Min;set[f.Key]=v=>c.SelectedIndex=v-f.Min;
                    line.Children.Add(c);
                }else{
                    var b=new TextBox{Text=o.Value.ToString(),Width=145,Padding=new Thickness(7,4,7,4),MaxLength=5};
                    set[f.Key]=v=>b.Text=v.ToString();
                    read[f.Key]=()=>{int val;if(!Int32.TryParse(b.Text,out val))throw new IOException(f.Title+" 需要整数。");return val;};
                    line.Children.Add(b);
                }
                line.Children.Add(Text("     当前   "+f.Format(o.Value),13));
            }
            Action<List<Choice>> fill=values=>{
                foreach(var r in rows){
                    var a=values.FirstOrDefault(c=>c.Source.Id==r.Source.Id);
                    set[r.Source.Field.Key](a==null?r.Source.Value:a.Target);
                }
                status.Text="已载入草稿，尚未应用。";
            };
            Func<List<Choice>> draft=()=>{
                foreach(var r in rows)r.Target=read[r.Source.Field.Key]();
                return ManualPolicy.Bind(s,ac,rows);
            };
            navs.Children.Add(Btn("载入当前档建议",()=>fill(proposed)));
            navs.Children.Add(Btn("重置为当前值",()=>fill(new List<Choice>())));
            if(!ac&&s.Mapped){
                navs.Children.Add(Btn("增强日常",()=>{
                    var plus=Advisor.Propose(s,"B");
                    foreach(var item in plus){
                        string key=item.Source.Field.Key;
                        if(key=="MHz0")item.Target=1800;
                        if(key=="Max0")item.Target=100;
                        if(key.StartsWith("Epp"))item.Target=75;
                    }
                    fill(plus);
                }));
                top.Children.Add(Text("增强日常尚未完成独立整机能耗验证。",13,"925315"));
            }
            var group=Box(body,"我的配置","按设备、计划和供电侧分开保存。输入同名可更新。");
            var inputs=Row(group);
            var names=ListBoxFor(inputs,"已保存",demo?new string[0]:library.Names,-1);
            var col=new StackPanel();inputs.Children.Add(col);col.Children.Add(Text("配置名称",13));
            var name=new TextBox{Width=186,MaxLength=32,Padding=new Thickness(6)};col.Children.Add(name);
            group.IsEnabled=!demo;
            var buttons=Row(group);
            Action<Action> safe=act=>{try{act();}catch(Exception ex){status.Text=ex.Message;}};
            buttons.Children.Add(Btn("载入",()=>safe(()=>{
                if(names.SelectedItem==null)throw new IOException("请先选择配置。");
                name.Text=(string)names.SelectedItem;fill(library.Load(name.Text));
            })));
            buttons.Children.Add(Btn("另存 / 更新",()=>safe(()=>{
                string title=name.Text.Trim();
                if(library.Names.Contains(title,StringComparer.OrdinalIgnoreCase)&&!Confirm("更新配置","覆盖已保存的「"+title+"」？"))return;
                library.Save(title,draft());names.ItemsSource=library.Names;names.SelectedItem=title;
                status.Text="配置已保存，未改变 Windows 参数。";
            })));
            buttons.Children.Add(Btn("删除所选",()=>safe(()=>{
                if(names.SelectedItem==null)throw new IOException("请先选择配置。");
                string title=(string)names.SelectedItem;
                if(!Confirm("删除配置","删除「"+title+"」？不会改变当前策略。"))return;
                library.Save(title,null);names.ItemsSource=library.Names;name.Clear();status.Text="已删除所选配置。";
            })));
            var actions=Row(body);
            actions.Children.Add(Btn("核对并应用自定义配置",()=>safe(()=>{
                var data=draft();var diff=data.Where(x=>x.Changed).ToList();
                if(diff.Count==0){status.Text="各项与当前值一致。";return;}
                string detail=String.Join("\n",diff.Select(x=>Advisor.Label(s,x.Source.Field)+"    "+x.Source.Field.Format(x.Source.Value)+" → "+x.Source.Field.Format(x.Target)));
                if(!Confirm(ac?"保存插电参数":"保存离电参数",detail+"\n\n这会刷新当前计划，可能影响性能、温度和耗电。继续吗？"))return;
                Reload(()=>tx.Apply(s,ac?"V":"U",diff.Select(x=>x.Source.Id),false,data),"已保存并回读，可在备份与恢复页撤销。");
            }),true));
            actions.Children[0].IsEnabled=!demo;
            actions.Children.Add(Btn("返回策略",()=>Render()));
        }
    }
}
