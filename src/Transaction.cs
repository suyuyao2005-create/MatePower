using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace MatePower
{
    public interface IStore
    {
        Snapshot Scan();
        void Put(Snapshot s,Observation o,int expected,int value);
        void Refresh(Snapshot s,bool ac);
    }

    // The file contains neither an executable command nor a destination to trust.
    // Recovery re-resolves each ID from the same machine and same policy layer.
    public sealed class Transaction
    {
        readonly IStore store;
        readonly string root;
        public Transaction(IStore power,string folder){store=power;root=folder;}
        string PendingFile {get{return Path.Combine(root,"pending.txt");}}
        string UndoFile(bool ac){return Path.Combine(root,ac?"undo-ac.txt":"undo-dc.txt");}
        public bool Pending {get{return File.Exists(PendingFile);}}
        public RecoveryBook Book(Snapshot s,bool ac){return new RecoveryBook(root,s,ac);}
        public bool CanUndo(bool ac,Snapshot s=null){
            try{return Book(s??store.Scan(),ac).Depth>0||File.Exists(UndoFile(ac));}
            catch(Exception){return false;}
        }
        public int Capture(Snapshot s){
            Require(!Pending,"请先恢复中断事务。");
            int fields=0;
            foreach(bool ac in new[]{false,true}){
                if(s.Block(ac)!="")continue;
                var book=Book(s,ac);book.Capture(s);fields+=book.Fields;
            }
            return fields;
        }
        public void Reset(Snapshot seen,bool ac){
            Require(!Pending,"请先恢复中断事务。");
            var preview=Book(seen,ac).Preview(seen);
            Require(preview.Count>0,"本侧没有可恢复的修改。");
            string mode=ac?"S":"R";
            var fresh=store.Scan();
            var rows=Book(fresh,ac).Preview(fresh);
            string record=Journal(seen,mode,preview);
            Require(record==Journal(fresh,mode,rows));
            Validate(fresh,rows,true);
            Save(PendingFile,record);
            Restore(true,ac);
        }
        public static string Hash(string text){
            using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }
        public static void Save(string path,string text){
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".tmp");
            try{
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    var bytes=Encoding.UTF8.GetBytes(text);f.Write(bytes,0,bytes.Length);f.Flush(true);
                }
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        static void Require(bool ok,string message="配置已变更，请重新识别。"){
            if(!ok)throw new InvalidOperationException(message);
        }
        static void Validate(Snapshot s,List<Choice> rows,bool back){
            Require(rows.Count>0,"没有可写入的差异。");
            bool ac=rows[0].Source.AC;
            Require(s.Block(ac)=="",s.Block(ac));
            Require(rows.Select(x=>x.Source.Id).Distinct().Count()==rows.Count);
            foreach(var r in rows){
                var o=r.Source;Require(o.AC==ac && r.Changed);
                o.Field.Check(r.Target);o.Field.Check(o.Value);
            }
            foreach(string k in new[]{"0","1"}){
                Func<string,int?> after=name=>{
                    var choice=rows.FirstOrDefault(c=>c.Source.Field.Key==name+k);
                    return choice==null?s.Get(ac,name+k):back?choice.Source.Value:choice.Target;
                };
                if(!rows.Any(c=>c.Source.Field.Key=="Min"+k||c.Source.Field.Key=="Max"+k))continue;
                Require(after("Min")<=after("Max"),"最小与最大状态不匹配或无法成对验证。");
            }
        }
        static bool IsAC(string mode){return mode=="D"||mode=="P"||mode=="S"||mode=="V";}
        static string Journal(Snapshot s,string mode,List<Choice> rows){
            return Hash(s.Identity(IsAC(mode)))+"|"+mode+"\n"+String.Join("\n",rows.Select(r=>
                r.Source.Id+"|"+r.Source.Layer+"|"+r.Source.Value+"|"+r.Target));
        }
        static List<Choice> Decode(Snapshot s,string record,bool partial,List<string> external){
            Require(record.Length<=8192,"记录大小异常。");
            var lines=record.Replace("\r","").Split('\n');Require(lines.Length>1);
            var header=lines[0].Split('|');
            Require(header.Length==2 && header[0]==Hash(s.Identity(IsAC(header[1]))),"机器或计划已变化，暂停恢复。");
            string mode=header[1];var rows=new List<Choice>();
            foreach(string line in lines.Skip(1)){
                var a=line.Split('|');Require(a.Length==4 && s.Fields.ContainsKey(a[0]));
                var cur=s.Fields[a[0]];
                int old=Int32.Parse(a[2]),target=Int32.Parse(a[3]);
                Require(cur.Layer.ToString()==a[1] && cur.AC==IsAC(mode));
                if(cur.Value!=target && !(partial && cur.Value==old)){
                    Require(partial && (mode=="P"||mode=="Q"),"发现外部更改，未覆盖。");
                    external.Add(cur.Field.Title);continue;
                }
                if(mode=="R"||mode=="S")Require(partial);
                else if(mode=="U"||mode=="V")Require(ManualPolicy.Options(s,cur.AC).Any(c=>c.Source.Id==cur.Id));
                else if(mode=="Q"||mode=="P")Require(DeepPolicy.Allowed(cur.Field.Key));
                else if(mode=="T")Require(!cur.AC && cur.Field.Key.StartsWith("Epp") && new[]{60,75,85}.Contains(target) && old<target);
                else Require(Advisor.Propose(s,mode).Any(c=>c.Source.Id==cur.Id && c.Target==target)
                    || (mode!="D" && cur.Field.Key.StartsWith("Min") && target==5 && old>5));
                rows.Add(new Choice{Source=new Observation{AC=cur.AC,Layer=cur.Layer,Field=cur.Field,Value=old},Target=target});
            }
            if(rows.Count!=0||external.Count==0)Validate(s,rows,true);
            return rows;
        }
        static void Verify(Snapshot s,Snapshot check,List<Choice> rows,bool back){
            Require(s.Identity(rows[0].Source.AC)==check.Identity(rows[0].Source.AC) && check.Block(rows[0].Source.AC)=="");
            foreach(var r in rows){
                Observation v;
                Require(check.Fields.TryGetValue(r.Source.Id,out v) && v.Layer==r.Source.Layer &&
                    v.Value==(back?r.Source.Value:r.Target),"写入后核对失败。");
            }
        }

        public void Apply(Snapshot seen,string mode,IEnumerable<string> selected,bool temporary=false,List<Choice> custom=null){
            Require(!Pending,"请先恢复中断事务。");
            bool deep=mode=="P"||mode=="Q",manual=mode=="U"||mode=="V",ac=IsAC(mode);
            Require((deep||manual)==(custom!=null) && (!manual||!temporary));
            Require(seen.Block(ac)=="",seen.Block(ac));
            var s=store.Scan();
            Require(s.Identity(ac)==seen.Identity(ac) && s.Block(ac)=="");
            if(temporary)Require(deep?DeepPolicy.Block(s,ac)=="":mode=="T" && Calibration.Block(s)=="","校准前提已变化。");
            var ids=selected.ToList();
            var options=manual?ManualPolicy.Bind(s,ac,custom):deep?DeepPolicy.Bind(s,ac,custom):mode=="T"?Calibration.Candidate(s):Advisor.Propose(s,mode);
            var rows=options.Where(c=>c.Changed && ids.Contains(c.Source.Id)).ToList();
            Require(rows.Count==ids.Count && (mode!="T" || rows.Count==options.Count));
            if(manual){
                Require(rows.Count==options.Count(c=>c.Changed));
                rows=rows.OrderBy(r=>r.Source.Field.Key.StartsWith("Max")?(r.Target>r.Source.Value?-1:1):0).ToList();
            }
            if(deep){
                Require(rows.Count==options.Count(c=>c.Changed),"请完整核对本机组合。");
                if(temporary)Require(DeepPolicy.Steps(ac).Any(level=>DeepPolicy.Profile(s,ac,level)
                    .Select(r=>r.Target).SequenceEqual(options.Select(r=>r.Target))),"候选不在校准范围内。");
            }
            foreach(var o in seen.Fields.Values.Where(v=>v.AC==ac)){
                Observation now;
                Require(s.Fields.TryGetValue(o.Id,out now) && now.Layer==o.Layer && now.Value==o.Value);
            }
            Require(s.Fields.Values.Count(x=>x.AC==ac)==seen.Fields.Values.Count(x=>x.AC==ac));
            Validate(s,rows,false);
            var book=Book(s,ac);
            book.Capture(s);book.Guard(rows);
            string record=Journal(s,mode,rows);
            Save(PendingFile,record);
            try{
                foreach(var c in rows)store.Put(s,c.Source,c.Source.Value,c.Target);
                store.Refresh(s,ac);
                Verify(s,store.Scan(),rows,false);
                if(!temporary){book.Commit(record,rows);File.Delete(PendingFile);}
            }catch(Exception failure){
                try{Restore(true,ac);}
                catch(Exception ex){throw new InvalidOperationException("写入中断，请检查待恢复记录。"+ex.Message);}
                throw new InvalidOperationException("未完成，已回退。"+failure.Message);
            }
        }

        public void Restore(bool pending,bool ac){
            if(!pending)Require(!Pending,"请先恢复中断事务。");
            var s=store.Scan();
            string file=pending?PendingFile:UndoFile(ac);
            string record=pending?null:Book(s,ac).Top;
            if(record==null){
                Require(File.Exists(file)&&new FileInfo(file).Length<=8192,"未找到有效的恢复记录。");
                record=File.ReadAllText(file);
            }
            var external=new List<string>();
            var rows=Decode(s,record,pending,external);
            var mode=record.Split('\n')[0].Split('|')[1].Trim();
            bool reset=mode=="R"||mode=="S";
            var book=Book(s,IsAC(mode));
            if(reset)book.CheckReset(rows);
            if(!pending){
                Require(ac==rows[0].Source.AC);
                Save(PendingFile,record);
            }
            if(rows.Count>0){
                ac=rows[0].Source.AC;
                rows.Reverse();
                rows=rows.OrderBy(r=>r.Source.Field.Key.StartsWith("Max") && r.Source.Value>r.Target?-1:
                    r.Source.Field.Key.StartsWith("Max")?1:0).ToList();
                foreach(var r in rows)
                    if(s.Fields[r.Source.Id].Value==r.Target)store.Put(s,r.Source,r.Target,r.Source.Value);
                store.Refresh(s,ac);
                Verify(s,store.Scan(),rows,true);
            }
            book.Finish(record,rows,reset);
            if(File.Exists(UndoFile(ac)) && File.ReadAllText(UndoFile(ac))==record)File.Delete(UndoFile(ac));
            File.Delete(PendingFile);
            if(external.Count>0)throw new InvalidOperationException("其余项目已核对，保留了外部更改的项目 "+String.Join("、",external));
        }
    }
}
