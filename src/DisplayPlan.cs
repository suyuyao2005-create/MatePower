using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MatePower
{
    // 0 denotes the 60/120 virtual refresh pair, never an arbitrary timing.
    public sealed class DisplayPlan
    {
        public readonly int DC,AC;
        public readonly bool Auto;
        public DisplayPlan(bool enabled,int dc,int ac){
            if(!Valid(dc)||!Valid(ac))throw new InvalidDataException("无效的显示偏好。");
            Auto=enabled;DC=dc;AC=ac;
        }
        static bool Valid(int n){return n==0 || n>=20 && n<=1000;}
        public int Target(bool ac){return ac?AC:DC;}
        public static string Label(int n){return n==0?"DRR 60 / 120 Hz":n+" Hz";}
        public override string ToString(){return "v4|"+(Auto?"1":"0")+"|"+DC+"|"+AC;}
        public static DisplayPlan Parse(string data){
            if(data=="auto"||data=="off"||data=="smooth")return new DisplayPlan(data!="off",0,data=="smooth"?120:144);
            var a=data.Split('|');int d,c;
            if(a.Length!=4 || (a[0]!="v33" && a[0]!="v4") || (a[1]!="1"&&a[1]!="0")
                ||!Int32.TryParse(a[2],out d)||!Int32.TryParse(a[3],out c))
                throw new InvalidDataException("显示偏好损坏，已暂停切换。");
            return new DisplayPlan(a[1]=="1",d,c);
        }
        public static int[] Options(IEnumerable<int> rates,bool dynamicPair){
            var set=new SortedSet<int>(rates.Where(x=>x!=0&&Valid(x)));
            if(dynamicPair && set.Contains(60) && set.Contains(120))set.Add(0);
            return set.ToArray();
        }
        public static DisplayPlan Default(int[] modes){
            if(modes.Length==0)throw new InvalidOperationException("没有可用的面板模式。");
            return new DisplayPlan(false,modes.Contains(0)?0:modes.Contains(60)?60:modes.Min(),
                modes.Contains(144)?144:modes.Max());
        }
        public static bool Matches(int target,double desktop,double signal,bool boost){
            if(target==0)return boost && Math.Abs(desktop-60)<.25 && Math.Abs(signal-120)<.35;
            return !boost && Math.Abs(desktop-target)<.35 && (target!=144||Math.Abs(signal-144)<.35);
        }
        public static void RequireStable(bool power,bool now,string path,string current){
            if(power!=now || String.IsNullOrEmpty(path) || path!=current)throw new IOException("供电或显示路径变化，停止切换。");
        }
    }
}
