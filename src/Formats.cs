using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace MatePower
{
    // A GUID may be listed even if one power source inherits the base setting.
    public sealed class Overlay
    {
        static readonly Regex guid=new Regex(@"\b[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}\b",RegexOptions.IgnoreCase);
        readonly Dictionary<Guid,List<string>> sections=new Dictionary<Guid,List<string>>();
        readonly Guid layer;
        public Overlay(Guid id,string raw){
            layer=id;
            if(id==Guid.Empty)return;
            List<string> current=null;
            foreach(string entry in raw.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                string line=entry.Trim();if(line.Length==0)continue;
                var m=guid.Match(line);
                if(m.Success){
                    current=new List<string>();
                    sections.Add(Guid.Parse(m.Value),current);
                }else if(current!=null)current.Add(line);
            }
            if(!sections.ContainsKey(id)||!sections.ContainsKey(Guid.Parse(Setting.Processor))||
               !Setting.All.Any(f=>sections.ContainsKey(f.Id)))throw new InvalidOperationException("无法解析覆盖层。");
        }
        public Guid? Resolve(Guid plan,Setting setting,bool ac){
            List<string> lines;
            if(!sections.TryGetValue(setting.Id,out lines))return plan;
            if(lines.Count<2)return null;
            var side=lines[lines.Count-(ac?2:1)];
            // Known powercfg layouts put current AC and DC indexes last, in that order.
            // A malformed or unrecognized entry is never treated as an absent override.
            if(!lines.Skip(lines.Count-2).All(x=>Regex.IsMatch(x,@"(?i)\b(AC|DC)\b|交流|直流")))return null;
            if(!Regex.IsMatch(side,ac?@"(?i)\bAC\b|交流":@"(?i)\bDC\b|直流"))return null;
            if(Regex.IsMatch(side,@"(?i)0x[0-9a-f]{8}$"))return layer;
            if(Regex.IsMatch(side,@"(?i)[:：]\s*(none|无)$"))return plan;
            return null;
        }
    }

    public static class BatteryFormat
    {
        public static double? Watts(byte[] data){
            if(data.Length!=32 || data[0]!=0 || data[1]==0 || data[2]!=0 || data[3]==0)return null;
            double rate=-(double)BitConverter.ToInt32(data,16)/1000;
            return rate>=0.1 && rate<400?(double?)rate:null;
        }
    }
}
