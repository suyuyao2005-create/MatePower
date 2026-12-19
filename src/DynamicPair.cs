using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;

namespace MatePower
{
    // Preserve the exact desktop rational reported by CCD. Never manufacture a physical timing.
    public sealed class DynamicPair
    {
        public readonly uint N,D;
        public readonly int High;
        public readonly string Panel;
        public double Low {get{return N/(double)D;}}
        public string Label {get{return "DRR "+Low.ToString("0.##",CultureInfo.InvariantCulture)+" / "+High+" Hz";}}
        public DynamicPair(uint n,uint d,int high,string panel){
            N=n;D=d;High=high;Panel=panel;
            if(d==0||Low<20||Low>high-1||high<120||high>1000||String.IsNullOrEmpty(panel)
                ||panel.Length!=24||panel.Any(x=>!Char.IsLetterOrDigit(x)&&x!='-'&&x!='_'))
                throw new InvalidDataException("动态刷新率组合无效。");
        }
        public static bool Near(double a,double b){return Math.Abs(a-b)<=Math.Max(.35,b*.0015);}
        public bool Matches(double desktop,double signal,bool boost){
            return boost&&Near(desktop,Low)&&Near(signal,High);
        }
        public bool Same(DynamicPair p){return p!=null&&p.Panel==Panel&&p.High==High&&Near(Low,p.Low);}
        public override string ToString(){return N+"|"+D+"|"+High+"|"+Panel;}
        public static DynamicPair Observed(bool boost,uint n,uint d,double signal,string panel){
            if(!boost||d==0||signal<119.65||signal>1000||n/(double)d<20||n/(double)d>signal-1)return null;
            return new DynamicPair(n,d,(int)Math.Round(signal),panel);
        }
        // A virtual driver mode is only a candidate, even after Windows validates the path.
        public static DynamicPair Candidate(IEnumerable<int> native,IEnumerable<int> virtualRates,
            double signal,string panel,Func<DynamicPair,bool> validate){
            int high=(int)Math.Round(signal);
            if(high<120||high>1000||!Near(signal,high)||!native.Contains(high))return null;
            var options=virtualRates.Intersect(native).Where(x=>x>=48 && x<=high-10 && x<=120)
                .OrderBy(x=>x==60?0:1).ThenBy(x=>Math.Abs(x*2-high)).ThenBy(x=>x);
            foreach(int low in options.Take(3)){
                var p=new DynamicPair((uint)low,1,high,panel);
                if(validate(p))return p;
            }
            return null;
        }
        public static bool SuppressRetry(string last,string current,double seconds){
            return !String.IsNullOrEmpty(current)&&current==last&&seconds>=0&&seconds<15;
        }
        public bool LogicalOnly(int target,double signal,bool boost){
            return Near(signal,High)&&(target==0||boost&&(target==High||Near(target,Low)));
        }
    }
}
