using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MatePower
{
    // Zero selects the device-bound pair. Earlier files used zero for 60/120 only.
    public sealed class DisplayPlan
    {
        public readonly int DC,AC;
        public readonly bool Auto;
        public readonly DynamicPair Pair;
        public DisplayPlan(bool enabled,int dc,int ac,DynamicPair pair=null){
            Pair=dc==0||ac==0?pair:null;
            if(!Valid(dc)||!Valid(ac))throw new InvalidDataException("无效的显示偏好。");
            Auto=enabled;DC=dc;AC=ac;
        }
        static bool Valid(int n){return n==0 || n>=20 && n<=1000;}
        public bool SameSignal{
            get{return Pair!=null&&((DC==0&&AC==Pair.High)||(AC==0&&DC==Pair.High));}
        }
        public bool CanAutoSwitch(double signal){
            return !SameSignal||DynamicPair.Near(signal,Pair.High);
        }
        public int Target(bool ac){return ac?AC:DC;}
        public static string Label(int n){return n==0?"DRR 60 / 120 Hz":n+" Hz";}
        public override string ToString(){return (Pair==null?"v4|":"v5|")+(Auto?"1":"0")+"|"+DC+"|"+AC+(Pair==null?"":"|"+Pair);}
        public static DisplayPlan Parse(string data){
            if(data=="auto"||data=="off"||data=="smooth")return new DisplayPlan(data!="off",0,data=="smooth"?120:144);
            var a=data.Split('|');int d,c;
            bool modern=a.Length==8&&a[0]=="v5";
            if((!modern&&(a.Length!=4 || (a[0]!="v33" && a[0]!="v4"))) || (a[1]!="1"&&a[1]!="0")
                ||!Int32.TryParse(a[2],out d)||!Int32.TryParse(a[3],out c))
                throw new InvalidDataException("显示偏好损坏，已暂停切换。");
            if(!modern)return new DisplayPlan(a[1]=="1",d,c);
            uint n,den;int high;
            if((d!=0&&c!=0)||!uint.TryParse(a[4],out n)||!uint.TryParse(a[5],out den)||!int.TryParse(a[6],out high))
                throw new InvalidDataException("动态偏好无效。");
            return new DisplayPlan(a[1]=="1",d,c,new DynamicPair(n,den,high,a[7]));
        }
        public static int[] Options(IEnumerable<int> rates,bool dynamicPair){
            var set=new SortedSet<int>(rates.Where(x=>x!=0&&Valid(x)));
            if(dynamicPair && set.Contains(60) && set.Contains(120))set.Add(0);
            return set.ToArray();
        }
        public static int[] Modes(IEnumerable<int> rates,DynamicPair pair){
            var set=new SortedSet<int>(rates.Where(x=>x!=0&&Valid(x)));
            if(pair!=null)set.Add(0);
            return set.ToArray();
        }
        public static DisplayPlan Default(int[] modes,DynamicPair pair=null){
            if(modes.Length==0)throw new InvalidOperationException("没有可用的面板模式。");
            return new DisplayPlan(false,modes.Contains(0)?0:modes.Contains(60)?60:modes.Min(),
                pair!=null&&modes.Contains(0)?(modes.Contains(pair.High)?pair.High:0):modes.Contains(144)?144:modes.Max(),pair);
        }
        public static bool Matches(int target,double desktop,double signal,bool boost,DynamicPair pair=null){
            if(target==0&&pair!=null)return pair.Matches(desktop,signal,boost);
            if(target==0)return boost && Math.Abs(desktop-60)<.25 && Math.Abs(signal-120)<.35;
            return !boost && Math.Abs(desktop-target)<.35 && (target!=144||Math.Abs(signal-144)<.35);
        }
        public static void RequireStable(bool power,bool now,string path,string current){
            if(power!=now || String.IsNullOrEmpty(path) || path!=current)throw new IOException("供电或显示路径变化，停止切换。");
        }
    }
}
