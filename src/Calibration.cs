using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Diagnostics;

namespace MatePower
{
    public static class Calibration
    {
        public static List<Choice> Candidate(Snapshot s){
            var result=new List<Choice>();
            if(s.Block(false)!="")return result;
            foreach(string key in s.Hybrid?new[]{"DC.Epp0","DC.Epp1"}:new[]{"DC.Epp0"}){
                Observation o;
                if(!s.Fields.TryGetValue(key,out o))return new List<Choice>();
                int to=o.Value<60?60:o.Value<75?75:o.Value<85?85:o.Value;
                if(to>o.Value)result.Add(new Choice{Source=o,Target=to,Reason="本机校准候选"});
            }
            return result;
        }

        public static string Block(Snapshot s){
            if(s.Block(false)!="")return s.Block(false);
            if(s.Online!=false)return "需要电池供电";
            if(!(s.Charge>=30))return "电量须至少 30%";
            if(!s.Absolute || !s.Watts.HasValue)return "缺少单电池绝对放电功率";
            if(!s.Effective.HasValue || s.Effective!=s.DCMode || s.Saver)return "当前模式被覆盖或无法核验";
            if(Candidate(s).Count==0)return "EPP 不完整或已经很高，跳过对照";
            return "";
        }

        // The baseline includes other DC settings and display state, never the charge level.
        public static string Key(Snapshot s,List<Choice> patch=null){
            var overrides=(patch??new List<Choice>()).ToDictionary(c=>c.Source.Id,c=>c.Target);
            return Transaction.Hash("abBA1|"+s.Identity(false)+"|"+s.Gpu+"|"+s.Display+"|"+s.DesktopHz+"|"+
                s.SignalHz+"|"+s.Drr+"|"+s.NativeRate+"|"+String.Join(",",s.Fields.Values.Where(o=>!o.AC).OrderBy(o=>o.Id)
                .Select(o=>o.Id+"@"+o.Layer+"="+(overrides.ContainsKey(o.Id)?overrides[o.Id]:o.Value))));
        }

        public sealed class Result
        {
            public bool Favor;
            public string Summary;
        }
        public static Result Evaluate(double[][] blocks){
            if(blocks.Length!=4 || blocks.Any(a=>a.Length!=15 || a.Any(v=>!(v>0 && v<400))))
                throw new InvalidOperationException("样本不完整。");
            double[] means=blocks.Select(b=>b.Average()).ToArray();
            bool noisy=false;
            for(int i=0;i<4;i++){
                var b=blocks[i];double mean=means[i];
                int changes=Enumerable.Range(1,b.Length-1).Count(k=>Math.Abs(b[k]-b[k-1])>0.001);
                if(changes<3 || Math.Sqrt(b.Average(v=>(v-mean)*(v-mean)))/mean>0.18)noisy=true;
            }
            double baseline=(means[0]+means[3])/2,trial=(means[1]+means[2])/2;
            double margin=Math.Max(0.5,baseline*0.08);
            if(Math.Abs(means[0]-means[3])>margin || Math.Abs(means[1]-means[2])>margin)noisy=true;
            bool favor=!noisy && means[0]-means[1]>=margin && means[3]-means[2]>=margin;
            string reason=noisy?"读数更新慢或波动大，保留原设置。":favor?"两组差异同向且超过筛选线，可预览本机候选。":"缺少一致的降低证据，保留原设置。";
            return new Result{Favor=favor,Summary=String.Format("原设置 {0:F2} W    /    候选 {1:F2} W    ·    {2}\n四段均值  {3} W。短时观察受工作负载影响，不代表续航增益。",
                baseline,trial,reason,String.Join("  /  ",means.Select(x=>x.ToString("F2"))))};
        }

        public static Result Load(string path,Snapshot s){
            try{
                if(!File.Exists(path)||new FileInfo(path).Length>4096)return null;
                string[] lines=File.ReadAllLines(path);
                if(lines.Length!=5 || lines[0]!=Key(s))return null;
                return Evaluate(lines.Skip(1).Select(line=>line.Split(',').Select(x=>Double.Parse(x,CultureInfo.InvariantCulture)).ToArray()).ToArray());
            }catch(Exception){return null;}
        }

        public static void Delay(int seconds,Stopwatch timer,CancellationToken token){
            double remaining=seconds-timer.Elapsed.TotalSeconds;
            if(remaining>0 && token.WaitHandle.WaitOne(TimeSpan.FromSeconds(remaining)))token.ThrowIfCancellationRequested();
            token.ThrowIfCancellationRequested();
            if(Math.Abs(seconds-timer.Elapsed.TotalSeconds)>4)throw new InvalidOperationException("计时中断或系统休眠。");
        }

        // No load generator. The user keeps a similar, light workload in all four blocks.
        public static Result Run(Snapshot seen,IStore store,Transaction tx,string path,CancellationToken token,
            Func<Snapshot> sample,Action<int,Stopwatch,CancellationToken> wait,Action<int> progress){
            if(tx.Pending||Block(seen)!="")throw new InvalidOperationException("请核对校准条件与待恢复记录。");
            var candidate=Candidate(seen);
            var samples=new double[4][];
            bool armed=false;
            string baseline=Key(seen),trial=null;
            try{
                for(int i=0;i<4;i++){
                    token.ThrowIfCancellationRequested();
                    if(i==1){
                        tx.Apply(seen,"T",candidate.Select(c=>c.Source.Id),true);
                        armed=true;
                        trial=Key(seen,candidate);
                    }
                    if(i==3){tx.Restore(true,false);armed=false;}
                    var check=store.Scan();
                    if(Key(check)!=(armed?trial:baseline)||check.Effective!=check.DCMode||check.Saver||
                       !check.Absolute||check.Online!=false||!(check.Charge>=30))
                        throw new InvalidOperationException("电源、显示或策略条件已变化。");
                    samples[i]=new double[15];
                    var timer=Stopwatch.StartNew();
                    for(int tick=1;tick<=18;tick++){
                        wait(tick*10,timer,token);
                        token.ThrowIfCancellationRequested();
                        Snapshot b=sample();
                        if(b.Online!=false || b.Battery!=true || b.Saver || !(b.Charge>=30) || !b.Watts.HasValue)
                            throw new InvalidOperationException("供电变化、电量低、节能模式介入或电池读数丢失。");
                        if(tick>3)samples[i][tick-4]=b.Watts.Value;
                        progress(i*18+tick);
                    }
                    var end=store.Scan();
                    if(Key(end)!=(armed?trial:baseline)||end.Effective!=end.DCMode||end.Saver||
                        !end.Absolute||end.Online!=false||!(end.Charge>=30))
                        throw new InvalidOperationException("结束复核未通过。");
                }
                token.ThrowIfCancellationRequested();
                var result=Evaluate(samples);
                Transaction.Save(path,baseline+"\n"+String.Join("\n",samples.Select(block=>
                    String.Join(",",block.Select(v=>v.ToString("R",CultureInfo.InvariantCulture))))));
                return result;
            }finally{
                if(armed)tx.Restore(true,false);
            }
        }
    }
}
