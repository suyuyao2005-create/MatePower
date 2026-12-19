using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace MatePower
{
    public sealed class PowerStore : IStore
    {
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr k,out IntPtr p);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr k,ref Guid g);
        [DllImport("powrprof.dll")] static extern uint PowerGetUserConfiguredDCPowerMode(out Guid g);
        [DllImport("powrprof.dll")] static extern uint PowerGetUserConfiguredACPowerMode(out Guid g);
        [DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid g);
        [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr k,ref Guid a,ref Guid b,ref Guid d,out uint v);
        [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr k,ref Guid a,ref Guid b,ref Guid d,out uint v);
        [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(IntPtr k,ref Guid a,ref Guid b,ref Guid d,uint v);
        [DllImport("powrprof.dll")] static extern uint PowerWriteDCValueIndex(IntPtr k,ref Guid a,ref Guid b,ref Guid d,uint v);

        static void Check(uint code){if(code!=0)throw new Win32Exception((int)code);}
        static Guid Current(){
            IntPtr p;Check(PowerGetActiveScheme(IntPtr.Zero,out p));
            try{return (Guid)Marshal.PtrToStructure(p,typeof(Guid));}finally{LocalFree(p);}
        }
        static Guid Selected(bool ac){
            Guid g;Check(ac?PowerGetUserConfiguredACPowerMode(out g):PowerGetUserConfiguredDCPowerMode(out g));return g;
        }
        static string Listed(Guid mode){
            if(mode==Guid.Empty)return "";
            var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"powercfg.exe"),"/qh "+mode.ToString("D")){
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
            };
            using(var p=Process.Start(start)){
                var output=p.StandardOutput.ReadToEndAsync();
                p.BeginErrorReadLine();
                if(!p.WaitForExit(5000)||p.ExitCode!=0||!output.Wait(1000))throw new InvalidOperationException();
                return output.Result;
            }
        }

        static int Read(Observation o){
            Guid g=o.Layer,b=o.Field.Group,id=o.Field.Id;uint v;
            Check(o.AC?PowerReadACValueIndex(IntPtr.Zero,ref g,ref b,ref id,out v)
                      :PowerReadDCValueIndex(IntPtr.Zero,ref g,ref b,ref id,out v));
            o.Field.Check(checked((int)v));return (int)v;
        }

        public static void Inspect(Snapshot s){
            s.Plan=Current();
            try{Guid g;if(PowerGetEffectiveOverlayScheme(out g)==0)s.Effective=g;}catch(EntryPointNotFoundException){}
            foreach(bool ac in new[]{false,true}){
                try{
                    Guid mode=Selected(ac);
                    var overlay=new Overlay(mode,Listed(mode));
                    if(ac)s.ACMode=mode;else s.DCMode=mode;
                    foreach(var f in Setting.All){
                        if(!s.Hybrid && f.Key.EndsWith("1"))continue;
                        var layer=overlay.Resolve(s.Plan,f,ac);
                        if(!layer.HasValue){
                            s.Notes.Add((ac?"插电":"离电")+"存在无法解析的覆盖项，已跳过。");continue;
                        }
                        var o=new Observation{AC=ac,Field=f,Layer=layer.Value};
                        try{o.Value=Read(o);s.Fields.Add(o.Id,o);}
                        catch(Win32Exception){}
                        catch(ArgumentException){}
                        catch(OverflowException){}
                    }
                }catch(Exception){s.Notes.Add((ac?"插电":"离电")+"覆盖层无法可靠枚举，跳过本侧。");}
            }
            if(s.Online.HasValue && s.Effective.HasValue && s.Mode(s.Online.Value)!=s.Effective)
                s.Notes.Add("当前生效模式与用户配置不同，写入偏好可能被其他策略覆盖。");
        }

        public Snapshot Scan(){return WindowsProbe.Read();}
        // Re-read the active plan, both selected modes and every original field. Never
        // re-use a cached setting value as evidence that a transaction succeeded.
        internal static Snapshot Checkpoint(Snapshot original){
            var s=new Snapshot{Maker=original.Maker,Model=original.Model,Arch=original.Arch,Build=original.Build,
                Cores=original.Cores,Threads=original.Threads,Cpu=original.Cpu,Gpu=original.Gpu,Vendor=original.Vendor,
                Mobile=original.Mobile,Virtual=original.Virtual,Demo=original.Demo,Absolute=original.Absolute,
                NativeRate=original.NativeRate,Plan=Current()};
            foreach(var c in original.Classes)s.Classes.Add(c.Key,c.Value);
            foreach(var c in original.Masks)s.Masks.Add(c.Key,c.Value);
            foreach(var c in original.Rated)s.Rated.Add(c.Key,c.Value);
            if(original.ACMode.HasValue)s.ACMode=Selected(true);
            if(original.DCMode.HasValue)s.DCMode=Selected(false);
            if(s.Plan!=original.Plan||s.ACMode!=original.ACMode||s.DCMode!=original.DCMode)
                throw new InvalidOperationException("计划或模式变化，请检查恢复记录。");
            Guid g;if(PowerGetEffectiveOverlayScheme(out g)==0)s.Effective=g;
            WindowsProbe.Battery(s,true,s.NativeRate);
            WindowsProbe.Display(s,false);
            foreach(var o in original.Fields.Values)
                s.Fields.Add(o.Id,new Observation{AC=o.AC,Field=o.Field,Layer=o.Layer,Value=Read(o)});
            return s;
        }
        public void Put(Snapshot s,Observation o,int expected,int value){
            o.Field.Check(value);
            if(Current()!=s.Plan || Selected(o.AC)!=s.Mode(o.AC) || Read(o)!=expected)
                throw new InvalidOperationException("计划、覆盖层或参数已变化。");
            Guid g=o.Layer,b=o.Field.Group,id=o.Field.Id;
            Check(o.AC?PowerWriteACValueIndex(IntPtr.Zero,ref g,ref b,ref id,(uint)value)
                      :PowerWriteDCValueIndex(IntPtr.Zero,ref g,ref b,ref id,(uint)value));
            if(Read(o)!=value)throw new InvalidOperationException("Windows 回读不一致。");
        }
        public void Refresh(Snapshot s,bool ac){
            Guid g=s.Plan;
            if(Current()!=g || Selected(ac)!=s.Mode(ac))throw new InvalidOperationException("配置已切换。");
            Check(PowerSetActiveScheme(IntPtr.Zero,ref g));
        }
    }
    public sealed class SessionStore:IStore
    {
        readonly Snapshot start;
        readonly PowerStore real=new PowerStore();
        public SessionStore(Snapshot start){this.start=start;}
        public Snapshot Scan(){return PowerStore.Checkpoint(start);}
        public void Put(Snapshot s,Observation o,int expected,int value){real.Put(s,o,expected,value);}
        public void Refresh(Snapshot s,bool ac){real.Refresh(s,ac);}
    }
}
