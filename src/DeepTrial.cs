using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Globalization;
using System.Collections.Generic;

namespace MatePower
{
    public static class DeepTrial
    {
        static readonly CultureInfo inv=CultureInfo.InvariantCulture;
        public static string FileName(string folder,bool ac){return Path.Combine(folder,ac?"deep-ac.txt":"deep-dc.txt");}
        public static int Ticks(bool ac){return ac?3:9;}
        public static int[] Sequence(Snapshot s,bool ac,bool quick,int[] original=null){
            if(!quick || ac)return DeepPolicy.Steps(ac);
            var start=original??DeepPolicy.Profile(s,false,0).Select(r=>r.Target).ToArray();
            var levels=new List<int>{0};
            var existing=new List<int[]>{start};
            foreach(int level in new[]{1,2,3}){
                var values=DeepPolicy.Profile(s,false,level).Select(r=>r.Target).ToArray();
                if(existing.Any(x=>x.SequenceEqual(values)))continue;
                levels.Add(level);existing.Add(values);
            }
            return levels.Concat(levels.AsEnumerable().Reverse()).ToArray();
        }
        static void Need(bool condition,string message="校准记录不完整。"){
            if(!condition)throw new InvalidOperationException(message);
        }

        // Each paired comparison uses a separate baseline. Fast but inconsistent trials do not win.
        public static DeepResult Rank(Snapshot s,bool ac,int[] original,Reading[][] data,bool quick=false){
            int[] sequence=Sequence(s,ac,quick,original);
            var before=DeepPolicy.Profile(s,ac,0);
            Need(original.Length==before.Count && original.Length>0);
            for(int i=0;i<before.Count;i++)before[i].Source.Field.Check(original[i]);
            Need(data.Length==sequence.Length && data.All(b=>b.Length==(ac?2:quick?3:7) && b.All(x=>x.Valid(ac))));
            int end=data.Length-1;
            var avg=data.Select(b=>new Reading{Low=b.Average(r=>r.Low),High=b.Average(r=>r.High),Watts=b.Average(r=>r.Watts)}).ToArray();
            Func<double,double,double> ratio=(a,b)=>Math.Max(a,b)/Math.Min(a,b);
            Func<int,bool> speedSteady=i=>{
                var b=data[i];var z=avg[i];
                return !b.Any(r=>ratio(r.Low,z.Low)>1.30 || ratio(r.High,z.High)>1.30);
            };
            Func<int,bool> meterSteady=i=>{
                if(ac)return true;
                var b=data[i];var z=avg[i];
                int changes=Enumerable.Range(1,b.Length-1).Count(j=>Math.Abs(b[j].Watts-b[j-1].Watts)>.001);
                return changes>=2 && Math.Sqrt(b.Average(r=>Math.Pow(r.Watts-z.Watts,2)))/z.Watts<=.20;
            };
            Func<int,bool> pairedSpeed=i=>{
                var a=avg[i];var b=avg[end-i];
                return speedSteady(i)&&speedSteady(end-i)&&ratio(a.Low,b.Low)<=1.15&&ratio(a.High,b.High)<=1.15;
            };
            Func<int,bool> pairedPower=i=>{
                var a=avg[i];var b=avg[end-i];
                return ac || (meterSteady(i)&&meterSteady(end-i)&&Math.Abs(a.Watts-b.Watts)<=Math.Max(.6,.12*(a.Watts+b.Watts)/2));
            };
            int count=ac?1:3;
            var picks=new int[count];var best=new double[count];
            var report=new List<string>();
            var points=new List<SamplePoint>();
            string fastest=null;
            double speedFloor=1.05;
            var reasons=Enumerable.Repeat("有效差异不足，沿用校准开始时的参数。",count).ToArray();
            for(int i=0;i<data.Length/2;i++){
                int level=sequence[i];
                var a=avg[i];var b=avg[end-i];
                bool reliableSpeed=pairedSpeed(0)&&pairedSpeed(i),reliablePower=pairedPower(0)&&pairedPower(i);
                bool valid=reliableSpeed&&reliablePower;
                double low=(a.Low/avg[0].Low+b.Low/avg[end].Low)/2;
                double high=(a.High/avg[0].High+b.High/avg[end].High)/2;
                points.Add(new SamplePoint{Level=level,Power=(a.Watts+b.Watts)/2,Throughput=100*(.4*low+.6*high),Reliable=valid});
                string throughput=s.Hybrid?String.Format("{0:P0} / {1:P0}",low,high):String.Format("{0:P0}",low);
                report.Add(DeepPolicy.Names[level]+"    "+(ac?"":String.Format("{0:F2} W    ",(a.Watts+b.Watts)/2))+
                    "相对吞吐 "+throughput+(reliableSpeed?"":"    吞吐波动大")+(reliablePower?"":"    功率证据不足"));
                if(!ac && reliableSpeed && !reliablePower && level!=0){
                    double floor=new[]{a.Low/avg[0].Low,a.High/avg[0].High,b.Low/avg[end].Low,b.High/avg[end].High}.Min();
                    if(floor>speedFloor){fastest=DeepPolicy.Names[level];speedFloor=floor;}
                }
                if(!valid||level==0||DeepPolicy.Profile(s,ac,level).Select(x=>x.Target).SequenceEqual(original))continue;
                for(int role=0;role<count;role++){
                    double worst=Double.PositiveInfinity;
                    foreach(int j in new[]{i,end-i}){
                        var row=avg[j];var baseline=avg[j==i?0:end];
                        double e=row.Low/baseline.Low,p=row.High/baseline.High;
                        double speed=.4*e+.6*p;
                        double power=ac?1:row.Watts/baseline.Watts;
                        double score=0;
                        if(ac){
                            if(speed>=1.04 && Math.Min(e,p)>=.95)score=speed;
                        }else if(role==0){
                            if(Math.Min(e,p)>=.50 && baseline.Watts-row.Watts>=Math.Max(.4,baseline.Watts*.06))score=1/power;
                        }else if(role==1){
                            if(Math.Min(e,p)>=.80 && power<=1.02 && speed/power>=1.05)score=speed/power;
                        }else{
                            if(speed>=1.06 && Math.Min(e,p)>=.90 && power<=1.30 && speed/power>=.92)score=speed;
                        }
                        worst=Math.Min(worst,score);
                    }
                    if(worst>best[role]){
                        picks[role]=level;best[role]=worst;
                        reasons[role]=ac?"两轮吞吐改善，未测墙上功耗。":new[]{
                            "两轮放电功率下降，优先低功耗。","两轮单位功率吞吐改善，保留基本响应。","两轮吞吐改善，允许适度增耗。"}[role];
                    }
                }
            }
            if(fastest!=null)report.Add(fastest+"组合两轮短任务均更快，放电读数不足以判断是否省电。");
            return new DeepResult{AC=ac,Original=original,Stamp=DeepPolicy.Context(s,ac),Picks=picks,Reasons=reasons,Points=points.ToArray(),
                Quick=quick,Summary=(quick?"快速初筛 · 已合并相同参数，不能确认长期节电幅度\n":"")+String.Join("\n",report)};
        }

