using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OrbitDesk
{
    // Native widget bodies. The parent owns windowing, visibility and placement.
    public abstract class PlannerWidget : UserControl
    {
        protected readonly Action<string,object> Send;
        protected readonly Action<string> Open;
        protected readonly Color Ink = Color.FromArgb(240,245,250), Muted = Color.FromArgb(148,157,172),
            Accent = Color.FromArgb(84,223,189), Surface = Color.FromArgb(28,35,47),
            Stroke = Color.FromArgb(47,57,72), Tint = Color.FromArgb(27,56,56);
        protected readonly Font MainText, Small, Bold;
        protected readonly ToolTip Tips = new ToolTip { InitialDelay = 550, ReshowDelay = 200, ShowAlways = true };
        protected Point Pointer = new Point(-1,-1);
        readonly float scale;
        string lastHint;

        protected PlannerWidget(Action<string,object> send, Action<string> open)
        {
            Send=send; Open=open;
            using(Graphics g=Graphics.FromHwnd(IntPtr.Zero)) scale=Math.Max(1,g.DpiX/96f);
            MainText=new Font("Microsoft YaHei UI",13*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            Small=new Font("Microsoft YaHei UI",11.5f*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            Bold=new Font("Microsoft YaHei UI",12*scale,FontStyle.Bold,GraphicsUnit.Pixel);
            AutoScaleMode=AutoScaleMode.None;
            SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            BackColor=Color.FromArgb(19,24,34); ForeColor=Ink;
            Dock=DockStyle.Fill;
            TabStop=false;
        }

        protected int D(float unit) { return (int)Math.Round(unit*scale); }
        protected static string Value(Dictionary<string,object> item,string key)
        {
            object raw;
            return item!=null && item.TryGetValue(key,out raw) && raw!=null ? Convert.ToString(raw,CultureInfo.InvariantCulture) : "";
        }
        protected static long Number(Dictionary<string,object> item,string key)
        {
            long n;
            return long.TryParse(Value(item,key),out n)?n:0;
        }
        protected static bool IsTrue(Dictionary<string,object> item,string key)
        {
            return string.Equals(Value(item,key),"true",StringComparison.OrdinalIgnoreCase);
        }
        protected static IEnumerable<Dictionary<string,object>> Items(Dictionary<string,object> data,string key)
        {
            object raw;
            if(data==null || !data.TryGetValue(key,out raw) || !(raw is IEnumerable))yield break;
            foreach(object o in (IEnumerable)raw)
            {
                var dict=o as Dictionary<string,object>;
                if(dict!=null && Value(dict,"id").Length>0) yield return dict;
            }
        }
        protected void Box(Graphics g,Rectangle r,int radius,Color fill,Color edge)
        {
            if(r.Width<2||r.Height<2)return;
            float a=Math.Max(1,Math.Min(D(radius*2),Math.Min(r.Width-1,r.Height-1)));
            using(var p=new GraphicsPath())
            {
                p.AddArc(r.X,r.Y,a,a,180,90);p.AddArc(r.Right-1-a,r.Y,a,a,270,90);
                p.AddArc(r.Right-1-a,r.Bottom-1-a,a,a,0,90);p.AddArc(r.X,r.Bottom-1-a,a,a,90,90);p.CloseFigure();
                using(var brush=new SolidBrush(fill))g.FillPath(brush,p);
                if(edge!=Color.Empty)using(var pen=new Pen(edge))g.DrawPath(pen,p);
            }
        }
        protected static void LabelText(Graphics g,Rectangle r,string s,Font f,Color c,bool center)
        {
            if(r.Width<=0||r.Height<=0)return;
            var flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|
                TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping;
            if(center)flags|=TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(g,s,f,r,c,flags);
        }
        protected void Chip(Graphics g,Rectangle r,string s,bool active,bool enabled)
        {
            if(active || enabled&&r.Contains(Pointer))Box(g,r,7,active?Tint:Surface,Color.Empty);
            LabelText(g,r,s,active?Bold:Small,active?Accent:enabled&&r.Contains(Pointer)?Ink:Muted,true);
        }
        protected void Hover(string tip)
        {
            Cursor=string.IsNullOrEmpty(tip)?Cursors.Default:Cursors.Hand;
            if(tip==lastHint)return;
            lastHint=tip; Tips.SetToolTip(this,tip);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); Pointer=e.Location; Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e); Pointer=new Point(-1,-1); Invalidate();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing&&!IsDisposed)
            {
                Tips.Dispose();
                MainText.Dispose(); Small.Dispose(); Bold.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    public sealed class TaskWidget : PlannerWidget
    {
        class Entry
        {
            public string Id,Title,Due,Project;
            public bool Done;
            public int Priority;
            public long Updated;
        }
        readonly TextBox input;
        List<Entry> all=new List<Entry>(), list=new List<Entry>();
        readonly Timer timer;
        bool showAll,dragging;
        DateTime captureAt;
        int first,grab,completed;
        string today;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr param,string text);

        public TaskWidget(Action<string,object> send,Action<string> open) : base(send,open)
        {
            input=new TextBox {Font=MainText,BorderStyle=BorderStyle.None,BackColor=Surface,ForeColor=Ink,
                MaxLength=240,AccessibleName="快速添加待办"};
            input.HandleCreated+=delegate{SendMessage(input.Handle,0x1501,(IntPtr)1,"添加待办，按 Enter 确认");};
            input.GotFocus+=delegate{Invalidate();};
            input.LostFocus+=delegate{Invalidate();};
            input.TextChanged+=delegate{Invalidate();};
            input.KeyDown+=delegate(object obj,KeyEventArgs e){
                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Add();}
            };
            Tips.SetToolTip(input,"示例：修复接口 #后端 明天 10:00 !3\n默认今天，空格分隔项目、时间和优先级。");
            Controls.Add(input);
            timer=new Timer { Interval=30000 };
            timer.Tick+=delegate{
                if(today!=Today())RefreshList();
                else Invalidate();
            };
            timer.Start();
            RefreshList();
            PositionInput();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing&&timer!=null)timer.Dispose();
            base.Dispose(disposing);
        }
        static string Today() { return DateTime.Now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture); }
        public void SetData(Dictionary<string,object> data)
        {
            var previous=all;
            all=Items(data,"tasks").Select(row=>new Entry{
                Id=Value(row,"id"),Title=Value(row,"title"),Done=IsTrue(row,"done"),
                Due=Value(row,"due"),Project=Value(row,"project"),Priority=(int)Number(row,"priority"),
                Updated=Number(row,"updated")
            }).ToList();
            string added=null;
            if(captureAt>DateTime.UtcNow.AddSeconds(-5) && all.Count>previous.Count)
            {
                var known=new HashSet<string>(previous.Select(t=>t.Id));
                var created=all.FirstOrDefault(t=>!known.Contains(t.Id));
                if(created!=null)
                {
                    captureAt=DateTime.MinValue;
                    added=created.Id;
                    if(!created.Due.StartsWith(Today(),StringComparison.Ordinal))showAll=true;
                }
            }
            RefreshList();
            if(added!=null)
            {
                int index=list.FindIndex(t=>t.Id==added);
                if(index>=VisibleRows){first=index;Clamp();}
            }
        }
        void RefreshList()
        {
            today=Today();
            list=all.Where(t=>showAll||t.Due.StartsWith(today,StringComparison.Ordinal)||
                !t.Done&&t.Due.Length>=10&&string.CompareOrdinal(t.Due,today)<0)
                .OrderBy(t=>t.Done)
                .ThenByDescending(t=>t.Priority)
                .ThenBy(t=>t.Due.Length==0?"z":t.Due,StringComparer.Ordinal)
                .ThenByDescending(t=>t.Updated).ToList();
            completed=list.Count(t=>t.Done);
            Clamp(); Invalidate();
        }
        void Add()
        {
            string text=input.Text.Trim();
            if(text.Length>0)
            {
                first=0;captureAt=DateTime.UtcNow;
                Send("quickToday",text);
                input.Clear();
            }
            input.Focus();
        }
        Rectangle TodayButton { get{return new Rectangle(D(12),D(3),D(53),D(25));} }
        Rectangle AllButton { get{return new Rectangle(D(68),D(3),D(53),D(25));} }
        Rectangle Summary { get{return new Rectangle(Width-D(123),D(3),D(110),D(25));} }
        Rectangle CaptureBar { get{return new Rectangle(D(12),Height-D(46),Width-D(24),D(34));} }
        Rectangle Submit { get{var r=CaptureBar;return new Rectangle(r.Right-D(34),r.Top+D(4),D(28),r.Height-D(8));} }
        int RowHeight { get{return Math.Min(D(34),Math.Max(D(24),ListHeight/VisibleRows));} }
        int ListTop { get{return D(32);} }
        int ListHeight { get{return Math.Max(0,CaptureBar.Top-D(2)-ListTop);} }
        int VisibleRows { get{return Math.Max(1,ListHeight/Math.Max(1,D(29)));} }
        int LastStart { get{return Math.Max(0,list.Count-VisibleRows);} }
        Rectangle Track {get{return new Rectangle(Width-D(10),ListTop,D(9),VisibleRows*RowHeight);} }
        Rectangle Thumb
        {
            get{
                var track=Track;
                int h=Math.Max(D(15),track.Height*VisibleRows/Math.Max(1,list.Count));
                return new Rectangle(Width-D(7),track.Top+(track.Height-h)*first/Math.Max(1,LastStart),D(3),h);
            }
        }
        void Clamp(){first=Math.Max(0,Math.Min(first,LastStart));}
        void PositionInput()
        {
            if(input==null)return;
            Rectangle bar=CaptureBar;
            input.SetBounds(bar.X+D(11),bar.Y+(bar.Height-input.PreferredHeight)/2,Math.Max(1,bar.Width-D(51)),input.PreferredHeight);
            Clamp();
        }
        protected override void OnResize(EventArgs e){base.OnResize(e);PositionInput();}
        int RowAt(Point p)
        {
            if(p.X<D(11)||p.X>Width-D(11)||p.Y<ListTop||p.Y>=ListTop+VisibleRows*RowHeight)return -1;
            int n=first+(p.Y-ListTop)/RowHeight;
            return n<list.Count?n:-1;
        }
        void ScrollTo(int y)
        {
            first=(int)Math.Round((y-Track.Top-grab)*(double)LastStart/Math.Max(1,Track.Height-Thumb.Height));
            Clamp();Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Left && LastStart>0 && Track.Contains(e.Location)){
                dragging=true;Capture=true;
                grab=e.Y>=Thumb.Top&&e.Y<=Thumb.Bottom?e.Y-Thumb.Top:Thumb.Height/2;
                ScrollTo(e.Y);
            }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if(dragging){ScrollTo(e.Y);return;}
            int row=RowAt(e.Location);
            string tip=null;
            if(row>=0){
                var t=list[row];
                tip=e.X<D(40)?(t.Done?"恢复待办":"标记完成"):t.Title+
                    (t.Project.Length>0?"   #"+t.Project:"")+(t.Due.Length>0?"\n"+t.Due.Replace('T',' '):"");
            }
            else if(TodayButton.Contains(e.Location))tip="今天与逾期未完成的待办";
            else if(AllButton.Contains(e.Location))tip="显示所有待办";
            else if(Summary.Contains(e.Location))tip="打开待办清单";
            else if(Submit.Contains(e.Location))tip="添加待办";
            else if(Track.Contains(e.Location)&&LastStart>0)tip="滚动列表";
            Hover(tip);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if(!Capture)dragging=false;
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(e.Button!=MouseButtons.Left)return;
            if(dragging){dragging=false;Capture=false;return;}
            int row=RowAt(e.Location);
            if(TodayButton.Contains(e.Location)||AllButton.Contains(e.Location)){
                showAll=AllButton.Contains(e.Location);first=0;RefreshList();
            }
            else if(Summary.Contains(e.Location))Open("tasks");
            else if(Submit.Contains(e.Location))Add();
            else if(CaptureBar.Contains(e.Location))input.Focus();
            else if(row>=0)Send(e.X<D(40)?"toggleTask":"editTask",list[row].Id);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            first-=Math.Sign(e.Delta)*Math.Max(1,VisibleRows/2);
            Clamp();Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Chip(g,TodayButton,"今天",!showAll,true);Chip(g,AllButton,"全部",showAll,true);
            Chip(g,Summary,"已完成  "+completed+" / "+list.Count,false,true);
            for(int i=first;i<Math.Min(list.Count,first+VisibleRows);i++)
            {
                var t=list[i];
                int y=ListTop+(i-first)*RowHeight;
                var r=new Rectangle(D(12),y,Width-D(24),RowHeight);
                bool hot=r.Contains(Pointer);
                if(hot)Box(g,r,6,Surface,Color.Empty);
                int mid=y+r.Height/2,x=D(25),rad=D(6.5f);
                Color circle=t.Done?Accent:t.Priority>=3?Color.FromArgb(255,125,134):
                    t.Priority==2?Color.FromArgb(239,186,118):t.Priority==1?Color.FromArgb(137,175,255):Muted;
                if(t.Done)
                {
                    using(var b=new SolidBrush(circle))g.FillEllipse(b,x-rad,mid-rad,rad*2,rad*2);
                    using(var p=new Pen(BackColor,D(1.6f)))
                        g.DrawLines(p,new[]{new Point(x-D(3.5f),mid),new Point(x-D(1),mid+D(2.5f)),new Point(x+D(3.5f),mid-D(2.5f))});
                }
                else using(var p=new Pen(hot&&Pointer.X<D(40)?Accent:circle,Math.Max(1,D(1.3f))))
                    g.DrawEllipse(p,x-rad,mid-rad,rad*2,rad*2);
                string due="";
                bool late=false;
                DateTime parsed;
                if(DateTime.TryParseExact(t.Due,new[]{"yyyy-MM-dd","yyyy-MM-dd'T'HH:mm"},CultureInfo.InvariantCulture,DateTimeStyles.None,out parsed))
                {
                    late=!t.Done && (t.Due.Length>10?parsed<DateTime.Now:parsed<DateTime.Today);
                    due=parsed.Date==DateTime.Today?(t.Due.Length>10?t.Due.Substring(11):"今天"):
                        parsed.Date==DateTime.Today.AddDays(1)?"明天":parsed.ToString("MM/dd",CultureInfo.InvariantCulture);
                }
                int right=r.Right-D(4);
                if(due.Length>0){
                    LabelText(g,new Rectangle(right-D(44),y,D(44),r.Height),due,Small,late?Color.FromArgb(255,125,134):Muted,true);
                    right-=D(49);
                }
                var title=new Rectangle(D(40),y,right-D(40),r.Height);
                LabelText(g,title,t.Title,MainText,t.Done?Muted:Ink,false);
                if(t.Done)
                {
                    int w=Math.Min(title.Width,TextRenderer.MeasureText(g,t.Title,MainText,new Size(int.MaxValue,int.MaxValue),TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix).Width);
                    using(var p=new Pen(Muted))g.DrawLine(p,title.X,mid,title.X+w,mid);
                }
            }
            if(list.Count==0)LabelText(g,new Rectangle(D(10),ListTop,Width-D(20),CaptureBar.Top-ListTop),showAll?"还没有待办，在下方添加":"今天暂无待办",MainText,Muted,true);
            if(LastStart>0)Box(g,Thumb,2,Track.Contains(Pointer)||dragging?Muted:Color.FromArgb(68,79,97),Color.Empty);
            Box(g,CaptureBar,8,Surface,input.Focused?Accent:Stroke);
            var add=Submit;
            bool active=input.Text.Trim().Length>0||add.Contains(Pointer);
            if(active)Box(g,add,6,Tint,Color.Empty);
            int cx=add.X+add.Width/2,cy=add.Y+add.Height/2;
            using(var pen=new Pen(active?Accent:Muted,D(1.5f)))
            {g.DrawLine(pen,cx-D(5),cy,cx+D(5),cy);g.DrawLine(pen,cx,cy-D(5),cx,cy+D(5));}
        }
    }

    public sealed class NoteWidget : PlannerWidget
    {
        sealed class Note
        {
            public string Id,Title,Body;
            public bool Pinned;
            public long Updated;
        }
        sealed class MenuPalette : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground {get{return Color.FromArgb(29,36,49);}}
            public override Color MenuBorder {get{return Color.FromArgb(55,67,82);}}
            public override Color MenuItemSelected {get{return Color.FromArgb(39,66,69);}}
            public override Color MenuItemBorder {get{return Color.FromArgb(39,66,69);}}
            public override Color MenuItemSelectedGradientBegin {get{return MenuItemSelected;}}
            public override Color MenuItemSelectedGradientEnd {get{return MenuItemSelected;}}
        }
        sealed class Editor : TextBox
        {
            [DllImport("user32.dll")]
            static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr a,IntPtr b);
            protected override void WndProc(ref Message m)
            {
                if(m.Msg==0x020A) // WM_MOUSEWHEEL: scroll the edit control without a permanent white scrollbar.
                {
                    int delta=(short)(m.WParam.ToInt64()>>16);
                    SendMessage(Handle,0x00B6,IntPtr.Zero,(IntPtr)(-3*Math.Sign(delta)));
                    return;
                }
                base.WndProc(ref m);
            }
        }
        readonly Editor input;
        readonly Label hint;
        List<Note> notes=new List<Note>();
        // Retain unacknowledged changes while the shell is still sending the previous state.
        readonly Dictionary<string,string> pending=new Dictionary<string,string>();
        string key="", scratch="", shownKey="";
        bool loading,focusEdited;
        ContextMenuStrip menu;
        DateTime savedUntil;
        readonly Timer timer;

        public NoteWidget(Action<string,object> send,Action<string> open):base(send,open)
        {
            input=new Editor {Font=MainText,ForeColor=Ink,BackColor=Surface,BorderStyle=BorderStyle.None,Multiline=true,
                AcceptsReturn=true,AcceptsTab=true,WordWrap=true,MaxLength=0,AccessibleName="桌面速记",HideSelection=false};
            hint=new Label {Font=MainText,ForeColor=Muted,BackColor=Surface,AutoSize=false,
                Text="记下想法、命令或一段代码…",Cursor=Cursors.IBeam,UseMnemonic=false};
            hint.Click+=delegate{input.Focus();};
            Controls.Add(input); Controls.Add(hint);hint.BringToFront();
            input.GotFocus+=delegate{focusEdited=false;UpdateHint();Invalidate();};
            input.LostFocus+=delegate{focusEdited=false;LoadText();};
            input.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Control&&e.KeyCode==Keys.A){e.SuppressKeyPress=true;input.SelectAll();}
                else if(e.Control&&e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;if(key=="")Keep();}
                else if(e.Control&&e.KeyCode==Keys.S){e.SuppressKeyPress=true;SaveText();}
            };
            input.TextChanged+=delegate{if(!loading)SaveText();};
            Tips.SetToolTip(input,"直接编辑，自动保存。Ctrl+Enter 将速记存为备忘录。");
            timer=new Timer {Interval=2500};
            timer.Tick+=delegate{timer.Stop();Invalidate();};
            PositionInput();UpdateHint();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                if(timer!=null)timer.Dispose();
                if(menu!=null)menu.Dispose();
            }
            base.Dispose(disposing);
        }
        static string Normalize(string s){return (s??"").Replace("\r\n","\n").Replace('\r','\n');}
        static string Heading(string title,string body)
        {
            if(string.IsNullOrWhiteSpace(title))
            {
                string text=body.TrimStart();
                int end=text.IndexOfAny(new[]{'\r','\n'});
                title=end<0?text:text.Substring(0,end);
            }
            title=title.Trim().Replace('\n',' ').Replace('\r',' ');
            if(title.Length==0)return "无标题";
            return title.Length>32?title.Substring(0,31)+"…":title;
        }
        string Received(string id,string body)
        {
            string intended;
            body=Normalize(body);
            if(pending.TryGetValue(id,out intended))
            {
                if(intended==body)pending.Remove(id);
                else return intended;
            }
            return body;
        }
        public void SetData(Dictionary<string,object> data)
        {
            scratch=Received("",Value(data,"scratch"));
            notes=Items(data,"notes").Select(row=>{
                string id=Value(row,"id"),body=Received(id,Value(row,"body"));
                return new Note{Id=id,Title=Heading(Value(row,"title"),body),Body=body,
                    Updated=Number(row,"updated"),Pinned=IsTrue(row,"pinned")};
            }).OrderByDescending(n=>n.Pinned).ThenByDescending(n=>n.Updated).ToList();
            if(key!=""&&!notes.Any(n=>n.Id==key)){pending.Remove(key);key="";}
            LoadText();
        }
        Note Current(){return key==""?null:notes.FirstOrDefault(n=>n.Id==key);}
        void LoadText()
        {
            if(IsDisposed||Disposing||input.IsDisposed)return;
            var current=Current();
            string body=current==null?scratch:current.Body;
            if(shownKey!=key||!(input.Focused&&focusEdited))
            {
                if(shownKey!=key || Normalize(input.Text)!=body)
                {
                    loading=true;
                    try
                    {
                        bool same=shownKey==key;
                        int pos=same?input.SelectionStart:0;
                        input.Text=body.Replace("\n","\r\n");
                        input.SelectionStart=Math.Min(input.TextLength,pos);
                        input.ClearUndo();
                        shownKey=key;
                        focusEdited=false;
                    }
                    finally{loading=false;}
                }
            }
            UpdateHint();Invalidate();
        }
        void SaveText()
        {
            if(loading || IsDisposed || Disposing)return;
            string body=Normalize(input.Text);
            focusEdited=input.Focused;
            pending[key]=body;
            if(key==""){
                scratch=body;Send("scratch",body);
            }
            else{
                var n=Current();
                if(n!=null){n.Body=body;Send("noteBody",new{id=key,body=body});}
            }
            UpdateHint();Invalidate();
        }
        void Keep()
        {
            if(key!=""||string.IsNullOrWhiteSpace(scratch))return;
            pending[""]=scratch="";
            focusEdited=false;
            LoadText();
            Send("keepScratch",null);
            savedUntil=DateTime.UtcNow.AddSeconds(2.5);
            timer.Stop();timer.Start();
            input.Focus();
        }
        void SelectNote(string id)
        {
            if(id!=""&&!notes.Any(n=>n.Id==id))return;
            key=id;focusEdited=false;LoadText();input.Focus();
        }
        void UpdateHint()
        {
            hint.Text=key==""?"记下想法、命令或一段代码…":"在这里编辑备忘录…";
            hint.Visible=input.TextLength==0&&!input.Focused;
        }
        Rectangle DraftButton { get{return new Rectangle(D(12),D(3),D(49),D(25));} }
        Rectangle Picker { get{return new Rectangle(D(65),D(3),Width-D(176),D(25));} }
        Rectangle ActionButton { get{return new Rectangle(Width-D(105),D(3),D(93),D(25));} }
        Rectangle TextArea { get{return new Rectangle(D(12),D(34),Width-D(24),Height-D(62));} }
        Rectangle Footer { get{return new Rectangle(D(16),Height-D(26),Width-D(32),D(22));} }
        void PositionInput()
        {
            if(input==null||hint==null)return;
            Rectangle r=TextArea;r.Inflate(-D(10),-D(8));
            input.SetBounds(r.X,r.Y,Math.Max(1,r.Width),Math.Max(1,r.Height));
            hint.SetBounds(r.X,r.Y,Math.Max(1,r.Width),Math.Min(Math.Max(1,r.Height),D(22)));
        }
        protected override void OnResize(EventArgs e){base.OnResize(e);PositionInput();}
        void ShowNotes()
        {
            if(menu!=null)menu.Dispose();
            menu=new ContextMenuStrip {ShowImageMargin=false,Font=MainText,BackColor=Surface,ForeColor=Ink,
                Renderer=new ToolStripProfessionalRenderer(new MenuPalette()) {RoundedEdges=false}};
            foreach(var n in notes.Take(50))
            {
                string id=n.Id;
                string title=n.Title.Replace("&","&&");
                var item=new ToolStripMenuItem((n.Pinned?"置顶  ·  ":"")+title)
                    { ForeColor=id==key?Accent:Ink,Padding=new Padding(D(8),D(4),D(8),D(4)) };
                item.Click+=delegate{SelectNote(id);};
                menu.Items.Add(item);
            }
            if(notes.Count!=0)menu.Items.Add(new ToolStripSeparator());
            var show=new ToolStripMenuItem(notes.Count==0?"暂无备忘录，打开清单":"打开备忘录")
                { ForeColor=Accent,Padding=new Padding(D(8),D(4),D(8),D(4)) };
            show.Click+=delegate{Open("notes");};
            menu.Items.Add(show);
            menu.Show(this,new Point(Picker.Left,Picker.Bottom+D(3)));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string tip=DraftButton.Contains(e.Location)?"切换到速记草稿":Picker.Contains(e.Location)?"选择置顶或最近编辑的备忘录":
                ActionButton.Contains(e.Location)?(key==""?"存为备忘录  Ctrl+Enter":"打开备忘录清单"):null;
            Hover(tip);
            if(TextArea.Contains(e.Location))Cursor=Cursors.IBeam;
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(e.Button!=MouseButtons.Left)return;
            if(DraftButton.Contains(e.Location))SelectNote("");
            else if(Picker.Contains(e.Location))ShowNotes();
            else if(ActionButton.Contains(e.Location)){
                if(key=="")Keep();else Open("notes");
            }
            else if(TextArea.Contains(e.Location))input.Focus();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            var n=Current(); bool draft=n==null;
            Chip(g,DraftButton,"速记",draft,true);
            var pick=Picker;
            if(!draft||pick.Contains(Pointer))Box(g,pick,7,!draft?Tint:Surface,Color.Empty);
            Color color=draft?Muted:Accent;
            var text=pick;text.X+=D(8);text.Width-=D(33);
            LabelText(g,text,draft?"最近备忘录":n.Title,Small,color,false);
            int x=pick.Right-D(12),y=pick.Top+pick.Height/2;
            using(var pen=new Pen(color,D(1.4f)))
                g.DrawLines(pen,new[]{new Point(x-D(4),y-D(2)),new Point(x,y+D(2)),new Point(x+D(4),y-D(2))});
            bool enabled=!draft||!string.IsNullOrWhiteSpace(scratch);
            if(enabled&&ActionButton.Contains(Pointer))Box(g,ActionButton,7,Tint,Color.Empty);
            LabelText(g,ActionButton,draft?"存为备忘录":"打开清单",Small,enabled?Accent:Muted,true);
            Box(g,TextArea,8,Surface,input.Focused?Accent:Stroke);
            var foot=Footer;
            bool justSaved=DateTime.UtcNow<savedUntil&&draft&&input.TextLength==0;
            LabelText(g,foot,justSaved?"已存为备忘录":"自动保存",Small,justSaved?Accent:Muted,false);
            string size=input.TextLength+" 字符";
            TextRenderer.DrawText(g,size,Small,foot,Muted,TextFormatFlags.Right|TextFormatFlags.SingleLine|
                TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
        }
    }
}

