using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OrbitDesk
{
    // Explorer clips its selection rectangle along with the grouped icons.
    // Complete only the missing pixels, in the same coordinate space as the
    // desktop list. Neither surface receives input or changes the selection.
    internal sealed class SelectionTint : IDisposable
    {
        const int RgnDiff = 4, RgnCopy = 5;
        const uint CaptureStart = 8, CaptureEnd = 9;
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct ThreadState
        {
            public int size, flags;
            public IntPtr active, focus, capture, owner, move, caret;
            public Rect area;
        }
        delegate void EventProc(IntPtr handle, uint evt, IntPtr hwnd, int obj, int child, uint tid, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr lib,EventProc callback,uint pid,uint thread,uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref ThreadState state);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Rect r);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,int command);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h,IntPtr region,bool redraw);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int command);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,int key,byte alpha,int flags);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int x,int y,int right,int bottom);
        [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr result,IntPtr a,IntPtr b,int op);
        [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr region,out Rect box);
        [DllImport("gdi32.dll")] static extern int OffsetRgn(IntPtr region,int x,int y);
        [DllImport("gdi32.dll")] static extern bool EqualRgn(IntPtr a,IntPtr b);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

        static IntPtr RegionOf(Rectangle area)
        {
            if (area.Width < 1 || area.Height < 1) area = Rectangle.Empty;
            IntPtr result = CreateRectRgn(area.Left,area.Top,area.Right,area.Bottom);
            if (result == IntPtr.Zero) throw new InvalidOperationException();
            return result;
        }

        // Clip AFTER insetting so a drag beyond a display edge doesn't create a
        // new border along the edge of that display. Caller owns the result.
        internal static IntPtr BuildRegion(IntPtr original, Rectangle bounds, Rectangle selection, bool edge)
        {
            Rectangle inside = Rectangle.Inflate(selection,-1,-1);
            IntPtr result = RegionOf(Rectangle.Intersect(bounds,edge ? selection : inside));
            try
            {
                if (edge)
                {
                    IntPtr center = RegionOf(inside);
                    try { if (CombineRgn(result,result,center,RgnDiff)==0) throw new InvalidOperationException(); }
                    finally { DeleteObject(center); }
                }
                if (CombineRgn(result,result,original,RgnDiff)==0) throw new InvalidOperationException();
                return result;
            }
            catch { DeleteObject(result); throw; }
        }

        // The two native tool windows sit immediately above the shell, behind
        // apps and desktop widgets. They're created lazily on first overlap.
        sealed class Surface : Form
        {
            readonly byte alpha;
            IntPtr previous;
            Rectangle placement;
            internal Surface(Color color, byte opacity)
            {
                alpha=opacity;
                BackColor=color;
                FormBorderStyle=FormBorderStyle.None;
                AutoScaleMode=AutoScaleMode.None;
                ShowInTaskbar=false;
                StartPosition=FormStartPosition.Manual;
                SetStyle(ControlStyles.Selectable,false);
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp=base.CreateParams;
                    // NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT
                    cp.ExStyle|=0x080800A0;
                    return cp;
                }
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg==0x84) { m.Result=(IntPtr)(-1); return; }  // HTTRANSPARENT
                base.WndProc(ref m);
            }
            internal void Clear()
            {
                if (IsHandleCreated && IsWindowVisible(Handle)) ShowWindow(Handle,0);
                if (previous!=IntPtr.Zero) { DeleteObject(previous); previous=IntPtr.Zero; }
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) Clear();
                base.Dispose(disposing);
            }
            internal void Display(IntPtr shell,Point origin,IntPtr shape)
            {
                // Always consume the GDI handle, even for an empty or unchanged frame.
                IntPtr copy=IntPtr.Zero;
                try
                {
                    Rect box;
                    if (GetRgnBox(shape,out box)<=1) { Clear(); return; }
                    Rectangle next=new Rectangle(origin.X+box.left,origin.Y+box.top,box.right-box.left,box.bottom-box.top);
                    if (OffsetRgn(shape,-box.left,-box.top)==0) throw new InvalidOperationException();
                    if (previous!=IntPtr.Zero && next==placement && EqualRgn(shape,previous) && IsWindowVisible(Handle)) return;
                    copy=RegionOf(Rectangle.Empty);
                    if (CombineRgn(copy,shape,shape,RgnCopy)==0) throw new InvalidOperationException();
                    bool visible=IsHandleCreated && IsWindowVisible(Handle);
                    if (!visible && !SetLayeredWindowAttributes(Handle,0,alpha,2)) throw new InvalidOperationException();
                    IntPtr above=GetWindow(shell,3);
                    if (above==IntPtr.Zero) { Clear(); return; }
                    if (SetWindowRgn(Handle,shape,true)==0) throw new InvalidOperationException();
                    shape=IntPtr.Zero; // owned by the window now
                    const uint show=0x0040|0x0010|0x0200;
                    if (!SetWindowPos(Handle,above,next.X,next.Y,next.Width,next.Height,
                        show | (visible || above==Handle ? 4u : 0u))) throw new InvalidOperationException();
                    if (previous!=IntPtr.Zero) DeleteObject(previous);
                    previous=copy; copy=IntPtr.Zero;
                    placement=next;
                    Invalidate();
                    Update();
                }
                finally
                {
                    if (copy!=IntPtr.Zero) DeleteObject(copy);
                    if (shape!=IntPtr.Zero) DeleteObject(shape);
                }
            }
        }

        readonly Timer tick = new Timer { Interval=15 };
        readonly EventProc callback;
        readonly Surface fill = new Surface(SystemColors.HotTrack,70);
        readonly Surface border = new Surface(SystemColors.Highlight,255);
        IntPtr list, host, hook, original;
        uint thread;
        Point anchor, origin;
        Rectangle bounds, last;
        List<Rectangle> items;
        bool started;

        internal SelectionTint()
        {
            callback=OnCapture;
            tick.Tick+=delegate { Advance(); };
        }
        internal void Connect(IntPtr desktopList,uint pid,uint tid)
        {
            Disconnect();
            if (desktopList==IntPtr.Zero || pid==0 || tid==0) return;
            list=desktopList; thread=tid; host=GetParent(desktopList);
            // Out of process and restricted to the desktop's own Explorer thread.
            hook=SetWinEventHook(CaptureStart,CaptureEnd,IntPtr.Zero,callback,pid,tid,2);
        }
        internal void SetMask(IntPtr mask,List<Rectangle> visibleItems)
        {
            original=mask;
            items=visibleItems;
            if (mask==IntPtr.Zero) Stop();
            else last=Rectangle.Empty;
        }
        bool Captured()
        {
            var state=new ThreadState { size=Marshal.SizeOf(typeof(ThreadState)) };
            return list!=IntPtr.Zero && GetGUIThreadInfo(thread,ref state) && state.capture==list &&
                GetAsyncKeyState(SystemInformation.MouseButtonsSwapped ? 2 : 1)<0;
        }
        void OnCapture(IntPtr h,uint evt,IntPtr hwnd,int obj,int child,uint tid,uint time)
        {
            if (h!=hook || hwnd!=list || tid!=thread || original==IntPtr.Zero) return;
            try
            {
                Stop();
                if (evt!=CaptureStart || !Captured()) return;
                Rect box;
                Point screen;
                if (!GetWindowRect(list,out box) || !GetCursorPos(out screen) || WindowFromPoint(screen)!=list) return;
                origin=new Point(box.left,box.top);
                bounds=new Rectangle(0,0,box.right-box.left,box.bottom-box.top);
                anchor=new Point(screen.X-origin.X,screen.Y-origin.Y);
                if (!bounds.Contains(anchor) || items==null || items.Exists(r=>r.Contains(anchor))) return;
                if (SystemInformation.HighContrast || (int)Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    "ListviewAlphaSelect",1)==0) return;
                tick.Start();
            }
            catch { Stop(); }
        }
        void Advance()
        {
            try
            {
                Point pt;
                if (original==IntPtr.Zero || !Captured() || !GetCursorPos(out pt) || !IsWindow(host)) { Stop(); return; }
                pt.Offset(-origin.X,-origin.Y);
                var selection=Rectangle.FromLTRB(Math.Min(anchor.X,pt.X),Math.Min(anchor.Y,pt.Y),
                    Math.Max(anchor.X,pt.X),Math.Max(anchor.Y,pt.Y));
                if (!started && selection.Width<SystemInformation.DragSize.Width && selection.Height<SystemInformation.DragSize.Height) return;
                started=true;
                if (last==selection) return;
                last=selection;
                IntPtr shell=GetParent(host);
                if (!IsWindow(shell)) { Stop(); return; }
                fill.Display(shell,origin,BuildRegion(original,bounds,selection,false));
                border.Display(shell,origin,BuildRegion(original,bounds,selection,true));
            }
            catch { Stop(); }
        }
        void Stop()
        {
            tick.Stop();
            started=false; last=Rectangle.Empty;
            fill.Clear(); border.Clear();
        }
        internal void Disconnect()
        {
            if (hook!=IntPtr.Zero) { UnhookWinEvent(hook); hook=IntPtr.Zero; }
            SetMask(IntPtr.Zero,null);
            list=host=IntPtr.Zero; thread=0;
        }
        public void Dispose()
        {
            Disconnect();
            tick.Dispose(); fill.Dispose(); border.Dispose();
        }
    }
}
