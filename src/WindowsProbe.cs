using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace MatePower
{
    public sealed class WindowsProbe
    {
        [DllImport("kernel32.dll")] static extern void GetNativeSystemInfo(IntPtr info);
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus([Out] byte[] status);
        [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level,IntPtr input,uint inputSize,[Out]byte[] state,uint size);
        [DllImport("kernel32.dll")] static extern bool GetSystemCpuSetInformation(IntPtr buf,int len,out int size,IntPtr proc,uint flags);
        [DllImport("ntdll.dll")] static extern int RtlGetVersion([In,Out] byte[] info);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool EnumDisplaySettings(string name,int i,[In,Out]byte[] dm);
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint paths,[Out]byte[] path,ref uint modes,[Out]byte[] mode,IntPtr topology);

        static void Query(string fields,string type,Action<ManagementBaseObject> action,string area=@"root\cimv2")
        {
            using(var search=new ManagementObjectSearcher(area,"SELECT "+fields+" FROM "+type))
            {
                search.Options.Timeout=TimeSpan.FromSeconds(4);
                using(var objects=search.Get())foreach(ManagementBaseObject row in objects)using(row)action(row);
            }
        }
        static void Optional(Snapshot s,string note,Action read)
        {
            try{read();}catch(Exception){s.Notes.Add(note);}
        }

        static void Topology(Snapshot s)
        {
            int n;GetSystemCpuSetInformation(IntPtr.Zero,0,out n,IntPtr.Zero,0);
            if(n<24||n>4*1024*1024)return;
            var ptr=Marshal.AllocHGlobal(n);
            try{
                if(!GetSystemCpuSetInformation(ptr,n,out n,IntPtr.Zero,0))return;
                bool single=true;
                for(int i=0;i+24<=n;){
                    int step=Marshal.ReadInt32(ptr,i);
                    if(step<24||step>n-i){s.Classes.Clear();return;}
                    if(Marshal.ReadInt32(ptr,i+4)==0){
                        int k=Marshal.ReadByte(ptr,i+18),c;
                        s.Classes.TryGetValue(k,out c);s.Classes[k]=c+1;
                        int number=Marshal.ReadByte(ptr,i+14);
                        if(Marshal.ReadInt16(ptr,i+12)!=0||number>=64)single=false;
                        ulong mask;s.Masks.TryGetValue(k,out mask);
                        s.Masks[k]=mask|(1UL<<number);
                    }
                    i+=step;
                }
                if(!single||s.Threads<1||s.Threads>64){s.Masks.Clear();return;}
                var records=new byte[24*s.Threads];
                if(CallNtPowerInformation(11,IntPtr.Zero,0,records,(uint)records.Length)==0)
                    DeepPolicy.ReadRatings(s,records);
            }finally{Marshal.FreeHGlobal(ptr);}
        }

        internal static void Display(Snapshot s,bool inventory=true)
        {
            var current=new byte[220];current[68]=220;
            if(!EnumDisplaySettings(null,-1,current))return;
            int width=BitConverter.ToInt32(current,172),height=BitConverter.ToInt32(current,176);
            s.Display=width+" × "+height;
            s.DesktopHz=BitConverter.ToInt32(current,184);
            for(int i=0;inventory && i<4096;i++){
                byte[] dm=new byte[220];dm[68]=220;
                if(!EnumDisplaySettings(null,i,dm))break;
                int hz=BitConverter.ToInt32(dm,184);
                if(hz>1 && width==BitConverter.ToInt32(dm,172) && height==BitConverter.ToInt32(dm,176)
                    && BitConverter.ToInt32(dm,168)==BitConverter.ToInt32(current,168)
                    && BitConverter.ToInt32(dm,84)==BitConverter.ToInt32(current,84)
                    && (BitConverter.ToInt32(dm,180)&2)==0)s.Rates.Add(hz);
            }

            // Only pair a timing with a desktop rate when exactly one path is active.
            uint flags=(uint)(s.Build>=22000?82:18),p,m;
            if(GetDisplayConfigBufferSizes(flags,out p,out m)!=0||p==0||p>64||m==0||m>512)return;
            var paths=new byte[p*72];var modes=new byte[m*64];
            if(QueryDisplayConfig(flags,ref p,paths,ref m,modes,IntPtr.Zero)!=0 || p!=1){
                s.Notes.Add("未确认单一显示路径，仅列出主屏幕模式。");return;
            }
            uint type=BitConverter.ToUInt32(paths,36);
            if(type!=11 && type!=0x80000000 && type!=13)return;
            uint mode=(paths[68]&8)!=0?(uint)BitConverter.ToUInt16(paths,34):BitConverter.ToUInt32(paths,32);
            if(mode>=m || BitConverter.ToUInt32(modes,(int)mode*64)!=2)return;
            int k=(int)mode*64+32;
            uint d=BitConverter.ToUInt32(modes,k+4);
            if(d!=0)s.SignalHz=(int)Math.Round((double)BitConverter.ToUInt32(modes,k)/d);
            uint den=BitConverter.ToUInt32(paths,52);
            if(den!=0)s.DesktopHz=(int)Math.Round((double)BitConverter.ToUInt32(paths,48)/den);
            if(s.Build>=22000)s.Drr=(paths[68]&16)!=0;
        }

        static double? NativeWatts(){
            byte[] data=new byte[32];
            return CallNtPowerInformation(5,IntPtr.Zero,0,data,32)==0?BatteryFormat.Watts(data):null;
        }
        public static void Battery(Snapshot s,bool quick=false,bool native=false)
        {
            byte[] b=new byte[12];
            if(!GetSystemPowerStatus(b))return;
            if(b[0]<2)s.Online=b[0]==1;
            if(b[1]!=255)s.Battery=(b[1]&128)==0;
            if(b[2]<=100)s.Charge=b[2];
            if(s.Battery!=true)return;
            s.Saver=b[3]!=0;
            if(s.Saver)s.Notes.Add("系统节能模式正在运行，可能覆盖处理器偏好。");
            if(quick && native){s.Watts=NativeWatts();return;}
            // Never sum unlike battery units or assume a pack index across WMI providers.
            Optional(s,"未读取到电池容量和放电读数。",()=>{
                int count=0;
                Query("RemainingCapacity,Discharging,DischargeRate","BatteryStatus",r=>{
                    count++;s.RemainingWh=ValidWh(r["RemainingCapacity"]);
                    double w=Convert.ToDouble(r["DischargeRate"])/1000;
                    if(s.Online==false&&Convert.ToBoolean(r["Discharging"])&&w>0&&w<400)s.Watts=w;
                },@"root\wmi");
                if(count!=1){
                    s.RemainingWh=s.Watts=null;
                    s.Notes.Add("电池组数未知或存在多个电池组，不估算容量和整机功率。");return;
                }
                if(quick)return;
                int packs=0;bool relative=false;
                Optional(s,"电池静态数据缺失，尝试系统放电接口。",()=>{
                    Query("Capabilities","BatteryStaticData",r=>{
                        packs++;relative |= r["Capabilities"]==null || (Convert.ToUInt32(r["Capabilities"])&0x40000000)!=0;
                    },@"root\wmi");
                });
                if(packs>1 || relative){
                    s.Absolute=false;s.RemainingWh=s.Watts=null;s.Notes.Add("无法确认电池物理单位。");return;
                }
                s.Absolute=packs==1;
                if(!s.Absolute){
                    s.RemainingWh=null;s.Watts=s.Online==false?NativeWatts():null;
                    s.NativeRate=s.Absolute=s.Watts.HasValue;
                    s.Notes.Add("电池容量不可核对，放电功率仅采用可用的系统接口。");return;
                }
                Optional(s,"未读取到满充容量。",()=>s.FullWh=OneCapacity("BatteryFullChargedCapacity","FullChargedCapacity"));
                Optional(s,"设计容量不可用，跳过健康度推算。",()=>s.DesignWh=OneCapacity("BatteryStaticData","DesignedCapacity"));
                if(s.FullWh.HasValue && s.RemainingWh>s.FullWh*1.1)s.RemainingWh=null;
            });
            if(!quick && !s.Absolute)s.RemainingWh=s.Watts=null;
        }
        static double? ValidWh(object value)
        {
            double wh=Convert.ToDouble(value)/1000;return wh>0&&wh<400?(double?)wh:null;
        }
        static double? OneCapacity(string type,string field)
        {
            int n=0;double? result=null;
            Query(field,type,r=>{n++;result=ValidWh(r[field]);},@"root\wmi");
            return n==1?result:null;
        }

        public static Snapshot Read()
        {
            var s=new Snapshot();
            var info=new byte[284];Buffer.BlockCopy(BitConverter.GetBytes(info.Length),0,info,0,4);
            if(RtlGetVersion(info)==0)s.Build=BitConverter.ToInt32(info,12);
            var p=Marshal.AllocHGlobal(64);
            try{
                GetNativeSystemInfo(p);int arch=Marshal.ReadInt16(p);
                s.Arch=arch==9?"x64":arch==12?"ARM64":"other";
            }finally{Marshal.FreeHGlobal(p);}
            Optional(s,"无法读取整机型号。",()=>Query("Manufacturer,Model,PCSystemType","Win32_ComputerSystem",r=>{
                s.Maker=Convert.ToString(r["Manufacturer"]).Trim();s.Model=Convert.ToString(r["Model"]).Trim();
                s.Mobile=Convert.ToInt32(r["PCSystemType"])==2;
                string text=(s.Maker+" "+s.Model).ToLowerInvariant();
                s.Virtual=new[]{"virtual","vmware","qemu","parallels","kvm","xen","hyper-v","bochs"}.Any(text.Contains);
            }));
            Optional(s,"无法完整识别处理器。",()=>{
                int n=0;
                Query("Name,Manufacturer,NumberOfCores,NumberOfLogicalProcessors","Win32_Processor",r=>{
                    n++;s.Cpu=Convert.ToString(r["Name"]).Trim();s.Vendor=Convert.ToString(r["Manufacturer"]).Trim();
                    s.Cores+=Convert.ToInt32(r["NumberOfCores"]);s.Threads+=Convert.ToInt32(r["NumberOfLogicalProcessors"]);
                });
                if(n!=1)s.Vendor="";
            });
            Optional(s,"无法识别核心类别。",()=>Topology(s));
            Optional(s,"显卡型号未知。",()=>{
                var gpus=new List<string>();
                Query("Name","Win32_VideoController",r=>gpus.Add(Convert.ToString(r["Name"])));
                s.Gpu=String.Join(" / ",gpus.Distinct());
            });
            Optional(s,"电池状态不可用。",()=>Battery(s));
            Optional(s,"显示路径无法读取。",()=>Display(s));
            Optional(s,"电源策略枚举失败，限制建议范围。",()=>PowerStore.Inspect(s));
            return s;
        }
    }
}
