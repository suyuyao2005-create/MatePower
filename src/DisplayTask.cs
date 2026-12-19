using System;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading;

namespace MatePower
{
    // Current interactive user, no credentials or elevation. Never overwrite another task.
    public static class DisplayTask
    {
        const string LegacyName="MatePower-Display";
        const string Command="--display-sync";
        static string User{get{return WindowsIdentity.GetCurrent().User.Value;}}
        static string Name{get{return LegacyName+"-"+User;}}
        static string AppPath{get{return new Bundle(Edition.Folder).App;}}
        public static bool Installed{get{return String.Equals(Assembly.GetExecutingAssembly().Location,AppPath,StringComparison.OrdinalIgnoreCase);}}
        static dynamic Folder(){
            dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
            service.Connect();
            return service.GetFolder(@"\");
        }
        static dynamic Find(dynamic folder,string name){
            try{return folder.GetTask(name);}
            catch(Exception e){if(e.HResult==unchecked((int)0x80070002))return null;throw;}
        }
        static bool Same(dynamic t,string path){
            if(t==null)return false;
            dynamic d=t.Definition;
            if(d.Actions.Count!=1||d.Actions.Item(1).Type!=0||d.Principal.LogonType!=3||d.Principal.RunLevel!=0)return false;
            string owner=d.Principal.UserId;
            if(!String.Equals(owner,User,StringComparison.OrdinalIgnoreCase)){
                try{if(new NTAccount(owner).Translate(typeof(SecurityIdentifier)).Value!=User)return false;}
                catch(IdentityNotMappedException){return false;}
            }
            dynamic a=d.Actions.Item(1);
            return String.Equals((string)a.Path,path,StringComparison.OrdinalIgnoreCase)&&(string)a.Arguments==Command;
        }
        static dynamic Ours(dynamic folder,bool checkLegacy){
            dynamic task=Find(folder,Name);
            if(task!=null&&!Same(task,AppPath))throw new IOException("同名事件任务不属于本程序，已停止。");
            dynamic legacy=Find(folder,LegacyName);
            if(Same(legacy,AppPath)){
                if(task!=null)throw new IOException("发现两个显示任务，请先检查任务计划程序。");
                return legacy;
            }
            string old=Path.Combine(Path.GetDirectoryName(Edition.Folder),"MatePower125","MatePower.exe");
            if(checkLegacy&&Same(legacy,old)&&legacy.Enabled)throw new IOException("个人版显示任务仍在使用，请先迁移旧任务。");
            return task;
        }
        public static bool Active(){
            dynamic t=Ours(Folder(),true);
            return t!=null && t.Enabled;
        }
        static string Trigger(string condition,int delay){
            return "<EventTrigger><Delay>PT"+delay+"S</Delay><Subscription>&lt;QueryList&gt;&lt;Query Id=\"0\" Path=\"System\"&gt;&lt;Select Path=\"System\"&gt;*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and ("+condition+")]]&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;</Subscription></EventTrigger>";
        }
        static string Definition(){
            return "<Task version=\"1.4\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"+
                "<RegistrationInfo><Description>MatePower Community · Internal display on power, logon or resume</Description></RegistrationInfo>"+
                "<Triggers>"+Trigger("EventID=105",1)+Trigger("EventID=107 or EventID=507",4)+
                "<LogonTrigger><Delay>PT10S</Delay><UserId>"+User+"</UserId></LogonTrigger></Triggers>"+
                "<Principals><Principal id=\"User\"><UserId>"+User+"</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"+
                "<Settings><MultipleInstancesPolicy>Queue</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"+
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT30S</ExecutionTimeLimit></Settings>"+
                "<Actions Context=\"User\"><Exec><Command>"+System.Security.SecurityElement.Escape(AppPath)+"</Command><Arguments>"+Command+"</Arguments></Exec></Actions></Task>";
        }
        static void Ensure(){
            dynamic dir=Folder(),t=Ours(dir,true);
            if(t==null)dir.RegisterTask(Name,Definition(),2,User,null,3,null);
            else if(!t.Enabled)t.Enabled=true;
            if(!Active())throw new IOException("未能核对事件任务。");
        }
        public static string Config{get{return Path.Combine(Edition.Folder,"display-mode.txt");}}
        public static DisplayPlan Load(){
            if(!File.Exists(Config))return null;
            Bundle.CheckFile(Config);
            if(new FileInfo(Config).Length>128)throw new InvalidDataException("显示偏好文件异常。");
            return DisplayPlan.Parse(File.ReadAllText(Config).Trim());
        }
        static void Store(DisplayPlan p){
            new Bundle(Edition.Folder).CheckFolder();Bundle.CheckFile(Config);
            Transaction.Save(Config,p.ToString());
        }
        public static void Save(DisplayPlan p){
            if(!Installed)throw new IOException("自动切换需使用已安装的主程序。");
            Exclusive(delegate{
                if(p.Auto){
                    var panel=new InternalPanel();
                    var rates=panel.Inspect(Load());
                    if((p.DC==0||p.AC==0)&&(!panel.Confirmed||p.Pair==null||!p.Pair.Same(panel.Pair)))
                        throw new IOException("请先手动启用 DRR 并确认回读，再保存自动切换。");
                    if(Array.IndexOf(rates,p.DC)<0||Array.IndexOf(rates,p.AC)<0)throw new IOException("驱动列表已变化。");
                    Ensure();
                }
                Store(p);
                return "";
            });
        }
        // Rollback must not launch an older build (which might open the main window).
        public static void Detach(){
            Exclusive(delegate{
                dynamic dir=Folder(),t=Ours(dir,false);
                if(t!=null)dir.DeleteTask((string)t.Name,0);
                if(!File.Exists(Config))return "";
                DisplayPlan p;
                try{p=Load();}catch(InvalidDataException){p=new DisplayPlan(false,0,144);}
                Store(new DisplayPlan(false,p.DC,p.AC));
                return "";
            });
        }
        static string Exclusive(Func<string> work){
            using(var m=new Mutex(false,@"Local\MatePower125-Display-v2")){
                try{if(!m.WaitOne(5000))throw new IOException("正在切换显示，请稍后再试。");}
                catch(AbandonedMutexException){}
                try{return work();}finally{m.ReleaseMutex();}
            }
        }
        static string FailureFile{get{return Path.Combine(Edition.Folder,"display-error.txt");}}
        static bool Recent(string token){
            try{
                if(!File.Exists(FailureFile)||new FileInfo(FailureFile).Length>4096)return false;
                Bundle.CheckFile(FailureFile);
                using(var f=File.OpenText(FailureFile))
                    return DynamicPair.SuppressRetry(f.ReadLine(),token,(DateTime.UtcNow-File.GetLastWriteTimeUtc(FailureFile)).TotalSeconds);
            }catch(IOException){return false;}
        }
        public static string Execute(int? manual,DynamicPair preview=null){
            return Exclusive(delegate{
                DisplayPlan plan=Load();
                if(!manual.HasValue && (plan==null||!plan.Auto||!Installed))return "自动切换已关闭。";
                if(File.Exists(Path.Combine(Edition.Folder,"pending.txt")))throw new IOException("有未完成的电源操作。");
                bool ac=InternalPanel.Power();
                if(!manual.HasValue){
                    Thread.Sleep(650);
                    if(File.Exists(Path.Combine(Edition.Folder,"pending.txt")))throw new IOException("有未完成的电源操作。");
                }
                if(InternalPanel.Power()!=ac)throw new IOException("供电正在变化。");
                var panel=new InternalPanel();
                int target=manual??plan.Target(ac);
                string token=Transaction.Hash(plan+"|"+ac+"|"+panel);
                if(!manual.HasValue&&Recent(token))return "相同切换刚失败，已略过重复事件。";
                try{return panel.Switch(target,ac,plan,preview,!manual.HasValue);}
                catch(Exception e){
                    if(!manual.HasValue)try{
                        Bundle.CheckFile(FailureFile);
                        Transaction.Save(FailureFile,token+"\n"+DateTime.Now.ToString("s")+"  "+e.Message);
                    }catch(IOException){}
                    throw;
                }
            });
        }
        public static int Background(){
            try{Execute(null);return 0;}
            catch(Exception){return 1;}
        }
    }
}
