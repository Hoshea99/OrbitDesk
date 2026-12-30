using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OrbitDesk {
    sealed partial class Desk {
        ClipHistory clipBook;
        ClipWindow clipWindow;
        ShotOverlay shotOverlay;
        bool takingShot;
        internal void InitClipboardTool(){if(clipBook==null)clipBook=new ClipHistory(App.Root);}
        internal void OpenClipboardTool(){
            InitClipboardTool();
            if(clipWindow==null||clipWindow.IsDisposed)clipWindow=new ClipWindow(clipBook);
            clipWindow.Present();
        }
        internal async void StartScreenshot(){
            if(takingShot||closed||IsDisposed)return;
            if(shotOverlay!=null&&!shotOverlay.IsDisposed){shotOverlay.Activate();return;}
            takingShot=true;
            try{
                if(clipWindow!=null&&!clipWindow.IsDisposed)clipWindow.Hide();
                await System.Threading.Tasks.Task.Delay(250);
                if(IsDisposed||closed)return;
                var area=SystemInformation.VirtualScreen;
                if((long)area.Width*area.Height>90000000)throw new InvalidOperationException("屏幕范围过大，请调整显示器排列后重试。");
                var frame=new Bitmap(area.Width,area.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                try{
                    ShotOverlay.CaptureScreen(frame,area);
                    shotOverlay=new ShotOverlay(frame,area);shotOverlay.Show();shotOverlay.Activate();
                }catch{frame.Dispose();throw;}
            }catch(Exception ex){ClipUI.Error(null,"无法截取当前桌面。"+ex.GetBaseException().Message);}
            finally{takingShot=false;}
        }
        internal void DisposeClipboardTool(){
            if(shotOverlay!=null&&!shotOverlay.IsDisposed)shotOverlay.Dispose();
            if(clipWindow!=null&&!clipWindow.IsDisposed)clipWindow.Dispose();
            if(clipBook!=null){clipBook.Dispose();clipBook=null;}
            foreach(var pin in Application.OpenForms.OfType<ShotPin>().ToList())pin.Dispose();
        }
    }

    static class ClipUI {
        internal static readonly Color Base=Color.FromArgb(20,23,30), Panel=Color.FromArgb(32,37,48),
            Highlight=Color.FromArgb(35,60,66), Accent=Color.FromArgb(115,229,200), Ink=Color.FromArgb(235,239,247),
            Sub=Color.FromArgb(163,176,194), Edge=Color.FromArgb(55,64,80), Rose=Color.FromArgb(255,144,148);
        internal static readonly float Scale=ReadScale();
        static float ReadScale(){using(var g=Graphics.FromHwnd(IntPtr.Zero))return Math.Max(1f,g.DpiX/96f);}
        internal static int D(int v){return (int)Math.Round(v*Scale);}
        internal static Font Face(float size,bool bold=false){return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Point);}
        internal static Size Fit(Size actual,Size area){
            double r=Math.Min(1,Math.Min((double)area.Width/actual.Width,(double)area.Height/actual.Height));
            return new Size(Math.Max(1,(int)Math.Round(actual.Width*r)),Math.Max(1,(int)Math.Round(actual.Height*r)));
        }
        internal static Point Within(Rectangle bounds,Size size,Point location){
            return new Point(Math.Max(bounds.Left,Math.Min(bounds.Right-size.Width,location.X)),Math.Max(bounds.Top,Math.Min(bounds.Bottom-size.Height,location.Y)));
        }
        [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int value,int length);
        internal static void Decorate(Form w,string title,int width,int height){
            w.Text="OrbitDesk  ·  "+title;w.BackColor=Base;w.ForeColor=Ink;w.AutoScaleMode=AutoScaleMode.None;
            w.StartPosition=FormStartPosition.Manual; w.ShowIcon=false;
            w.Font=Face(9.5f);
            var wa=Screen.FromPoint(Cursor.Position).WorkingArea;
            w.ClientSize=new Size(Math.Min(D(width),wa.Width-28),Math.Min(D(height),wa.Height-D(52)));
            w.Location=Within(wa,w.Size,new Point(wa.X+(wa.Width-w.Width)/2,wa.Y+(wa.Height-w.Height)/2));
            w.HandleCreated+=(s,e)=>{try{int one=1;DwmSetWindowAttribute(w.Handle,20,ref one,4);}catch{}};
        }
        internal static Button Btn(Control parent,string text,Action click,bool primary=false){
            var b=new Button{Text=text,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,BackColor=primary?Accent:Panel,ForeColor=primary?Base:Ink,UseMnemonic=false,Padding=Padding.Empty,Margin=Padding.Empty};
            b.FlatAppearance.BorderSize=0;b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(151,245,221):Edge;
            b.Click+=(s,e)=>click();parent.Controls.Add(b);return b;
        }
        internal static Label Label(Control parent,string text){
            var l=new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,ForeColor=Sub,AutoEllipsis=true};
            parent.Controls.Add(l);return l;
        }
        internal static void Error(IWin32Window owner,string message){
            MessageBox.Show(owner,message,"OrbitDesk",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        internal static bool Copy(IWin32Window owner,Action action){
            try{action();return true;}catch(Exception){Error(owner,"剪贴板正忙，请稍后再复制。");return false;}
        }
        internal static void Place(Control c,int x,int y,int width,int height){
            c.SetBounds(D(x),D(y),D(width),D(height));
        }
        internal static void Draw(Graphics g,string text,Font font,Rectangle rect,Color color,bool center=false){
            TextRenderer.DrawText(g,text,font,rect,color,TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|(center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
        }
        internal static GraphicsPath Rounded(Rectangle r,int radius){
            int d=radius*2;var path=new GraphicsPath();
            path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
        }
    }

    sealed class ClipList : ListBox {
        internal ClipList(){SetStyle(ControlStyles.OptimizedDoubleBuffer,true);DrawMode=DrawMode.OwnerDrawFixed;IntegralHeight=false;ItemHeight=ClipUI.D(65);BorderStyle=BorderStyle.None;BackColor=ClipUI.Base;ForeColor=ClipUI.Ink;}
        protected override void OnDrawItem(DrawItemEventArgs e){
            if(e.Index<0||e.Index>=Items.Count)return;
            var item=(ClipEntry)Items[e.Index];
            var r=e.Bounds;bool active=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(BackColor))e.Graphics.FillRectangle(b,r);
            r.Inflate(0,-ClipUI.D(2));e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var shape=ClipUI.Rounded(r,ClipUI.D(7)))using(var brush=new SolidBrush(active?ClipUI.Highlight:ClipUI.Panel))e.Graphics.FillPath(brush,shape);
            int l=ClipUI.D(12),w=ClipUI.D(50);
            if(item.Thumb!=null){
                Size size=ClipUI.Fit(item.Thumb.Size,new Size(w,ClipUI.D(41)));
                e.Graphics.DrawImage(item.Thumb,l+(w-size.Width)/2,r.Top+(r.Height-size.Height)/2,size.Width,size.Height);
            }else{
                ClipUI.Draw(e.Graphics,item.Kind,Font,new Rectangle(l,r.Y,w,r.Height),item.Kind=="代码"?Color.FromArgb(163,185,255):ClipUI.Sub,true);
            }
            int start=l+w+ClipUI.D(14);
            ClipUI.Draw(e.Graphics,item.Caption,Font,new Rectangle(start,r.Top+ClipUI.D(6),r.Width-start-l,ClipUI.D(25)),ClipUI.Ink);
            using(var small=ClipUI.Face(8.5f)){
                var detail=(item.Pinned?"置顶    ":"")+(item.Created.Date==DateTime.Today?"今天 ":"")+item.Created.ToString(item.Created.Date==DateTime.Today?"HH:mm":"M 月 d 日  HH:mm")+"    ·    "+(item.Text==null?(item.Length/1024+1)+" KB":item.Text.Length+" 字符");
                ClipUI.Draw(e.Graphics,detail,small,new Rectangle(start,r.Top+ClipUI.D(31),r.Width-start-l,ClipUI.D(22)),item.Pinned?ClipUI.Accent:ClipUI.Sub);
            }
        }
    }

    sealed class ClipWindow : Form {
        readonly ClipHistory book;
        readonly ClipList list=new ClipList();
        readonly TextBox search=new TextBox{BorderStyle=BorderStyle.None,BackColor=ClipUI.Panel,ForeColor=ClipUI.Ink};
        readonly Panel searchBox=new Panel{BackColor=ClipUI.Panel};
        readonly Label header,description,empty,find,tip;
        readonly Button toggle,write,copy,pin,preview,delete,clear;
        readonly List<Button> filters=new List<Button>();
        readonly string[] tabs={"全部","置顶","文本","代码","图片"};
        int filter;
        ClipEntry Current{get{return list.SelectedItem as ClipEntry;}}
        internal ClipWindow(ClipHistory history){
            book=history;
            ClipUI.Decorate(this,"超级剪贴板",670,612);MinimumSize=new Size(ClipUI.D(586),ClipUI.D(436));KeyPreview=true;
            header=ClipUI.Label(this,"超级剪贴板");header.ForeColor=ClipUI.Ink;header.Font=ClipUI.Face(15,true);
            description=ClipUI.Label(this,"");
            toggle=ClipUI.Btn(this,"",Toggle);
            write=ClipUI.Btn(this,"＋ 常用文本",Write);
            Controls.Add(searchBox);find=ClipUI.Label(searchBox,"搜索");searchBox.Controls.Add(search);search.AccessibleName="搜索历史与常用文本";
            search.TextChanged+=(s,e)=>RefreshList(false);
            search.KeyDown+=(s,e)=>{
                if((e.KeyCode==Keys.Down||e.KeyCode==Keys.Up)&&list.Items.Count>0){
                    list.SelectedIndex=Math.Max(0,Math.Min(list.Items.Count-1,list.SelectedIndex+(e.KeyCode==Keys.Down?1:-1)));e.SuppressKeyPress=true;
                }
            };
            for(int i=0;i<tabs.Length;i++){int tab=i;filters.Add(ClipUI.Btn(this,tabs[i],()=>{filter=tab;RefreshList(false);}));}
            clear=ClipUI.Btn(this,"清空…",Clear);
            list.SelectedIndexChanged+=(s,e)=>RefreshActions();list.DoubleClick+=(s,e)=>CopyEntry();
            list.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Delete)Delete();};
            Controls.Add(list);
            empty=ClipUI.Label(this,"");empty.TextAlign=ContentAlignment.MiddleCenter;
            tip=ClipUI.Label(this,"");tip.Font=ClipUI.Face(8.5f);
            copy=ClipUI.Btn(this,"复制并关闭",CopyEntry,true);
            pin=ClipUI.Btn(this,"置顶",()=>Change(()=>book.Pin(Current,!Current.Pinned)));
            preview=ClipUI.Btn(this,"查看",Preview);delete=ClipUI.Btn(this,"删除",Delete);delete.ForeColor=ClipUI.Rose;
            Resize+=(s,e)=>Arrange();Arrange();book.Updated+=OnChange;RefreshList(false);
        }
        void Arrange(){
            int w=(int)(ClientSize.Width/ClipUI.Scale),h=(int)(ClientSize.Height/ClipUI.Scale);
            ClipUI.Place(header,20,12,w-279,37);ClipUI.Place(write,w-265,15,111,33);ClipUI.Place(toggle,w-145,15,125,33);
            ClipUI.Place(description,20,53,w-40,25);
            ClipUI.Place(searchBox,20,87,w-40,39);ClipUI.Place(find,12,2,40,35);ClipUI.Place(search,58,9,w-113,26);
            for(int i=0;i<filters.Count;i++)ClipUI.Place(filters[i],20+i*66,138,60,31);
            ClipUI.Place(clear,w-99,138,79,31);
            ClipUI.Place(list,20,181,w-40,h-270);empty.Bounds=list.Bounds;
            ClipUI.Place(tip,20,h-84,w-40,25);
            ClipUI.Place(preview,20,h-53,75,35);ClipUI.Place(delete,103,h-53,71,35);
            ClipUI.Place(pin,w-252,h-53,96,35);ClipUI.Place(copy,w-148,h-53,128,35);
        }
        internal void Present(){
            var wa=Screen.FromPoint(Cursor.Position).WorkingArea;
            if(!Visible||!wa.IntersectsWith(Bounds))Location=ClipUI.Within(wa,Size,new Point(wa.Left+(wa.Width-Width)/2,wa.Top+(wa.Height-Height)/2));
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            if(!Visible)Show();Activate();search.Focus();search.SelectAll();
        }
        void Toggle(){
            if(!book.Enabled&&MessageBox.Show(this,"开启后将读取之后复制的文字和图片，包括远程桌面同步的内容。应用标记为禁止记录的内容会跳过，未标记的密码等也可能被记录。\n\n未置顶记录仅保存在内存中，退出 OrbitDesk 后清除。置顶内容使用当前 Windows 账户加密保存在本机。此设置在重启后保留。确定开启？","开启剪贴板历史",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            Change(()=>book.Enable(!book.Enabled));
        }
        void Change(Action action){try{action();}catch(Exception ex){ClipUI.Error(this,ex.GetBaseException().Message);}}
        void OnChange(){RefreshList(!search.Focused||list.SelectedIndex>0);}
        void RefreshList(bool keep){
            ClipEntry old=keep?Current:null;string q=search.Text.Trim();
            list.BeginUpdate();list.Items.Clear();
            foreach(var item in book.Items.OrderByDescending(x=>x.Pinned)){
                if(filter==1&&!item.Pinned||filter>1&&item.Kind!=tabs[filter])continue;
                if(q!=""&&(item.Text??item.Caption).IndexOf(q,StringComparison.CurrentCultureIgnoreCase)<0&&item.Kind.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)<0)continue;
                list.Items.Add(item);
            }
            if(list.Items.Count>0)list.SelectedIndex=old!=null&&list.Items.Contains(old)?list.Items.IndexOf(old):0;
            list.EndUpdate();
            list.Visible=list.Items.Count>0;empty.Visible=list.Items.Count==0;
            empty.Text=filter!=0||q!=""?"没有匹配的记录":book.Enabled?"复制文字或图片后会出现在这里。":"历史记录已关闭\n\n点击右上角开启，或添加常用文本。";
            description.Text=book.Warning??(book.Enabled?"正在记录 · 最近 80 条 · 未置顶内容退出后清除":"记录已关闭 · 手动添加的常用文本仍可使用");
            toggle.Text=book.Enabled?"暂停记录":"开启记录";toggle.ForeColor=book.Enabled?ClipUI.Sub:ClipUI.Base;toggle.BackColor=book.Enabled?ClipUI.Panel:ClipUI.Accent;
            for(int i=0;i<filters.Count;i++){filters[i].ForeColor=i==filter?ClipUI.Accent:ClipUI.Sub;filters[i].BackColor=i==filter?ClipUI.Highlight:ClipUI.Panel;}
            tip.Text=list.Items.Count+" 项     ↑ ↓ 选择     Enter 复制并关闭     Ctrl + F 搜索     Esc 关闭";
            RefreshActions();
        }
        void RefreshActions(){
            copy.Enabled=pin.Enabled=preview.Enabled=delete.Enabled=Current!=null;
            pin.Text=Current!=null&&Current.Pinned?"取消置顶":"置顶";
            clear.Enabled=book.Items.Count!=0||book.Warning!=null;
        }
        void CopyEntry(){
            var item=Current;if(item==null)return;
            if(ClipUI.Copy(this,()=>{
                if(item.Text!=null)Clipboard.SetText(item.Text);
                else using(var image=item.BitmapCopy())Clipboard.SetImage(image);
            }))Close();
        }
        void Delete(){
            var old=Current;if(old==null)return;
            if(old.Pinned&&MessageBox.Show(this,"删除此置顶内容？","超级剪贴板",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            Change(()=>book.Remove(old));
        }
        void Clear(){
            if(book.Items.All(i=>!i.Pinned)&&book.Warning==null){
                if(MessageBox.Show(this,"清空 OrbitDesk 中的临时历史？系统剪贴板不会改变。","清空记录",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK)Change(()=>book.Clear(false));
            }else{
                var menu=new ContextMenuStrip();
                menu.Items.Add("清空临时记录，保留置顶",null,(s,e)=>Change(()=>book.Clear(false)));
                menu.Items.Add("清空全部（含置顶）…",null,(s,e)=>{
                    if(MessageBox.Show(this,"删除 OrbitDesk 的所有历史和置顶内容？此操作无法撤销。","清空全部",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.OK)Change(()=>book.Clear(true));
                });
                menu.Closed+=(s,e)=>{if(!IsDisposed&&IsHandleCreated)BeginInvoke((Action)(()=>menu.Dispose()));else menu.Dispose();};
                menu.Show(clear,new Point(0,clear.Height));
            }
        }
        void Write(){
            string text=ClipEdit.Ask(this,"添加常用文本","", "保存并置顶");
            if(text==null)return;filter=1;search.Clear();Change(()=>book.Snippet(text));RefreshList(false);
        }
        void Preview(){
            var item=Current;if(item==null)return;
            if(item.Png!=null){new ShotPin(item.BitmapCopy()).Show();return;}
            var text=ClipEdit.Ask(this,"查看与编辑副本",item.Text,"复制");
            if(!string.IsNullOrWhiteSpace(text)&&ClipUI.Copy(this,()=>Clipboard.SetText(text)))Close();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(key==Keys.Escape){Close();return true;}
            if(key==Keys.Enter&&(search.Focused||list.Focused)){CopyEntry();return true;}
            if(key==(Keys.Control|Keys.F)){search.Focus();search.SelectAll();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void Dispose(bool disposing){if(disposing)book.Updated-=OnChange;base.Dispose(disposing);}
    }

    static class ClipEdit {
        internal static string Ask(IWin32Window owner,string title,string initial,string confirm){
            using(var w=new Form()){
                ClipUI.Decorate(w,title,570,360);
                w.MinimumSize=new Size(ClipUI.D(340),ClipUI.D(220));w.MaximizeBox=false;w.MinimizeBox=false;w.ShowInTaskbar=false;
                var box=new TextBox{Text=initial,MaxLength=ClipHistory.MaxText,Multiline=true,AcceptsReturn=true,AcceptsTab=true,ScrollBars=ScrollBars.Vertical,
                    BorderStyle=BorderStyle.None,BackColor=ClipUI.Panel,ForeColor=ClipUI.Ink,Font=ClipUI.Face(10)};
                w.Controls.Add(box);
                box.SetBounds(ClipUI.D(14),ClipUI.D(14),w.ClientSize.Width-ClipUI.D(28),w.ClientSize.Height-ClipUI.D(80));
                box.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right|AnchorStyles.Bottom;
                var ok=ClipUI.Btn(w,confirm,()=>{w.DialogResult=DialogResult.OK;},true);
                var cancel=ClipUI.Btn(w,"取消",()=>{w.DialogResult=DialogResult.Cancel;});
                foreach(var b in new[]{ok,cancel}){
                    b.SetBounds(w.ClientSize.Width-ClipUI.D(b==ok?134:231),w.ClientSize.Height-ClipUI.D(51),ClipUI.D(b==ok?120:89),ClipUI.D(35));
                    b.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
                }
                var hint=ClipUI.Label(w,"Ctrl + Enter 确认");
                hint.SetBounds(ClipUI.D(14),w.ClientSize.Height-ClipUI.D(51),ClipUI.D(156),ClipUI.D(35));hint.Anchor=AnchorStyles.Bottom|AnchorStyles.Left;
                w.CancelButton=cancel;
                box.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter&&e.Control){e.SuppressKeyPress=true;ok.PerformClick();}};
                w.Shown+=(s,e)=>{box.Focus();box.Select(0,0);};
                return w.ShowDialog(owner)==DialogResult.OK?box.Text:null;
            }
        }
    }
}
