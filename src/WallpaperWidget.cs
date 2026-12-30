using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OrbitDesk
{
    // This is a native, self-contained desktop control. The same Wallpapers
    // instance serves the gallery and this control so imports and undo agree.
    public sealed class WallpaperWidget : UserControl
    {
        sealed class Photo
        {
            public string Id, Title, Data;
            public bool Panorama;
        }
        sealed class Gallery
        {
            public readonly List<Photo> Items = new List<Photo>();
            public string Current, Fit;
            public bool CanRestore;
        }
        enum Part { None, Previous, Next, Import, Restore, Library, Set }
        readonly Wallpapers walls;
        readonly Action<string> open;
        readonly Action changed;
        readonly ToolTip tips = new ToolTip { InitialDelay = 420, AutoPopDelay = 4000, ReshowDelay = 120, ShowAlways = true };
        readonly Timer dismiss = new Timer { Interval = 3700 };
        readonly Color accent = Color.FromArgb(84, 223, 189);
        readonly float scale;
        Gallery gallery = new Gallery();
        int index;
        Bitmap image;
        bool busy, reading, refreshAgain;
        string selectId, appliedId, message;
        Part hover, down;
        Rectangle frame;
        readonly Rectangle[] zones = new Rectangle[7];

        public WallpaperWidget(Wallpapers walls, Action<string> open, Action changed)
        {
            this.walls = walls;
            this.open = open;
            this.changed = changed;
            AutoScaleMode = AutoScaleMode.None;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            Dock = DockStyle.Fill;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleName = "壁纸预览，左右切换，回车设为壁纸";
            BackColor = Color.FromArgb(19, 24, 34);
            ForeColor = Color.FromArgb(240, 245, 250);
            dismiss.Tick += delegate { dismiss.Stop(); message = null; Invalidate(); };
        }

        int D(float value) { return (int)Math.Round(value * scale); }
        Photo Selected { get { return gallery.Items.Count == 0 ? null : gallery.Items[index]; } }
        bool SelectedIsCurrent { get { return Selected != null && Selected.Id == gallery.Current && (!Selected.Panorama || gallery.Fit == "span"); } }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            RefreshGallery();
        }

        // Handle() exposes anonymous objects to WebView2. Read that immutable
        // projection in the background, keeping all GDI+ work on the UI thread.
        static object Field(object value, string name)
        {
            return value.GetType().GetProperty(name).GetValue(value, null);
        }

        Gallery ReadGallery()
        {
            object result = walls.Handle("wall.list", null);
            var g = new Gallery {
                Current = (string)Field(result, "current"),
                Fit = (string)Field(result, "currentFit"),
                CanRestore = (bool)Field(result, "canRestore")
            };
            foreach (object item in (IEnumerable)Field(result, "items"))
                g.Items.Add(new Photo { Id = (string)Field(item, "id"), Title = (string)Field(item, "name"),
                    Data = (string)Field(item, "thumb"), Panorama = (bool)Field(item, "panorama") });
            return g;
        }

        public async void RefreshGallery()
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            if (InvokeRequired) { BeginInvoke((Action)RefreshGallery); return; }
            if (reading) { refreshAgain = true; return; }
            reading = true;
            try
            {
                Gallery next = await Task.Run((Func<Gallery>)ReadGallery);
                if (IsDisposed || Disposing || refreshAgain) return;
                string wanted = selectId;
                if (String.IsNullOrEmpty(wanted) && Selected != null)
                    wanted = gallery.Current != next.Current && !String.IsNullOrEmpty(next.Current)
                        ? next.Current : Selected.Id;
                selectId = null;
                gallery = next;
                index = gallery.Items.FindIndex(p => p.Id == wanted);
                if (index < 0) index = gallery.Items.FindIndex(p => p.Id == gallery.Current);
                if (index < 0) index = Math.Max(0, gallery.Items.FindIndex(p => p.Title == "极光海岸"));
                ShowSelected();
                if (!String.IsNullOrEmpty(appliedId) && gallery.Current != appliedId)
                    Feedback("已请求切换，请检查 Windows 桌面设置");
                appliedId = null;
            }
            catch (Exception ex) { if (!IsDisposed) Feedback(ex.Message); }
            finally
            {
                reading = false;
                Invalidate();
                if (refreshAgain) { refreshAgain = false; RefreshGallery(); }
            }
        }

        void Feedback(string text)
        {
            message = text;
            dismiss.Stop();
            dismiss.Start();
            Invalidate();
        }

        void ShowSelected()
        {
            if (image != null) { image.Dispose(); image = null; }
            if (Selected != null)
            {
                try
                {
                    string data = Selected.Data;
                    using (var stream = new MemoryStream(Convert.FromBase64String(data.Substring(data.IndexOf(',') + 1))))
                    using (var raw = Image.FromStream(stream)) image = new Bitmap(raw);
                }
                catch (Exception) { Feedback("图片预览不可用，请打开图库"); }
            }
            Invalidate();
        }

        void Step(int delta)
        {
            int count = gallery.Items.Count;
            if (count <= 1 || busy) return;
            message = null;
            index = (index + delta + count) % count;
            ShowSelected();
        }

        void Act(Part part)
        {
            if (busy || part == Part.None) return;
            if (part == Part.Library) { open("gallery"); return; }
            if (part == Part.Previous || part == Part.Next) { Step(part == Part.Next ? 1 : -1); return; }
            if (part == Part.Set && (Selected == null || SelectedIsCurrent)) return;
            if (part == Part.Restore && !gallery.CanRestore) return;
            busy = true;
            message = null;
            Cursor = Cursors.WaitCursor;
            try
            {
                if (part == Part.Import)
                {
                    var added = (string)walls.Handle("wall.import", null);
                    if (String.IsNullOrEmpty(added)) return;
                    selectId = added;
                    Feedback("已加入图库，点击右下角即可应用");
                }
                else if (part == Part.Set)
                {
                    string id = Selected.Id;
                    // The only apply path is an explicit click or keyboard action.
                    walls.Handle("wall.apply", new Dictionary<string, object> { { "id", id }, { "fit", Selected.Panorama ? "span" : "fill" } });
                    appliedId = selectId = id;
                }
                else if (part == Part.Restore)
                {
                    walls.Handle("wall.restore", null);
                    Feedback("已恢复上一张壁纸");
                }
                RefreshGallery();
                if (changed != null) changed();
            }
            catch (Exception ex) { Feedback(ex.Message); }
            finally { busy = false; Cursor = Cursors.Default; Invalidate(); }
        }

        static GraphicsPath Round(Rectangle box, int radius)
        {
            int n = Math.Max(1, Math.Min(2 * radius, Math.Min(box.Width, box.Height)));
            var p = new GraphicsPath();
            p.AddArc(box.X, box.Y, n, n, 180, 90);
            p.AddArc(box.Right - n, box.Y, n, n, 270, 90);
            p.AddArc(box.Right - n, box.Bottom - n, n, n, 0, 90);
            p.AddArc(box.X, box.Bottom - n, n, n, 90, 90);
            p.CloseFigure();
            return p;
        }
        void Fill(Graphics g, Rectangle r, Color color, int radius)
        {
            using (var p = Round(r, D(radius)))
            using (var b = new SolidBrush(color)) g.FillPath(b, p);
        }
        void TextAt(Graphics g, string text, Rectangle r, float size, Color color, bool bold, bool center)
        {
            using (var f = new Font("Microsoft YaHei UI", size * scale, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var fmt = new StringFormat {
                Alignment = center ? StringAlignment.Center : StringAlignment.Near, LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter
            }) g.DrawString(text, f, brush, r, fmt);
        }

        void Geometry()
        {
            frame = new Rectangle(D(10), 0, Width - D(20), Height - D(10));
            int top = frame.Top + D(8), far = frame.Right - D(9), left = frame.Left + D(9);
            int mid = frame.Top + frame.Height / 2 - D(14);
            zones[(int)Part.Library] = new Rectangle(far - D(55), top, D(55), D(24));
            zones[(int)Part.Import] = new Rectangle(far - D(86), top, D(26), D(24));
            zones[(int)Part.Restore] = gallery.CanRestore ? new Rectangle(far - D(117), top, D(26), D(24)) : Rectangle.Empty;
            zones[(int)Part.Previous] = new Rectangle(left, mid, D(27), D(27));
            zones[(int)Part.Next] = new Rectangle(far - D(27), mid, D(27), D(27));
            zones[(int)Part.Set] = new Rectangle(far - D(83), frame.Bottom - D(36), D(83), D(27));
        }
        Color Glass(Part part)
        {
            int alpha = down == part ? 228 : hover == part && part != Part.None ? 194 : 132;
            return Color.FromArgb(alpha, 9, 18, 30);
        }

        void PaintButton(Graphics g, Part part)
        {
            Rectangle r = zones[(int)part];
            if (r.IsEmpty || (part == Part.Set && Selected == null)) return;
            Color ink = Color.White;
            bool set = part == Part.Set;
            Color fill = Glass(part);
            if (set && !SelectedIsCurrent)
            {
                fill = down == part ? Color.FromArgb(56, 190, 157) : hover == part ? Color.FromArgb(125, 242, 211) : accent;
                ink = Color.FromArgb(8, 43, 36);
            }
            if (set && SelectedIsCurrent) { fill = Color.FromArgb(218, 16, 53, 50); ink = accent; }
            Fill(g, r, fill, part == Part.Previous || part == Part.Next ? 14 : 7);
            int x = r.X + (set || part == Part.Library ? D(14) : r.Width / 2), y = r.Y + r.Height / 2;
            using (var pen = new Pen(ink, 1.5f * scale))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                if (part == Part.Previous || part == Part.Next)
                {
                    int d = part == Part.Previous ? 1 : -1;
                    g.DrawLines(pen, new[] { new Point(x + D(2)*d,y-D(5)),new Point(x-D(3)*d,y),new Point(x+D(2)*d,y+D(5)) });
                }
                else if (part == Part.Library)
                {
                    for (int i = 0; i < 4; i++)
                        g.DrawRectangle(pen, x + D(i%2==0 ? -5 : 1), y + D(i<2 ? -5 : 1), D(4), D(4));
                }
                else if (part == Part.Import)
                {
                    g.DrawLine(pen, x-D(5), y, x+D(5), y);
                    g.DrawLine(pen, x, y-D(5), x, y+D(5));
                }
                else if (part == Part.Restore)
                {
                    g.DrawArc(pen, x-D(5), y-D(4), D(10), D(9), 270, 195);
                    g.DrawLine(pen, x-D(5), y-D(4), x, y-D(4));
                    g.DrawLines(pen, new[] {new Point(x-D(2), y-D(7)),new Point(x-D(5), y-D(4)),new Point(x-D(2), y-D(1))});
                }
                else if (set && SelectedIsCurrent)
                    g.DrawLines(pen, new[] {new Point(x-D(5),y),new Point(x-D(1),y+D(4)),new Point(x+D(5),y-D(4))});
                else if (set)
                {
                    g.DrawRectangle(pen, x-D(6), y-D(5), D(12), D(8));
                    g.DrawLine(pen,x,y+D(3),x,y+D(5));
                    g.DrawLine(pen,x-D(3),y+D(5),x+D(3),y+D(5));
                }
            }
            if (set || part == Part.Library)
            {
                string label = set ? (SelectedIsCurrent ? "当前壁纸" : Selected.Panorama ? "跨屏应用" : "设为壁纸") : "图库";
                Rectangle tx = new Rectangle(r.X+D(22), r.Y, r.Width-D(27), r.Height);
                TextAt(g, label, tx, set ? 12 : 11.5f, ink, set, true);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Geometry();
            if (frame.Width < D(160) || frame.Height < D(78)) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var saved = g.Save();
            using (var path = Round(frame, D(10))) g.SetClip(path, CombineMode.Intersect);
            if (image != null)
            {
                bool wide = Selected != null && Selected.Panorama;
                double zx = frame.Width / (double)image.Width, zy = frame.Height / (double)image.Height;
                double zoom = wide ? Math.Min(zx,zy) : Math.Max(zx,zy);
                if (wide) using (var dark = new SolidBrush(Color.FromArgb(10,16,25))) g.FillRectangle(dark, frame);
                int w = (int)Math.Ceiling(image.Width * zoom), h = (int)Math.Ceiling(image.Height * zoom);
                g.DrawImage(image, new Rectangle(frame.X + (frame.Width - w)/2, frame.Y + (int)((frame.Height-h)*.47), w, h));
            }
            else
            {
                using (var b = new LinearGradientBrush(frame, Color.FromArgb(23, 49, 60), Color.FromArgb(18, 31, 48), 20f))
                    g.FillRectangle(b, frame);
                TextAt(g, reading ? "正在载入壁纸…" : "导入图片，开始布置桌面", frame, 12, ForeColor, false, true);
            }
            var shade = new Rectangle(frame.Left, frame.Bottom-D(63), frame.Width, D(65));
            using (var fade = new LinearGradientBrush(shade, Color.FromArgb(0,4,9,16), Color.FromArgb(220,4,9,16), 90f))
            {
                fade.WrapMode = WrapMode.TileFlipXY;
                g.FillRectangle(fade, shade);
            }
            if (Selected != null)
            {
                var count = new Rectangle(frame.Left+D(9),frame.Top+D(8),D(56),D(23));
                Fill(g, count, Color.FromArgb(130,9,18,30), 7);
                TextAt(g, (index+1) + " / " + gallery.Items.Count, count, 11, ForeColor, false, true);
                var title = new Rectangle(frame.Left+D(12), frame.Bottom-D(37), frame.Width-D(115), D(29));
                TextAt(g, Selected.Title + (Selected.Panorama ? "  ·  双屏 4K" : ""), title, 13, Color.White, true, false);
                if (gallery.Items.Count > 1) { PaintButton(g, Part.Previous); PaintButton(g, Part.Next); }
                PaintButton(g, Part.Set);
            }
            PaintButton(g, Part.Import);
            PaintButton(g, Part.Restore);
            PaintButton(g, Part.Library);
            if (!String.IsNullOrEmpty(message))
            {
                var box = new Rectangle(frame.Left+D(42),frame.Top+frame.Height/2-D(16),frame.Width-D(84),D(32));
                Fill(g,box,Color.FromArgb(229,13,24,36),7);
                TextAt(g,message,box,11,ForeColor,false,true);
            }
            g.Restore(saved);
        }

        Part Hit(Point point)
        {
            Geometry();
            for (int i=1; i<zones.Length; i++)
                if (zones[i].Contains(point))
                {
                    Part part = (Part)i;
                    if (part == Part.Set && (Selected == null || SelectedIsCurrent)) return Part.None;
                    if ((part == Part.Previous || part == Part.Next) && gallery.Items.Count < 2) return Part.None;
                    return part;
                }
            return Part.None;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Part hit = Hit(e.Location);
            Cursor = busy ? Cursors.WaitCursor : hit == Part.None ? Cursors.Default : Cursors.Hand;
            if (hit == hover) return;
            hover = hit;
            string[] help = { "", "上一张", "下一张", "从本地导入图片", "恢复上一张壁纸", "打开壁纸图库",
                Selected != null && Selected.Panorama ? "让全景壁纸横跨两台显示器" : "填充所有显示器" };
            tips.SetToolTip(this, help[(int)hit]);
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = down = Part.None;
            tips.SetToolTip(this, "");
            Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { down = Hit(e.Location); Invalidate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Part hit = Hit(e.Location), pressed = down;
            down = Part.None;
            Invalidate();
            if (e.Button == MouseButtons.Left && pressed == hit) Act(hit);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.Right) { Step(keyData == Keys.Left ? -1 : 1); return true; }
            if (keyData == Keys.Enter) { Act(Part.Set); return true; }
            if (keyData == (Keys.Control | Keys.O)) { Act(Part.Import); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tips.Dispose();
                dismiss.Dispose();
                if (image != null) image.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
