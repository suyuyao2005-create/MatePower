using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MatePower
{
    // Power setting identifiers are Windows settings, never hardware register addresses.
    public sealed class Setting
    {
        public const string Processor = "54533251-82be-4824-96c1-47b60b740d00";
        public readonly string Key, Title, Unit;
        public readonly Guid Id, Group;
        public readonly int Min, Max;

        public Setting(string key, string title, string id, int min, int max, string unit = "", string group = Processor)
        {
            Key = key; Title = title; Min = min; Max = max; Unit = unit;
            Id = new Guid(id); Group = new Guid(group);
        }

        public void Check(int v)
        {
            if (v < Min || v > Max || (Unit == "MHz" && v > 0 && v < 400))
                throw new ArgumentException(Title + " 超出支持范围。");
        }

        public string Format(int v)
        {
            if (Unit == "MHz" && v == 0) return "不限";
            if (Key == "Boost") return new[] { "关", "开启", "积极", "高效率", "高效积极", "积极且有保障", "高效积极且有保障" }[v];
            if (Key == "GPU") return new[] { "节能", "平衡", "性能" }[v];
            if (Key == "Auto") return v == 1 ? "开" : "关";
            if (Key == "Cool") return v == 1 ? "主动" : "被动";
            if (Key == "Long" || Key == "Short")
                return new[] { "全部核心", "仅性能核", "优先性能核", "仅能效核", "优先能效核", "自动" }[v];
            return v + Unit;
        }

        public static readonly Setting[] All = {
            new Setting("Epp0","能效偏好 · 0","36687f9e-e3a5-4dbf-b1dc-15eb381c6863",0,100),
            new Setting("Epp1","能效偏好 · 1","36687f9e-e3a5-4dbf-b1dc-15eb381c6864",0,100),
            new Setting("Max0","最大状态 · 0","bc5038f7-23e0-4960-96da-33abaf5935ec",1,100,"%"),
            new Setting("Max1","最大状态 · 1","bc5038f7-23e0-4960-96da-33abaf5935ed",1,100,"%"),
            new Setting("Min0","最小状态 · 0","893dee8e-2bef-41e0-89c6-b55d0929964c",0,100,"%"),
            new Setting("Min1","最小状态 · 1","893dee8e-2bef-41e0-89c6-b55d0929964d",0,100,"%"),
            new Setting("MHz0","频率请求 · 0","75b0ae3f-bce0-45a7-8c89-c9611c25e100",0,10000,"MHz"),
            new Setting("MHz1","频率请求 · 1","75b0ae3f-bce0-45a7-8c89-c9611c25e101",0,10000,"MHz"),
            new Setting("Boost","睿频策略","be337238-0d82-4146-a960-4f3749d470c7",0,6),
            new Setting("Auto","自主调频","8baa4a8a-14c6-4451-8e8b-14bdbd197537",0,1),
            new Setting("Park","性能核可用上限","ea062031-0e34-4ff1-9b6d-eb1059334029",0,100,"%"),
            new Setting("Long","长线程调度","93b8b6dc-0698-4d1c-9ee4-0644e900c85d",0,5),
            new Setting("Short","短线程调度","bae08b81-2d5e-4688-ad6a-13243356654b",0,5),
            new Setting("Cool","散热策略","94d3a615-a899-4ac5-ae2b-e4d8f634367f",0,1),
            new Setting("GPU","Intel 核显偏好","3619c3f2-afb2-4afc-b0e9-e7fef372de36",0,2,"","44f3beca-a7c0-460e-9df2-bb8b99e0cba6")
        };
    }

    public sealed class Observation
    {
        public Setting Field;
        public bool AC;
        public Guid Layer;
        public int Value;
        public string Id { get { return (AC ? "AC." : "DC.") + Field.Key; } }
    }

    public sealed class Snapshot
    {
        public string Maker="", Model="", Cpu="", Gpu="", Arch="", Vendor="", Display="";
        public int Build, Cores, Threads, DesktopHz, SignalHz;
        public bool? Battery, Online, Drr;
        public double? RemainingWh, DesignWh, FullWh, Watts;
        public int? Charge;
        public Guid Plan;
        public Guid? ACMode, DCMode, Effective;
        public bool Mobile, Virtual, Demo, Saver, Absolute, NativeRate;
        public readonly Dictionary<int,int> Classes = new Dictionary<int,int>();
        public readonly Dictionary<int,ulong> Masks = new Dictionary<int,ulong>();
        public readonly Dictionary<int,int> Rated = new Dictionary<int,int>();
        public readonly SortedSet<int> Rates = new SortedSet<int>();
        public readonly Dictionary<string,Observation> Fields = new Dictionary<string,Observation>();
        public readonly List<string> Notes = new List<string>();

        public bool Hybrid { get { return Classes.Count > 1; } }
        public bool Mapped
        {
            get
            {
                return Arch == "x64" && !Virtual && Maker.Trim().Equals("HUAWEI",StringComparison.OrdinalIgnoreCase)
                    && Model.Trim().Equals("ENZH-XX",StringComparison.OrdinalIgnoreCase)
                    && Vendor == "GenuineIntel" && Regex.IsMatch(Cpu,@"\b125H\b",RegexOptions.IgnoreCase)
                    && Cores == 14 && Threads == 18 && Classes.Count == 2
                    && Classes.ContainsKey(0) && Classes[0]==10 && Classes.ContainsKey(1) && Classes[1]==8
                    && Mobile && Battery==true;
            }
        }

        public Guid? Mode(bool ac) { return ac ? ACMode : DCMode; }

        public string Block(bool ac)
        {
            if (Demo) return "示例模式仅供浏览";
            if (Arch!="x64" || Build<19041 || Virtual) return "该平台仅提供诊断";
            if (String.IsNullOrWhiteSpace(Maker) || String.IsNullOrWhiteSpace(Model) || String.IsNullOrWhiteSpace(Cpu)) return "机型不完整，仅提供诊断";
            if (Vendor!="GenuineIntel" && Vendor!="AuthenticAMD") return "未知处理器平台，仅提供诊断";
            if (Cores<=0 || Threads<Cores || !Classes.ContainsKey(0) || (Hybrid && !Classes.ContainsKey(1)) || Classes.Count<1 || Classes.Count>2 || Classes.Values.Sum()!=Threads)
                return "核心拓扑不完整或超出适配范围";
            if (!ac && (!Mobile || Battery!=true)) return "未确认移动设备和有效电池，不写入离电参数";
            if (Plan==Guid.Empty || !Mode(ac).HasValue) return "无法确认电源计划或覆盖层";
            if (!Fields.Values.Any(v=>v.AC==ac)) return "没有可核验的策略项";
            return "";
        }
        public int? Get(bool ac,string key)
        {
            Observation x;
            return Fields.TryGetValue((ac?"AC.":"DC.")+key,out x)?(int?)x.Value:null;
        }
        public string Identity(bool ac)
        {
            return String.Join("|",Arch,Vendor,Maker,Model,Cpu,Cores,Threads,Build,Plan,ac,Mode(ac),
                String.Join(",",Classes.OrderBy(x=>x.Key).Select(x=>x.Key+"="+x.Value)));
        }
    }

    public sealed class Rule
    {
        public string Tag, Title, Description;
        public Rule(string tag,string title,string text){Tag=tag;Title=title;Description=text;}
    }
    public sealed class Choice
    {
        public Observation Source;
        public int Target;
        public string Reason;
        public bool Changed {get{return Source.Value!=Target;}}
    }
}
