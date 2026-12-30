using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace OrbitDesk
{
    public sealed partial class Wallpapers
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MonitorRect { public int left,top,right,bottom; }
        sealed class Monitor {
            public string Id;
            public MonitorRect Rect;
        }
        // Windows may also enumerate displays that have been disconnected.
        // Monitor rectangles identify the active pair, in physical desktop order.
        static Monitor[] ActiveDisplays(IDesktopWallpaper desktop){
            uint count;
            desktop.GetMonitorDevicePathCount(out count);
            var result=new List<Monitor>();
            for(uint i=0;i<count;i++){
                string id;
                MonitorRect r;
                desktop.GetMonitorDevicePathAt(i,out id);
                if(desktop.GetMonitorRECT(id,out r)!=0 || r.right<=r.left || r.bottom<=r.top)continue;
                result.Add(new Monitor {Id=id,Rect=r});
            }
            return result.OrderBy(m=>m.Rect.left).ThenBy(m=>m.Rect.top).ToArray();
        }
        static Monitor[] Connected(){
            var desktop=(IDesktopWallpaper)new DesktopWallpaper();
            try{return ActiveDisplays(desktop);}
            finally{Marshal.FinalReleaseComObject(desktop);}
        }
        object DisplayInfo(){
            try{
                var desktop=(IDesktopWallpaper)new DesktopWallpaper();
                try{
                    var displays=ActiveDisplays(desktop);
                    bool stacked=displays.Length==2 && displays[1].Rect.left<displays[0].Rect.right;
                    return displays.Select((screen,i)=>{
                        var r=screen.Rect;
                        string path;
                        Picture current;
                        bool primary=r.left==0 && r.top==0;
                        string label=displays.Length==2?(stacked?(i==0?"上屏":"下屏"):(i==0?"左屏":"右屏")):"屏幕 "+(i+1);
                        if(primary)label+=" · 主屏";
                        string id=desktop.GetWallpaper(screen.Id,out path)>=0 && !String.IsNullOrEmpty(path) && byPath.TryGetValue(path,out current)?current.Id:"";
                        return new {label,current=id,width=r.right-r.left,height=r.bottom-r.top};
                    }).ToArray();
                }finally{Marshal.FinalReleaseComObject(desktop);}
            }catch(COMException){return new object[0];}
        }
        bool ApplyPair(Picture first,Picture second){
            var screens=Connected();
            if(screens.Length!=2)throw new WallpaperError("请确认两台显示器已连接，并已选择「扩展这些显示器」。");
            var before=Capture();
            var next=new DesktopState{Position=4,Monitors=screens.Select(s=>s.Id).ToArray(),Paths=new[]{first.Path,second.Path}};
            if(before.Position==next.Position && before.Paths.SequenceEqual(next.Paths,StringComparer.OrdinalIgnoreCase)
               && before.Monitors.SequenceEqual(next.Monitors,StringComparer.OrdinalIgnoreCase))return true;
            return CommitDesktop(next,before);
        }
        // Store gallery content IDs only. The web UI can never schedule a raw path.
        internal sealed class Frame
        {
            public string at="",first="",second="";
            public Frame(){}
        }
        internal sealed class Schedule
        {
            public bool enabled;
            public string kind="interval",layout="span";
            public int minutes=60;
            public Frame[] rows=new Frame[0];
            public long startUtc,slot=-1;
            public Schedule(){}
        }
        Schedule schedule=new Schedule();
        string scheduleFile;
        bool waitingForScreens;
        static JavaScriptSerializer PlanJson(){
            return new JavaScriptSerializer{MaxJsonLength=131072,RecursionLimit=8};
        }
        void LoadSchedule(string folder){
            scheduleFile=Path.Combine(folder,"wallpaper-rotation.json");
            try{
                if(!File.Exists(scheduleFile))return;
                var p=PlanJson().Deserialize<Schedule>(File.ReadAllText(scheduleFile));
                ValidatePlan(p,false);
                if(p.startUtc<1 || p.startUtc>DateTime.MaxValue.Ticks-TimeSpan.TicksPerDay)throw new InvalidDataException();
                schedule=p;
            }catch{schedule=new Schedule();}
        }
        void SaveSchedule(Schedule p){
            string staging=scheduleFile+".tmp";
            File.WriteAllText(staging,PlanJson().Serialize(p));
            if(File.Exists(scheduleFile))File.Replace(staging,scheduleFile,null);
            else File.Move(staging,scheduleFile);
        }
        static int AtMinute(string time){
            DateTime dt;
            if(!DateTime.TryParseExact(time,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out dt))
                throw new WallpaperError("请为每个时段设置开始时间。");
            return dt.Hour*60+dt.Minute;
        }
        void ValidatePlan(Schedule p,bool verify){
            if(p==null || (p.kind!="daily" && p.kind!="interval") || (p.layout!="pair" && p.layout!="span" && p.layout!="fill"))
                throw new WallpaperError("请重新选择轮换方式和显示方式。");
            if(p.rows==null || p.rows.Length<2 || p.rows.Length>100)
                throw new WallpaperError("轮换计划需要 2 至 100 组壁纸。");
            if(p.minutes<1 || p.minutes>1440)
                throw new WallpaperError("请输入 1 至 1440 分钟的间隔。");
            var times=new HashSet<int>();
            foreach(var row in p.rows){
                if(row==null||String.IsNullOrEmpty(row.first)||row.first.Length!=64||
                    (p.layout=="pair" && (String.IsNullOrEmpty(row.second)||row.second.Length!=64)))
                    throw new WallpaperError("请给每一组选择完整的壁纸。");
                if(p.kind=="daily"&&!times.Add(AtMinute(row.at)))throw new WallpaperError("多个时段不能从同一时间开始。");
                if(verify){
                    Lookup(row.first);
                    if(p.layout=="pair")Lookup(row.second);
                }
                if(p.layout!="pair")row.second="";
                if(p.kind!="daily")row.at="";
            }
            if(p.kind=="daily")p.rows=p.rows.OrderBy(r=>AtMinute(r.at)).ToArray();
            if(verify && p.layout!="fill" && Connected().Length!=2)
                throw new WallpaperError("跨屏和双屏独立需要两台启用扩展模式的显示器。");
        }
        // An interval is based on elapsed UTC time. Daily time slots use the
        // local clock. A wake or restart jumps directly to the current slot.
        internal static int Locate(Schedule p,DateTime utc,DateTime local,out long slot,out DateTime next){
            if(p.kind=="interval"){
                long length=TimeSpan.TicksPerMinute*p.minutes;
                slot=Math.Max(0,utc.Ticks-p.startUtc)/length;
                next=new DateTime(p.startUtc+(slot+1)*length,DateTimeKind.Utc).ToLocalTime();
                return (int)(slot%p.rows.Length);
            }
            int now=local.Hour*60+local.Minute;
            int index=Array.FindLastIndex(p.rows,r=>AtMinute(r.at)<=now);
            DateTime day=local.Date;
            if(index<0){day=day.AddDays(-1);index=p.rows.Length-1;}
            slot=day.Ticks+TimeSpan.TicksPerMinute*AtMinute(p.rows[index].at);
            next=index+1<p.rows.Length?day.AddMinutes(AtMinute(p.rows[index+1].at)):
                day.AddDays(1).AddMinutes(AtMinute(p.rows[0].at));
            return index;
        }
        object PlanInfo(){
            var p=schedule;
            string next="";
            if(p.enabled){
                long slot;
                DateTime time;
                Locate(p,DateTime.UtcNow,DateTime.Now,out slot,out time);
                next=time.ToString(time.Date==DateTime.Today?"HH:mm":"M 月 d 日 HH:mm",CultureInfo.InvariantCulture);
            }
            return new {p.enabled,p.kind,p.layout,p.minutes,p.rows,next,waitingForScreens};
        }
        bool Scheduled(string id){return schedule.enabled&&schedule.rows.Any(r=>r.first==id||r.second==id);}
        void ApplyFrame(Schedule p,int index){
            Frame row=p.rows[index];
            var first=Lookup(row.first);
            if(p.layout=="pair")ApplyPair(first,Lookup(row.second));
            else Apply(first,p.layout);
        }
        bool StartSchedule(string spec){
            Schedule p;
            try{p=PlanJson().Deserialize<Schedule>(spec);}
            catch{throw new WallpaperError("请重新设置轮换计划。");}
            ValidatePlan(p,true);
            p.enabled=true;
            p.startUtc=DateTime.UtcNow.Ticks;
            DateTime next;
            int index=Locate(p,DateTime.UtcNow,DateTime.Now,out p.slot,out next);
            SaveSchedule(p);
            try{ApplyFrame(p,index);}
            catch{SaveSchedule(schedule);throw;}
            schedule=p;
            waitingForScreens=false;
            return true;
        }
        bool StopSchedule(){
            if(!schedule.enabled)return true;
            schedule.enabled=false;
            try{SaveSchedule(schedule);}
            catch{schedule.enabled=true;throw;}
            waitingForScreens=false;
            return true;
        }
        internal bool TickSchedule(out string issue){
            issue="";
            // The clock runs on the UI thread. Do not block it while another
            // thread decodes the gallery or a preview.
            if(!System.Threading.Monitor.TryEnter(gate))return false;
            try{
                var p=schedule;
                if(!p.enabled)return false;
                DateTime next;
                long slot;
                int index=Locate(p,DateTime.UtcNow,DateTime.Now,out slot,out next);
                if(p.slot==slot && !waitingForScreens)return false;
                if(p.layout!="fill" && Connected().Length!=2){
                    bool changed=!waitingForScreens;
                    waitingForScreens=true;
                    return changed;
                }
                waitingForScreens=false;
                ApplyFrame(p,index);
                p.slot=slot;
                SaveSchedule(p);
                return true;
            }catch(Exception ex){
                issue=ex is WallpaperError?ex.Message:"请检查显示器、图片和 Windows 个性化设置，再启用轮换。";
                schedule.enabled=false;
                waitingForScreens=false;
                try{SaveSchedule(schedule);}catch{issue+=" 本次停用状态无法保存。";}
                return true;
            }finally{System.Threading.Monitor.Exit(gate);}
        }
    }
}
