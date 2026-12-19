using System;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;

namespace MatePower {
sealed class LoadItem {
 public string Name;
 public int Pid,Count;
 public long Created;
 public double Cpu,Gpu;
 public bool Focus,HasGpu;
 public string Engines;
 public string Status {get{return Focus?"曾在前台":"未见前台";}}
 public string Summary {get{return Name+"  ("+Count+")";}}
 public string Ctext {get{return Cpu.ToString("F2")+"%";}}
 public string Gtext {get{return HasGpu?Gpu.ToString("F1")+"%":"—";}}
 public double Score {get{return Math.Max(Cpu*Environment.ProcessorCount,Gpu);}}
 public override string ToString(){return Summary+"   "+Status+"  CPU "+Ctext+"  GPU "+Gtext+"  PID "+Pid+"  "+Engines;}
}
sealed class AppProbe:IDisposable {
 [DllImport("pdh.dll")] static extern int PdhOpenQueryW(string path,IntPtr user,out IntPtr h);
 [DllImport("pdh.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int PdhAddEnglishCounterW(IntPtr h,string path,IntPtr user,out IntPtr c);
 [DllImport("pdh.dll")]static extern int PdhCollectQueryData(IntPtr h);
 [DllImport("pdh.dll")]static extern int PdhGetFormattedCounterArrayW(IntPtr c,uint flags,ref uint size,ref uint count,IntPtr items);
 [DllImport("pdh.dll")]static extern int PdhCloseQuery(IntPtr h);
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
 IntPtr query,counter;
 int good;
 Dictionary<int,Dictionary<string,double>> engines=new Dictionary<int,Dictionary<string,double>>();
 public void Dispose(){if(query!=IntPtr.Zero)PdhCloseQuery(query);query=IntPtr.Zero;}
 void StartGpu(){
  if(PdhOpenQueryW(null,IntPtr.Zero,out query)!=0)return;
  if(PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",IntPtr.Zero,out counter)!=0)return;
  PdhCollectQueryData(query);
 }
 static Regex pat=new Regex(@"^pid_(\d+)_(.+)$",RegexOptions.IgnoreCase);
 void Gpu(){
  if(counter==IntPtr.Zero||PdhCollectQueryData(query)!=0)return;
  uint size=0,count=0;
  PdhGetFormattedCounterArrayW(counter,0x200,ref size,ref count,IntPtr.Zero);
  if(size==0||size>16777216)return;
  IntPtr p=Marshal.AllocHGlobal((int)size);
  try{
   if(PdhGetFormattedCounterArrayW(counter,0x200,ref size,ref count,p)!=0||count*24>size)return;
   good++;
   for(int i=0;i<count;i++){
    var item=IntPtr.Add(p,i*24);
    if(Marshal.ReadInt32(item,8)>1)continue;
    double x=BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item,16));
    if(!(x>0&&x<=100))continue;
    string name=Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));if(name==null)continue;
    var mr=pat.Match(name);if(!mr.Success)continue;
    int id;if(!int.TryParse(mr.Groups[1].Value,out id))continue;
    if(!engines.ContainsKey(id))engines[id]=new Dictionary<string,double>();
    var dict=engines[id];var k=mr.Groups[2].Value;
    double last;dict.TryGetValue(k,out last);dict[k]=last+x;
   }
  }finally{Marshal.FreeHGlobal(p);}
 }
 static Dictionary<int,Tuple<long,long,string>> Times(){
  var data=new Dictionary<int,Tuple<long,long,string>>();
  int own,session;using(var me=Process.GetCurrentProcess()){own=me.Id;session=me.SessionId;}
  foreach(var p in Process.GetProcesses())using(p)try{
   if(p.Id<=4||p.SessionId!=session||p.Id==own||p.ProcessName.Equals("MatePower.Community",StringComparison.OrdinalIgnoreCase))continue;
   data[p.Id]=Tuple.Create(p.StartTime.ToUniversalTime().ToFileTimeUtc(),p.TotalProcessorTime.Ticks,p.ProcessName);
  }catch{}
  return data;
 }
 public List<LoadItem> Scan(Func<bool> cancel){
  var focused=new HashSet<int>();StartGpu();
  var start=Times();var clock=Stopwatch.StartNew();
  for(int i=0;i<6;i++){
   int fg;GetWindowThreadProcessId(GetForegroundWindow(),out fg);focused.Add(fg);
   Thread.Sleep(1000);if(cancel())throw new OperationCanceledException("采样已停止。");Gpu();
  }
  var end=Times();double ticks=clock.Elapsed.Ticks;
  var items=new List<LoadItem>();
  foreach(var pair in end){
   int id=pair.Key;var v=pair.Value;
   if(!start.ContainsKey(id)||start[id].Item1!=v.Item1)continue;
   var values=engines.ContainsKey(id)?engines[id].Values.ToArray():new double[0];
   items.Add(new LoadItem{Pid=id,Name=v.Item3,Created=v.Item1,Focus=focused.Contains(id),Cpu=Math.Max(0,100*(v.Item2-start[id].Item2)/ticks/Environment.ProcessorCount),Gpu=values.Length==0?0:values.Max()/Math.Max(good,1),HasGpu=good>0});
  }
  var result=new List<LoadItem>();
  foreach(var group in items.GroupBy(i=>i.Name,StringComparer.OrdinalIgnoreCase)){
   var main=group.OrderByDescending(i=>i.Score).First();
   var values=group.Where(i=>engines.ContainsKey(i.Pid)).SelectMany(i=>engines[i.Pid]).GroupBy(x=>x.Key).OrderByDescending(x=>x.Sum(k=>k.Value)).FirstOrDefault();
   double pct=values==null?0:Math.Min(100,values.Sum(v=>v.Value)/Math.Max(good,1));
   var engine=values==null?"":values.Key.Split(new[]{"engtype_"},StringSplitOptions.None).Last();
   var row=new LoadItem{Name=main.Name,Pid=main.Pid,Created=main.Created,Focus=group.Any(i=>i.Focus),Cpu=group.Sum(i=>i.Cpu),Gpu=pct,HasGpu=good>0,Count=group.Count(),Engines=engine};
   if(row.Cpu>=.01||row.Gpu>=.05)result.Add(row);
  }
  return result.OrderByDescending(i=>i.Score).ToList();
 }
}
}
