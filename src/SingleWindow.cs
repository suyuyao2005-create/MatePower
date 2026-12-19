using System;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

[assembly: System.Reflection.AssemblyTitle("MatePower Community")]
sealed class SingleWindow:IDisposable {
 static readonly string key="MatePower.Community.UI.v1";
 readonly EventWaitHandle pulse;
 RegisteredWaitHandle watch;
 public readonly bool First;
 delegate bool EnumProc(IntPtr h,IntPtr param);
 [DllImport("user32.dll")]static extern bool EnumWindows(EnumProc callback,IntPtr param);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool SetProp(IntPtr h,string k,IntPtr v);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetProp(IntPtr h,string k);
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")]static extern bool AllowSetForegroundWindow(uint pid);
 [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")]static extern IntPtr GetLastActivePopup(IntPtr h);
 [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int cmd);
 public SingleWindow(){
  // Signal remains pending if a second launch happens before WPF is ready.
  pulse=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\"+key,out First);
  if(First)return;
  EnumWindows(delegate(IntPtr h,IntPtr unused){
   if(GetProp(h,key)==IntPtr.Zero)return true;
   uint pid;GetWindowThreadProcessId(h,out pid);
   if(pid!=0)AllowSetForegroundWindow(pid);
   return false;
  },IntPtr.Zero);
  pulse.Set();
 }
 public void Bind(Window w){
  w.SourceInitialized+=delegate{SetProp(new WindowInteropHelper(w).Handle,key,new IntPtr(1));};
  w.Loaded+=delegate{
   if(watch!=null)return;
   watch=ThreadPool.RegisterWaitForSingleObject(pulse,delegate{
    if(w.Dispatcher.HasShutdownStarted)return;
    w.Dispatcher.BeginInvoke(new Action(delegate{
     var h=new WindowInteropHelper(w).Handle;
     if(h==IntPtr.Zero)return;
     if(IsIconic(h))ShowWindow(h,9);
     if(!w.IsVisible)w.Show();
     var popup=GetLastActivePopup(h);
     if(popup!=h&&IsWindowVisible(popup))SetForegroundWindow(popup);
     else {w.Activate();SetForegroundWindow(h);}
    }));
   },null,Timeout.Infinite,false);
  };
 }
 public void Dispose(){if(watch!=null)watch.Unregister(null);pulse.Dispose();}
}
