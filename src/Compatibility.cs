using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;

namespace MatePower
{
    public static class Compatibility
    {
        // Only fixed keys and enum/boolean values go into the shareable format.
        public static string Json(Snapshot s){
            var list=new List<string>();
            Action<string,string> add=(key,v)=>list.Add("  \""+key+"\": \""+v+"\"");
            Action<string,bool> flag=(key,v)=>list.Add("  \""+key+"\": "+(v?"true":"false"));
            add("schema","matepower.compatibility.v1");add("app",Edition.Version);
            flag("simulated",s.Demo);
            add("windows",s.Build>=22000?"11-class":s.Build>=19041?"10-class":"other");
            add("platform",s.Arch=="x64"?"x64":s.Arch=="ARM64"?"arm64":"other");
            add("cpu",s.Vendor=="GenuineIntel"?"intel":s.Vendor=="AuthenticAMD"?"amd":"other");
            add("topology",s.Classes.Count==1?"single":s.Classes.Count==2?"dual":"unknown");
            flag("mobile",s.Mobile);flag("virtual_hint",s.Virtual);
            flag("battery_detected",s.Battery==true);flag("battery_rate_available",s.Watts.HasValue);
            flag("desktop_rate_readable",s.DesktopHz>1);flag("signal_readable",s.SignalHz>1);
            flag("dynamic_state_readable",s.Drr.HasValue);
            flag("cpu_masks_known",DeepPolicy.ValidMasks(s));
            flag("nominal_rates_known",s.Rated.Count>0 && s.Rated.Count==s.Classes.Count);
            foreach(bool ac in new[]{false,true}){
                string prefix=ac?"ac_":"dc_";
                flag(prefix+"mode_readable",s.Mode(ac).HasValue);
                flag(prefix+"eligible",s.Block(ac)=="");
                foreach(var f in Setting.All){
                    Observation o;
                    add(prefix+f.Key,s.Fields.TryGetValue((ac?"AC.":"DC.")+f.Key,out o)?(o.Layer==s.Plan?"plan":"overlay"):"unknown");
                }
            }
            return "{\r\n"+String.Join(",\r\n",list)+"\r\n}";
        }
        public static string Hours(double? remaining,double? full,double watts){
            if(!remaining.HasValue||!full.HasValue||remaining>full*1.1||!(watts>0))return "—";
            return (Math.Max(0,remaining.Value-.1*full.Value)/watts).ToString("0.0")+" 小时";
        }
    }
}
