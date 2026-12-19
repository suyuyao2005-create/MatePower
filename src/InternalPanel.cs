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
        readonly bool boost;
        readonly int slot;
        readonly string key;
        public DynamicPair Observed{get;private set;}
        public DynamicPair Pair{get;private set;}
        public bool Confirmed{get;private set;}
        public string Evidence{get;private set;}
        public double Signal{get{return signal;}}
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
            int k=i*64;slot=k;
            if(Read(modes,k)!=2||Read(modes,k+4)!=Read(path,28)||Read(modes,k+8)!=Read(path,20)||Read(modes,k+12)!=Read(path,24))
                throw new IOException("无法配对面板与信号。");
            width=(int)Read(modes,k+40);height=(int)Read(modes,k+44);
            var b=new byte[420];Write(b,0,2);Write(b,4,(uint)b.Length);Buffer.BlockCopy(path,20,b,8,12);
            if(DisplayConfigGetDeviceInfo(b)!=0)throw new IOException("无法读取面板标识。");
            var name=Encoding.Unicode.GetString(b,164,256).TrimEnd('\0');
            if(String.IsNullOrWhiteSpace(name))throw new IOException("面板标识缺失。");
            id=name+"|"+BitConverter.ToString(path,0,12)+"|"+BitConverter.ToString(path,20,12)+"|"+width+"x"+height;
            key=Transaction.Hash(name+"|"+width+"x"+height).Substring(0,24).Replace('+','-').Replace('/','_');
            desktop=Ratio(path,48);signal=Ratio(modes,k+32);boost=(path[68]&16)!=0;
            Observed=DynamicPair.Observed(boost,Read(path,48),Read(path,52),signal,key);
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
        // GET_TARGET_PREFERRED_MODE returns a driver-provided DISPLAYCONFIG_TARGET_MODE.
        // Only use the exact 48-byte timing for this same target, size and scan type.
        byte[] Preferred(){
            var b=new byte[80];Write(b,0,3);Write(b,4,(uint)b.Length);Buffer.BlockCopy(path,20,b,8,12);
            if(DisplayConfigGetDeviceInfo(b)!=0||Read(b,20)!=width||Read(b,24)!=height||
               Read(b,56)!=width||Read(b,60)!=height||Read(b,76)!=1||Read(b,48)==0||Read(b,52)==0)return null;
            var copy=(byte[])modes.Clone();
            Buffer.BlockCopy(b,32,copy,slot+16,48);
            return copy;
        }
        byte[] DynamicPath(DynamicPair pair){
            var p=(byte[])path.Clone();p[68]|=16;
            Write(p,48,pair.N);Write(p,52,pair.D);return p;
        }
        bool Accept(byte[] p,byte[] target){
            return SetDisplayConfig(n,(byte[])p.Clone(),m,(byte[])target.Clone(),Validate)==0;
        }
        public int[] Options(){return Inspect(null);}
        public int[] Inspect(DisplayPlan saved){
            var rates=Native().Keys;
            Pair=Observed;Confirmed=Pair!=null;
            Evidence=Confirmed?"系统正在使用 "+Pair.Label+"，已从当前路径回读。":"";
            if(Pair==null && saved!=null && saved.Pair!=null && saved.Pair.Panel==key &&
                (rates.Contains(saved.Pair.High)||DynamicPair.Near(signal,saved.Pair.High))){
                Pair=saved.Pair;Confirmed=true;
                Evidence="此内屏曾回读 "+Pair.Label+"，切换前会重新预检。";
            }
            if(Pair==null){
                var hints=PanelModes.VirtualRates(path,width,height);
                if(hints.Length>0){
                    var preferred=Preferred();
                    if(preferred!=null){
                        double hz=Ratio(preferred,slot+32);
                        if(!DynamicPair.Near(hz,signal))Pair=DynamicPair.Candidate(rates,hints,hz,key,
                            p=>Accept(DynamicPath(p),preferred));
                    }
                    if(Pair==null)Pair=DynamicPair.Candidate(rates,hints,signal,key,p=>Accept(DynamicPath(p),modes));
                }
                if(Pair!=null)Evidence=Pair.Label+" 通过预检，尚未确认。先手动切换一次，回读成功后才可自动使用。";
                else Evidence=hints.Length==0?"驱动未报告可用的虚拟刷新模式。":"当前路径未确认可用的动态组合。";
            }
            return DisplayPlan.Modes(rates,Pair);
        }
        public override string ToString(){
            return String.Format("桌面 {0:0.##} Hz  ·  活动信号 {1:0.##} Hz  ·  DRR {2}",desktop,signal,boost?"开":"关");
        }
        InternalPanel Check(bool ac){
            var next=new InternalPanel();
            DisplayPlan.RequireStable(ac,Power(),id,next.id);
            return next;
        }
        bool Is(int target,DynamicPair pair){return DisplayPlan.Matches(target,desktop,signal,boost,pair);}
        bool SameMode(InternalPanel other){
            return other.boost==boost&&DynamicPair.Near(other.desktop,desktop)&&DynamicPair.Near(other.signal,signal);
        }
        void Stable(bool ac){
            if(!SameMode(Check(ac)))throw new IOException("显示模式已由其他程序改变，未继续切换。");
        }
        void Commit(byte[] next,byte[] timing,bool ac,ref bool changed,bool restore=false){
            if(!Accept(next,timing))throw new IOException("驱动未通过显示预检。");
            if(restore)Check(ac);else Stable(ac);
            if(SetDisplayConfig(n,next,m,timing,Apply)!=0)throw new IOException("驱动拒绝显示切换。");
            changed=true;Thread.Sleep(450);
        }
        byte[] FixedPath(int rate,DynamicPair pair){
            var p=(byte[])path.Clone();p[68]&=0xef;
            bool full=rate==pair.High;
            Write(p,48,full?Read(modes,slot+32):pair.N);Write(p,52,full?Read(modes,slot+36):pair.D);
            return p;
        }
        void FixedNative(byte[] dm,bool ac,ref bool changed){
            if(ChangeDisplaySettingsEx(null,dm,IntPtr.Zero,2,IntPtr.Zero)!=0)throw new IOException("原生模式预检失败。");
            Stable(ac);
            if(ChangeDisplaySettingsEx(null,dm,IntPtr.Zero,0,IntPtr.Zero)!=0)throw new IOException("系统拒绝切换。");
            changed=true;Thread.Sleep(650);
        }
        public string Switch(int target,bool ac,DisplayPlan saved,DynamicPair preview,bool automatic){
            if(target!=0&&Is(target,null))return "模式一致，已跳过。";
            if(automatic&&saved.Pair!=null&&saved.Pair.Panel!=key)throw new IOException("内屏或分辨率变化，请重新保存显示偏好。");
            if(automatic&&!saved.CanAutoSwitch(signal))throw new IOException("当前物理信号已变化，同信号策略已跳过。");
            var desired=target==0?(automatic?saved.Pair:preview):null;
            if(target==0&&automatic&&desired==null)desired=new DynamicPair(60,1,120,key);
            if(target==0&&(desired==null||desired.Panel!=key))throw new IOException("动态组合已变化，请重新识别。");
            if(target==0&&Is(0,desired))return "DRR 已一致，已跳过。";
            var native=Native();
            if(target!=0&&!native.ContainsKey(target))throw new IOException("当前驱动未提供目标刷新率。");
            if(target==0&&automatic&&saved.Pair!=null&&boost&&Observed!=null&&!desired.Same(Observed))
                throw new IOException("系统 DRR 组合已改变，请重新核对偏好。");
            if(target==0&&(!automatic||saved.Pair==null)){
                Inspect(saved);
                if((automatic&&!Confirmed)||!desired.Same(Pair))throw new IOException("动态组合未通过当前面板验证。");
            }
            bool changed=false;
            try{
                var pair=target==0?desired:automatic&&saved.SameSignal?saved.Pair:Observed;
                bool logical=pair!=null&&pair.LogicalOnly(target,signal,boost);
                if(automatic&&saved.SameSignal&&!logical&&target==saved.Pair.High&&DynamicPair.Near(signal,target))
                    logical=true;
                if(automatic&&saved.SameSignal&&!logical)throw new IOException("同信号策略不执行物理模式切换。");
                if(logical){
                    // Never fall back to a physical modeset when the virtual-only change fails.
                    Commit(target==0?DynamicPath(pair):FixedPath(target,pair),modes,ac,ref changed);
                }else if(target==0){
                    var preferred=Preferred();
                    if(preferred!=null&&DynamicPair.Near(Ratio(preferred,slot+32),desired.High)){
                        Commit(DynamicPath(desired),preferred,ac,ref changed);
                    }else{
                        if(!automatic||saved.Pair==null||!native.ContainsKey(desired.High))
                            throw new IOException("需先在 Windows 中选择对应的原生高刷新模式。");
                        FixedNative(native[desired.High],ac,ref changed);
                        var high=Check(ac);
                        if(!DynamicPair.Near(high.signal,desired.High))throw new IOException("目标信号与预期不符。");
                        if(!high.Is(0,desired))high.Commit(high.DynamicPath(desired),high.modes,ac,ref changed);
                    }
                }else FixedNative(native[target],ac,ref changed);
                var actual=Check(ac);
                if(!actual.Is(target,desired)){Thread.Sleep(550);actual=Check(ac);}
                if(!actual.Is(target,desired)||(automatic&&saved.SameSignal&&!saved.CanAutoSwitch(actual.signal)))throw new IOException("未回读到目标模式。");
                return actual.ToString();
            }catch(Exception e){
                if(!changed)throw;
                try{
                    if(!SameMode(Check(ac))){
                        Commit(path,modes,ac,ref changed,true);
                        if(!SameMode(Check(ac)))throw new IOException("恢复核对失败。");
                    }
                }catch(Exception err){throw new IOException(e.Message+" 未确认回退，请检查 Windows 显示设置。"+err.Message);}
                throw new IOException(e.Message+" 已核对切换前模式。");
            }
        }
        public bool ValidateFixedHigh(){
            return Observed!=null&&Native().ContainsKey(Observed.High)&&Accept(FixedPath(Observed.High,Observed),modes);
        }
    }
}
