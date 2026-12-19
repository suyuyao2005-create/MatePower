using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Collections.Generic;
using MatePower;

sealed class MemoryPower : IStore
{
    public int Writes,FailAt;
    public Func<Snapshot> Factory;

    public readonly Dictionary<string,int> Values=new Dictionary<string,int>();
    public Snapshot Scan(){
        var s=Factory==null?Example.Create():Factory();
        if(Factory==null){s.Demo=false;s.Online=false;}
        foreach(var pair in Values)s.Fields[pair.Key].Value=pair.Value;
        return s;
    }
    public void Put(Snapshot s,Observation o,int expected,int value){
        if(Scan().Fields[o.Id].Value!=expected)throw new Exception("unexpected precondition");
        Writes++;
        Values[o.Id]=value;
        if(Writes==FailAt)throw new IOException("simulated partial write");
    }
    public void Refresh(Snapshot s,bool ac){}
}

static partial class OfflineTests
{
    static int passed;
    static string root;
    static void Check(bool ok,string title){
        if(!ok)throw new Exception("FAIL "+title);
        Console.WriteLine("PASS "+title);passed++;
    }
    static void Throws(Action action,string title){
        try{action();}catch(Exception){Check(true,title);return;}
        throw new Exception("Expected rejection: "+title);
    }
    static Transaction New(MemoryPower backend){
        return new Transaction(backend,Path.Combine(root,Guid.NewGuid().ToString("N")));
    }
    static Snapshot Reference(){
        var s=new MemoryPower().Scan();
        s.Vendor="GenuineIntel";s.Maker="HUAWEI";s.Cpu="Intel Core Ultra 5 125H";s.Model="ENZH-XX";
        s.Gpu="Intel Graphics";s.Cores=14;s.Threads=18;s.Classes[0]=10;s.Classes[1]=8;
        foreach(var f in Setting.All)foreach(bool ac in new[]{true,false}){
            var o=new Observation{Field=f,AC=ac,Layer=s.Plan,Value=f.Key.StartsWith("Max")?100:0};
            s.Fields[o.Id]=o;
        }
        return s;
    }
    static void Formats(){
        Guid plan=Guid.NewGuid(),layer=Guid.NewGuid();
        var f=Setting.All.First(x=>x.Key=="MHz0");
        string prefix=layer+"\r\n"+Setting.Processor+"\r\n"+f.Id+"\r\n";
        var cn=new Overlay(layer,prefix+"当前交流电源设置索引: 无\r\n当前直流电源设置索引: 0x00000000\r\n");
        Check(cn.Resolve(plan,f,true)==plan && cn.Resolve(plan,f,false)==layer,"per-side absent versus explicit zero");
        var en=new Overlay(layer,prefix+"Current AC Power Setting Index: 0x00000000\nCurrent DC Power Setting Index: None");
        Check(en.Resolve(plan,f,true)==layer && en.Resolve(plan,f,false)==plan,"English overlay");
        Check(en.Resolve(plan,Setting.All[0],true)==plan,"unlisted key uses base");
        Check(new Overlay(layer,prefix+"bad input").Resolve(plan,f,true)==null,"malformed field skipped");
        Throws(()=>new Overlay(layer,""),"unknown overlay");
        var data=new byte[32];data[1]=data[3]=1;
        Buffer.BlockCopy(BitConverter.GetBytes(-6520),0,data,16,4);
        Check(BatteryFormat.Watts(data)==6.52,"signed milliwatt conversion");
        data[0]=1;Check(BatteryFormat.Watts(data)==null,"AC ignored");data[0]=0;
        Buffer.BlockCopy(BitConverter.GetBytes(-1),0,data,16,4);
        Check(BatteryFormat.Watts(data)==null,"battery unknown sentinel");
    }
    static void Policies(){
        var s=Reference();Check(s.Mapped && s.Block(false)=="","strict reference match");
        foreach(string mode in new[]{"A","B","C","D"}){
            var rows=Advisor.Propose(s,mode);
            var p=rows.ToDictionary(c=>c.Source.Field.Key,c=>c.Target);
            bool fast=mode=="C"||mode=="D",ac=mode=="D";
            Check(rows.Count==15 && rows.All(c=>c.Source.AC==ac) && p["Epp0"]==p["Epp1"] &&
                p["Epp0"]==(ac?0:fast?75:60) && p["Min0"]==5 && p["Min1"]==5 && p["Auto"]==1 &&
                p["Max0"]==(fast?100:70) && p["Max1"]==(fast?100:80) &&
                p["MHz0"]==(fast?0:mode=="A"?1000:1300) && p["MHz1"]==(fast?0:1500) &&
                p["Long"]==(ac?5:4) && p["Short"]==5 && p["Cool"]==(ac?1:0) &&
                p["GPU"]==(ac?2:0) && p["Boost"]==(ac?2:0) && p["Park"]==100,"reference "+mode);
        }
        string report=Advisor.Report(s);
        Check(!report.Contains(s.Model)&&!report.Contains(s.Cpu)&&!report.Contains(s.Plan.ToString())&&!report.Contains("125H"),"redaction");
        s.Model="Other";
        Check(!s.Mapped && Advisor.Propose(s,"A").All(c=>new[]{"Min0","Min1","Boost","Epp0","Epp1"}.Contains(c.Source.Field.Key)),"Intel hybrid fallback");
        s=new MemoryPower().Scan();
        Check(!s.Hybrid && s.Block(false)=="" && Advisor.Propose(s,"B").Count==2,"AMD single class");
        Check(Advisor.Audit(s).Any(x=>x.Tag=="电池") && Advisor.Audit(s).Any(x=>x.Tag=="显示"),"capacity and display warnings");
        s.Mobile=false;s.Battery=false;
        Check(Advisor.Propose(s,"B").Count==0 && s.Block(true)=="" && s.Block(false)!="","desktop no DC");
        foreach(var mutation in new Action<Snapshot>[]{
            m=>m.Arch="ARM64",m=>m.Build=18000,m=>m.Virtual=true,m=>m.Vendor="other",m=>m.Model="",
            m=>m.Classes.Clear(),m=>m.Classes[2]=1,m=>m.DCMode=null,m=>m.Plan=Guid.Empty,m=>m.Fields.Clear(),m=>m.Demo=true}){
            var a=Reference();mutation(a);Check(a.Block(false)!="" && Calibration.Block(a)!="","unsupported or missing information gated");
        }
        s=Reference();s.Fields.Remove("DC.Epp1");
        Check(Calibration.Block(s)!="" && Advisor.Propose(s,"A").All(r=>r.Source.Id!="DC.Epp1"),"missing EPP class");
        s=new MemoryPower().Scan();s.Fields["DC.Epp0"].Value=60;
        Check(Calibration.Candidate(s).Single().Target==75,"candidate 75");
        s.Fields["DC.Epp0"].Value=75;Check(Calibration.Candidate(s).Single().Target==85,"candidate 85");
        s.Fields["DC.Epp0"].Value=85;Check(Calibration.Block(s)!="","high EPP skipped");
        foreach(var mutate in new Action<Snapshot>[]{
            x=>x.Online=true,x=>x.Charge=29,x=>x.Watts=null,x=>x.Saver=true,x=>x.Absolute=false,x=>x.Effective=null}){
            s=new MemoryPower().Scan();mutate(s);Check(Calibration.Block(s)!="","calibration eligibility");
        }
        Throws(()=>Setting.All.Single(f=>f.Key=="Epp0").Check(101),"EPP bounds");
        Throws(()=>Advisor.Propose(s,"Z"),"unknown policy");
    }
    static void Transactions(){
        var m=new MemoryPower();var t=New(m);
        var keys=new[]{"DC.Epp0","DC.Min0"};
        Throws(()=>t.Apply(Example.Create(),"B",keys),"demo blocked");
        Throws(()=>t.Apply(m.Scan(),"B",new[]{"DC.MHz0"}),"no unverified MHz");
        Throws(()=>t.Apply(m.Scan(),"B",new[]{"AC.Epp0"}),"no cross-side write");
        Throws(()=>t.Apply(m.Scan(),"B",new[]{"DC.Min0","DC.Min0"}),"duplicate");
        var original=m.Scan();var unrelated=m.Scan();unrelated.ACMode=Guid.NewGuid();
        Check(original.Identity(false)==unrelated.Identity(false) && original.Identity(true)!=unrelated.Identity(true),"isolate unrelated overlay");
        var stale=m.Scan();m.Values["DC.Min0"]=7;
        Throws(()=>t.Apply(stale,"B",keys),"stale preview");
        stale=m.Scan();stale.DCMode=Guid.NewGuid();
        Throws(()=>t.Apply(stale,"B",keys),"changed overlay");
        Check(m.Writes==0,"blocked calls no writes");
        m.FailAt=2;
        Throws(()=>t.Apply(m.Scan(),"B",keys),"partial write");
        Check(!t.Pending && m.Scan().Get(false,"Epp0")==25 && m.Scan().Get(false,"Min0")==7,"compensation");
        t.Apply(m.Scan(),"B",keys);t.Apply(m.Scan(),"D",new[]{"AC.Epp0"});
        Check(t.CanUndo(true)&&t.CanUndo(false) && !t.Pending,"separate undo");
        m.Values["DC.Epp0"]=70;
        Throws(()=>t.Restore(false,false),"external edit preserved");
        m.Values["DC.Epp0"]=60;t.Restore(false,false);t.Restore(false,true);
        Check(!t.Pending && !t.CanUndo(false) && m.Scan().Get(false,"Min0")==7 && m.Scan().Get(true,"Epp0")==25,"undo roundtrip");
        t.Apply(m.Scan(),"T",new[]{"DC.Epp0"},true);
        Throws(()=>t.Apply(m.Scan(),"B",keys),"interrupted operation blocks next write");
        Check(t.Pending,"temporary journal");
        t.Restore(true,false);
        Check(m.Scan().Get(false,"Epp0")==25 && !t.Pending,"interrupted recovery");
        var d=Path.Combine(root,"tampered");
        t=new Transaction(m,d);
        t.Apply(m.Scan(),"T",new[]{"DC.Epp0"},true);
        string path=Path.Combine(d,"pending.txt");
        File.WriteAllText(path,File.ReadAllText(path).Replace("DC.Epp0","DC.Unknown"));
        Throws(()=>t.Restore(true,false),"invalid journal ID");
    }
    static void Trials(){
        var m=new MemoryPower();var t=New(m);string path=Path.Combine(root,"result");
        var c=new CancellationTokenSource();int n=0;int scenario=0;
        Func<Calibration.Result> run=()=>Calibration.Run(m.Scan(),m,t,path,c.Token,()=>{
            var b=m.Scan();
            b.Watts=(b.Get(false,"Epp0")==60?6.0:7.0)+(n++%3)*0.03;
            if(n==26){
                if(scenario==1)c.Cancel();
                if(scenario==2)b.Charge=15;
                if(scenario==3)b.Online=true;
                if(scenario==4)b.Watts=null;
                if(scenario==5)throw new IOException();
            }
            return b;
        },(seconds,timer,token)=>token.ThrowIfCancellationRequested(),tick=>{});
        Check(run().Favor && n==72 && m.Writes==2 && !t.Pending && m.Scan().Get(false,"Epp0")==25,"ABBA virtual clock and restore");
        Check(Calibration.Load(path,m.Scan()).Favor,"local calibration replay");
        var other=m.Scan();other.SignalHz=60;Check(Calibration.Load(path,other)==null,"stale result hidden");
        for(scenario=1;scenario<=5;scenario++){
            n=0;c=new CancellationTokenSource();Throws(()=>run(),"trial interruption "+scenario);
            Check(!t.Pending && m.Scan().Get(false,"Epp0")==25,"trial restored "+scenario);
        }
        Func<double,double[]> data=v=>Enumerable.Range(0,15).Select(k=>v+0.02*(k%2)).ToArray();
        Check(!Calibration.Evaluate(new[]{data(7),data(6.8),data(6.9),data(7)}).Favor,"small effect");
        Check(!Calibration.Evaluate(new[]{data(7),data(6),data(8),data(7)}).Favor,"opposite pairs");
        Check(!Calibration.Evaluate(new[]{data(7),Enumerable.Repeat(5.0,15).ToArray(),data(5),data(7)}).Favor,"stale meter");
        Check(!Calibration.Evaluate(new[]{data(7),data(6),data(6),data(9)}).Favor,"baseline drift");
        Throws(()=>Calibration.Evaluate(new[]{data(7)}),"incomplete recording");
        File.WriteAllText(path,"broken");Check(Calibration.Load(path,m.Scan())==null,"damaged local data ignored");
    }
    static void Main(){
        root=Path.Combine(Path.GetTempPath(),"mp-"+Guid.NewGuid().ToString("N").Substring(0,16));
        Directory.CreateDirectory(root);
        try{Formats();Policies();Transactions();Trials();DeepChecks();SafetyChecks();DisplayChecks();Console.WriteLine("Total passing: "+passed);}
        catch(Exception e){Console.Error.WriteLine(e.GetType().Name+" "+e.Message);Environment.ExitCode=1;}
        finally{Directory.Delete(root,true);}
    }
}
