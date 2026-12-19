using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace MatePower
{
    // One active internal path only. The driver owns all physical mode data.
    public sealed class InternalPanel
    {
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint paths,[Out]byte[] path,ref uint modes,[Out]byte[] mode,IntPtr topology);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In,Out]byte[] data);
        [DllImport("user32.dll")] static extern int SetDisplayConfig(uint n,byte[] path,uint m,byte[] modes,uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool EnumDisplaySettings(string device,int index,[In,Out]byte[] dm);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device,[In,Out]byte[] dm,IntPtr hwnd,uint flags,IntPtr param);
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus([Out]byte[] status);
        const uint Query=0x52,Validate=0x28060,Apply=0x280a0;
        readonly byte[] path,modes;
        uint n,m;
        readonly string id;
        readonly double desktop,signal;
        readonly bool boost,reference;
        readonly int width,height;
        static uint Read(byte[] data,int i){return BitConverter.ToUInt32(data,i);}
        static void Write(byte[] data,int i,uint x){Buffer.BlockCopy(BitConverter.GetBytes(x),0,data,i,4);}
        static double Ratio(byte[] b,int k){
            if(Read(b,k)==0||Read(b,k+4)==0)throw new IOException("无法核对显示时序。");
            return Read(b,k)/(double)Read(b,k+4);
        }
        public static bool Power(){
            var a=new byte[12];
            if(!GetSystemPowerStatus(a)||a[0]>1||a[1]==255||(a[1]&128)!=0)throw new IOException("未确认电池与供电状态。");
            return a[0]==1;
        }
        public InternalPanel(){
            if(GetDisplayConfigBufferSizes(Query,out n,out m)!=0||n<1||n>64||m<1||m>512)
                throw new IOException("需 Windows 11 且驱动支持虚拟刷新路径。");
            path=new byte[n*72];modes=new byte[m*64];
            if(QueryDisplayConfig(Query,ref n,path,ref m,modes,IntPtr.Zero)!=0||n!=1)
                throw new IOException("仅支持单一活动内屏，多屏或远程会话时暂停。");
            uint type=Read(path,36);
            int i=BitConverter.ToUInt16(path,34);
            if((type!=11&&type!=13&&type!=0x80000000)||i>=m||(path[68]&9)!=9||Read(path,60)==0)
                throw new IOException("不是受支持的活动内屏。");
            int k=i*64;
            if(Read(modes,k)!=2||Read(modes,k+4)!=Read(path,28)||Read(modes,k+8)!=Read(path,20)||Read(modes,k+12)!=Read(path,24))
                throw new IOException("无法配对面板与信号。");
            width=(int)Read(modes,k+40);height=(int)Read(modes,k+44);
            var b=new byte[420];Write(b,0,2);Write(b,4,(uint)b.Length);Buffer.BlockCopy(path,20,b,8,12);
            if(DisplayConfigGetDeviceInfo(b)!=0)throw new IOException("无法读取面板标识。");
            var name=Encoding.Unicode.GetString(b,164,256).TrimEnd('\0');
            if(String.IsNullOrWhiteSpace(name))throw new IOException("面板标识缺失。");
            id=name+"|"+BitConverter.ToString(path,0,12)+"|"+BitConverter.ToString(path,20,12)+"|"+width+"x"+height;
            reference=width==2880&&height==1920&&name.IndexOf("DISPLAY#EDO1420#",StringComparison.OrdinalIgnoreCase)>=0;
            desktop=Ratio(path,48);signal=Ratio(modes,k+32);boost=(path[68]&16)!=0;
        }
        Dictionary<int,byte[]> Native(){
            var result=new Dictionary<int,byte[]>();
            byte[] now=new byte[220];now[68]=220;
            if(!EnumDisplaySettings(null,-1,now)||Read(now,172)!=width||Read(now,176)!=height||Read(now,84)!=0)
                throw new IOException("需内屏原生分辨率与标准方向。");
            for(int i=0;i<4096;i++){
                var dm=new byte[220];dm[68]=220;
                if(!EnumDisplaySettings(null,i,dm))break;
                if(Read(dm,172)==width&&Read(dm,176)==height&&Read(dm,84)==0&&Read(dm,168)==Read(now,168)
                    &&(Read(dm,180)&2)==0)result[(int)Read(dm,184)]=dm;
            }
            return result;
        }
        bool Pair{get{return reference;}}
        public int[] Options(){return DisplayPlan.Options(Native().Keys,Pair);}
        public override string ToString(){
            return String.Format("桌面 {0:0.##} Hz  ·  活动信号 {1:0.##} Hz  ·  DRR {2}",desktop,signal,boost?"开":"关");
        }
        InternalPanel Check(bool ac){
            var next=new InternalPanel();
            DisplayPlan.RequireStable(ac,Power(),id,next.id);
            return next;
        }
        bool Is(int target){return DisplayPlan.Matches(target,desktop,signal,boost);}
        void Commit(byte[] next,bool ac,ref bool changed){
            if(SetDisplayConfig(n,next,m,modes,Validate)!=0)throw new IOException("驱动未通过显示预检。");
            Check(ac);
            if(SetDisplayConfig(n,next,m,modes,Apply)!=0)throw new IOException("驱动拒绝显示切换。");
            changed=true;Thread.Sleep(450);
        }
        void Virtual(bool enabled,bool ac,ref bool changed){
            if(Math.Abs(signal-120)>=.35)throw new IOException("未确认 120 Hz 原生活动信号。");
            var p=(byte[])path.Clone();p[68]=(byte)((p[68]&~16)|(enabled?16:0));
            Write(p,48,60);Write(p,52,1);
            Commit(p,ac,ref changed);
        }
        public string Switch(int target,bool ac){
            if(Is(target))return "模式一致，已跳过。"+ToString();
            var native=Native();
            if(!DisplayPlan.Options(native.Keys,Pair).Contains(target))throw new IOException("当前面板未确认所选原生模式。");
            bool changed=false;
            try{
                if((target==0||target==60&&boost)&&Math.Abs(signal-120)<.35)
                    Virtual(target==0,ac,ref changed);
                else{
                    var dm=native[target==0?60:target];
                    if(ChangeDisplaySettingsEx(null,dm,IntPtr.Zero,2,IntPtr.Zero)!=0)throw new IOException("原生模式预检失败。");
                    Check(ac);
                    if(ChangeDisplaySettingsEx(null,dm,IntPtr.Zero,0,IntPtr.Zero)!=0)throw new IOException("系统拒绝切换。");
                    changed=true;Thread.Sleep(650);
                    var after=Check(ac);
                    if(target==0&&!after.boost)after.Virtual(true,ac,ref changed);
                    if(target==60&&after.boost)after.Virtual(false,ac,ref changed);
                }
                var actual=Check(ac);
                if(!actual.Is(target)){Thread.Sleep(550);actual=Check(ac);}
                if(!actual.Is(target))throw new IOException("未回读到目标模式。");
                return actual.ToString();
            }catch(Exception e){
                if(!changed)throw;
                try{
                    Check(ac);
                    Commit(path,ac,ref changed);
                    var back=Check(ac);
                    if(back.boost!=boost||Math.Abs(back.desktop-desktop)>.35||Math.Abs(back.signal-signal)>.35)
                        throw new IOException("恢复核对失败。");
                }catch(Exception err){throw new IOException(e.Message+" 未确认回退，请检查 Windows 显示设置。"+err.Message);}
                throw new IOException(e.Message+" 已恢复切换前模式。");
            }
        }
    }
}
