using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace MatePower
{
    // One checksummed file per device / plan / side. Initial values are immutable.
    // The last values and up to ten undo frames are replaced together.
    public sealed class RecoveryBook
    {
        sealed class Slot{
            public Guid Layer;
            public int Initial;
            public int? Last;
        }
        readonly SortedDictionary<string,Slot> slots=new SortedDictionary<string,Slot>();
        readonly List<string> frames=new List<string>();
        readonly string path,signature;
        readonly bool ac;
        public int Depth {get{return frames.Count;}}
        public int Fields {get{return slots.Count;}}
        public int Managed {get{return slots.Count(x=>x.Value.Last.HasValue);}}
        public string Top {get{return Depth==0?null:frames[0];}}
        public bool Exists {get{return File.Exists(path);}}
        public string PathOnDisk {get{return path;}}
        public static string Side(bool ac){return ac?"插电":"离电";}
        static void Check(bool ok){if(!ok)throw new InvalidDataException("恢复记录无法核对，已停止写入。请保留原文件。");}
        public RecoveryBook(string folder,Snapshot s,bool plugged){
            ac=plugged;
            signature=Transaction.Hash("mp3|"+s.Identity(ac)).Replace('/','_').Replace('+','-').TrimEnd('=');
            path=Path.Combine(folder,(ac?"ac-":"dc-")+signature.Substring(0,16)+".mpstate");
            if(!Exists)return;
            Check(new FileInfo(path).Length<150000);
            string raw=File.ReadAllText(path);
            int i=raw.IndexOf('\n');Check(i>0);
            string text=raw.Substring(i+1);
            Check(Transaction.Hash(text)==raw.Substring(0,i));
            string[] lines=text.Split('\n');
            Check(lines.Length>=2 && lines[0]==signature);
            foreach(string line in lines.Skip(1)){
                if(line.StartsWith("!")){
                    Check(frames.Count<10);
                    frames.Add(Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(1))));
                    continue;
                }
                string[] a=line.Split('|');Check(a.Length==4);
                string prefix=ac?"AC.":"DC.";
                Check(a[0].StartsWith(prefix));
                var f=Setting.All.Single(x=>x.Key==a[0].Substring(3));
                var v=new Slot{Layer=Guid.Parse(a[1]),Initial=Int32.Parse(a[2])};
                f.Check(v.Initial);
                if(a[3]!="-"){v.Last=Int32.Parse(a[3]);f.Check(v.Last.Value);}
                slots.Add(a[0],v);
            }
            Check(slots.Count>0);
        }
        void Save(){
            string body=String.Join("\n",new[]{signature}.Concat(slots.Select(x=>
                x.Key+"|"+x.Value.Layer+"|"+x.Value.Initial+"|"+(x.Value.Last.HasValue?x.Value.Last.Value.ToString():"-")))
                .Concat(frames.Select(f=>"!"+Convert.ToBase64String(Encoding.UTF8.GetBytes(f)))));
            Transaction.Save(path,Transaction.Hash(body)+"\n"+body);
        }
        public void Capture(Snapshot s){
            if(s.Block(ac)!="")throw new InvalidOperationException(s.Block(ac));
            bool changed=false;
            foreach(var o in s.Fields.Values.Where(v=>v.AC==ac)){
                if(slots.ContainsKey(o.Id))continue;
                o.Field.Check(o.Value);
                slots.Add(o.Id,new Slot{Layer=o.Layer,Initial=o.Value});changed=true;
            }
            if(changed)Save();
        }
        public void Guard(IEnumerable<Choice> rows){
            foreach(var r in rows){
                Slot v;
                if(!slots.TryGetValue(r.Source.Id,out v)||v.Layer!=r.Source.Layer)
                    throw new InvalidOperationException("设置的作用层已变化，暂停写入。");
            }
        }
        public void CheckReset(IEnumerable<Choice> rows){
            Guard(rows);
            foreach(var r in rows){
                Slot v=slots[r.Source.Id];
                Check(v.Initial==r.Source.Value && (v.Last==r.Target||!v.Last.HasValue));
            }
        }
        public void Commit(string record,List<Choice> rows){
            Guard(rows);
            foreach(var r in rows)SetLast(r.Source.Id,r.Target);
            frames.Insert(0,record);if(frames.Count>10)frames.RemoveAt(10);
            Save();
        }
        void SetLast(string key,int value){
            var slot=slots[key];
            slot.Last=value==slot.Initial?(int?)null:value;
        }
        public void Finish(string record,List<Choice> rows,bool reset){
            if(!Exists)return;
            if(reset){
                foreach(var row in rows)SetLast(row.Source.Id,row.Source.Value);
                frames.Clear();
            }else if(Top==record){
                foreach(var row in rows)SetLast(row.Source.Id,row.Source.Value);
                frames.RemoveAt(0);
            }else return;
            Save();
        }
        public List<Choice> Preview(Snapshot s){
            if(s.Block(ac)!="")throw new InvalidOperationException(s.Block(ac));
            var rows=new List<Choice>();
            foreach(var pair in slots){
                var v=pair.Value;
                if(!v.Last.HasValue)continue;
                Observation o;
                if(!s.Fields.TryGetValue(pair.Key,out o)||o.Layer!=v.Layer)
                    throw new InvalidOperationException(pair.Key+" 的作用层有变化，暂停恢复。");
                if(o.Value!=v.Initial && o.Value!=v.Last.Value)
                    throw new InvalidOperationException(Advisor.Label(s,o.Field)+" 已被外部修改，暂不覆盖本侧。");
                if(o.Value==v.Initial)continue;
                rows.Add(new Choice{Source=new Observation{AC=ac,Field=o.Field,Value=v.Initial,Layer=o.Layer},
                    Target=o.Value,Reason="初始值"});
            }
            return rows;
        }
        public static string Summary(Snapshot s,List<Choice> rows){
            return String.Join("\n",rows.Select(r=>Advisor.Label(s,r.Source.Field)+"    "+
                r.Source.Field.Format(r.Target)+" → "+r.Source.Field.Format(r.Source.Value)));
        }
    }
}
