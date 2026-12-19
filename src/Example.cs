using System;
using System.Linq;

namespace MatePower
{
    public static class Example
    {
        public static DeepResult Simulated(Snapshot s){
            if(!s.Demo)throw new InvalidOperationException("仅用于示例。");
            var samples=DeepPolicy.Steps(false).Select(i=>Enumerable.Range(0,7).Select(t=>{
                double speed=new[]{100,68,96,121}[i];
                return new Reading{Low=speed,High=speed,Watts=new[]{10,6,8,12}[i]+t%2*.04};
            }).ToArray()).ToArray();
            return DeepTrial.Rank(s,false,DeepPolicy.Profile(s,false,0).Select(c=>c.Target).ToArray(),samples);
        }
        public static Snapshot Create(){
            var s=new Snapshot{Demo=true,Maker="示例",Model="Notebook 14",Cpu="8 核移动处理器",
                Arch="x64",Vendor="AuthenticAMD",Gpu="集成图形",Build=26100,Mobile=true,
                Battery=true,Online=false,Absolute=true,Charge=78,FullWh=50,DesignWh=65,RemainingWh=39,
                Watts=7.5,Cores=8,Threads=16,Display="1920 × 1200",DesktopHz=120,SignalHz=120,Drr=false,
                Plan=new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"),ACMode=Guid.Empty,DCMode=Guid.Empty,Effective=Guid.Empty};
            s.Classes[0]=16;s.Masks[0]=65535;s.Rated[0]=3200;s.Rates.UnionWith(new[]{60,120});
            foreach(var f in Setting.All){
                if(f.Key.EndsWith("1") || f.Key=="GPU")continue;
                foreach(bool ac in new[]{false,true}){
                    int value=f.Key=="Boost"?(ac?0:2):f.Key=="Epp0"?25:f.Key=="Max0"?100:f.Key=="Min0"?30:0;
                    var o=new Observation{AC=ac,Field=f,Value=value,Layer=s.Plan};
                    s.Fields.Add(o.Id,o);
                }
            }
            return s;
        }
    }
}
