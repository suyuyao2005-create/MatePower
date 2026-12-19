using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace MatePower
{
    // Only used after the user confirms a multi-setting comparison. Never linked into tests.
    public sealed class Pulse
    {
        readonly Snapshot baseline;
        readonly bool ac;
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll",SetLastError=true)] static extern UIntPtr SetThreadAffinityMask(IntPtr thread,UIntPtr mask);
        public Pulse(Snapshot s,bool plugged){baseline=s;ac=plugged;}
        public void Settle(CancellationToken token){
            if(token.WaitHandle.WaitOne(5000))token.ThrowIfCancellationRequested();
            Sample();
        }

        static double Work(ulong mask,int milliseconds,CancellationToken token){
            var thread=GetCurrentThread();
            UIntPtr previous=SetThreadAffinityMask(thread,new UIntPtr(mask));
            if(previous==UIntPtr.Zero)throw new InvalidOperationException("当前账户无法指定测试线程的核心类别。");
            try{
                var clock=Stopwatch.StartNew();
                uint state=31;long batches=0;
                do{
                    token.ThrowIfCancellationRequested();
                    // Identical dependent integer arithmetic per batch, no I/O or external processes.
                    unchecked{
                        for(int i=0;i<32768;i++)state=(state*1664525u+1013904223u)^(state>>13);
                    }
                    batches++;
                }while(clock.ElapsedMilliseconds<milliseconds);
                clock.Stop();
                GC.KeepAlive(state);
                if(clock.ElapsedMilliseconds>milliseconds+500)throw new InvalidOperationException("测试线程计时异常。");
                return batches/clock.Elapsed.TotalSeconds;
            }finally{
                if(SetThreadAffinityMask(thread,previous)==UIntPtr.Zero)throw new InvalidOperationException("测试线程无法恢复，已停止。");
            }
        }
        double Sample(){
            var b=new Snapshot();
            WindowsProbe.Battery(b,true,ac||baseline.NativeRate);
            if(b.Online!=ac||b.Saver||(!ac && (b.Battery!=true || !(b.Charge>=30) || !b.Watts.HasValue)))
                throw new InvalidOperationException("供电变化、电量低或电池读数丢失。");
            return ac?0:b.Watts.Value;
        }
        // Runs on a dedicated thread which terminates on cancellation or failure.
        public Reading Tick(int phase,int tick,Stopwatch timer,CancellationToken token){
            int start=tick*10;
            Calibration.Delay(start,timer,token);
            if(tick==0)Sample();
            var r=new Reading();
            if(baseline.Hybrid){
                int first=tick%2;
                double a=Work(baseline.Masks[first],2350,token),b=Work(baseline.Masks[1-first],2350,token);
                r.Low=first==0?a:b;r.High=first==1?a:b;
            }else r.Low=r.High=Work(baseline.Masks[0],4700,token);
            Calibration.Delay(start+5,timer,token);
            double active=Sample();
            Calibration.Delay(start+10,timer,token);
            r.Watts=(active+Sample())/2;
            if(timer.Elapsed.TotalSeconds>start+11)throw new InvalidOperationException("电池接口响应过慢，停止对照。");
            return r;
        }
    }
}
