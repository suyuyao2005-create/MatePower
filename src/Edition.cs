using System;
using System.Threading;
using System.IO;
[assembly:System.Reflection.AssemblyVersion("0.5.0.0")]
[assembly:System.Reflection.AssemblyFileVersion("0.5.0.0")]
[assembly:System.Reflection.AssemblyProduct("MatePower Community")]
namespace MatePower
{
    public static class Edition
    {
        public const string Version="0.5.0";
        public const string Title="MatePower Community";
        public const string WindowEvent=@"Local\MatePower.Community.UI.v1";
        public static string Folder {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MatePowerCommunity");}}
        public static Mutex Lock(){
            bool first;
            var m=new Mutex(false,@"Local\MatePower.Community.Maintenance.v3",out first);
            if(!first){m.Dispose();throw new InvalidOperationException("请先退出正在运行的社区版或维护工具。");}
            return m;
        }
        public static void CheckClosed(){
            EventWaitHandle pulse;
            if(EventWaitHandle.TryOpenExisting(WindowEvent,out pulse)){
                pulse.Dispose();throw new InvalidOperationException("请先退出已打开的 MatePower Community。");
            }
        }
    }
}