        static string Encode(DeepResult result,Reading[][] data){
            var lines=new List<string>{(result.Quick?"quick1:":"")+result.Stamp,String.Join(",",result.Original)};
            foreach(var b in data)lines.Add(String.Join(",",b.SelectMany(r=>new[]{r.Low,r.High,r.Watts}).Select(v=>v.ToString("R",inv))));
            return String.Join("\n",lines);
        }
        public static DeepResult Load(string path,Snapshot s,bool ac){
            try{
                if(s.Block(ac)!=""||!File.Exists(path)||new FileInfo(path).Length>16384)return null;
                var lines=File.ReadAllLines(path);
                bool quick=!ac && lines.Length>0 && lines[0].StartsWith("quick1:");
                if(lines.Length<4||lines[0]!=(quick?"quick1:":"")+DeepPolicy.Context(s,ac))return null;
                var original=lines[1].Split(',').Select(x=>Int32.Parse(x,inv)).ToArray();
                var blocks=lines.Skip(2).Select(line=>{
                    var nums=line.Split(',').Select(x=>Double.Parse(x,inv)).ToArray();
                    Need(nums.Length%3==0);
                    return Enumerable.Range(0,nums.Length/3).Select(i=>new Reading{
                        Low=nums[3*i],High=nums[3*i+1],Watts=nums[3*i+2]}).ToArray();
                }).ToArray();
                return Rank(s,ac,original,blocks,quick);
            }catch(Exception){return null;}
        }
        static void Check(Snapshot seen,Snapshot now,bool ac,List<Choice> rows){
            Need(now.Block(ac)=="" && now.Online==ac && now.Effective==now.Mode(ac) && !now.Saver &&
                (ac || (now.Charge>=30 && now.Absolute && now.Watts.HasValue && now.NativeRate==seen.NativeRate)) &&
                DeepPolicy.Context(seen,ac)==DeepPolicy.Context(now,ac) &&
                now.Display==seen.Display && now.DesktopHz==seen.DesktopHz && now.SignalHz==seen.SignalHz && now.Drr==seen.Drr,
                "供电、显示、系统模式或设备配置已变化。");
            foreach(var v in seen.Fields.Values.Where(o=>o.AC==ac)){
                var row=rows.SingleOrDefault(r=>r.Source.Id==v.Id);
                Need(now.Get(ac,v.Field.Key)==(row==null?v.Value:row.Target),"检测到外部修改或参数未保留。");
            }
        }
        public delegate Reading Measure(int phase,int tick,Stopwatch clock,CancellationToken token);
        public static Snapshot ConfirmBaseline(Snapshot preview,Snapshot fresh,bool ac){
            Check(preview,fresh,ac,DeepPolicy.Profile(preview,ac,0));
            return fresh;
        }
        public static DeepResult Run(Snapshot seen,bool ac,IStore store,Transaction tx,string path,CancellationToken token,
            Measure measure,Action<int,int> progress,bool quick=false,Action<CancellationToken> settle=null,Func<Snapshot> finalScan=null){
            Need(!tx.Pending && DeepPolicy.Block(seen,ac)=="","请核对条件或恢复中断事务。");
            Need(!quick||!ac);
            var sequence=Sequence(seen,ac,quick);
            var original=DeepPolicy.Profile(seen,ac,0);
            var data=new Reading[sequence.Length][];
            bool armed=false;
            var total=Stopwatch.StartNew();
            Action guard=()=>{
                token.ThrowIfCancellationRequested();
                Need(total.Elapsed.TotalSeconds<(ac?180:quick?320:900),"系统响应慢，已达到时间上限。");
            };
            try{
                for(int phase=0;phase<sequence.Length;phase++){
                    guard();
                    int level=sequence[phase];
                    var rows=DeepPolicy.Profile(seen,ac,level);
                    if(phase==0 || level!=sequence[phase-1]){
                        if(armed){armed=false;tx.Restore(true,ac);}
                        guard();
                        Check(seen,store.Scan(),ac,original);
                        guard();
                        if(rows.Any(r=>r.Changed)){
                            tx.Apply(seen,ac?"P":"Q",rows.Where(r=>r.Changed).Select(r=>r.Source.Id),true,rows);
                            armed=true;
                        }
                    }
                    Check(seen,store.Scan(),ac,rows);
                    if(quick && settle!=null)settle(token);
                    var clock=Stopwatch.StartNew();
                    var list=new List<Reading>();
                    for(int tick=0;tick<(quick?3:Ticks(ac));tick++){
                        guard();
                        var r=measure(phase,tick,clock,token);
                        guard();Need(r.Valid(ac),"功率或速度读数无效。");
                        if(quick || tick>=(ac?1:2))list.Add(r);
                        progress(phase,tick+1);
                    }
                    data[phase]=list.ToArray();
                    Check(seen,store.Scan(),ac,rows);
                }
                guard();Need(!armed);
                if(finalScan!=null)Check(seen,finalScan(),ac,original);
                guard();
                var result=Rank(seen,ac,original.Select(r=>r.Target).ToArray(),data,quick);
                Transaction.Save(path,Encode(result,data));
                return result;
            }finally{
                if(armed)tx.Restore(true,ac);
            }
        }
    }
}
