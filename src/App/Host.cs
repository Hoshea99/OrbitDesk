using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("OrbitDesk Desktop")]
[assembly: AssemblyProduct("OrbitDesk")]
[assembly: AssemblyDescription("OrbitDesk 桌面工具箱")]
[assembly: AssemblyVersion("3.0.2.0")]
[assembly: AssemblyFileVersion("3.0.2.0")]

namespace OrbitDesk {
    static class App {
        internal static string Root, RuntimeDir,Library;
        internal static uint Wake;
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint msg, IntPtr a, IntPtr b);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int id);
        internal static Stream Resource(string name) { return typeof(App).Assembly.GetManifestResourceStream(name); }
        static byte[] Bytes(string name) {
            using(var input=Resource(name)) using(var mem=new MemoryStream()){input.CopyTo(mem);return mem.ToArray();}
        }
        static void Extract(string resource,string file) {
            var content=Bytes(resource);
            if(File.Exists(file)&&System.Linq.Enumerable.SequenceEqual(content,File.ReadAllBytes(file))) return;
            File.WriteAllBytes(file,content);
        }
        static void InstallPanoramas(){
            const string prefix="Dual4K.";
            string folder=Path.Combine(Library,"Builtin","Dual4K");
            Directory.CreateDirectory(folder);
            foreach(string name in typeof(App).Assembly.GetManifestResourceNames()){
                if(!name.StartsWith(prefix,StringComparison.Ordinal) || !name.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase))continue;
                string file=Path.Combine(folder,Path.GetFileName(name.Substring(prefix.Length)));
                using(var input=Resource(name)){
                    if(File.Exists(file) && new FileInfo(file).Length==input.Length)continue;
                    string temp=file+".pending";
                    using(var stream=File.Create(temp))input.CopyTo(stream);
                    if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                }
            }
        }
        [STAThread] static void Main(string[] args) {
            if(args.Length==2&&args[0]=="--restore-on-exit"){DesktopIconFilter.Guard(args[1]);return;}
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string key="OrbitDesk.Desktop.2";
            Library=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OrbitDesk");
            Root=Path.Combine(Library,"Desktop");
#if QA
            Root=Library=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"qa-desktop");key+=".qa";
