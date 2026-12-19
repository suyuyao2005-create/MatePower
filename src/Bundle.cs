using System;
using System.IO;
using System.Security.Cryptography;
using System.Linq;

namespace MatePower
{
    // Work only with the named program files. Never scan, move, or remove a directory tree.
    public sealed class Bundle
    {
        public readonly string Root,App,Tool,Previous;
        public Bundle(string folder){
            Root=Path.GetFullPath(folder);
            App=Path.Combine(Root,"MatePower.Community.exe");
            Tool=Path.Combine(Root,"MatePower.Recovery.exe");
            Previous=App+".bak";
        }
        public static string Digest(byte[] bytes){
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","");
        }
        public static void CheckFile(string path){
            if(File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("目标是文件链接，已停止。");
        }
        public void CheckFolder(){
            if(Directory.Exists(Root) && (File.GetAttributes(Root)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("安装目录为重解析点，已停止。");
            foreach(var name in new[]{App,Tool,Previous})CheckFile(name);
        }
        static void Replace(string path,byte[] next){
            CheckFile(path);
            if(next==null){if(File.Exists(path))File.Delete(path);return;}
            if(File.Exists(path) && Digest(File.ReadAllBytes(path))==Digest(next))return;
            var tmp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".tmp");
            try{
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    f.Write(next,0,next.Length);f.Flush(true);
                }
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
                if(Digest(File.ReadAllBytes(path))!=Digest(next))throw new IOException("安装文件校验失败。");
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        static byte[] Existing(string path){
            if(!File.Exists(path))return null;
            if(new FileInfo(path).Length>16777216)throw new IOException("目标文件大小异常。");
            return File.ReadAllBytes(path);
        }
        public void Update(byte[] next,byte[] recovery,Action register){
            if(next==null || next.Length==0 || recovery==null || recovery.Length==0)throw new InvalidDataException();
            CheckFolder();Directory.CreateDirectory(Root);
            byte[] old=Existing(App),oldTool=Existing(Tool),older=Existing(Previous);
            try{
                Replace(Tool,recovery);
                if(old!=null&&!old.SequenceEqual(next))Replace(Previous,old);
                Replace(App,next);
                register();
            }catch{
                Replace(App,old);Replace(Previous,older);Replace(Tool,oldTool);throw;
            }
        }
        public void Rollback(){
            CheckFolder();
            var prior=Existing(Previous);var current=Existing(App);
            if(prior==null || current==null)throw new IOException("缺少可回退的程序。");
            try{Replace(App,prior);Replace(Previous,current);}
            catch{Replace(App,current);Replace(Previous,prior);throw;}
        }
        public void RemovePrograms(){
            CheckFolder();
            Replace(App,null);Replace(Previous,null);
        }
    }
}
