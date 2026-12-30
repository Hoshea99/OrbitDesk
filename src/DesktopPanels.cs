using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using System.IO;
using System.Web.Script.Serialization;
using System.Text;

namespace OrbitDesk
{
    // Each widget is a separate tool window. No hooks into the Explorer process.
    internal sealed class PanelLayout
    {
        public int left,top,width,height;
        public bool collapsed,locked,visible=true;
        public PanelLayout() {}
    }

    internal sealed class DesktopPanel : Form
    {
        readonly float scale=FenceManager.Native.DesktopScale();
        readonly Action saved,editor;
        readonly Color accent;
        readonly Font caption;
        readonly ToolTip tip=new ToolTip { ShowAlways=true, InitialDelay=400, ReshowDelay=100 };
        readonly int minInner;
        readonly Control surface;
        readonly string label;
        internal PanelLayout layout;
        internal bool suspended;
        ContextMenuStrip menu;
        bool lowering,dragging,resizing;
        int hover=-1,down=-1;
        Point anchor;
        Rectangle original;
        int U(float d){return (int)Math.Round(scale*d);}
        int Bar { get{return U(42);} }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x112 && (m.WParam.ToInt64()&0xfff0)==0xf020){m.Result=IntPtr.Zero;return;}
            base.WndProc(ref m);
        }
        protected override CreateParams CreateParams {
            get{
                var p=base.CreateParams;
                p.ExStyle|=0x80; // TOOLWINDOW; text inputs intentionally accept activation and IME.
                return p;
            }
        }
        internal DesktopPanel(string text,Control control,int min,Color color,Action manage,Action changed)
        {
            AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=ControlBox=MinimizeBox=MaximizeBox=false;
            DoubleBuffered=true;
            SetStyle(ControlStyles.ResizeRedraw|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint,true);
            Text="OrbitDesk · "+text;
            label=text;accent=color;editor=manage;saved=changed;minInner=min;
            BackColor=Color.FromArgb(19,24,34);
            ForeColor=Color.FromArgb(240,245,251);
            Opacity=.96;
            caption=new Font("Microsoft YaHei UI",14*scale,FontStyle.Bold,GraphicsUnit.Pixel);
            Padding=new Padding(U(8),Bar,U(8),U(14));
            surface=control;
            Controls.Add(control);
            control.Dock=DockStyle.Fill;
            Deactivate+=delegate { lowering=true; };
        }
        internal void Bind(PanelLayout value)
        {
            layout=value;
            if(suspended||!layout.visible){Hide();return;}
            surface.Visible=!layout.collapsed;
            var bounds=Clamp(new Rectangle(value.left,value.top,value.width,value.height));
            Bounds=bounds;
            if(!Visible){lowering=true;Show();}
            Place(true);Invalidate();
        }
        internal void Place(bool check){
            if(suspended)return;
            if(layout==null||!layout.visible||IsDisposed||dragging||resizing)return;
            if(!Visible){lowering=true;Show();}
            if((ContainsFocus&&WindowState!=FormWindowState.Minimized)||Capture||(menu!=null&&menu.Visible))return;
            if(check){
                var target=Clamp(Bounds);
                if(target!=Bounds)Bounds=target;
            }
            FenceManager.Native.Place(Handle,FenceManager.Native.Desktop(),lowering,true);
            lowering=false;
        }
        int ClampValue(int x,int min,int max){return Math.Max(min,Math.Min(max,x));}
        Rectangle Clamp(Rectangle b)
        {
            var screen=Screen.FromRectangle(b).WorkingArea;
            int width=Math.Min(screen.Width,Math.Max(U(298),b.Width));
            int height=layout.collapsed?Bar:Math.Min(screen.Height,Math.Max(Bar+U(minInner+14),b.Height));
            return new Rectangle(ClampValue(b.X,screen.Left,screen.Right-width),ClampValue(b.Y,screen.Top,screen.Bottom-height),width,height);
        }
        internal void ShowPanel(bool show)
        {
            layout.visible=show;Bind(layout);saved();
        }
        internal void Collapse()
        {
            layout.collapsed=!layout.collapsed;Bind(layout);saved();
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if(Width<30||Height<30)return;
            int d=Math.Max(8,U(22));
            using(var p=new GraphicsPath()){
                p.AddArc(0,0,d,d,180,90);p.AddArc(Width-d,0,d,d,270,90);
                p.AddArc(Width-d,Height-d,d,d,0,90);p.AddArc(0,Height-d,d,d,90,90);
                p.CloseFigure();
                Region=new Region(p);
            }
        }
        Rectangle Btn(int index){return new Rectangle(Width-U(38+32*index),U(6),U(30),U(30));}
        int Hit(Point p){
            if(!ClientRectangle.Contains(p))return -1;
            if(p.Y<Bar){
                for(int i=0;i<3;i++)if(Btn(i).Contains(p))return i;
                return 3;
            }
            return !layout.locked&&p.X>=Width-U(25)&&p.Y>=Height-U(20)?4:-1;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(layout==null)return;
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var b=new SolidBrush(accent))g.FillEllipse(b,U(16),U(17),U(8),U(8));
            TextRenderer.DrawText(g,label,caption,new Rectangle(U(33),0,Width-U(145),Bar),ForeColor,
                TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            using(var pen=new Pen(Color.FromArgb(50,60,75),1))
            {if(!layout.collapsed)g.DrawLine(pen,U(10),Bar-1,Width-U(10),Bar-1);}
            for(int i=0;i<3;i++){
                var b=Btn(i);
                if(i==hover)using(var br=new SolidBrush(Color.FromArgb(45,56,72)))g.FillEllipse(br,b);
                int x=b.X+b.Width/2,y=b.Y+b.Height/2;
                using(var pen=new Pen(hover==i?ForeColor:Color.FromArgb(166,179,199),Math.Max(1.3f,1.5f*scale))){
                    pen.StartCap=pen.EndCap=LineCap.Round;
                    if(i==0){
                        int dir=layout.collapsed?-1:1;
                        g.DrawLines(pen,new[]{new Point(x-U(5),y+dir*U(2)),new Point(x,y-dir*U(3)),new Point(x+U(5),y+dir*U(2))});
                    }else if(i==1){
                        using(var brush=new SolidBrush(pen.Color))for(int k=-1;k<=1;k++)g.FillEllipse(brush,x+U(5*k)-U(1),y-U(1),U(2.4f),U(2.4f));
                    }else{
                        g.DrawLine(pen,x-U(5),y+U(5),x+U(5),y-U(5));
                        g.DrawLines(pen,new[]{new Point(x-U(3),y-U(5)),new Point(x+U(5),y-U(5)),new Point(x+U(5),y+U(3))});
                    }
                }
            }
            if(!layout.locked&&!layout.collapsed)using(var pen=new Pen(Color.FromArgb(107,122,144),Math.Max(1,scale)))
                for(int i=0;i<2;i++)g.DrawLine(pen,Width-U(16-4*i),Height-U(5),Width-U(5),Height-U(16-4*i));
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left)return;
            down=Hit(e.Location);
            if(!layout.locked&&(down==3||down==4)){
                anchor=Cursor.Position;original=Bounds;
                dragging=down==3;resizing=down==4;Capture=true;
            }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(dragging||resizing){
                var now=Cursor.Position;
                int dx=now.X-anchor.X,dy=now.Y-anchor.Y;
                var b=original;
                if(dragging)b.Offset(dx,dy);else{b.Width+=dx;b.Height+=dy;}
                Bounds=Clamp(b);return;
            }
            int h=Hit(e.Location);
            if(hover==h)return;
            hover=h;
            Cursor=h==4?Cursors.SizeNWSE:h==3?layout.locked?Cursors.Default:Cursors.SizeAll:h>=0?Cursors.Hand:Cursors.Default;
            tip.SetToolTip(this,h==0?(layout.collapsed?"展开":"折叠"):h==1?"组件选项或退出 OrbitDesk":h==2?"在管理器中打开":h==3?"拖动标题移动 · 双击折叠":"");
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=-1;Invalidate();}
        void FinishMove(){
            if(!dragging&&!resizing)return;
            dragging=resizing=false;Capture=false;
            layout.left=Left;layout.top=Top;layout.width=Width;
            if(!layout.collapsed)layout.height=Height;
            if(original!=Bounds)saved();
        }
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)FinishMove();}
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);FinishMove();
            int hit=Hit(e.Location);
            if(e.Button==MouseButtons.Right)Options(e.Location);
            if(e.Button==MouseButtons.Left&&down==hit){
                if(hit==0)Collapse();
                else if(hit==1)Options(e.Location);
                else if(hit==2)editor();
            }
            down=-1;
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e){
            base.OnMouseDoubleClick(e);
            if(e.Button==MouseButtons.Left&&Hit(e.Location)==3){FinishMove();Collapse();}
        }
        internal Action ManageWidgets, ExitApplication;
        internal ContextMenuStrip BuildOptions(){
            if(menu!=null)menu.Dispose();
            menu=new ContextMenuStrip();
            menu.Items.Add("打开"+label,null,(s,e)=>editor());
            menu.Items.Add(layout.collapsed?"展开":"折叠",null,(s,e)=>Collapse());
            menu.Items.Add(layout.locked?"解锁位置":"锁定位置",null,(s,e)=>{layout.locked=!layout.locked;saved();Invalidate();});
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("管理桌面组件",null,(s,e)=>ManageWidgets());
            menu.Items.Add("隐藏此组件",null,(s,e)=>ShowPanel(false));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出 OrbitDesk",null,(s,e)=>ExitApplication());
            return menu;
        }
        void Options(Point p){BuildOptions().Show(this,p);}
        protected override void OnFormClosing(FormClosingEventArgs e){
            if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;ShowPanel(false);}
            base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing){
            if(disposing&&!IsDisposed){
                if(menu!=null)menu.Dispose();
                caption.Dispose();tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    sealed partial class Desk
    {
        readonly Dictionary<string,DesktopPanel> panels=new Dictionary<string,DesktopPanel>();
        readonly string layoutFile=Path.Combine(App.Root,"widgets.json");
        TaskWidget tasksPanel;
        NoteWidget notesPanel;
        WallpaperWidget wallpaperPanel;
        CalendarWidget calendarPanel;
        System.Windows.Forms.Timer wallpaperClock;
        int desktopRevision,placeTick;
        System.Windows.Forms.Timer placement;
        readonly Dictionary<string,string> widgetNames=new Dictionary<string,string>{{"tasks","待办清单"},{"notes","桌面便签"},{"gallery","桌面壁纸"},{"calendar","桌面日历"},{"monitor","系统监控"}};
        void InstallPanels(){
            tasksPanel=new TaskWidget(WidgetInput,Reveal);
            notesPanel=new NoteWidget(WidgetInput,Reveal);
            wallpaperPanel=new WallpaperWidget(walls,Reveal,()=>Signal("galleryChanged",null));
            AddPanel("tasks",tasksPanel,140,Color.FromArgb(84,223,189));
            AddPanel("notes",notesPanel,140,Color.FromArgb(192,158,255));
            AddPanel("gallery",wallpaperPanel,128,Color.FromArgb(108,176,255));
            calendarPanel=new CalendarWidget(WidgetInput,Reveal);
            AddPanel("calendar",calendarPanel,308,Color.FromArgb(246,190,106));
            AddPanel("monitor",new MonitorWidget(),228,Color.FromArgb(103,208,238));
            bool first=!File.Exists(layoutFile);
            Dictionary<string,PanelLayout> stored=null;
            if(!first)try{stored=Json().Deserialize<Dictionary<string,PanelLayout>>(File.ReadAllText(layoutFile));}catch{}
            var defaults=LayoutDefaults();
            foreach(var pair in panels){
                PanelLayout found;
                if(stored==null||!stored.TryGetValue(pair.Key,out found)||found==null){
                    found=defaults[pair.Key];
                    if(!first&&(pair.Key=="calendar"||pair.Key=="monitor"))found.visible=false;
                }
                pair.Value.Bind(found);
            }
            if(first){
#if !QA
                InitialGroup();
#endif
                SaveLayout();
            }
            placement=new System.Windows.Forms.Timer{Interval=550};
            placement.Tick+=(s,e)=>{
                bool clamp=++placeTick%8==0;
                if(quietDesktop&&placeTick%2==0)fences.CheckConcealment();
                foreach(var panel in panels.Values)panel.Place(clamp);
            };
            placement.Start();
            wallpaperClock=new System.Windows.Forms.Timer{Interval=15000};
            wallpaperClock.Tick+=(s,e)=>RunWallpaperClock();
            wallpaperClock.Start();
            RunWallpaperClock();
            Signal("widgetRefresh",null);
        }
        void RunWallpaperClock(){
            if(closed)return;
            string problem;
            if(walls.TickSchedule(out problem)){
                wallpaperPanel.RefreshGallery();
                Signal("galleryChanged",null);
            }
            if(!String.IsNullOrEmpty(problem))Notify("壁纸轮换已暂停",problem,"gallery");
        }
        void InitialGroup(){
            if(File.Exists(Path.Combine(App.Root,"fences.json")))return;
            try{
                var links=new List<string>();
                foreach(var location in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory}){
                    string folder=Environment.GetFolderPath(location);
                    if(String.IsNullOrEmpty(folder)||!Directory.Exists(folder))continue;
                    try{
                        foreach(var path in Directory.GetFiles(folder,"*.lnk").OrderBy(x=>Path.GetFileName(x))){
                            if((File.GetAttributes(path)&(FileAttributes.Hidden|FileAttributes.System))==0)links.Add(path);
                        }
                    }catch(UnauthorizedAccessException){}
                }
                fences.Handle("fences.create",new Dictionary<string,object>{{"name","常用应用"},{"color","#54dfbd"}});
                var result=(object[])fences.Handle("fences.list",null);
                if(links.Count>0&&result.Length>0){
                    var g=result[0];
                    var id=g.GetType().GetProperty("id").GetValue(g,null);
                    fences.Handle("fences.add",new Dictionary<string,object>{{"id",id},{"paths",links.ToArray()}});
                }
            }catch(Exception ex){Notify("无法创建初始分组",ex.Message,"groups");}
        }
        void AddPanel(string key,Control control,int min,Color color){
            string page=key=="calendar"?"tasks":key=="monitor"?"kit":key;
            var panel=new DesktopPanel(widgetNames[key],control,min,color,()=>Reveal(page),SaveLayout);
            panel.ManageWidgets=()=>Reveal("widgets");
            panel.ExitApplication=RequestExit;
            panels.Add(key,panel);
        }
        Dictionary<string,PanelLayout> LayoutDefaults(){
            var wa=Screen.PrimaryScreen.WorkingArea;
            float scale=FenceManager.Native.DesktopScale();
            Func<int,int> d=n=>(int)Math.Round(n*scale);
            int width=d(372),gap=d(14),y=wa.Top+d(16);
            int x=wa.Right-width-d(16);
            var heights=new[]{d(271),d(238),d(204)};
            int spare=wa.Height-d(32)-2*gap;
            if(spare<heights.Sum()){
                var min=new[]{d(196),d(196),d(184)};
                int available=Math.Max(0,spare-min.Sum());
                heights=new[]{min[0]+available/2,min[1]+available/3,min[2]+available/6};
            }
            var map=new Dictionary<string,PanelLayout>();int index=0;
            foreach(string name in new[]{"tasks","notes","gallery"}){
                int height=heights[index++];
                if(y+height>wa.Bottom){x-=width+gap;y=wa.Top+d(16);}
                map[name]=new PanelLayout{left=x,top=y,width=width,height=height};y+=height+gap;
            }
            x-=width+gap;
            y=wa.Top+d(16);
            int room=wa.Height-d(32)-gap;
            int calendarHeight=Math.Min(d(436),Math.Max(d(364),room-d(284)));
            int monitorHeight=Math.Min(d(315),Math.Max(d(284),room-calendarHeight));
            map["calendar"]=new PanelLayout{left=x,top=y,width=width,height=calendarHeight};
            if(calendarHeight+monitorHeight<=room)y+=calendarHeight+gap;
            else x-=width+gap;
            map["monitor"]=new PanelLayout{left=x,top=y,width=width,height=monitorHeight};
            return map;
        }
        void SaveLayout(){
            try{
                string temp=layoutFile+".tmp";
                File.WriteAllText(temp,Json().Serialize(panels.ToDictionary(k=>k.Key,v=>v.Value.layout)),Utf8);
                if(File.Exists(layoutFile))File.Replace(temp,layoutFile,null);else File.Move(temp,layoutFile);
                Signal("widgetLayout",PanelState());
            }catch(Exception e){Notify("组件布局保存失败",e.Message,"widgets");}
        }
        object PanelState(){
            return panels.Select(p=>new{key=p.Key,label=widgetNames[p.Key],visible=p.Value.layout.visible,locked=p.Value.layout.locked,collapsed=p.Value.layout.collapsed}).ToArray();
        }
        void WidgetInput(string kind,object payload){
            if(!ready||closed)return;
            if(kind=="editTask"||kind=="newDatedTask")Reveal(null);
            int revision=++desktopRevision;
            Signal("widgetInput",new {action=kind,value=payload,revision=revision});
            if(kind=="scratch"||kind=="noteBody")QueueNoteWrite();
        }
        System.Windows.Forms.Timer noteWrite;
        void QueueNoteWrite(){
            if(noteWrite==null){
                noteWrite=new System.Windows.Forms.Timer {Interval=300};
                noteWrite.Tick+=(s,e)=>{noteWrite.Stop();Signal("flushWidget",null);};
            }
            noteWrite.Stop();noteWrite.Start();
        }
        void UpdatePanels(Dictionary<string,object> value,int revision){
            if(revision<desktopRevision||tasksPanel==null||closed)return;
            tasksPanel.SetData(value);notesPanel.SetData(value);calendarPanel.SetData(value);
        }
        void ResetWidgets(){
            foreach(var pair in LayoutDefaults())panels[pair.Key].Bind(pair.Value);
            SaveLayout();
        }
        void ToggleWidgets(bool show){
            foreach(var p in panels.Values){
                p.layout.visible=show;p.Bind(p.layout);
            }
            SaveLayout();
            if(show)Signal("widgetRefresh",null);
        }
        void AddTrayItems(ContextMenuStrip menu){
            var plugins=new ToolStripMenuItem("桌面组件");
            foreach(string k in widgetNames.Keys){
                string key=k;
                var item=plugins.DropDownItems.Add(widgetNames[key],null,(s,e)=>{
                    if(!panels.ContainsKey(key))return;
                    var panel=panels[key];panel.ShowPanel(!panel.layout.visible);
                }) as ToolStripMenuItem;
                plugins.DropDownOpening+=(s,e)=>item.Checked=panels.ContainsKey(key)&&panels[key].layout.visible;
            }
            plugins.DropDownItems.Add(new ToolStripSeparator());
            plugins.DropDownItems.Add("全部显示",null,(s,e)=>ToggleWidgets(true));
            plugins.DropDownItems.Add("全部隐藏",null,(s,e)=>ToggleWidgets(false));
            plugins.DropDownItems.Add("恢复默认布局",null,(s,e)=>{if(ready)ResetWidgets();});
            menu.Items.Add(plugins);
            menu.Items.Add("管理桌面组件",null,(s,e)=>Reveal("widgets"));
            menu.Items.Add("管理图标分组",null,(s,e)=>Reveal("groups"));
        }
        void RemovePanels(){
            if(wallpaperClock!=null)wallpaperClock.Dispose();
            if(noteWrite!=null)noteWrite.Dispose();
            if(placement!=null)placement.Dispose();
            foreach(var panel in panels.Values)panel.Dispose();
            panels.Clear();
        }
    }
}
