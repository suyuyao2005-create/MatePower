using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MatePower
{
    // Read only. x64 D3DKMT_DISPLAYMODE contains two 32-bit flag groups.
    internal static class PanelModes
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Adapter { public uint Low,High,Handle; }
        [StructLayout(LayoutKind.Sequential)]
        struct Request { public uint Handle,Source; public IntPtr List; public uint Count; }
        [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromLuid(ref Adapter a);
        [DllImport("gdi32.dll")] static extern int D3DKMTGetDisplayModeList(ref Request r);
        [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref uint h);

        internal static int[] VirtualRates(byte[] path,int width,int height){
            var virtualRates=new SortedSet<int>();
            var a=new Adapter{Low=BitConverter.ToUInt32(path,0),High=BitConverter.ToUInt32(path,4)};
            const int stride=44;
            IntPtr memory=IntPtr.Zero;
            try{
                if(D3DKMTOpenAdapterFromLuid(ref a)!=0||a.Handle==0)return new int[0];
                var r=new Request{Handle=a.Handle,Source=BitConverter.ToUInt32(path,8)};
                D3DKMTGetDisplayModeList(ref r);
                uint count=r.Count;
                if(count==0||count>16384)return new int[0];
                memory=Marshal.AllocHGlobal((int)count*stride);
                r.List=memory;
                if(D3DKMTGetDisplayModeList(ref r)!=0||r.Count>count)return new int[0];
                for(int i=0;i<r.Count;i++){
                    var b=IntPtr.Add(memory,i*stride);
                    if(Marshal.ReadInt32(b,0)!=width||Marshal.ReadInt32(b,4)!=height)continue;
                    int flags=Marshal.ReadInt32(b,40);
                    if((flags&0x100)==0||(flags&16)!=0||Marshal.ReadInt32(b,24)>1||Marshal.ReadInt32(b,28)!=1)continue;
                    int rate=Marshal.ReadInt32(b,12);
                    if(rate>=20&&rate<=1000)virtualRates.Add(rate);
                }
            }catch(EntryPointNotFoundException){}catch(DllNotFoundException){}
            finally{
                if(memory!=IntPtr.Zero)Marshal.FreeHGlobal(memory);
                if(a.Handle!=0)D3DKMTCloseAdapter(ref a.Handle);
            }
            return new List<int>(virtualRates).ToArray();
        }
    }
}