#endif
            Wake=RegisterWindowMessage(key);
            bool first;
            using(var guard=new Mutex(true,@"Local\"+key,out first)){
                if(!first){ AllowSetForegroundWindow(-1); PostMessage(new IntPtr(65535), Wake, IntPtr.Zero, IntPtr.Zero); return; }
                try{
                    RuntimeDir=Path.Combine(Root,"Runtime","3537");
                    Directory.CreateDirectory(RuntimeDir);
                    Directory.CreateDirectory(Path.Combine(Library,"Builtin"));
                    if(!File.Exists(Path.Combine(Root,"widgets.json"))){
                        foreach(string name in new[]{"workspace.json","fences.json"}){
                            string previous=Path.Combine(Library,name),copy=Path.Combine(Root,name);
                            if(File.Exists(previous)&&!File.Exists(copy))File.Copy(previous,copy);
                        }
                    }
                    Extract("WebView2Loader.dll",Path.Combine(RuntimeDir,"WebView2Loader.dll"));
                    Extract("aurora.png",Path.Combine(Library,"Builtin","极光海岸.png"));
                    InstallPanoramas();
                    AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{
                        string name=new AssemblyName(e.Name).Name;
                        if(name=="Microsoft.Web.WebView2.Core" || name=="Microsoft.Web.WebView2.WinForms")
                            return Assembly.Load(Bytes(name+".dll"));
                        return null;
                    };
                    Run(Array.IndexOf(args,"--manage")<0);
                }catch(Exception ex){ Fail(ex); }
            }
        }
        internal static void Fail(Exception ex){
#if QA
            File.AppendAllText(Path.Combine(Root,"error.txt"),ex.ToString());Environment.Exit(1);
#else
            MessageBox.Show("无法启动 OrbitDesk。请检查 WebView2 运行时和本地数据目录。\n\n"+ex.GetBaseException().Message,"OrbitDesk",MessageBoxButtons.OK,MessageBoxIcon.Error);
#endif
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Run(bool silent) {
            CoreWebView2Environment.SetLoaderDllFolderPath(RuntimeDir);
            Application.Run(new Desk(silent));
        }
    }
    sealed partial class Desk:Form {
        const string Origin="https://orbitdesk.local/";
        const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const int HOTKEY_ID=1931;
        WebView2 view;
        FenceManager fences;
        Wallpapers walls;
        NotifyIcon tray;
        System.Windows.Forms.Timer clock;
        bool ready,closed,toTray=true,quietStart,hotkey,tipSent;
        string pendingPage,notifyPage;
        string dataFile=Path.Combine(App.Root,"workspace.json");
        static readonly Encoding Utf8=new UTF8Encoding(false);
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=67108864,RecursionLimit=64};}
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int v,int n);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint code);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
        [StructLayout(LayoutKind.Sequential)] struct MemoryInfo{
            public uint size,load;public ulong total,avail,page,pageAvailable,virtualTotal,virtualAvail,extended;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryInfo status);
        ulong prevIdle,prevTotal;
        object Metrics(){
            var info=new MemoryInfo();info.size=(uint)Marshal.SizeOf(info);
            GlobalMemoryStatusEx(ref info);
            ulong idle,k,u;GetSystemTimes(out idle,out k,out u);ulong total=k+u;
            int cpu=prevTotal==0||total<=prevTotal?0:(int)Math.Round(100-100.0*(idle-prevIdle)/(total-prevTotal));
            prevIdle=idle;prevTotal=total;
            return new {cpu=Math.Max(0,Math.Min(100,cpu)),memory=info.load,ram=Math.Round(info.total/1073741824.0,1)};
        }
        internal Desk(bool silent){
            quietStart=silent;
            AutoScaleMode=AutoScaleMode.None;
            Text="OrbitDesk · 组件管理";BackColor=Color.FromArgb(16,18,23);
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition=FormStartPosition.Manual;
            var wa=Screen.FromPoint(Cursor.Position).WorkingArea;
            Location=new Point(wa.Left+30,wa.Top+30);
            double scale=GetDpiForWindow(Handle)/96.0;
            MinimumSize=new Size(Math.Min(wa.Width,(int)(910*scale)),Math.Min(wa.Height,(int)(590*scale)));
            Size=new Size(Math.Min(wa.Width-16,(int)(1200*scale)), Math.Min(wa.Height-16,(int)(796*scale)));
            Location=new Point(wa.X+(wa.Width-Width)/2,wa.Y+(wa.Height-Height)/2);
            int yes=1;DwmSetWindowAttribute(Handle,20,ref yes,4);
            int corner=2;DwmSetWindowAttribute(Handle,33,ref corner,4);
            view=new WebView2{Dock=DockStyle.Fill,DefaultBackgroundColor=BackColor,AllowExternalDrop=false};
            Controls.Add(view);
            if(quietStart){Opacity=0;ShowInTaskbar=false;}
            Padding=new Padding(0,4,0,0);
            tray=new NotifyIcon{Icon=Icon,Text="OrbitDesk · 桌面组件（右键可退出）"};
            tray.MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left)Reveal("widgets");};
            tray.BalloonTipClicked+=(s,e)=>Reveal(notifyPage);
            var menu=new ContextMenuStrip();
            menu.Items.Add("打开组件管理器",null,(s,e)=>Reveal(null));
            AddTrayItems(menu);
            AddKitMenu(menu);
            menu.Items.Add("新建待办",null,(s,e)=>Reveal("newTask"));
            menu.Items.Add("写备忘录",null,(s,e)=>Reveal("newNote"));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("显示所有分组框",null,(s,e)=>AllGroups(true));
            menu.Items.Add("隐藏所有分组框",null,(s,e)=>AllGroups(false));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出 OrbitDesk",null,(s,e)=>RequestExit());
            tray.ContextMenuStrip=menu;
#if !QA
            tray.Visible=true;
