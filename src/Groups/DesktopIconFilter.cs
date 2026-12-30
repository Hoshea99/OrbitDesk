using System;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OrbitDesk {
    // A reversible drawing and hit-test region on the *desktop list*, not a file
    // attribute or an overlay window. Only the exact paths of visible groups qualify.
    internal sealed partial class DesktopIconFilter : IDisposable {
        static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
        static readonly string[] desktopRoots={
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
        };
        public static bool IsDesktopFile(string path){
            if(String.IsNullOrWhiteSpace(path))return false;
            try{
                string parent=Path.GetDirectoryName(Path.GetFullPath(path).TrimEnd('\\'));
                return desktopRoots.Any(d=>!String.IsNullOrEmpty(d)&&Paths.Equals(parent,d))
                    && !String.Equals(Path.GetFileName(path),"desktop.ini",StringComparison.OrdinalIgnoreCase);
            }catch{return false;}
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds { public int left,top,right,bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Bounds bounds);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr w,IntPtr rgn);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr w,IntPtr rgn,bool redraw);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr w,string name,IntPtr token);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr w,string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr w,string name);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("gdi32.dll")]static extern IntPtr CreateRectRgn(int x,int y,int r,int b);
        [DllImport("gdi32.dll")]static extern int CombineRgn(IntPtr result,IntPtr a,IntPtr b,int op);
        [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]static extern bool EqualRgn(IntPtr a,IntPtr b);
        [DllImport("oleacc.dll")]static extern int AccessibleObjectFromWindow(IntPtr w,uint obj,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out Accessibility.IAccessible client);
        [DllImport("user32.dll")]static extern IntPtr SendMessageTimeout(IntPtr h,int msg,IntPtr w,IntPtr l,uint flags,uint ms,out IntPtr result);
        [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr lib,EventProc cb,uint pid,uint thread,uint flags);
        [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
        delegate void EventProc(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
        const string Lease="OrbitDesk.DesktopIconClip.2";
        static readonly IntPtr token=(IntPtr)Process.GetCurrentProcess().Id;
        readonly HashSet<string> desired=new HashSet<string>(Paths);
        Dictionary<int,string> clipped=new Dictionary<int,string>();
        readonly Timer rebuild = new Timer{Interval=100};
        readonly SelectionTint selection = new SelectionTint();
        DesktopView view;
        IntPtr list, owned, lastMask, hook;
        // During a switch of the primary monitor Explorer may restore a previous
        // window region without our property. Keep a bounded set of exact shapes,
        // scoped to this desktop-list HWND, even after a transient disconnect.
        readonly Queue<IntPtr> previousMasks=new Queue<IntPtr>();
        IntPtr historyWindow;
        int displayRetries;
        EventProc handler;
        bool disposed,busy,needUpdate,conceal;
        internal void Conceal(bool hide){
            if(disposed || conceal==hide)return;
            conceal=hide;Reconcile();
        }
        int polls;
        Process guard;
        public string Status { get; private set; }
        internal int HiddenCount { get {return clipped.Count;} }

        internal DesktopIconFilter(){
            Status="";
            handler=OnShellEvent;
            rebuild.Tick+=delegate {rebuild.Stop();Reconcile();};
        }
        internal void DisplayChanged(){
            if(disposed||(!conceal&&desired.Count==0))return;
            displayRetries=3;
            needUpdate=true;
            rebuild.Stop();rebuild.Start();
        }
        // No synthetic drop or move is sent to Explorer. Removing the region
        // brings the original icon back to its original, unchanged grid cell.
        public void Sync(IEnumerable<string> paths){
            if(disposed)return;
            var next=new HashSet<string>(paths.Where(IsDesktopFile),Paths);
            if(desired.SetEquals(next)&&String.IsNullOrEmpty(Status)&&!needUpdate)return;
            desired.Clear();desired.UnionWith(next);
            Reconcile();
        }
        public void Refresh(){
            if(disposed||(!conceal&&desired.Count==0)||busy)return;
            // Events cover Explorer edits. Poll occasionally for display changes,
            // shell restarts, missed accessibility notifications and resets.
            bool settling=displayRetries>0;
            if(settling)displayRetries--;
            if(needUpdate||settling||!IsWindow(list)||owned==IntPtr.Zero||
                GetProp(list,Lease)!=token||++polls%4==0)Reconcile();
        }
        static bool MatchesExplorer(IntPtr window){
            if(window==IntPtr.Zero||!IsWindow(window))return false;
            uint a,b;GetWindowThreadProcessId(GetShellWindow(),out a);GetWindowThreadProcessId(window,out b);
            return a==b&&a!=0;
        }
        static IntPtr ActiveList(){
            var host=FenceManager.Native.Desktop();
            if(host==IntPtr.Zero)return IntPtr.Zero;
            var defView=DesktopView.FindWindowEx(host,IntPtr.Zero,"SHELLDLL_DefView",null);
            return defView==IntPtr.Zero?IntPtr.Zero:DesktopView.FindWindowEx(defView,IntPtr.Zero,"SysListView32",null);
        }
        public bool IsVacatedCell(Point screen){
            if(owned==IntPtr.Zero||disposed||GetProp(owned,Lease)!=token||lastMask==IntPtr.Zero)return false;
            IntPtr top=WindowFromPoint(screen);
            if(top!=GetParent(owned)&&top!=GetParent(GetParent(owned)))return false;
            Bounds rc;
            return GetWindowRect(owned,out rc)&&screen.X>=rc.left&&screen.X<rc.right&&screen.Y>=rc.top&&screen.Y<rc.bottom
                &&!PtInRegion(lastMask,screen.X-rc.left,screen.Y-rc.top);
        }
        [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr rgn,int x,int y);

        void Connect(){
            if(view!=null&&list!=IntPtr.Zero&&IsWindow(list)&&ActiveList()==list)return;
            ReleaseMask();
            Disconnect();
            view=new DesktopView();
            list=DesktopView.FindWindowEx(view.hwnd,IntPtr.Zero,"SysListView32",null);
            if(list==IntPtr.Zero||!MatchesExplorer(list)||ActiveList()!=list)throw new InvalidOperationException();
            if(historyWindow!=list)ClearHistory();
            uint pid;
            uint thread=GetWindowThreadProcessId(list,out pid);
            if(pid!=0&&thread!=0){
                hook=SetWinEventHook(0x8000,0x800C,IntPtr.Zero,handler,pid,thread,2);
                selection.Connect(list,pid,thread);
            }
        }
        void Disconnect(){
            selection.Disconnect();
            if(hook!=IntPtr.Zero){UnhookWinEvent(hook);hook=IntPtr.Zero;}
            if(view!=null){view.Dispose();view=null;}
            list=IntPtr.Zero;
        }
        void OnShellEvent(IntPtr h,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time){
            if(disposed||hwnd!=list||obj!=-4||(!conceal&&desired.Count==0)||busy)return;
            try{
                if(evt==0x8006||evt==0x8007||evt==0x8009){
                    if(owned!=IntPtr.Zero)Deselect();
                }else if(evt<=0x8004||evt==0x800B||evt==0x800C){
                    if(!rebuild.Enabled)rebuild.Start();
                }
            }catch{needUpdate=true;}
        }
        // Explorer can still enumerate its backing items on Ctrl+A. Remove
        // only grouped items from an Explorer-originated selection, by identity.
        void Deselect(){
            if(view==null||clipped.Count==0)return;
            IntPtr value;
            if(SendMessageTimeout(list,0x1032,IntPtr.Zero,IntPtr.Zero,2,50,out value)==IntPtr.Zero||value==IntPtr.Zero)return;
            foreach(var item in clipped){
                if(SendMessageTimeout(list,0x102C,(IntPtr)item.Key,(IntPtr)2,2,50,out value)==IntPtr.Zero||value==IntPtr.Zero)continue;
                IntPtr id=IntPtr.Zero;
                if(view.folder.Item(item.Key,out id)!=0||id==IntPtr.Zero)continue;
                try{
                    if(conceal||Paths.Equals(view.PathOf(id),item.Value))view.folder.SelectItem(item.Key,0);
                }finally{Marshal.FreeCoTaskMem(id);}
            }
        }
        void Reconcile(){
            if(disposed)return;
            if(busy){needUpdate=true;return;}
            busy=true;needUpdate=false;rebuild.Stop();
            try{
                if(!conceal&&desired.Count==0){ReleaseMask();Disconnect();Status="";return;}
                Connect();
                Bounds window;Point spacing;
                if(!GetWindowRect(list,out window)||view.folder.GetSpacing(out spacing)!=0||spacing.X<=0||spacing.Y<=0)throw new InvalidOperationException();
                int width=window.right-window.left,height=window.bottom-window.top;
                if(width<=0||height<=0)throw new InvalidOperationException();
                int n=view.Count();
                var map=new Dictionary<int,string>();
                var cuts=new List<Rectangle>();
                var others=new List<Rectangle>();
                Accessibility.IAccessible client=null;
                var iid=typeof(Accessibility.IAccessible).GUID;
                if(AccessibleObjectFromWindow(list,0xfffffffc,ref iid,out client)!=0||client==null)throw new InvalidOperationException();
                try{
                    for(int i=0;i<n;i++){
                        int x,y,w,h;
                        client.accLocation(out x,out y,out w,out h,i+1);
                        var rect=new Rectangle(x-window.left,y-window.top,w,h);
                        IntPtr id=IntPtr.Zero;
                        if(view.folder.Item(i,out id)!=0||id==IntPtr.Zero)throw new InvalidOperationException();
                        try{
                            string path=view.PathOf(id);
                            if(!conceal && (path==null||!desired.Contains(path))){others.Add(rect);continue;}
                            Point p;
                            if(view.folder.GetItemPosition(id,out p)!=0||rect.Width<4||rect.Height<4||
                                rect.Width>spacing.X*2||rect.Height>spacing.Y*5||
                                Math.Abs(rect.Left-p.X)>spacing.X/2||Math.Abs(rect.Top-p.Y)>spacing.Y/2)throw new InvalidOperationException();
                            // Include label antialiasing but stay within one icon cell.
                            var cell=new Rectangle(rect.X-1,rect.Y-3,rect.Width+2,Math.Min(rect.Height+6,spacing.Y));
                            cuts.Add(cell);map.Add(i,path);
                        }finally{Marshal.FreeCoTaskMem(id);}
                    }
                }finally{Marshal.ReleaseComObject(client);}
                if(n!=view.Count())throw new InvalidOperationException();
                if(cuts.Count==0){ReleaseMask();Status="";return;}
                ApplyMask(width,height,cuts,others);
                selection.SetMask(lastMask,others);
                clipped=map;
                Deselect();
                Status="";
            }catch(Exception){
                ReleaseMask();Disconnect();
                Status="Windows 桌面视图暂不可用，已优先保留原图标显示。程序会自动重试。";
            }finally{busy=false;}
        }
        static void Op(IntPtr mask,Rectangle r,int mode){
            if(r.Width<1||r.Height<1)return;
            var part=CreateRectRgn(r.X,r.Y,r.Right,r.Bottom);
            if(part==IntPtr.Zero)throw new InvalidOperationException();
            try{if(CombineRgn(mask,mask,part,mode)==0)throw new InvalidOperationException();}
            finally{DeleteObject(part);}
        }
        void ClearHistory(){
            while(previousMasks.Count!=0)DeleteObject(previousMasks.Dequeue());
            historyWindow=IntPtr.Zero;
        }
        void RetireMask(){
            if(lastMask==IntPtr.Zero)return;
            if(historyWindow!=owned)ClearHistory();
            historyWindow=owned;
            if(disposed||previousMasks.Any(r=>EqualRgn(r,lastMask)))DeleteObject(lastMask);
            else previousMasks.Enqueue(lastMask);
            lastMask=IntPtr.Zero;
            while(previousMasks.Count>6)DeleteObject(previousMasks.Dequeue());
        }
        bool Recognized(IntPtr window,IntPtr actual,IntPtr marker){
            if(window==IntPtr.Zero||(marker!=IntPtr.Zero&&marker!=token))return false;
            if(owned==window&&lastMask!=IntPtr.Zero&&EqualRgn(actual,lastMask))return true;
            if(historyWindow==window&&previousMasks.Any(r=>EqualRgn(actual,r)))return true;
            // On a temporary shrink Windows can clip an installed region. Accept
            // this only with a live lease, and only if precisely the intersection.
            Bounds b;
            if(marker!=token||owned!=window||lastMask==IntPtr.Zero||!GetWindowRect(window,out b))return false;
            int w=b.right-b.left,h=b.bottom-b.top;
            if(w<1||h<1)return false;
            var part=CreateRectRgn(0,0,w,h);
            if(part==IntPtr.Zero)return false;
            try{return CombineRgn(part,part,lastMask,1)>1&&EqualRgn(actual,part);}
            finally{DeleteObject(part);}
        }
        void ApplyMask(int w,int h,List<Rectangle> cuts,List<Rectangle> other){
            IntPtr mask=CreateRectRgn(0,0,w,h),actual=CreateRectRgn(0,0,1,1),saved=CreateRectRgn(0,0,1,1);
            try{
                if(mask==IntPtr.Zero||actual==IntPtr.Zero||saved==IntPtr.Zero)throw new InvalidOperationException();
                foreach(var c in cuts)Op(mask,c,4);
                var bounds=new Rectangle(0,0,w,h);
                foreach(var r in other)if(cuts.Any(c=>c.IntersectsWith(r)))Op(mask,Rectangle.Intersect(r,bounds),2);
                int existing=GetWindowRgn(list,actual);
                IntPtr marker=GetProp(list,Lease);
                if(marker!=IntPtr.Zero&&marker!=token)throw new InvalidOperationException();
                if(existing!=0){
                    if(!Recognized(list,actual,marker))throw new InvalidOperationException();
                    if(marker==token&&owned==list&&lastMask!=IntPtr.Zero&&EqualRgn(lastMask,actual)&&EqualRgn(mask,actual))return;
                }
                if(CombineRgn(saved,mask,mask,5)<=1)throw new InvalidOperationException();
#if QA
                if(!testSurface)
#endif
                if(guard==null||guard.HasExited)StartGuard();
                if(!SetProp(list,Lease,token))throw new InvalidOperationException();
                if(SetWindowRgn(list,mask,true)==0){if(owned!=list)RemoveProp(list,Lease);throw new InvalidOperationException();}
                mask=IntPtr.Zero;
                selection.SetMask(IntPtr.Zero,null);
                RetireMask();
                owned=list;
                lastMask=saved;saved=IntPtr.Zero;
                if(GetWindowRgn(list,actual)==0||!EqualRgn(lastMask,actual))throw new InvalidOperationException();
            }finally{
                if(actual!=IntPtr.Zero)DeleteObject(actual);
                if(saved!=IntPtr.Zero)DeleteObject(saved);
                if(mask!=IntPtr.Zero)DeleteObject(mask);
            }
        }
        void ReleaseMask(){
            selection.SetMask(IntPtr.Zero,null);
            if(owned!=IntPtr.Zero&&IsOurDesktop(owned)){
                var current=CreateRectRgn(0,0,1,1);
                try{
                    if(current==IntPtr.Zero)return;
                    IntPtr marker=GetProp(owned,Lease);
                    if(GetWindowRgn(owned,current)!=0&&Recognized(owned,current,marker)){
                        if(SetWindowRgn(owned,IntPtr.Zero,true)==0)return;
                    }
                    if(marker==token&&GetProp(owned,Lease)==token)RemoveProp(owned,Lease);
                }finally{if(current!=IntPtr.Zero)DeleteObject(current);}
            }
            RetireMask();
            owned=IntPtr.Zero;clipped.Clear();
        }
        bool IsOurDesktop(IntPtr window){
#if QA
            if(testSurface)return window==list;
#endif
            return MatchesExplorer(window);
        }
        // A passive, same-user helper waits for this instance only. If the
        // main process crashes, discard only the region tagged with its PID.
        void StartGuard(){
            if(guard!=null)guard.Dispose();
            guard=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--restore-on-exit "+token.ToInt64()){
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden});
        }
        internal static void Guard(string parent){
            try{
                int id;
                if(!int.TryParse(parent,out id)||id<1||id==token.ToInt64())return;
                using(var p=Process.GetProcessById(id)){
                    if(!Paths.Equals(p.MainModule.FileName,Application.ExecutablePath))return;
                    p.WaitForExit();
                }
                IntPtr window=ActiveList();
                if(MatchesExplorer(window)&&GetProp(window,Lease)==(IntPtr)id){
                    if(SetWindowRgn(window,IntPtr.Zero,true)!=0)RemoveProp(window,Lease);
                }
            }catch{}
        }
        public void Dispose(){
            if(disposed)return;disposed=true;
            rebuild.Dispose();ReleaseMask();Disconnect();selection.Dispose();
            ClearHistory();
            if(lastMask!=IntPtr.Zero){DeleteObject(lastMask);lastMask=IntPtr.Zero;}
            if(guard!=null)guard.Dispose();
        }
    }
}
