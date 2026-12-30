using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows.Forms;
using System.IO;
using System.Net.NetworkInformation;
using System.Management;
using System.Runtime.InteropServices;

namespace OrbitDesk {
    sealed class MonitorWidget:Control {
        [StructLayout(LayoutKind.Sequential)] struct Mem{
            internal uint size,load;internal ulong total,avail,page,pageAvail,virt,virtAvail,ext;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Mem m);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
        internal sealed class Sample {
            internal double[] pct={-1,-1,-1,-1};
            internal string[] text={"采样中","—","—","—","—","—"};
        }
        internal class Sampler {
            ulong lastIdle,lastTotal;
            long lastTime;
            Dictionary<string,long[]> traffic=new Dictionary<string,long[]>();
            string temp="—",gpu="—";double load=-1;
            long lastTemp,lastGpu;
            static string Rate(double v){return v<1024?(int)v+" B/s":v<1048576?(v/1024).ToString("F0")+" KB/s":(v/1048576).ToString("F1")+" MB/s";}
            static string P(double pct){return (int)Math.Round(pct)+"%";}
            static double ReadGPU(){
                var engines=new Dictionary<string,double>();
                using(var search=new ManagementObjectSearcher(@"root\cimv2","SELECT Name,UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine"))
                using(var items=search.Get()){
                    foreach(ManagementObject item in items)using(item){
                        string name=Convert.ToString(item["Name"]);int offset=name.IndexOf("luid_",StringComparison.Ordinal);
                        if(offset<0)continue;
                        string id=name.Substring(offset);double n;
                        engines.TryGetValue(id,out n);engines[id]=n+Convert.ToDouble(item["UtilizationPercentage"]);
                    }
                }
                return engines.Count==0?-1:Math.Min(100,engines.Values.Max());
            }
            static string Temperature(){
                double high=-999;
                using(var search=new ManagementObjectSearcher(@"root\cimv2","SELECT Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation"))
                using(var items=search.Get()){
                    foreach(ManagementObject it in items)using(it){
                        var x=Convert.ToDouble(it["Temperature"])-273.15;
                        if(x>-30&&x<150)high=Math.Max(x,high);
                    }
                }
                return high< -30?"未提供":Math.Round(high)+" °C";
            }
            internal Sample Read(){
                var s=new Sample();var now=Stopwatch.GetTimestamp();
                ulong idle,k,u;
                if(GetSystemTimes(out idle,out k,out u)){
                    if(lastTotal!=0&&k+u>lastTotal&&idle>=lastIdle){
                        s.pct[0]=Math.Max(0,100-100.0*(idle-lastIdle)/(k+u-lastTotal));s.text[0]=P(s.pct[0]);
                    }
                    lastIdle=idle;lastTotal=k+u;
                }
                var m=new Mem{size=(uint)Marshal.SizeOf(typeof(Mem))};
                if(GlobalMemoryStatusEx(ref m)){
                    s.pct[1]=m.load;s.text[1]=((m.total-m.avail)/1073741824d).ToString("F1")+" GB   "+P(m.load);
                }
                try{
                    var drive=new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                    var total=drive.TotalSize;var free=drive.AvailableFreeSpace;
                    s.pct[3]=100.0*(total-free)/total;
                    s.text[3]="剩余 "+Math.Round(free/1073741824d)+" GB   "+P(s.pct[3]);
                }catch{}
                try{
                    double rx=0,tx=0;
                    var next=new Dictionary<string,long[]>();
                    foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
                        if(nic.NetworkInterfaceType==NetworkInterfaceType.Loopback||nic.OperationalStatus!=OperationalStatus.Up)continue;
                        try{
                            var io=nic.GetIPStatistics();long[] prev;var t=new[]{io.BytesReceived,io.BytesSent};
                            next[nic.Id]=t;
                            if(traffic.TryGetValue(nic.Id,out prev)){
                                rx+=Math.Max(0,t[0]-prev[0]);tx+=Math.Max(0,t[1]-prev[1]);
                            }
                        }catch{}
                    }
                    double sec=(now-lastTime)/(double)Stopwatch.Frequency;
                    if(lastTime!=0&&sec>0)s.text[4]="↓ "+Rate(rx/sec)+"    ↑ "+Rate(tx/sec);
                    lastTime=now;traffic=next;
                }catch{}
                if(lastGpu==0||now-lastGpu>=Stopwatch.Frequency*5){
                    lastGpu=now;
                    try{load=ReadGPU();gpu=load<0?"未提供":P(load);}catch{load=-1;gpu="未提供";}
                }
                if(lastTemp==0||now-lastTemp>=Stopwatch.Frequency*30){
                    lastTemp=now;try{temp=Temperature();}catch{temp="未提供";}
                }
                s.pct[2]=load;s.text[2]=gpu;s.text[5]=temp;
                return s;
            }
        }
        readonly Timer timer=new Timer{Interval=2000};
        readonly Sampler sensor=new Sampler();
        readonly List<double>[] wave={new List<double>(),new List<double>(),new List<double>(),new List<double>()};
        static readonly Color[] colors={Color.FromArgb(84,223,189),Color.FromArgb(192,158,255),Color.FromArgb(113,175,255),Color.FromArgb(246,186,104)};
        readonly string[] names={"CPU","内存","GPU","系统盘","网络","ACPI 温区"};
        readonly float scale=FenceManager.Native.DesktopScale();
        readonly Font small;
        readonly ToolTip help=new ToolTip();
        Sample data=new Sample();bool busy;
        internal MonitorWidget(){
            DoubleBuffered=true;ResizeRedraw=true;
            small=new Font("Microsoft YaHei UI",12*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            BackColor=Color.FromArgb(19,24,34);ForeColor=Color.FromArgb(224,232,244);
            timer.Tick+=delegate{ReadNow();};
            help.SetToolTip(this,"GPU 显示最忙引擎的负载。温度取自系统 ACPI 温区，非 CPU 核心温度。双击打开任务管理器。");
            DoubleClick+=delegate{try{Process.Start(Path.Combine(Environment.SystemDirectory,"Taskmgr.exe"));}catch{}};
        }
        protected override void OnVisibleChanged(EventArgs e){
            base.OnVisibleChanged(e);
            if(IsDisposed||Disposing)return;
            timer.Enabled=Visible;if(Visible&&IsHandleCreated)ReadNow();
        }
        async void ReadNow(){
            if(busy||IsDisposed||!Visible)return;
            busy=true;
            try{
                var result=await Task.Run(()=>sensor.Read());
                if(IsDisposed)return;
                data=result;
                for(int i=0;i<4;i++){
                    var a=wave[i];a.Add(Math.Max(0,data.pct[i]));if(a.Count>25)a.RemoveAt(0);
                }
                Invalidate();
            }catch{}finally{busy=false;}
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            int row=Height/6,pad=(int)(9*scale);
            var fmt=TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
            for(int i=0;i<6;i++){
                int y=i*row;
                TextRenderer.DrawText(g,names[i],small,new Rectangle(pad,y,Width/3,row),i<4?colors[i]:Color.FromArgb(165,182,204),fmt);
                TextRenderer.DrawText(g,data.text[i],small,new Rectangle(Width/4,y,Width-Width/4-pad,row),ForeColor,fmt|TextFormatFlags.Right);
                if(i<4){
                    float l=pad+54*scale,r=Width-pad-139*scale;
                    if(r<=l)continue;
                    using(var track=new Pen(Color.FromArgb(44,54,70),scale))g.DrawLine(track,l,y+row*.77f,r,y+row*.77f);
                    var a=wave[i];if(a.Count==0||data.pct[i]<0)continue;
                    var pts=a.Select((v,j)=>new PointF(r-(a.Count-1-j)*(r-l)/24,y+row*(.77f-.59f*(float)(v/100)))).ToArray();
                    using(var p=new Pen(colors[i],1.5f*scale)){
                        if(pts.Length>1)g.DrawLines(p,pts);
                        var end=pts[pts.Length-1];g.DrawEllipse(p,end.X-1,end.Y-1,2,2);
                    }
                }
            }
        }
        protected override void Dispose(bool disposing){if(disposing){timer.Dispose();small.Dispose();help.Dispose();}base.Dispose(disposing);}
    }
}
