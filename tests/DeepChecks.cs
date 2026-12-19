using System;
using System.IO;
using System.Threading;
using System.Linq;
using MatePower;

static partial class OfflineTests
{
    static Snapshot Machine(bool ac,bool hybrid=true){
        var s=hybrid?Reference():Example.Create();
        s.Demo=false;s.Online=ac;
        if(hybrid){
            s.Masks[0]=1023;s.Masks[1]=0x3FC00;
            s.Fields["DC.Epp0"].Value=30;s.Fields["DC.Epp1"].Value=25;
            s.Fields["DC.Boost"].Value=2;s.Fields["AC.Epp0"].Value=20;
        }else s.Masks[0]=65535;
        var mock=new byte[24*s.Threads];
        for(int i=0;i<s.Threads;i++){
            Buffer.BlockCopy(BitConverter.GetBytes(i),0,mock,i*24,4);
            Buffer.BlockCopy(BitConverter.GetBytes(i<10&&hybrid?2000:3200),0,mock,i*24+4,4);
        }
        DeepPolicy.ReadRatings(s,mock);
        return s;
    }

    static void DeepChecks(){
        var s=Machine(false);
        QuickChecks();
        var demo=Example.Create();
        Check(Example.Simulated(demo).Picks.SequenceEqual(new[]{1,2,3}) && demo.Block(false)!="","synthetic demo choices and lock");
        Throws(()=>Example.Simulated(s),"no simulation injection on live input");
        Check(s.Rated[0]==2000 && s.Rated[1]==3200 && DeepPolicy.Block(s,false)=="","per-class ratings");
        var values=DeepPolicy.Profile(s,false,1).ToDictionary(x=>x.Source.Field.Key,x=>x.Target);
        Check(values.Count==7 && values["MHz0"]==1000 && values["MHz1"]==1500 && values["Max0"]==70 && values["Max1"]==80 && values["Boost"]==0,"reference candidate");
        s.Model="New Intel";
        var generic=DeepPolicy.Profile(s,false,1).ToDictionary(x=>x.Source.Field.Key,x=>x.Target);
        Check(generic["MHz0"]==1100 && generic["MHz1"]==2100 && generic["Max1"]==75,"generic hybrid scales separately");
        s.Masks[1]=1;Check(DeepPolicy.Block(s,false)!="","overlapping masks rejected");
        s=Machine(false,false);Check(DeepPolicy.Profile(s,false,1).Count==4,"single class four settings");
        s.Fields.Remove("DC.Boost");s.Rated.Clear();
        Check(DeepPolicy.Profile(s,false,1).Count==2,"no ratings no MHz");
        s.Fields.Remove("DC.Min0");Check(DeepPolicy.Block(s,false)!="","EPP only fallback");
        s=Machine(false);s.Charge=29;Check(DeepPolicy.Block(s,false)!="","deep low charge");
        s=Machine(false);s.Effective=null;Check(DeepPolicy.Block(s,false)!="","deep unknown overlay");
        s=Machine(false);s.Demo=true;Check(DeepPolicy.Block(s,false)!="","deep disabled for demo");
        Check(DeepTrial.Ticks(true)*DeepPolicy.Steps(true).Length*10==120 &&
            DeepTrial.Ticks(false)*DeepPolicy.Steps(false).Length*10==720,"bounded schedule");

        foreach(bool ac in new[]{false,true}){
            var m=new MemoryPower{Factory=()=>Machine(ac)};
            var tx=New(m);
            var path=DeepTrial.FileName(root,ac);
            int ticks=0;
            var order=DeepPolicy.Steps(ac);
            var start=m.Scan();
            var result=DeepTrial.Run(start,ac,m,tx,path,CancellationToken.None,(phase,tick,timer,token)=>{
                int level=order[phase];ticks++;
                var expected=DeepPolicy.Profile(start,ac,level);
                if(expected.Any(c=>m.Scan().Fields[c.Source.Id].Value!=c.Target))throw new Exception("wrong simulated phase");
                double score=new[]{100,65,95,120,115}[level];
                return new Reading{Low=score,High=score,Watts=ac?0:new[]{10,6,8,12,0}[level]+(tick%2)*.04};
            },(i,j)=>{});
            Check(ticks==order.Length*DeepTrial.Ticks(ac)&& !tx.Pending &&
                m.Values.All(pair=>start.Fields[pair.Key].Value==pair.Value),"full synthetic restore "+ac);
            Check(result.Picks.SequenceEqual(ac?new[]{4}:new[]{1,2,3}),"individual role ranking "+ac);
            var loaded=DeepTrial.Load(path,m.Scan(),ac);
            Check(loaded!=null && loaded.Summary==result.Summary,"recalculate from recorded data "+ac);
            int role=ac?3:1;
            var choices=loaded.For(m.Scan(),role);
            string mode=ac?"P":"Q";
            string[] changed=choices.Where(c=>c.Changed).Select(c=>c.Source.Id).ToArray();
            Throws(()=>tx.Apply(m.Scan(),mode,changed.Take(1),false,choices),"partial profile blocked "+ac);
            tx.Apply(m.Scan(),mode,changed,false,choices);
            Check(choices.All(c=>m.Scan().Fields[c.Source.Id].Value==c.Target) && tx.CanUndo(ac),"personal apply "+ac);
            Check(DeepTrial.Load(path,m.Scan(),ac)!=null,"reusable after applying "+ac);
            tx.Restore(false,ac);
            Check(m.Values.All(pair=>start.Fields[pair.Key].Value==pair.Value),"personal undo "+ac);
            var stale=m.Scan();stale.Model="Another device";
            Check(DeepTrial.Load(path,stale,ac)==null,"device mismatch "+ac);
            var unstable=order.Select(i=>Enumerable.Range(0,ac?2:7).Select(t=>new Reading{
                Low=100,High=100,Watts=ac?0:8}).ToArray()).ToArray();
            unstable[1][0].High=300;
            Check(DeepTrial.Rank(start,ac,DeepPolicy.Profile(start,ac,0).Select(c=>c.Target).ToArray(),unstable).Picks.All(x=>x==0),"unstable baseline retained "+ac);
            File.WriteAllText(path,"broken");Check(DeepTrial.Load(path,m.Scan(),ac)==null,"damaged result "+ac);
        }
        for(int scenario=0;scenario<5;scenario++){
            bool changed=false;
            var m=new MemoryPower{Factory=()=>Machine(changed)};
            var tx=New(m);var start=m.Scan();var cancel=new CancellationTokenSource();
            string path=Path.Combine(root,"failed-"+scenario);
            if(scenario==4)m.FailAt=2;
            Throws(()=>DeepTrial.Run(start,false,m,tx,path,cancel.Token,(phase,tick,clock,token)=>{
                if(phase==1&&tick==2){
                    if(scenario==0)cancel.Cancel();
                    if(scenario==1)changed=true;
                    if(scenario==2)return new Reading{Low=10,High=10,Watts=Double.NaN};
                    if(scenario==3)throw new IOException("mock sensor");
                }
                return new Reading{Low=100,High=100,Watts=7};
            },(a,b)=>{}),"deep interrupted "+scenario);
            Check(!tx.Pending && !File.Exists(path) && m.Writes>0 && m.Values.All(pair=>start.Fields[pair.Key].Value==pair.Value),"deep rollback "+scenario);
        }
        var sim=new MemoryPower{Factory=()=>Machine(false)};var journal=New(sim);
        var test=DeepPolicy.Profile(sim.Scan(),false,1);
        test[0].Target=33;
        Throws(()=>journal.Apply(sim.Scan(),"Q",test.Where(x=>x.Changed).Select(x=>x.Source.Id),true,test),"unapproved combination");
        Check(sim.Writes==0,"invalid combination no write");
        var initial=sim.Scan();
        var bundle=DeepPolicy.Profile(initial,false,1);
        journal.Apply(initial,"Q",bundle.Where(x=>x.Changed).Select(x=>x.Source.Id),true,bundle);
        sim.Values["DC.Epp0"]=42;
        Throws(()=>journal.Restore(true,false),"external edit notified");
        Check(!journal.Pending && sim.Values["DC.Epp0"]==42 &&
            sim.Values.Where(x=>x.Key!="DC.Epp0").All(x=>x.Value==initial.Fields[x.Key].Value),"restore unaffected settings only");
    }
    static void QuickChecks(){
        var m=new MemoryPower{Factory=()=>Machine(false)};
        foreach(var row in DeepPolicy.Profile(m.Scan(),false,2))m.Values[row.Source.Id]=row.Target;
        var seen=m.Scan();
        int[] stages=DeepTrial.Sequence(seen,false,true);
        Check(stages.SequenceEqual(new[]{0,1,3,3,1,0}),"quick mirrored order excludes duplicate daily");
        var full=DeepTrial.Sequence(seen,false,false);
        Check(full.Length==8 && DeepTrial.Sequence(Machine(false),false,true).Length==8,"full schedule and unique quick schedule");
        var path=Path.Combine(root,"quick-dc.txt");int ticks=0,pause=0,final=0;
        var tx=New(m);
        var result=DeepTrial.Run(seen,false,m,tx,path,CancellationToken.None,(phase,tick,timer,token)=>{
            ticks++;
            var level=stages[phase];
            double speed=level==0?100:level==1?65:118;
            return new Reading{Low=speed,High=speed,Watts=(level==0?10:level==1?6:11)+tick*.04};
        },(i,t)=>{},true,token=>pause++,()=>{final++;return m.Scan();});
        Check(ticks==18 && pause==6 && final==1 && !tx.Pending && m.Values.All(v=>seen.Fields[v.Key].Value==v.Value),"quick duration and restoration");
        Check(result.Quick && result.Picks[0]==1 && result.Picks[2]==3,"quick ranking uses actual levels");
        Check(result.Points.Length==3 && result.Points[2].Level==3 && Math.Abs(result.Points[0].Throughput-100)<.01,"scatter plot follows measured levels");
        var saved=DeepTrial.Load(path,m.Scan(),false);
        Check(saved!=null && saved.Quick && saved.Picks.SequenceEqual(result.Picks),"quick result roundtrip");
        foreach(var row in DeepPolicy.Profile(seen,false,1))m.Values[row.Source.Id]=row.Target;
        Check(DeepTrial.Load(path,m.Scan(),false).Summary==saved.Summary,"replay dedupes against recorded baseline");
        Throws(()=>DeepTrial.ConfirmBaseline(seen,m.Scan(),false),"quick stale preview");
        var noisy=stages.Select(i=>Enumerable.Range(0,3).Select(t=>new Reading{
            Low=100,High=100,Watts=i==0?10:6}).ToArray()).ToArray();
        Check(DeepTrial.Rank(seen,false,saved.Original,noisy,true).Picks.All(i=>i==0),"quick stagnant meter never promoted");
        foreach(int idx in new[]{2,3})foreach(var r in noisy[idx])r.Low=r.High=160;
        var speedOnly=DeepTrial.Rank(seen,false,saved.Original,noisy,true);
        Check(speedOnly.Picks.All(i=>i==0) && speedOnly.Summary.Contains("短任务均更快"),"speed signal never treated as power advantage");
        Check(speedOnly.Points.All(x=>!x.Reliable),"unstable data visually flagged");
        Check(DeepTrial.Sequence(seen,false,true).Length*35==210,"quick reference time");
    }
}
