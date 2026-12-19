using System;
using System.Linq;
using System.Collections.Generic;

namespace MatePower
{
    public static class DeepPolicy
    {
        static readonly string[] keys={"Epp0","Epp1","MHz0","MHz1","Max0","Max1","Boost"};
        public static bool Allowed(string key){return keys.Contains(key);}
        public static int[] Classes(Snapshot s){return s.Hybrid?new[]{0,1}:new[]{0};}
        public static bool ValidMasks(Snapshot s){
            if(s.Threads<1 || s.Threads>64)return false;
            ulong all=0;
            foreach(int k in Classes(s)){
                ulong mask;int n;
                if(!s.Masks.TryGetValue(k,out mask)||mask==0||(mask&all)!=0||!s.Classes.TryGetValue(k,out n))return false;
                if(Enumerable.Range(0,s.Threads).Count(i=>(mask&(1UL<<i))!=0)!=n)return false;
                all|=mask;
            }
            return all==(s.Threads==64?UInt64.MaxValue:(1UL<<s.Threads)-1);
        }
        public static void ReadRatings(Snapshot s,byte[] records){
            s.Rated.Clear();
            if(!ValidMasks(s)||records.Length!=s.Threads*24)return;
            var mhz=new int[s.Threads];
            for(int i=0;i<records.Length;i+=24){
                int cpu=BitConverter.ToInt32(records,i),rate=BitConverter.ToInt32(records,i+4);
                if(cpu<0||cpu>=mhz.Length||mhz[cpu]!=0||rate<800||rate>8500)return;
                mhz[cpu]=rate;
            }
            foreach(int k in Classes(s))
                s.Rated[k]=mhz.Where((rate,i)=>(s.Masks[k]&(1UL<<i))!=0).Min();
        }
        public static string Block(Snapshot s,bool ac){
            if(s.Block(ac)!="")return s.Block(ac);
            if(s.Online!=ac)return ac?"需要插电":"需要电池供电";
            if(!ValidMasks(s))return "无法安全区分单一处理器组的核心类别";
            if(s.Saver||!s.Effective.HasValue||s.Effective!=s.Mode(ac))return "节能介入或模式不符";
            if(!ac && (!(s.Charge>=30)||!s.Absolute||!s.Watts.HasValue))return "需要至少 30% 电量及有效放电功率";
            if(!Profile(s,ac,0).Any(c=>!c.Source.Field.Key.StartsWith("Epp")))return "未识别到 EPP 以外的可调项";
            if(!Steps(ac).Any(x=>x!=0 && Profile(s,ac,x).Any(c=>c.Changed)))return "无可对照的兼容项目";
            return "";
        }
        public static int[] Steps(bool ac){return ac?new[]{0,4,4,0}:new[]{0,1,2,3,3,2,1,0};}
        public static readonly string[] Names={"原设置","节制","均衡","加速","插电性能"};
        static int Cap(Snapshot s,int k,int level){
            if(level>=3)return 0;
            if(s.Mapped)return k==1?1500:level==1?1000:1300;
            int percent=s.Hybrid&&k==0?(level==1?55:75):(level==1?65:85);
            return Math.Min(s.Rated[k],Math.Max(800,(int)Math.Round(s.Rated[k]*percent/10000.0)*100));
        }
        // Each candidate describes the entire measured subset, including unchanged values.
        public static List<Choice> Profile(Snapshot s,bool ac,int level){
            if(level<0||level>4 || (level>0 && ac!=(level==4)))throw new ArgumentException("候选与供电侧不匹配。");
            var options=new List<Choice>();
            Action<string,int> add=(key,target)=>{
                Observation o;
                if(!s.Fields.TryGetValue((ac?"AC.":"DC.")+key,out o))return;
                o.Field.Check(target);
                options.Add(new Choice{Source=o,Target=level==0?o.Value:target,Reason=Names[level]});
            };
            foreach(int k in Classes(s)){
                add("Epp"+k,new[]{0,s.Mapped?60:80,60,75,0}[level]);
                if(s.Mapped || s.Rated.ContainsKey(k))add("MHz"+k,Cap(s,k,level));
                var min=s.Get(ac,"Min"+k);
                if(min.HasValue){
                    bool efficient=s.Hybrid&&k==0;
                    int limit=s.Mapped && level<3?(efficient?70:80):
                        level==1?(efficient?65:75):level==2?(efficient?80:90):100;
                    add("Max"+k,Math.Max(min.Value,limit));
                }
            }
            add("Boost",level==4?2:level==3?1:0);
            return options;
        }

        public static List<Choice> Bind(Snapshot s,bool ac,List<Choice> input){
            var rows=Profile(s,ac,0);
            if(input.Count!=rows.Count||input.Count==0)throw new InvalidOperationException("本机能力已变化。");
            foreach(var row in rows){
                var requested=input.Single(c=>c.Source.Id==row.Source.Id);
                if(requested.Source.Layer!=row.Source.Layer || requested.Source.Value!=row.Source.Value)
                    throw new InvalidOperationException("预览参数已过期。");
                row.Source.Field.Check(requested.Target);
                row.Target=requested.Target;
            }
            return rows;
        }
        public static string Context(Snapshot s,bool ac){
            return Transaction.Hash("v2|"+s.Identity(ac)+"|"+s.Gpu+"|"+
                String.Join(",",s.Rated.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value))+"|"+
                String.Join(",",s.Masks.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value))+"|"+
                String.Join(",",s.Fields.Values.Where(o=>o.AC==ac).OrderBy(o=>o.Id)
                    .Select(o=>o.Id+"@"+o.Layer+"="+(Allowed(o.Field.Key)?"*":o.Value.ToString()))));
        }
        public static string Explain(Snapshot s,List<Choice> rows){
            return String.Join("   ·   ",rows.Select(c=>Advisor.Label(s,c.Source.Field)+" "+c.Source.Field.Format(c.Target)));
        }
    }

    public sealed class Reading
    {
        public double Low,High,Watts;
        public bool Valid(bool ac){
            return Low>0 && High>0 && Low<1e13 && High<1e13 &&
                (ac?Watts==0:Watts>0 && Watts<400);
        }
    }
    public sealed class SamplePoint
    {
        public int Level;
        public double Power,Throughput;
        public bool Reliable;
    }
    public sealed class DeepResult
    {
        public bool Quick;
        public SamplePoint[] Points;
        public bool AC;
        public string Stamp,Summary;
        public int[] Picks;
        public string[] Reasons;
        public int[] Original;
        public List<Choice> For(Snapshot s,int mode){
            if(AC!=(mode==3) || DeepPolicy.Context(s,AC)!=Stamp)throw new InvalidOperationException("校准条件不匹配。");
            int i=AC?0:mode;
            var rows=DeepPolicy.Profile(s,AC,Picks[i]);
            if(Picks[i]==0)for(int j=0;j<rows.Count;j++)rows[j].Target=Original[j];
            foreach(var row in rows)row.Reason="本机对照 · "+DeepPolicy.Names[Picks[i]];
            return rows;
        }
    }
}
