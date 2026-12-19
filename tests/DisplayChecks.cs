using System;
using System.Linq;
using MatePower;

static partial class OfflineTests
{
    static void DisplayChecks(){
        foreach(bool ac in new[]{false,true}){
            var mock=new MemoryPower{Factory=Reference};
            var tx=New(mock);var s=mock.Scan();
            var data=ManualPolicy.Options(s,ac);
            var mhz=data.Single(c=>c.Source.Field.Key=="MHz1");mhz.Target=1500;
            data.Single(c=>c.Source.Field.Key=="Epp0").Target=60;
            data.Single(c=>c.Source.Field.Key=="Min1").Target=5;
            data.Single(c=>c.Source.Field.Key=="Max1").Target=80;
            data.Single(c=>c.Source.Field.Key=="Cool").Target=1;
            var lib=new Profiles(root,s,ac);
            lib.Save("学习",data);
            lib=new Profiles(root,s,ac);
            Check(lib.Load("学习").Single(c=>c.Source.Field.Key=="MHz1").Target==1500&&mock.Writes==0,"named profile roundtrip");
            mhz.Target=1800;lib.Save("学习",data);
            Check(lib.Names.Length==1&&lib.Load("学习").Single(c=>c.Source.Field.Key=="MHz1").Target==1800,"edit saved profile");
            lib.Save("学习",null);Check(new Profiles(root,s,ac).Names.Length==0,"delete profile");
            var ids=data.Where(c=>c.Changed).Select(c=>c.Source.Id).ToList();
            string id=ac?"V":"U";
            Throws(()=>tx.Apply(s,id,ids,true,data),"manual input never used as calibration");
            Throws(()=>tx.Apply(s,ac?"U":"V",ids,false,data),"manual side mismatch");
            mhz.Target=2;Throws(()=>tx.Apply(s,id,ids,false,data),"reject invalid manual MHz");
            mhz.Target=1800;data.Single(c=>c.Source.Field.Key=="Max1").Target=3;
            Throws(()=>tx.Apply(s,id,ids,false,data),"reject manual min/max inversion");
            data.Single(c=>c.Source.Field.Key=="Max1").Target=80;
            tx.Apply(s,id,ids,false,data);
            Check(mock.Scan().Get(ac,"MHz1")==1800&&tx.CanUndo(ac),"manual write simulated");
            tx.Restore(false,ac);Check(mock.Scan().Get(ac,"MHz1")==0&&!tx.Pending,"manual undo simulated");
            mock.FailAt=mock.Writes+2;
            Throws(()=>tx.Apply(s,id,ids,false,data),"manual partial failure");
            Check(mock.Scan().Get(ac,"Epp0")==0&&!tx.Pending,"manual failure rolled back");
        }
        var legacy=DisplayPlan.Parse("auto");
        Check(legacy.Auto && legacy.Target(false)==0 && legacy.Target(true)==144,"personal display migration");
        Check(!DisplayPlan.Parse("off").Auto && DisplayPlan.Parse("smooth").AC==120,"off and smooth");
        Check(DisplayPlan.Parse("v33|1|48|100").ToString()=="v4|1|48|100","legacy manual choices");
        Check(DisplayPlan.Parse("v4|0|60|165").AC==165,"nonreference fixed refresh");
        Throws(()=>DisplayPlan.Parse("v4|2|48|100"),"invalid display enable");
        Throws(()=>DisplayPlan.Parse("v4|1|-1|144"),"invalid display request");
        Throws(()=>DisplayPlan.Parse(""),"no default enable on corruption");
        int[] native={24,30,48,60,75,100,120,144};
        var modes=DisplayPlan.Options(native,true);
        Check(modes.Skip(1).SequenceEqual(native)&&modes[0]==0,"native plus dynamic");
        Check(!DisplayPlan.Options(native,false).Contains(0),"unverified panel no dynamic");
        Check(!DisplayPlan.Options(new[]{60,90},true).Contains(0),"missing 120 Hz");
        Check(!DisplayPlan.Options(new[]{120,144},true).Contains(0),"missing 60 Hz");
        Check(DisplayPlan.Default(modes).ToString()=="v4|0|0|144","new machines opt in");
        Check(DisplayPlan.Default(new[]{60,165}).ToString()=="v4|0|60|165","native fallback");
        Check(DisplayPlan.Matches(0,60,119.99,true)&&!DisplayPlan.Matches(0,60,120,false),"DRR idempotence");
        Check(DisplayPlan.Matches(60,60,120,false)&&!DisplayPlan.Matches(60,60,120,true),"fixed from DRR");
        Check(DisplayPlan.Matches(144,143.99,144,false)&&!DisplayPlan.Matches(144,144,120,false),"mains signal check");
        Check(DisplayPlan.Matches(24,24,120,false),"low desktop refresh");
        Throws(()=>DisplayPlan.RequireStable(true,false,"a","a"),"supply race");
        Throws(()=>DisplayPlan.RequireStable(false,false,"a","b"),"panel race");
    }
}