#endif
            walls=new Wallpapers(App.Library);
            fences=CreateFenceManager();
            Shown+=Init;
            Resize+=(s,e)=>{
                if(WindowState!=FormWindowState.Minimized){
                    Padding=new Padding(0,WindowState==FormWindowState.Maximized?0:4,0,0);
                    Signal("maximize",WindowState==FormWindowState.Maximized);
                }
            };
        }
        FenceManager CreateFenceManager(){
            return new FenceManager(App.Root,()=>Signal("groups",null)){
                OpenManager=()=>Reveal("widgets"),OpenGroups=()=>Reveal("groups"),ExitApplication=RequestExit
            };
        }
        void AllGroups(bool visible){
            try { fences.Handle("fences.all",new Dictionary<string,object>{{"visible",visible}}); }
            catch(Exception e){ Notify("图标分组",e.Message,"groups"); }
        }
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int left,top,right,bottom; }
        protected override void WndProc(ref Message m){
            // Re-read Explorer's actual geometry after display, DPI, work area
            // and power transitions. Defer shell COM calls until after dispatch.
            if(!closed && fences!=null && (m.Msg==0x7E || m.Msg==0x2E0 ||
                (m.Msg==0x1A && m.WParam.ToInt64()==0x2F) ||
                (m.Msg==0x218 && (m.WParam.ToInt64()==18 || m.WParam.ToInt64()==7))))
                fences.DisplayChanged();
            if(m.Msg==0x83 && m.WParam!=IntPtr.Zero){
                // Keep the operating system's resizing frame, replace only the title bar.
                var rc=(Rect)Marshal.PtrToStructure(m.LParam,typeof(Rect));
                base.WndProc(ref m);
                var r=(Rect)Marshal.PtrToStructure(m.LParam,typeof(Rect));
                r.top=rc.top+(IsZoomed(m.HWnd)?Math.Max(0,r.left-rc.left):0);
                Marshal.StructureToPtr(r,m.LParam,false);
                m.Result=IntPtr.Zero;return;
            }
            if(m.Msg==0x84 && WindowState==FormWindowState.Normal && PointToClient(Cursor.Position).Y<5){
                m.Result=(IntPtr)12;return;
            }
            if(m.Msg==App.Wake && App.Wake!=0){Reveal(null);return;}
            if(m.Msg==0x312 && m.WParam.ToInt32()==HOTKEY_ID){Reveal("newTask");return;}
            
            base.WndProc(ref m);
        }
        void Reveal(string action) {
            quietStart=false;
            bool wasRegistered=hotkey && !ShowInTaskbar;
            if(wasRegistered)UnregisterHotKey(Handle,HOTKEY_ID);
            ShowInTaskbar=true;Opacity=1;Show();
            if(wasRegistered)hotkey=RegisterHotKey(Handle,HOTKEY_ID,0x4003,0x4e);
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            Activate();SetForegroundWindow(Handle);view.Focus();
            if(!ready)pendingPage=action;else if(action!=null)Signal("navigate",action);
        }
        void Quit(){ closed=true;Close(); }
        void RequestExit(){
            if(closed || IsDisposed || waitingToQuit)return;
            if(ready)SaveThenExit();else Quit();
        }
        int exitSequence;
        TaskCompletionSource<bool> exitSave;
        bool waitingToQuit { get { return exitSave!=null; } }
        async void SaveThenExit(){
            if(waitingToQuit)return;
            bool saved=false;
            exitSave=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try{
                Signal("exitRequested",++exitSequence);
                Task<bool> ack=exitSave.Task;
                saved=await Task.WhenAny(ack,Task.Delay(4000))==ack && await ack;
            }catch(Exception ex){Debug.WriteLine(ex);}
            if(!closed && !IsDisposed && (saved || MessageBox.Show("未收到保存确认，最新更改可能丢失。仍要退出 OrbitDesk 吗？","OrbitDesk",
                MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes))Quit();
            exitSave=null;
        }
        protected override void OnFormClosing(FormClosingEventArgs e){
            if(!closed&&ready&&toTray&&e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;Hide();
                if(!tipSent){tipSent=true;Notify("桌面组件仍在运行","右键桌面组件标题栏，选择「退出 OrbitDesk」可完全关闭。","widgets");}
                return;
            }
            if(!closed&&ready&&e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;BeginInvoke((Action)SaveThenExit);return;
            }
            closed=true;ready=false;
            CloseKit();
            if(clock!=null)clock.Dispose();
            if(hotkey)UnregisterHotKey(Handle,HOTKEY_ID);
            RemovePanels();
            if(fences!=null)fences.Dispose();
            if(tray!=null){tray.Visible=false;tray.Dispose();}
            base.OnFormClosing(e);
        }
        async void Init(object sender,EventArgs e) {
            try{
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(App.Root,"WebView"));
                await view.EnsureCoreWebView2Async(env);
                var core=view.CoreWebView2;
                core.Profile.PreferredColorScheme=CoreWebView2PreferredColorScheme.Dark;
                var settings=core.Settings;
                settings.AreDevToolsEnabled=false;settings.AreHostObjectsAllowed=false;
                settings.AreDefaultContextMenusEnabled=true;settings.IsStatusBarEnabled=false;
                core.ContextMenuRequested+=(s,a)=>{
                    if(!a.ContextMenuTarget.IsEditable&&!a.ContextMenuTarget.HasSelection){a.Handled=true;return;}
                    var allowed=new HashSet<string>{"cut","copy","paste","pasteAndMatchStyle","selectAll","undo","redo"};
                    for(int i=a.MenuItems.Count-1;i>=0;--i)if(!allowed.Contains(a.MenuItems[i].Name))a.MenuItems.RemoveAt(i);
                    if(a.MenuItems.Count==0)a.Handled=true;
                };
                settings.AreBrowserAcceleratorKeysEnabled=false;settings.IsZoomControlEnabled=false;
                settings.IsNonClientRegionSupportEnabled=true;
                settings.IsSwipeNavigationEnabled=false;
                core.NewWindowRequested+=(s,a)=>a.Handled=true;
                core.NavigationStarting+=(s,a)=>{a.Cancel=a.Uri!=Origin+"index.html";};
                core.PermissionRequested+=(s,a)=>a.State=CoreWebView2PermissionState.Deny;
                core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                core.WebResourceRequested+=(s,a)=>{
                    string url=a.Request.Uri;
                    string key=url.StartsWith(Origin,StringComparison.Ordinal)?url.Substring(Origin.Length):"";
                    string ext=Path.GetExtension(key);
                    string mime=ext==".css"?"text/css":ext==".js"?"text/javascript":ext==".html"?"text/html":ext==".png"?"image/png":null;
                    var stream=mime!=null?App.Resource(key):null;
                    if(stream==null)a.Response=env.CreateWebResourceResponse(null,404,"Missing","");
                    else a.Response=env.CreateWebResourceResponse(stream,200,"OK","Content-Type: "+mime+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
                };
                core.WebMessageReceived+=Receive;
                fences.Start();
                Metrics();
                clock=new System.Windows.Forms.Timer{Interval=1000};
                int tick=0;
                clock.Tick+=(s,a)=>{ if(ready){tick++; if(tick%2==0&&Visible&&WindowState!=FormWindowState.Minimized) Signal("metrics",Metrics());if(tick%5==0)Signal("pulse",null);} };
                clock.Start();
#if QA
                await core.AddScriptToExecuteOnDocumentCreatedAsync("window.errors=[]; window.addEventListener('error',e=>errors.push([e.message,e.filename,e.lineno,e.colno,e.error?.stack])); window.addEventListener('unhandledrejection',e=>errors.push(e.reason?.message));");
                core.NavigationCompleted+=async (s,a)=>{await Task.Delay(1500);if(!ready&&!closed){await Check("[document.body.innerText,window.errors]");Quit();}};
#endif
                core.Navigate(Origin+"index.html");
            }catch(Exception ex){App.Fail(ex);Quit();}
        }
        void Signal(string kind,object data){
            if(!ready||closed||IsDisposed)return;
            if(InvokeRequired){BeginInvoke((Action)(()=>Signal(kind,data)));return;}
            view.CoreWebView2.PostWebMessageAsJson(Json().Serialize(new {kind=kind,data=data}));
        }
        void Notify(string title,string text,string page) {
            notifyPage=page;
#if QA
            File.AppendAllText(Path.Combine(App.Root,"notify.txt"),title+" "+text+" "+page+"\n");return;
#else
            if(string.IsNullOrWhiteSpace(text))text=title;
            tray.ShowBalloonTip(5000,title,text.Substring(0,Math.Min(text.Length,180)),ToolTipIcon.Info);
#endif
        }
        object ReadState() {
            if(!File.Exists(dataFile))return null;
            try {return Json().DeserializeObject(File.ReadAllText(dataFile));}
            catch{
                File.Copy(dataFile,dataFile+"."+DateTime.Now.Ticks+".invalid",true);
                if(File.Exists(dataFile+".bak"))return Json().DeserializeObject(File.ReadAllText(dataFile+".bak"));
                throw new IOException("无法读取工作区。原文件已备份，请检查本地数据。");
            }
        }
        void WriteState(string data) {
            if(data.Length>25000000)throw new InvalidDataException("工作区已超过 25 MB，请导出并精简内容。");
            File.WriteAllText(dataFile+".tmp",data,Utf8);
            if(File.Exists(dataFile)) File.Replace(dataFile+".tmp",dataFile,dataFile+".bak",true);
            else File.Move(dataFile+".tmp",dataFile);
        }
        bool AutoStart(bool? enabled) {
            string cmd="\""+Application.ExecutablePath+"\" --tray";
            using(var key=Registry.CurrentUser.OpenSubKey(RunKey,enabled.HasValue)??Registry.CurrentUser.CreateSubKey(RunKey)){
                if(enabled==true)key.SetValue("OrbitDesk",cmd);
                else if(enabled==false)key.DeleteValue("OrbitDesk",false);
                return (key.GetValue("OrbitDesk") as string)==cmd;
            }
        }
        static string Arg(Dictionary<string,object> args,string key){return args.ContainsKey(key)?Convert.ToString(args[key]):"";}
        async void Receive(object sender,CoreWebView2WebMessageReceivedEventArgs ev) {
            if(closed||ev.Source!=Origin+"index.html")return;
            int rid=0; object output=null; string error=null;
            try{
                var msg=Json().Deserialize<Dictionary<string,object>>(ev.WebMessageAsJson);
                string cmd=(string)msg["cmd"];rid=Convert.ToInt32(msg["rid"]);
                var args=(Dictionary<string,object>)msg["args"];
                if(cmd=="wall.import"||cmd.StartsWith("pick.")||cmd=="import"||cmd=="export"||cmd.StartsWith("kit.")||cmd.StartsWith("fences."))await Task.Yield();
                switch(cmd){
                    case "load":
                        output=new{state=ReadState(),folder=App.Root,startup=AutoStart(null),maximized=WindowState==FormWindowState.Maximized,stats=Metrics()};break;
                    case "ready":
                        ready=true;
                        if(quietStart){Hide();Opacity=1;}
                        InstallPanels();
                        InitKit();
                        if(args.ContainsKey("json"))UpdatePanels(Json().Deserialize<Dictionary<string,object>>(Arg(args,"json")),0);
                        if(pendingPage!=null){Signal("navigate",pendingPage);pendingPage=null;}
#if QA
                        BeginInvoke((Action)RunDesktopTests);
#endif
                        break;
                    case "save":
                        var stored=Arg(args,"json");
                        WriteState(stored);
                        UpdatePanels(Json().Deserialize<Dictionary<string,object>>(stored),args.ContainsKey("revision")?Convert.ToInt32(args["revision"]):desktopRevision);
                        break;
                    case "widgets.snapshot":UpdatePanels(args,Convert.ToInt32(args["revision"]));break;
                    case "widgets.list":output=PanelState();break;
                    case "widgets.reset":ResetWidgets();break;
                    case "widgets.hideManager":Hide();break;
                    case "widgets.show":panels[Arg(args,"key")].ShowPanel((bool)args["visible"]);break;
                    case "widgets.fold":panels[Arg(args,"key")].Collapse();break;
                    case "widgets.all":ToggleWidgets((bool)args["visible"]);break;
                    case "prefs":
                        toTray=(bool)args["tray"];
                        if((bool)args["hotkey"]&&!hotkey) hotkey=RegisterHotKey(Handle,HOTKEY_ID,0x4003,0x4e);
                        else if(!(bool)args["hotkey"]&&hotkey){UnregisterHotKey(Handle,HOTKEY_ID);hotkey=false;}
                        output=hotkey;break;
                    case "startup":output=AutoStart((bool)args["enabled"]);break;
                    case "taskbarSettings":Process.Start(new ProcessStartInfo("ms-settings:taskbar"){UseShellExecute=true});break;
                    case "openFolder":Process.Start("explorer.exe","\""+App.Root+"\"");break;
                    case "min":WindowState=FormWindowState.Minimized;break;
                    case "max":WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;break;
                    case "close":BeginInvoke((Action)(()=>{if(toTray)Close();else Quit();}));return;
                    case "exitSaved":
                        if(exitSave!=null && Convert.ToInt32(args["sequence"])==exitSequence)
                            exitSave.TrySetResult((bool)args["saved"]);
                        return;
                    case "quit":BeginInvoke((Action)Quit);return;
                    case "notify":Notify(Arg(args,"title"),Arg(args,"text"),Arg(args,"page"));break;
                    case "export":
                        using(var dialog=new SaveFileDialog{Filter="JSON 数据文件|*.json",FileName="OrbitDesk-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".json"}){
                            output=dialog.ShowDialog(this)==DialogResult.OK;
                            if((bool)output)File.WriteAllText(dialog.FileName,Arg(args,"json"),Utf8);
                        }break;
                    case "import":
                        using(var dialog=new OpenFileDialog{Filter="OrbitDesk 数据文件|*.json"}){
                            if(dialog.ShowDialog(this)==DialogResult.OK){
                                if(new FileInfo(dialog.FileName).Length>25000000)throw new IOException("文件过大。");
                                output=File.ReadAllText(dialog.FileName);
                            }
                        }break;
                    case "pick.files":case "pick.folder":
                        string[] paths=null;
                        if(cmd=="pick.files"){
                            using(var d=new OpenFileDialog{Filter="所有文件|*.*",DereferenceLinks=false,Multiselect=true,Title="添加到图标分组"}){
                                if(d.ShowDialog(this)==DialogResult.OK)paths=d.FileNames;
                            }
                        }else{
                            using(var d=new FolderBrowserDialog{Description="选择要添加的文件夹",ShowNewFolderButton=false}){
                                if(d.ShowDialog(this)==DialogResult.OK)paths=new[]{d.SelectedPath};
                            }
                        }
                        if(paths!=null){args["paths"]=paths;output=fences.Handle("fences.add",args);}
                        break;
                    case "wall.preview":case "wall.list":
                        output=await Task.Run(()=>walls.Handle(cmd,args));break;
                    case "licenses":
                        var builder=new StringBuilder();
                        foreach(string fn in new[]{"Lucide-LICENSE.txt","WebView2-LICENSE.txt","WebView2-NOTICE.txt"})
                            using(var sr=new StreamReader(App.Resource(fn)))builder.AppendLine(fn+"\n"+sr.ReadToEnd()+"\n");
                        output=builder.ToString();break;
                    default:
                        if(cmd.StartsWith("kit."))output=KitCommand(cmd.Substring(4),args);
                        else if(cmd.StartsWith("wall.")){
                            output=walls.Handle(cmd,args);
                            if(wallpaperPanel!=null)wallpaperPanel.RefreshGallery();
                        }
                        else if(cmd.StartsWith("fences."))output=fences.Handle(cmd,args);
                        else throw new ArgumentException("无法识别的操作。");
                        break;
                }
            }catch(Exception ex){error=ex.GetBaseException().Message;}
            if(!closed&&!IsDisposed)view.CoreWebView2.PostWebMessageAsJson(Json().Serialize(new{rid=rid,data=output,error=error}));
        }
    }
}
