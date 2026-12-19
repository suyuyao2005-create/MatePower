using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Linq;
using Microsoft.Win32;
using MatePower;

[assembly:AssemblyTitle("MatePower Community Setup and Recovery")]
static class Setup
{
    const string Title=Edition.Title;
    const string uninstall=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\MatePowerCommunity";
    static readonly Bundle package=new Bundle(Edition.Folder);
    static readonly Transaction tx=new Transaction(new PowerStore(),Edition.Folder);
    static string Exe {get{return Assembly.GetExecutingAssembly().Location;}}
    static bool OpenApp;
    static void Info(string message){MessageBox.Show(message,Title,MessageBoxButtons.OK,MessageBoxIcon.Information);}
    static bool Ask(string text){return MessageBox.Show(text,Title,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
    static void Shortcut(bool remove){
        string desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if(String.IsNullOrWhiteSpace(desktop))return;
        string path=Path.Combine(desktop,Title+".lnk");
        if(remove!=File.Exists(path))return;
        Bundle.CheckFile(path);
        var shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        try{
            object lnk=shell.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{path});
            try{
                var t=lnk.GetType();
                if(remove){
                    var target=(string)t.InvokeMember("TargetPath",BindingFlags.GetProperty,null,lnk,null);
                    if(String.Equals(target,package.App,StringComparison.OrdinalIgnoreCase))File.Delete(path);
                }else{
                    t.InvokeMember("TargetPath",BindingFlags.SetProperty,null,lnk,new object[]{package.App});
                    t.InvokeMember("WorkingDirectory",BindingFlags.SetProperty,null,lnk,new object[]{package.Root});
                    t.InvokeMember("Save",BindingFlags.InvokeMethod,null,lnk,null);
                }
            }finally{Marshal.FinalReleaseComObject(lnk);}
        }finally{Marshal.FinalReleaseComObject(shell);}
    }

    static void Register(){
        using(var key=Registry.CurrentUser.CreateSubKey(uninstall)){
            key.SetValue("DisplayName",Title);
            key.SetValue("DisplayVersion",AssemblyName.GetAssemblyName(package.App).Version.ToString(3));
            key.SetValue("InstallLocation",package.Root);
            key.SetValue("DisplayIcon",package.App);
            key.SetValue("UninstallString","\""+package.Tool+"\" --remove");
            key.SetValue("ModifyPath","\""+package.Tool+"\" --repair");
        }
    }
    static void Ready(){
        Edition.CheckClosed();package.CheckFolder();
        if(tx.Pending)throw new InvalidOperationException("请先通过恢复工具处理未完成的事务。");
    }
    static void Install(){
        Ready();
        if(!Ask("MatePower Community "+Edition.Version+"\n\n安装或修复到当前账户，注册卸载入口并尝试创建桌面快捷方式。\n"+
            package.Root+"\n\n将读取硬件与电源设置并在本机备份可管理项。已有的初始记录会保留。不会切换电源或自动校准。继续吗？"))return;
        var s=WindowsProbe.Read();
        int n=tx.Capture(s);
        if(n==0&&!Ask("未识别到可写入的电源设置，无法建立初始备份。仍安装以查看只读诊断吗？"))return;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Product"))
        using(var data=new MemoryStream()){
            stream.CopyTo(data);
            package.Update(data.ToArray(),File.ReadAllBytes(Exe),Register);
        }
        string note="已核对 "+n+" 个备份字段。恢复工具保存在安装目录。\n";
        try{Shortcut(false);}catch(Exception){note+="未创建快捷方式，请手动打开 "+package.App+"\n";}
        OpenApp=Ask("安装完成。\n"+note+"\n现在打开设备诊断吗？");
    }
    static bool Registered(){
        using(var k=Registry.CurrentUser.OpenSubKey(uninstall))
            return k!=null && String.Equals(k.GetValue("InstallLocation") as string,package.Root,StringComparison.OrdinalIgnoreCase);
    }
    static void Remove(){
        Ready();
        if(!Registered())throw new InvalidOperationException("当前账户没有已登记的社区版，请核对安装路径。");
        if(!Ask("卸载 MatePower Community？\n\n移除本程序的自动显示任务、当前账户的主程序、程序备份、匹配的快捷方式及卸载登记。保留恢复工具和本机数据。Windows 参数不会自动还原。若希望先还原，请点否并选择初始设置。\n\n"+package.Root))return;
        DisplayTask.Detach();
        package.RemovePrograms();
        string warning="";
        try{Shortcut(true);}catch(Exception){warning="\n请手动检查桌面快捷方式。";}
        Registry.CurrentUser.DeleteSubKey(uninstall,false);
        Info("已卸载。确认不再需要恢复记录后，退出本工具并自行清理以下专属目录。\n"+package.Root+warning);
    }
    static void RestoreSide(bool ac,bool initial){
        Ready();
        var s=WindowsProbe.Read();
        var book=tx.Book(s,ac);
        if(initial){
            if(!book.Exists){Info("本计划在这一侧没有初始备份。");return;}
            var rows=book.Preview(s);
            if(rows.Count==0){Info("该侧没有仍需还原的托管参数。");return;}
            if(!Ask("恢复"+RecoveryBook.Side(ac)+"初始值？本侧撤销历史将清空。\n\n"+RecoveryBook.Summary(s,rows)))return;
            tx.Reset(s,ac);
        }else{
            if(!tx.CanUndo(ac,s)){Info("该侧没有可撤销的记录。");return;}
            if(!Ask("撤销最近一次"+RecoveryBook.Side(ac)+"保存并刷新同一计划？"))return;
            tx.Restore(false,ac);
        }
        Info("还原成功，已验证回读。");
    }
    static void Resolve(){
        Edition.CheckClosed();
        if(!tx.Pending){Info("没有中断事务。");return;}
        if(Ask("根据待恢复日志复核并还原参数？会刷新同一计划。")){
            tx.Restore(true,false);Info("日志已处理并回读。");
        }
    }
    static void Rollback(){
        Ready();
        if(!File.Exists(package.Previous))throw new IOException("没有旧程序副本。");
        var file=AssemblyName.GetAssemblyName(package.Previous);
        if(file.Name!="MatePower.Community")throw new InvalidDataException("无法识别旧程序。");
        if(!Ask("将程序文件回退至 "+file.Version+" 并保留当前程序副本？\n将移除自动显示任务，不会还原电源参数。降到 0.2 时仍请使用当前独立恢复工具管理 0.3 记录。"))return;
        DisplayTask.Detach();
        package.Rollback();Register();Info("已交换程序版本。");
    }
    static void Run(bool remove){
        using(var win=new Form()){
            win.Text=Title+"   /   "+Edition.Version;
            win.StartPosition=FormStartPosition.CenterScreen;
            win.Width=520;win.Height=575;win.AutoScaleMode=AutoScaleMode.Dpi;
            win.MinimumSize=new System.Drawing.Size(440,400);
            var list=new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(18),AutoScroll=true,
                FlowDirection=FlowDirection.TopDown,WrapContents=false};
            win.Controls.Add(list);
            list.Controls.Add(new Label{Width=408,Height=55,Text=(remove?"卸载前可先恢复电源设置。":"安装与独立恢复工具")+
                "\n请先退出社区版。所有电源修改都需要单独确认。"});
            Action<string,Action> item=(name,action)=>{
                var b=new Button{Width=376,Height=40,Text=name};
                b.Click+=delegate{
                    try{win.UseWaitCursor=true;action();if(OpenApp)win.Close();}
                    catch(Exception ex){MessageBox.Show(win,ex.Message,Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                    finally{win.UseWaitCursor=false;}
                };
                list.Controls.Add(b);
            };
            if(!remove)item("安装 / 更新 / 修复   "+Edition.Version,Install);
            item("处理未完成的电源事务",Resolve);
            item("恢复离电初始值",()=>RestoreSide(false,true));
            item("恢复插电初始值",()=>RestoreSide(true,true));
            item("撤销最近一次离电保存",()=>RestoreSide(false,false));
            item("撤销最近一次插电保存",()=>RestoreSide(true,false));
            if(!remove)item("回退程序版本",Rollback);
            item("卸载主程序并保留恢复工具",()=>{Remove();if(!Registered())win.Close();});
            Application.Run(win);
        }
    }
    [STAThread] static void Main(string[] args){
        Application.EnableVisualStyles();
        try{
            using(Edition.Lock()){
                Edition.CheckClosed();Run(args.Contains("--remove"));
            }
            if(OpenApp)Process.Start(new ProcessStartInfo(package.App){UseShellExecute=false,WorkingDirectory=package.Root});
        }catch(Exception ex){MessageBox.Show(ex.Message,Title,MessageBoxButtons.OK,MessageBoxIcon.Error);}
    }
}
