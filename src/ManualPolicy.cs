using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MatePower
{
    public static class ManualPolicy
    {
        public static List<Choice> Options(Snapshot s,bool ac){
            var rows=DeepPolicy.Profile(s,ac,0);
            var keys=new HashSet<string>(rows.Select(r=>r.Source.Field.Key));
            if(s.Mapped)foreach(var r in Advisor.Propose(s,ac?"D":"B"))keys.Add(r.Source.Field.Key);
            foreach(int k in DeepPolicy.Classes(s))if(s.Get(ac,"Max"+k).HasValue)keys.Add("Min"+k);
            return Setting.All.Where(f=>keys.Contains(f.Key)&&s.Get(ac,f.Key).HasValue)
                .Select(f=>s.Fields[(ac?"AC.":"DC.")+f.Key]).Select(o=>new Choice{Source=o,Target=o.Value}).ToList();
        }
        public static List<Choice> Bind(Snapshot s,bool ac,List<Choice> input){
            var rows=Options(s,ac);
            if(rows.Count!=input.Count||rows.Count==0)throw new InvalidOperationException("可编辑字段已变化。");
            foreach(var r in rows){
                var o=r.Source;
                var a=input.Single(c=>c.Source.Id==o.Id);
                if(a.Source.Layer!=o.Layer||a.Source.Value!=o.Value)throw new IOException("原值已变化，需要重新识别。");
                o.Field.Check(a.Target);r.Target=a.Target;
            }
            foreach(int k in DeepPolicy.Classes(s)){
                var min=rows.Find(c=>c.Source.Field.Key=="Min"+k);
                var max=rows.Find(c=>c.Source.Field.Key=="Max"+k);
                if(min!=null&&max!=null&&min.Target>max.Target)throw new IOException("最小状态不能高于最大状态。");
            }
            return rows;
        }
    }

    // The displayed name never becomes a file path. Each list is scoped to a device/plan/side.
    public sealed class Profiles
    {
        readonly string file;
        readonly Snapshot snapshot;
        readonly bool ac;
        string version;
        readonly SortedDictionary<string,List<Choice>> items=new SortedDictionary<string,List<Choice>>(StringComparer.OrdinalIgnoreCase);
        public string[] Names{get{return items.Keys.ToArray();}}
        string Read(){
            Bundle.CheckFile(file);
            if(!File.Exists(file))return "";
            if(new FileInfo(file).Length>65536)throw new InvalidDataException("配置文件大小异常。");
            return File.ReadAllText(file);
        }
        static void Validate(string name){
            if(String.IsNullOrWhiteSpace(name)||name.Length>32||name.Any(Char.IsControl))throw new IOException("请输入 1 至 32 字的配置名。");
        }
        public Profiles(string root,Snapshot s,bool plugged){
            snapshot=s;ac=plugged;
            string hash=Transaction.Hash(s.Identity(ac)).Replace('/','_').Replace('+','-').Substring(0,20);
            file=Path.Combine(root,"profiles-"+hash+".txt");
            version=Read();
            if(version=="")return;
            foreach(string line in version.Split('\n')){
                var a=line.Split('|');
                string name=Encoding.UTF8.GetString(Convert.FromBase64String(a[0]));
                Validate(name);
                var data=a.Skip(1).Select(v=>v.Split('=')).ToDictionary(p=>p[0],p=>Int32.Parse(p[1]));
                var rows=ManualPolicy.Options(s,ac);
                if(rows.Count!=data.Count)throw new InvalidDataException("配置与当前设备能力不一致。");
                foreach(var r in rows)r.Target=data[r.Source.Field.Key];
                items.Add(name,ManualPolicy.Bind(s,ac,rows));
            }
        }
        public List<Choice> Load(string name){return ManualPolicy.Bind(snapshot,ac,items[name]);}
        public void Save(string name,List<Choice> input){
            Validate(name);
            if(Read()!=version)throw new IOException("配置文件已变化，请重新进入本页。");
            var next=new SortedDictionary<string,List<Choice>>(items,items.Comparer);
            if(input==null)next.Remove(name);else next[name]=ManualPolicy.Bind(snapshot,ac,input);
            if(next.Count>40)throw new IOException("每侧最多保存 40 套配置。");
            string text=String.Join("\n",next.Select(x=>Convert.ToBase64String(Encoding.UTF8.GetBytes(x.Key))+"|"+
                String.Join("|",x.Value.Select(r=>r.Source.Field.Key+"="+r.Target))));
            Transaction.Save(file,text);
            version=text;items.Clear();foreach(var p in next)items.Add(p.Key,p.Value);
        }
    }
}
