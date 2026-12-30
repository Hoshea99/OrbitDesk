using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OrbitDesk {
    internal enum ShotMode { Move,Pen,Arrow,Rect,Cover,Text }

    internal sealed class ShotMark {
        internal ShotMode Kind;
        internal Color Color;
        internal Point A,B;
        internal string Text;
        internal readonly List<Point> Line=new List<Point>();
        internal static Rectangle Area(Point a,Point b){
            return Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
        }
        internal void Paint(Graphics g){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(Color,ClipUI.D(3)))
            using(var brush=new SolidBrush(Color)){
                pen.StartCap=LineCap.Round;pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                switch(Kind){
                    case ShotMode.Pen:
                        if(Line.Count>1)g.DrawLines(pen,Line.ToArray());
                        else g.FillEllipse(brush,A.X-2,A.Y-2,4,4);break;
                    case ShotMode.Arrow:
                        using(var cap=new AdjustableArrowCap(4,5,true)){pen.CustomEndCap=cap;g.DrawLine(pen,A,B);}break;
                    case ShotMode.Rect:g.DrawRectangle(pen,Area(A,B));break;
                    case ShotMode.Cover:
                        g.SmoothingMode=SmoothingMode.None;
                        g.FillRectangle(Brushes.Black,Area(A,B));break;
                    case ShotMode.Text:
                        using(var font=ClipUI.Face(15,true)){
                            g.DrawString(Text,font,Brushes.Black,new Point(A.X+1,A.Y+1));
                            g.DrawString(Text,font,brush,A);
                        }break;
                }
            }
        }
    }

    sealed class ShotOverlay : Form {
        readonly Bitmap frame;
        readonly Rectangle screen;
        readonly List<ShotMark> marks=new List<ShotMark>();
        readonly Stack<ShotMark> redo=new Stack<ShotMark>();
        readonly Dictionary<string,Rectangle> buttons=new Dictionary<string,Rectangle>();
        readonly Font prompt=ClipUI.Face(9.5f), small=ClipUI.Face(8.5f);
        readonly string[] tools={"重选","移动","画笔","箭头","方框","遮挡","文字","颜色","撤销","识字","贴图","保存","复制","取消"};
        readonly Color[] palette={Color.FromArgb(255,86,104),Color.FromArgb(255,209,85),ClipUI.Accent,Color.FromArgb(78,153,255),Color.White,Color.Black};
        Rectangle selection,initial,bar;
        Point start;
        ShotMode mode;
        ShotMark stroke;
        int color,edge;
        bool selecting,moving,working;
        string hover;
        internal ShotOverlay(Bitmap snapshot,Rectangle bounds){
            frame=snapshot;screen=bounds;
            AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            TopMost=true;Text="OrbitDesk · 截图";KeyPreview=true;Cursor=Cursors.Cross;
            SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque,true);
            Bounds=bounds;
            Shown+=(s,e)=>{Bounds=screen;Activate();};
        }
        [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr window,IntPtr dc);
        [DllImport("gdi32.dll",SetLastError=true)]static extern bool BitBlt(IntPtr dst,int dx,int dy,int w,int h,IntPtr src,int x,int y,uint mode);
        internal static void CaptureScreen(Bitmap output,Rectangle bounds){
            // CAPTUREBLT includes layered windows. Some remote display drivers only support SRCCOPY.
            IntPtr desktop=GetDC(IntPtr.Zero);
            if(desktop==IntPtr.Zero)throw new InvalidOperationException("系统桌面暂不可用。");
            try{
                using(var g=Graphics.FromImage(output)){
                    IntPtr dc=g.GetHdc();
                    try{
                        if(!BitBlt(dc,0,0,bounds.Width,bounds.Height,desktop,bounds.Left,bounds.Top,0x40CC0020)
                            &&!BitBlt(dc,0,0,bounds.Width,bounds.Height,desktop,bounds.Left,bounds.Top,0x00CC0020))
                            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    }finally{g.ReleaseHdc(dc);}
                }
            }finally{ReleaseDC(IntPtr.Zero,desktop);}
        }
        protected override void SetBoundsCore(int x,int y,int width,int height,BoundsSpecified specified){
            if(!screen.IsEmpty){x=screen.X;y=screen.Y;width=screen.Width;height=screen.Height;}
            base.SetBoundsCore(x,y,width,height,specified);
        }
        internal static Bitmap Render(Bitmap source,Rectangle crop,IEnumerable<ShotMark> annotations){
            var output=source.Clone(crop,PixelFormat.Format32bppArgb);
            try{
                using(var g=Graphics.FromImage(output)){
                    foreach(var item in annotations)item.Paint(g);
                }
                return output;
            }catch{output.Dispose();throw;}
        }
        static int Restrict(int value,int min,int max){return Math.Max(min,Math.Min(value,max));}
        static Point Clamp(Point p,Rectangle r){return new Point(Restrict(p.X,r.Left,r.Right),Restrict(p.Y,r.Top,r.Bottom));}
        Point Local(Point p){return new Point(p.X-selection.X,p.Y-selection.Y);}
        bool HasSelection {get{return selection.Width>2&&selection.Height>2;}}
        Rectangle ActiveScreen(Point p){
            var area=Screen.FromPoint(new Point(p.X+screen.X,p.Y+screen.Y)).Bounds;
            area.Offset(-screen.X,-screen.Y);return area;
        }
        void PlaceTools(Point p){
            buttons.Clear();
            var monitor=ActiveScreen(p);
            int cell=Math.Min(ClipUI.D(52),Math.Max(1,(monitor.Width-ClipUI.D(36))/tools.Length));
            int gap=ClipUI.D(6), h=ClipUI.D(43), w=tools.Length*cell+gap*2;
            int y=selection.Bottom+gap;
            if(y+h>monitor.Bottom-gap)y=selection.Top-h-gap;
            if(y<monitor.Top+gap)y=monitor.Bottom-h-gap;
            var anchor=ClipUI.Within(monitor,new Size(w,h),new Point(selection.Right-w,y));
            bar=new Rectangle(anchor,w==0?Size.Empty:new Size(w,h));
            for(int i=0;i<tools.Length;i++)buttons.Add(tools[i],new Rectangle(bar.Left+gap+i*cell,bar.Top+gap,cell,h-2*gap));
        }
        string ButtonAt(Point p){
            if(!HasSelection||!bar.Contains(p))return null;
            return buttons.FirstOrDefault(b=>b.Value.Contains(p)).Key;
        }
        int Edge(Point p){
            var inflated=selection;inflated.Inflate(ClipUI.D(6),ClipUI.D(6));
            if(!inflated.Contains(p)||mode!=ShotMode.Move||marks.Count>0)return 0;
            int bits=0, d=ClipUI.D(6);
            if(Math.Abs(p.X-selection.Left)<=d)bits|=1;else if(Math.Abs(p.X-selection.Right)<=d)bits|=2;
            if(Math.Abs(p.Y-selection.Top)<=d)bits|=4;else if(Math.Abs(p.Y-selection.Bottom)<=d)bits|=8;
            return bits;
        }
        protected override void OnMouseDown(MouseEventArgs e){
            if(working)return;
            if(e.Button==MouseButtons.Right){if(HasSelection)Reset();else Close();return;}
            if(e.Button!=MouseButtons.Left)return;
            string name=ButtonAt(e.Location);if(name!=null){Run(name);return;}
            if(HasSelection&&bar.Contains(e.Location))return;
            start=Clamp(e.Location,ClientRectangle);initial=selection;
            edge=HasSelection?Edge(start):0;
            if(edge!=0){Capture=true;return;}
            if(!HasSelection){
                selecting=true;Capture=true;selection=new Rectangle(start,Size.Empty);Invalidate();return;
            }
            if(!selection.Contains(start))return;
            if(mode==ShotMode.Move){moving=true;Capture=true;return;}
            if(mode==ShotMode.Text){
                var text=ClipEdit.Ask(this,"文字标注","","添加标注");
                if(!String.IsNullOrWhiteSpace(text)){
                    marks.Add(new ShotMark{Kind=mode,A=Local(start),Text=text,Color=palette[color]});redo.Clear();Invalidate();
                }
                return;
            }
            stroke=new ShotMark{Kind=mode,A=Local(start),B=Local(start),Color=palette[color]};stroke.Line.Add(stroke.A);Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e){
            if(working)return;
            Point p=Clamp(e.Location,ClientRectangle);var old=selection;
            if(selecting)selection=ShotMark.Area(start,p);
            else if(moving){
                selection.Location=ClipUI.Within(ClientRectangle,selection.Size,new Point(initial.Left+p.X-start.X,initial.Top+p.Y-start.Y));
            }else if(edge!=0){
                int l=(edge&1)!=0?Math.Min(initial.Right-3,p.X):initial.Left;
                int r=(edge&2)!=0?Math.Max(initial.Left+3,p.X):initial.Right;
                int t=(edge&4)!=0?Math.Min(initial.Bottom-3,p.Y):initial.Top;
                int b=(edge&8)!=0?Math.Max(initial.Top+3,p.Y):initial.Bottom;
                selection=Rectangle.FromLTRB(l,t,r,b);
            }else if(stroke!=null){
                stroke.B=Local(Clamp(p,selection));
                if(stroke.Kind==ShotMode.Pen&&stroke.Line.Last()!=stroke.B)stroke.Line.Add(stroke.B);
                Invalidate(selection);return;
            }else{
                string next=ButtonAt(p);
                if(next!=hover){hover=next;Invalidate(bar);}
                var hit=Edge(p);
                Cursor=hover!=null?Cursors.Hand:hit==1||hit==2?Cursors.SizeWE:hit==4||hit==8?Cursors.SizeNS:
                    hit==5||hit==10?Cursors.SizeNWSE:hit!=0?Cursors.SizeNESW:
                    mode==ShotMode.Move&&selection.Contains(p)?Cursors.SizeAll:Cursors.Cross;
                return;
            }
            var dirty=Rectangle.Union(old,selection);dirty.Inflate(ClipUI.D(165),ClipUI.D(55));Invalidate(dirty);
            if(!bar.IsEmpty)Invalidate(bar);
        }
        protected override void OnMouseUp(MouseEventArgs e){
            if(working||e.Button!=MouseButtons.Left)return;
            if(!selecting&&!moving&&edge==0&&stroke==null)return;
            OnMouseMove(e);
            if(stroke!=null){
                if(stroke.Kind==ShotMode.Pen||stroke.A!=stroke.B){marks.Add(stroke);redo.Clear();}
                stroke=null;
            }
            selecting=moving=false;edge=0;Capture=false;
            if(HasSelection)PlaceTools(e.Location);else selection=Rectangle.Empty;
            Invalidate();
        }
        void Reset(){
            Capture=false;stroke=null;marks.Clear();redo.Clear();buttons.Clear();mode=ShotMode.Move;edge=0;
            selection=bar=Rectangle.Empty;selecting=moving=false;hover=null;Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(key==Keys.Escape){Close();return true;}
            if(working||selecting||moving||stroke!=null||edge!=0)return base.ProcessCmdKey(ref msg,key);
            if(key==(Keys.Control|Keys.A)){
                Reset();var p=PointToClient(Cursor.Position);selection=ActiveScreen(p);PlaceTools(p);Invalidate();return true;
            }
            if(HasSelection){
                if(key==Keys.Enter||key==(Keys.Control|Keys.C)){Run("复制");return true;}
                if(key==(Keys.Control|Keys.S)){Run("保存");return true;}
                if(key==(Keys.Control|Keys.R)){Run("识字");return true;}
                if(key==(Keys.Control|Keys.P)){Run("贴图");return true;}
                if(key==(Keys.Control|Keys.Z)){Run("撤销");return true;}
                if(key==(Keys.Control|Keys.Y)){if(redo.Count>0)marks.Add(redo.Pop());Invalidate();return true;}
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        async void Run(string tool){
            if(working)return;
            int i=Array.IndexOf(tools,tool);
            if(i>=1&&i<=6){mode=(ShotMode)(i-1);Invalidate(bar);return;}
            if(tool=="取消"){Close();return;}
            if(tool=="重选"){Reset();return;}
            if(tool=="颜色"){color=(color+1)%palette.Length;Invalidate(bar);return;}
            if(tool=="撤销"){
                if(marks.Count>0){redo.Push(marks.Last());marks.RemoveAt(marks.Count-1);Invalidate();}return;
            }
            if(!HasSelection)return;
            working=true;Cursor=Cursors.WaitCursor;Invalidate(bar);
            bool completed=false;
            try{
                using(var image=Render(frame,selection,marks)){
                    if(tool=="复制")completed=ClipUI.Copy(this,()=>Clipboard.SetImage(image));
                    if(tool=="保存")completed=ShotSave.Choose(this,image);
                    if(tool=="贴图"){
                        var pin=new ShotPin(new Bitmap(image),PointToScreen(selection.Location));pin.Show();completed=true;
                    }
                    if(tool=="识字")completed=await ShotOcr.Recognize(this,new Bitmap(image));
                }
            }catch(Exception ex){if(!IsDisposed)ClipUI.Error(this,"无法处理截图。"+ex.GetBaseException().Message);}
            finally{working=false;if(!IsDisposed){Cursor=Cursors.Cross;Invalidate(bar);}}
            if(completed&&!IsDisposed)Close();
        }
        void DrawCard(Graphics g,Rectangle r){
            using(var shape=ClipUI.Rounded(r,ClipUI.D(8)))using(var b=new SolidBrush(ClipUI.Base))using(var pen=new Pen(ClipUI.Edge)){
                g.FillPath(b,shape);g.DrawPath(pen,shape);
            }
        }
        void PaintBar(Graphics g){
            DrawCard(g,bar);
            foreach(var button in buttons){
                string text=button.Key;
                bool active=text==tools[(int)mode+1], primary=text=="复制";
                var rect=button.Value;rect.Inflate(-1,0);
                if(primary||active||text==hover){
                    using(var b=new SolidBrush(primary?ClipUI.Accent:active?ClipUI.Highlight:ClipUI.Edge))
                    using(var path=ClipUI.Rounded(rect,Math.Max(1,Math.Min(rect.Width/3,ClipUI.D(5)))))g.FillPath(b,path);
                }
                if(text=="颜色"){
                    using(var b=new SolidBrush(palette[color]))using(var pen=new Pen(ClipUI.Sub)){
                        var swatch=new Rectangle(rect.X+(rect.Width-ClipUI.D(15))/2,rect.Y+(rect.Height-ClipUI.D(15))/2,ClipUI.D(15),ClipUI.D(15));
                        g.FillEllipse(b,swatch);g.DrawEllipse(pen,swatch);
                    }
                }else{
                    var tone=primary?ClipUI.Base:active?ClipUI.Accent:text=="撤销"&&marks.Count==0?ClipUI.Sub:ClipUI.Ink;
                    ClipUI.Draw(g,working&&text=="识字"?"…":text,prompt,rect,tone,true);
                }
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;var r=Rectangle.Intersect(e.ClipRectangle,ClientRectangle);
            if(r.Width<=0||r.Height<=0)return;
            g.DrawImage(frame,r,r,GraphicsUnit.Pixel);g.SmoothingMode=SmoothingMode.AntiAlias;
            var mask=g.Save();if(HasSelection)g.ExcludeClip(selection);
            using(var shade=new SolidBrush(Color.FromArgb(125,6,10,15)))g.FillRectangle(shade,r);
            g.Restore(mask);
            if(!HasSelection){
                if(selecting)return;
                foreach(var m in Screen.AllScreens){
                    var display=ActiveScreen(new Point(m.Bounds.Left-screen.Left+5,m.Bounds.Top-screen.Top+5));
                    int width=Math.Min(display.Width-8,ClipUI.D(473));
                    var box=new Rectangle(display.Left+(display.Width-width)/2,display.Top+ClipUI.D(52),width,ClipUI.D(45));
                    DrawCard(g,box);ClipUI.Draw(g,"拖动选区     ·     Ctrl + A 截取当前屏幕     ·     Esc 取消",prompt,box,ClipUI.Ink,true);
                }
                return;
            }
            var state=g.Save();
            g.SetClip(selection,CombineMode.Intersect);g.TranslateTransform(selection.X,selection.Y);
            foreach(var item in marks)item.Paint(g);
            if(stroke!=null)stroke.Paint(g);
            g.Restore(state);
            using(var pen=new Pen(ClipUI.Accent,2))g.DrawRectangle(pen,selection.X,selection.Y,selection.Width-1,selection.Height-1);
            if(mode==ShotMode.Move&&marks.Count==0){
                using(var b=new SolidBrush(ClipUI.Accent)){
                    foreach(int x in new[]{selection.Left,selection.Right})foreach(int y in new[]{selection.Top,selection.Bottom})
                        g.FillRectangle(b,x-4,y-4,8,8);
                }
            }
            var tagSize=new Size(ClipUI.D(124),ClipUI.D(25));
            var tag=new Rectangle(ClipUI.Within(ActiveScreen(selection.Location),tagSize,new Point(selection.X,selection.Y-ClipUI.D(30))),tagSize);
            DrawCard(g,tag);ClipUI.Draw(g,selection.Width+" × "+selection.Height,small,tag,ClipUI.Accent,true);
            if(!selecting&&!moving&&edge==0&&stroke==null&&!bar.IsEmpty)PaintBar(g);
        }
        protected override void Dispose(bool disposing){if(disposing){frame.Dispose();prompt.Dispose();small.Dispose();}base.Dispose(disposing);}
    }
}
