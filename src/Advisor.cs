using System;
using System.Collections.Generic;
using System.Linq;

namespace MatePower
{
    public static class Advisor
    {
        public static readonly string[] Modes = {"A   阅读","B   日常","C   计算","D   插电"};
        public static readonly string[] Purpose = {
            "静态阅读与课堂笔记。限制爆发负载，长计算可能变慢。",
            "日常学习和轻办公。均衡响应与后台活动，默认离电候选。",
            "集中计算与编译。缩短任务用时不一定降低固定窗口整机耗电。",
            "接通适配器后优先响应。可能增大风扇噪声和发热。"
        };

        public static List<Rule> Audit(Snapshot s)
        {
            var list=new List<Rule>();
            Action<string,string,string> add=(tag,name,msg)=>list.Add(new Rule(tag,name,msg));
            string dc=s.Block(false),ac=s.Block(true);
            if (dc!=""&&!s.Demo) add("范围","离电侧只读",dc+"。");
            if (ac!=""&&!s.Demo) add("范围","插电侧只读",ac+"。");
            if (s.Mapped) add("机型","命中 GT 14 · 125H 参考配置","复用了该机型的处理器策略。请核对驱动、固件、温度与实际用途。");
            else if (s.Hybrid) add("机型","检测到多种核心能效类别","类别编号不能直接推断 P、E 或 LP E 拓扑。通用策略不写入指定 MHz、停放比例或调度偏好。");
            else add("机型","使用通用建议","保留本机的频率上限、散热和显卡策略。是否可以写入取决于每侧读到的 Windows 接口。");

            if (s.Battery==true && s.Mobile)
            {
                if (s.FullWh>0 && s.DesignWh>0 && s.FullWh/s.DesignWh<0.8)
                    add("电池","当前满充估计低于设计容量的 80%","容量变化会缩短续航。先对照近期电池报告，单次读数无法确定电池故障。");
                if (s.DesktopHz>60 && s.Drr!=true)
                    add("显示","桌面刷新率较高","在系统高级显示设置检查动态刷新率。固定低刷新是否省电取决于面板和驱动。");
                if (s.SignalHz>0 && s.DesktopHz>0 && s.SignalHz>s.DesktopHz+1)
                    add("显示","桌面帧率低于活动信号","桌面 "+s.DesktopHz+" Hz，信号 "+s.SignalHz+" Hz。不能据此断定面板耗电或故障。");
                if (s.Get(false,"Boost")>0)
                    add("取舍","离电允许睿频","若主要阅读，可预览 A。需要突发响应时保留当前选项。");
                if (s.Get(false,"Epp0")<40 || s.Get(false,"Epp1")<40)
                    add("取舍","离电偏好倾向性能","检查实际生效的覆盖层。较高 EPP 更偏节能，最终选择由平台决定。");
                if (s.Get(false,"Min0")>20 || s.Get(false,"Min1")>20)
                    add("核对","离电最小处理器状态较高","较大的最小请求可能减少降频空间。请先排除低延迟或厂商配置需求。");
                if (s.Get(false,"Max0")<75 || s.Get(false,"Max1")<75 || (s.Get(false,"MHz0")>0 && s.Get(false,"MHz0")<=1300))
                    add("取舍","离电计算可能受到上限约束","任务拖长可能抵消瞬时降功耗的收益。对照计算档并优先保留厂商保护。");
            }
            if (s.Get(true,"Boost")==0 || s.Get(true,"Max0")<100 || s.Get(true,"Max1")<100)
                add("取舍","插电侧存在性能约束","静音、温控或单位策略可能有意设置上限。D 档仅供需要响应速度时选择。");
            if (!s.Fields.Values.Any(x=>x.Field.Key.StartsWith("Epp")))
                add("接口","未能定位 EPP","在系统电源模式中手动检查。无法确认的设置不会进入写入清单。");
            foreach (var msg in s.Notes.Distinct()) add("接口","部分信息不可用",msg);
            return list;
        }

        // Generic proposals deliberately avoid changing MHz, maximum state, GPU,
        // thermal, parking and scheduler settings on unverified platforms.
        public static List<Choice> Propose(Snapshot s, string mode)
        {
            if (!new[]{"A","B","C","D"}.Contains(mode)) throw new ArgumentException("未知用途");
            bool ac=mode=="D", exact=s.Mapped;
            var result=new List<Choice>();
            if (!ac && (!s.Mobile || s.Battery!=true)) return result;
            Action<string,int,string> offer=(key,value,why)=>{
                Observation o;
                if (!s.Fields.TryGetValue((ac?"AC.":"DC.")+key,out o)) return;
                o.Field.Check(value);
                result.Add(new Choice {Source=o,Target=value,Reason=why});
            };
            int epp=ac?0:mode=="C"?75:mode=="A"&&!exact?80:60;
            foreach(string k in s.Hybrid?new[]{"0","1"}:new[]{"0"})
            {
                offer("Epp"+k,epp,exact?"参考机策略":"通用偏好候选");
                var min=s.Get(ac,"Min"+k);
                if(exact || (!ac && min>5 && s.Get(ac,"Max"+k)>=5))
                    offer("Min"+k,5,"保留降频空间");
                if(exact)
                {
                    bool free=ac||mode=="C";
                    offer("Max"+k,free?100:k=="0"?70:80,free?"释放状态上限":"阅读与日常限制");
                    offer("MHz"+k,free?0:k=="1"?1500:mode=="A"?1000:1300,free?"取消 MHz 请求上限":"仅参考机适用");
                }
            }
            if (exact || mode!="B") offer("Boost",ac?2:0,ac?"积极提升":"关闭睿频");
            if(exact)
            {
                offer("Auto",1,"自主调频");offer("Park",100,"保留可用核心");
                offer("Long",ac?5:4,"长线程调度");offer("Short",5,"短线程自动");
                offer("Cool",ac?1:0,"散热优先级");
                if(s.Gpu.IndexOf("Intel",StringComparison.OrdinalIgnoreCase)>=0)
                    offer("GPU",ac?2:0,"Intel 核显策略");
            }
            return result;
        }

        public static string Label(Snapshot s,Setting f)
        {
            return f.Title.Replace(" · 0",s.Mapped?" · E":s.Hybrid?" · 类 0":"")
                          .Replace(" · 1",s.Mapped?" · P":" · 类 1");
        }

        public static string Report(Snapshot s)
        {
            var lines=new List<string>{
                "MatePower Community  |  本地诊断摘要",
                "机型与处理器名称、标识符、路径、序列号、进程及时间戳均不列出。",
                "此摘要仍可能反映硬件特征，分享前请检查。",
                "适配级别  "+(s.Mapped?"参考机":"通用")+"    类别数  "+s.Classes.Count,
                "桌面 / 信号 Hz  "+(s.DesktopHz>0?s.DesktopHz.ToString():"—")+" / "+(s.SignalHz>0?s.SignalHz.ToString():"—")
            };
            foreach(var r in Audit(s))if(r.Tag!="机型")lines.Add("["+r.Tag+"] "+r.Title+"  "+r.Description);
            foreach(var mode in new[]{"A","B","C","D"}){
                var proposed=Propose(s,mode);
                lines.Add("\r\n"+mode+"    建议预览，未确认执行");
                foreach(var c in proposed)
                    lines.Add("  "+Label(s,c.Source.Field)+"  "+c.Source.Field.Format(c.Source.Value)+" → "+c.Source.Field.Format(c.Target));
            }
            return String.Join("\r\n",lines);
        }
    }
}
