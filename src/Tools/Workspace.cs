using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.IO;
using System.Windows.Forms;
using System.Security.Cryptography;

namespace OrbitDesk {
    sealed class Workspace : IDisposable {
        [StructLayout(LayoutKind.Sequential)] internal struct Box {
            internal int x,y,r,b;
            public Rectangle Rect {get{return Rectangle.FromLTRB(x,y,r,b);}}
        }
        [StructLayout(LayoutKind.Sequential)] struct Placement {
            internal int length,flags,show; internal Point min,max;internal Box normal;
        }
        delegate bool EnumFn(IntPtr h,IntPtr arg);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumFn f,IntPtr arg);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Box r);
        [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h,ref Placement p);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder s,int n);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int id);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,int cmd);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int Style(IntPtr h,int index);
        [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)]static extern int Style(IntPtr h,int index,int v);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int v,int flags);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int cmd);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int v,int sz);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr h,string name,IntPtr v);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h,string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr h,string name);
        static readonly int Self=Process.GetCurrentProcess().Id;
        const int Top=8,Layer=0x80000;
        const string Owner="OrbitDesk.Pin.3";
        internal class Slot {
            public string app,kind,hash,screen;
            public int pid,index; public long handle;
            public bool max,min;
            public double x,y,w,h;
            public Slot(){}
        }
        internal class Layout {
            public string id,name,time;public List<Slot> slots;
            public Layout(){}
        }
        internal class Item {
            internal IntPtr hwnd;internal string title;internal Slot slot;
            internal string Key{get{return slot.handle+"."+slot.pid;}}
        }
        class Pin {
            internal Item item;internal bool layered;internal int opacity=100;
        }
        readonly Dictionary<string,Pin> pins=new Dictionary<string,Pin>();
        readonly string file=Path.Combine(App.Root,"workspaces.json");
        List<Layout> layouts;
        List<Slot> undo;
        internal Workspace(){layouts=KitStorage.Read<List<Layout>>(file);}
        internal static string Hash(string s){
            using(var a=SHA256.Create())return Convert.ToBase64String(a.ComputeHash(Encoding.UTF8.GetBytes(s)));
        }
        static bool Valid(Item item){
            int pid;return GetWindowThreadProcessId(item.hwnd,out pid)!=0&&pid==item.slot.pid;
        }
        internal static Item Inspect(IntPtr hwnd){
            int pid,cloak;
            if(hwnd==IntPtr.Zero||!IsWindowVisible(hwnd)||GetWindowThreadProcessId(hwnd,out pid)==0||pid==Self||pid<=4)return null;
            int style=Style(hwnd,-20);
            if((style&0x80)!=0||((style&0x40000)==0&&GetWindow(hwnd,4)!=IntPtr.Zero))return null;
            if(DwmGetWindowAttribute(hwnd,14,out cloak,4)==0&&cloak!=0)return null;
            var buf=new StringBuilder(512);
            if(GetClassName(hwnd,buf,512)==0)return null;
            string kind=buf.ToString();
            if(new[]{"Shell_TrayWnd","Shell_SecondaryTrayWnd","Progman","WorkerW","Windows.UI.Core.CoreWindow","IME","MultitaskingViewFrame"}.Contains(kind))return null;
            if(GetWindowText(hwnd,buf,512)==0)return null;
            string title=buf.ToString(),app;
            try{using(var p=Process.GetProcessById(pid))app=p.ProcessName;}catch{return null;}
            var screen=Screen.FromHandle(hwnd);var area=screen.WorkingArea; Box box;
            if(!GetWindowRect(hwnd,out box))return null;
            var b=box.Rect;
            bool min=IsIconic(hwnd),max=IsZoomed(hwnd);
            if(min||max){
                var pl=new Placement{length=Marshal.SizeOf(typeof(Placement))};
                if(!GetWindowPlacement(hwnd,ref pl))return null;
                b=pl.normal.Rect;b.Offset(area.X-screen.Bounds.X,area.Y-screen.Bounds.Y);
                if(min&&(pl.flags&2)!=0)max=true;
            }
            if(b.Width<32||b.Height<32||area.Width<=0||area.Height<=0)return null;
            return new Item{hwnd=hwnd,title=title,slot=new Slot{
                pid=pid,handle=hwnd.ToInt64(),hash=Hash(title),kind=kind,app=app,min=min,max=max,screen=screen.DeviceName,
                index=Array.FindIndex(Screen.AllScreens,s=>s.DeviceName==screen.DeviceName),
                x=(b.X-area.X)/(double)area.Width,y=(b.Y-area.Y)/(double)area.Height,
                w=b.Width/(double)area.Width,h=b.Height/(double)area.Height}};
        }
        internal static List<Item> Windows(){
            var result=new List<Item>();
            EnumWindows(delegate(IntPtr h,IntPtr arg){try{var item=Inspect(h);if(item!=null)result.Add(item);}catch{}return true;},IntPtr.Zero);
            return result;
        }
        bool Owned(Pin p){return Valid(p.item)&&GetProp(p.item.hwnd,Owner)==(IntPtr)Self;}
        internal object ListWindows(){
            foreach(var pair in pins.ToArray())if(!Owned(pair.Value))pins.Remove(pair.Key);
            return Windows().Select(i=>new{key=i.Key,title=i.title,app=i.slot.app,screen=i.slot.index+1,mini=i.slot.min,
                pinned=pins.ContainsKey(i.Key),top=(Style(i.hwnd,-20)&Top)!=0,
                opacity=pins.ContainsKey(i.Key)?pins[i.Key].opacity:100}).ToArray();
        }
        internal object Profiles(){
            return new{undo=undo!=null,layouts=layouts.Select(l=>new {id=l.id,name=l.name,time=l.time,count=l.slots.Count,
                apps=String.Join(" · ",l.slots.Select(s=>s.app).Distinct())}).ToArray()};
        }
        internal void Save(string name,HashSet<string> chosen){
            name=name.Trim();if(name.Length<1||name.Length>40)throw new IOException("布局名称请填 1 至 40 个字。");
            if(layouts.Any(l=>l.name==name))throw new IOException("名称已使用，请换一个名称。");
            var slots=Windows().Where(i=>chosen.Contains(i.Key)).Select(i=>i.slot).ToList();
            if(slots.Count==0)throw new IOException("请至少选择一个已打开的窗口。");
            var next=new List<Layout>(layouts);
            next.Insert(0,new Layout{id=Guid.NewGuid().ToString("N"),name=name,time=DateTime.Now.ToString("yyyy-MM-dd HH:mm"),slots=slots});
            KitStorage.Write(file,next);layouts=next;
        }
        internal void Remove(string id){
            var next=layouts.Where(l=>l.id!=id).ToList();
            KitStorage.Write(file,next);layouts=next;
        }
        internal static Rectangle Fit(Slot p,Rectangle a){
            int width=Math.Min(a.Width,Math.Max(160,(int)Math.Round(p.w*a.Width)));
            int height=Math.Min(a.Height,Math.Max(80,(int)Math.Round(p.h*a.Height)));
            return new Rectangle(Math.Max(a.Left,Math.Min(a.Right-width,a.Left+(int)Math.Round(p.x*a.Width))),
                Math.Max(a.Top,Math.Min(a.Bottom-height,a.Top+(int)Math.Round(p.y*a.Height))),width,height);
        }
        internal static List<KeyValuePair<Slot,Item>> Match(List<Slot> saved,List<Item> open,bool exact){
            var result=new List<KeyValuePair<Slot,Item>>();
            var remaining=new List<Item>(open);
            for(int pass=0;pass<(exact?1:3);pass++){
                foreach(var slot in saved){
                    if(result.Any(r=>r.Key==slot))continue;
                    var possible=remaining.Where(w=>w.slot.app==slot.app&&w.slot.kind==slot.kind).ToList();
                    var item=possible.FirstOrDefault(i=>pass==0?i.slot.pid==slot.pid&&i.slot.handle==slot.handle:
                        pass==1?i.slot.hash==slot.hash:possible.Count==1&&
                        saved.Count(s=>s.app==slot.app&&s.kind==slot.kind&&!result.Any(r=>r.Key==s))==1);
                    if(item!=null){remaining.Remove(item);result.Add(new KeyValuePair<Slot,Item>(slot,item));}
                }
            }
            return result;
        }
        internal string Restore(string id){
            var profile=layouts.FirstOrDefault(l=>l.id==id);
            bool reverting=id=="undo";
            var slots=reverting?undo:profile==null?null:profile.slots;
            if(slots==null)throw new IOException("找不到要恢复的布局。");
            var pairs=Match(slots,Windows(),reverting);
            int count=0;var previous=new List<Slot>();
            foreach(var kv in pairs){
                var p=kv.Key;var item=kv.Value;
                if(!Valid(item))continue;
                var screens=Screen.AllScreens;
                var screen=screens.FirstOrDefault(s=>s.DeviceName==p.screen)??(p.index>=0&&p.index<screens.Length?screens[p.index]:Screen.PrimaryScreen);
                var b=Fit(p,screen.WorkingArea);
                if(item.slot.max||item.slot.min)ShowWindowAsync(item.hwnd,9);
                if(!SetWindowPos(item.hwnd,IntPtr.Zero,b.X,b.Y,b.Width,b.Height,0x4014))continue;
                if(p.max)ShowWindowAsync(item.hwnd,3);
                if(p.min)ShowWindowAsync(item.hwnd,7);
                count++;previous.Add(item.slot);
            }
            if(count>0)undo=reverting?null:previous;
            return "已请求恢复 "+count+" 个窗口"+(count<slots.Count?"，跳过 "+(slots.Count-count)+" 个未打开、受限或无法匹配的窗口":"");
        }
        internal string ToggleActive(){return Toggle(Inspect(GetForegroundWindow()));}
        internal string Toggle(Item item){
            if(item==null||!Valid(item))throw new IOException("请先选中普通应用窗口，再按快捷键。");
            Pin pin;
            if(pins.TryGetValue(item.Key,out pin)&&Owned(pin)){
                Release(pin);pins.Remove(item.Key);return "已取消置顶 · "+item.slot.app;
            }
            var h=item.hwnd;
            if((Style(h,-20)&Top)!=0)throw new IOException("这个窗口已由其他程序置顶。");
            if(!SetProp(h,Owner,(IntPtr)Self))throw new IOException("Windows 不允许更改此窗口。");
            if(!SetWindowPos(h,(IntPtr)(-1),0,0,0,0,0x13)){
                RemoveProp(h,Owner);throw new IOException("窗口不支持置顶。");
            }
            pins[item.Key]=new Pin{item=item};return "已置顶 · "+item.slot.app;
        }
        internal void Opacity(string key,int percent){
            Pin pin;if(!pins.TryGetValue(key,out pin)||!Owned(pin))throw new IOException("请先将窗口置顶。");
            percent=Math.Min(100,Math.Max(35,percent));
            var h=pin.item.hwnd;
            if(percent==100){Unlayer(pin);return;}
            int old=Style(h,-20);
            if(!pin.layered){
                if((old&Layer)!=0)throw new IOException("应用自行管理窗口透明度，已保留原设置。");
                Style(h,-20,old|Layer);
                if((Style(h,-20)&Layer)==0)throw new IOException("无法修改这个窗口的透明度。");
                pin.layered=true;
            }
            if(!SetLayeredWindowAttributes(h,0,(byte)Math.Round(percent*2.55),2)){
                Unlayer(pin);throw new IOException("应用不支持调整透明度。");
            }
            pin.opacity=percent;
        }
        void Unlayer(Pin pin){
            var h=pin.item.hwnd;
            if(pin.layered&&Owned(pin)){
                SetLayeredWindowAttributes(h,0,255,2);
                Style(h,-20,Style(h,-20)&~Layer);
                pin.layered=false;pin.opacity=100;
            }
        }
        void Release(Pin p){
            if(!Owned(p))return;
            Unlayer(p);SetWindowPos(p.item.hwnd,(IntPtr)(-2),0,0,0,0,0x13);RemoveProp(p.item.hwnd,Owner);
        }
        public void Dispose(){foreach(var p in pins.Values)Release(p);pins.Clear();}
    }
}
