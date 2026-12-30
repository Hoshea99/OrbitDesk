using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;

namespace OrbitDesk {
    sealed class QuickPanel:Form {
        internal sealed class Entry {
            internal string name,path,kind,aliases;
            internal Action run;
            internal Entry(string p,string k){
                path=p;kind=k;name=Path.GetFileName(p.TrimEnd('\\'));if(String.IsNullOrEmpty(name))name=p;
                if(name.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))name=Path.GetFileNameWithoutExtension(name);
            }
            internal Entry(string n,string a,Action action){name=n;aliases=a;kind="命令";run=action;}
        }
        readonly bool shelf;
        readonly float unit=FenceManager.Native.DesktopScale();
        readonly TextBox search=new TextBox();
        readonly ListBox rows=new ListBox();
        readonly Label hint=new Label();
        readonly List<Entry> actions;
        readonly List<string> paths;
        readonly string file;
        List<Entry> index=new List<Entry>();
        bool indexing,drag;
        Point origin;int originIndex;
        readonly Font normal,small;
        readonly Color paper=Color.FromArgb(23,27,36),ink=Color.FromArgb(234,241,249),mint=Color.FromArgb(84,223,189),muted=Color.FromArgb(151,163,184);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int a,ref int v,int n);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,string text);
#if QA
        protected override bool ShowWithoutActivation {get{return true;}}
#endif
        int U(int n){return (int)Math.Round(n*unit);}
        internal QuickPanel(bool files,List<Entry> commands){
            shelf=files;actions=commands;
            file=Path.Combine(App.Root,files?"shelf.json":"quick-access.json");paths=KitStorage.Read<List<string>>(file);
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;KeyPreview=true;
            normal=new Font("Microsoft YaHei UI",U(14),FontStyle.Regular,GraphicsUnit.Pixel);
            small=new Font("Microsoft YaHei UI",U(12),FontStyle.Regular,GraphicsUnit.Pixel);
            Font=normal;Text=shelf?"文件中转站 · OrbitDesk":"快速启动 · OrbitDesk";
            FormBorderStyle=shelf?FormBorderStyle.SizableToolWindow:FormBorderStyle.FixedToolWindow;
            ShowInTaskbar=false;TopMost=true;BackColor=paper;ForeColor=ink;AllowDrop=true;
            MinimumSize=new Size(U(394),U(290));ClientSize=new Size(U(files?458:600),U(482));
            var top=new Panel{Dock=DockStyle.Top,Width=ClientSize.Width,Height=U(99),BackColor=paper};
            var heading=new Label{Text=shelf?"文件中转站":"快速启动",Font=normal,AutoSize=true,ForeColor=mint,Location=new Point(U(15),U(15))};
            top.Controls.Add(heading);
            var tools=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,AutoSize=false,Size=new Size(U(266),U(36)),Top=U(6),Left=ClientSize.Width-U(277),Anchor=AnchorStyles.Top|AnchorStyles.Right};
            top.Controls.Add(tools);
            Action<string,Action> button=(label,action)=>{
                var b=new Button{FlatStyle=FlatStyle.Flat,Text=label,Width=U(58),Height=U(28),Font=small,Cursor=Cursors.Hand,ForeColor=ink,BackColor=Color.FromArgb(42,49,63)};
                b.FlatAppearance.BorderSize=0;b.Click+=delegate{Guard(action);};tools.Controls.Add(b);
            };
            if(shelf)button("清空",()=>{if(paths.Count>0&&MessageBox.Show(this,"清空所有中转引用？磁盘上的文件均会保留。","文件中转站",MessageBoxButtons.OKCancel)==DialogResult.OK){paths.Clear();Persist();}});
            else button("刷新",RefreshIndex);
            button("移除",Remove);
            button("文件夹",()=>{using(var d=new FolderBrowserDialog{Description=shelf?"添加文件夹引用":"固定常用目录或项目",ShowNewFolderButton=false}){
                if(d.ShowDialog(this)==DialogResult.OK)Add(new[]{d.SelectedPath});
            }});
            button("添加",()=>{using(var d=new OpenFileDialog{Title=shelf?"选择中转文件":"固定文件或应用",Multiselect=true,DereferenceLinks=false}){
                if(d.ShowDialog(this)==DialogResult.OK)Add(d.FileNames);
            }});
            var box=new Panel{BackColor=Color.FromArgb(36,43,55),Location=new Point(U(12),U(48)),Size=new Size(ClientSize.Width-U(24),U(40)),Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top};
            search.BackColor=box.BackColor;search.ForeColor=ink;search.BorderStyle=BorderStyle.None;search.Font=normal;
            search.SetBounds(U(12),U(9),box.Width-U(24),U(24));search.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
            box.Controls.Add(search);top.Controls.Add(box);
            search.HandleCreated+=delegate{SendMessage(search.Handle,0x1501,(IntPtr)1,shelf?"筛选中转文件…":"输入应用、文件、命令或路径…");};
            search.TextChanged+=delegate{Filter();};
            rows.DrawMode=DrawMode.OwnerDrawFixed;rows.ItemHeight=U(53);rows.BorderStyle=BorderStyle.None;rows.BackColor=paper;rows.Font=normal;rows.Dock=DockStyle.Fill;rows.IntegralHeight=false;
            rows.SelectionMode=shelf?SelectionMode.MultiExtended:SelectionMode.One;
            rows.DrawItem+=Draw;rows.DoubleClick+=delegate{if(!drag&&rows.IndexFromPoint(rows.PointToClient(Cursor.Position))>=0)Guard(OpenSelected);};
            hint.Dock=DockStyle.Bottom;hint.Padding=new Padding(U(12),0,U(10),0);hint.Height=U(57);hint.ForeColor=muted;hint.Font=small;hint.TextAlign=ContentAlignment.MiddleLeft;
            Controls.Add(rows);Controls.Add(top);Controls.Add(hint);
            if(shelf){
                var empty=new Label{Dock=DockStyle.Fill,Font=normal,ForeColor=muted,TextAlign=ContentAlignment.MiddleCenter,Text="拖放文件或文件夹到此处\n\n也可以按 Ctrl + V 粘贴图片"};
                rows.Controls.Add(empty);
            }
            rows.MouseDown+=(s,e)=>{origin=e.Location;originIndex=rows.IndexFromPoint(origin);drag=false;};
            rows.MouseMove+=(s,e)=>{
                if(!shelf||drag||e.Button!=MouseButtons.Left||originIndex<0||Math.Abs(e.X-origin.X)+Math.Abs(e.Y-origin.Y)<U(7))return;
                drag=true;Guard(()=>{var pathsToDrag=CurrentFiles();if(pathsToDrag.Length>0)rows.DoDragDrop(new DataObject(DataFormats.FileDrop,pathsToDrag),DragDropEffects.Copy);});
            };
            rows.MouseUp+=delegate{drag=false;originIndex=-1;};
            DragEnter+=(s,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=e.AllowedEffect&DragDropEffects.Copy;};
            DragDrop+=(s,e)=>Guard(()=>Add((string[])e.Data.GetData(DataFormats.FileDrop)));
            var menu=new ContextMenuStrip();
            menu.Items.Add("打开",null,(s,e)=>Guard(OpenSelected));
            menu.Items.Add("复制文件",null,(s,e)=>Guard(Copy));
            menu.Items.Add("复制路径",null,(s,e)=>Guard(()=>{var a=Selected();if(a.Length>0)Clipboard.SetText(String.Join(Environment.NewLine,a));}));
            menu.Items.Add("打开所在目录",null,(s,e)=>Guard(()=>{var a=Selected();if(a.Length>0)Start(Path.GetDirectoryName(a[0]));}));
            menu.Items.Add(shelf?"移除引用":"取消固定",null,(s,e)=>Guard(Remove));
            rows.MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Right&&originIndex>=0){if(!rows.GetSelected(originIndex)){rows.ClearSelected();rows.SelectedIndex=originIndex;}menu.Show(rows,e.Location);}};
            Disposed+=delegate{menu.Dispose();normal.Dispose();small.Dispose();};
            FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
            int yes=1;DwmSetWindowAttribute(Handle,20,ref yes,4);
        }
        void Guard(Action op){try{op();}catch(Exception ex){hint.Text=ex.GetBaseException().Message;}}
        internal void OpenPanel(){
            var wa=Screen.FromPoint(Cursor.Position).WorkingArea;
            if(!Visible){
                Width=Math.Min(wa.Width,Width);Height=Math.Min(wa.Height,Height);
                Location=new Point(wa.Left+(wa.Width-Width)/2,wa.Top+(wa.Height-Height)/3);
            }
            search.Clear();Filter();Show();Activate();search.Focus();
            if(!shelf)RefreshIndex();
        }
        static void Scan(List<Entry> items,string root,bool programs,int depth,int cap){
            if(String.IsNullOrEmpty(root)||depth<0||items.Count>=cap)return;
            try{
                foreach(var path in Directory.EnumerateFileSystemEntries(root)){
                    if(items.Count>=cap)break;
                    try{
                        var attr=File.GetAttributes(path);
                        if((attr&(FileAttributes.Hidden|FileAttributes.System))!=0)continue;
                        bool dir=(attr&FileAttributes.Directory)!=0;
                        if(!programs||(!dir&&new[]{".lnk",".exe",".appref-ms"}.Contains(Path.GetExtension(path).ToLowerInvariant())))
                            items.Add(new Entry(path,dir?"目录":programs?"应用":"文件"));
                        if(dir&&(attr&FileAttributes.ReparsePoint)==0&&depth>0)
                            Scan(items,path,programs,depth-1,cap);
                    }catch{}
                }
            }catch{}
        }
        internal static List<Entry> Index(){
            var results=new List<Entry>();
            foreach(var root in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms})
                Scan(results,Environment.GetFolderPath(root),true,6,results.Count+3500);
            foreach(var path in new[]{Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.Recent)})
                Scan(results,path,false,0,results.Count+1800);
            return results.GroupBy(v=>v.path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToList();
        }
        async void RefreshIndex(){
            if(shelf||indexing)return;indexing=true;
            try{var next=await Task.Run(()=>Index());if(IsDisposed)return;index=next;}
            catch{}finally{indexing=false;}
            if(!IsDisposed)Filter();
        }
        void Filter(){
            string q=search.Text.Trim();var tokens=q.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            var pinned=paths.Select(p=>new Entry(p,shelf?"中转":"固定"));
            var items=pinned.Concat(actions).Concat(index.Where(i=>!paths.Contains(i.path,StringComparer.OrdinalIgnoreCase)));
            if(!shelf&&q.Length>=3&&q[1]==':'&&q[2]=='\\'&&q.IndexOfAny(Path.GetInvalidPathChars())<0)
                items=new[]{new Entry(q,"路径")}.Concat(items);
            var matched=items.Where(i=>tokens.All(t=>(i.name+" "+i.aliases+" "+i.kind+" "+i.path).IndexOf(t,StringComparison.OrdinalIgnoreCase)>=0));
            if(q.Length>0)matched=matched.OrderByDescending(i=>i.name.Equals(q,StringComparison.OrdinalIgnoreCase)?3:i.name.StartsWith(q,StringComparison.OrdinalIgnoreCase)?2:i.name.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0?1:0);
            rows.BeginUpdate();rows.Items.Clear();
            rows.Items.AddRange(matched.Take(shelf?500:100).Cast<object>().ToArray());if(rows.Items.Count>0)rows.SelectedIndex=0;rows.EndUpdate();
            hint.Text=shelf?"拖入或 Ctrl+V 暂存文件，选中后拖出副本。Delete 只移除引用。\n粘贴的位图保存在本地「中转图片」目录，清空后仍会保留。":
                (indexing?"正在更新本地索引…   ":"")+"搜索应用、桌面、文档、下载或最近文件，也可输入绝对路径。\n拖入项目可固定。↑ ↓ 选择，Enter 打开，Esc 收起。";
            if(shelf)rows.Controls[0].Visible=paths.Count==0;
            if(rows.Items.Count==0&&q.Length>0)hint.Text="没有匹配项。可添加常用文件或文件夹。";
        }
        void Draw(object sender,DrawItemEventArgs e){
            if(e.Index<0||e.Index>=rows.Items.Count)return;
            var item=(Entry)rows.Items[e.Index];bool picked=(e.State&DrawItemState.Selected)!=0;
            var b=e.Bounds;var g=e.Graphics;
            if(picked)using(var br=new SolidBrush(Color.FromArgb(32,58,61)))g.FillRectangle(br,b);
            var flags=TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g,item.kind,small,new Rectangle(U(14),b.Y,U(40),b.Height),mint,flags);
            TextRenderer.DrawText(g,item.name,normal,new Rectangle(U(58),b.Y+U(3),b.Width-U(76),U(25)),ink,flags);
            TextRenderer.DrawText(g,item.path??item.aliases,small,new Rectangle(U(58),b.Y+U(28),b.Width-U(76),U(20)),muted,flags);
        }
        void Persist(){KitStorage.Write(file,paths);search.Clear();Filter();}
        internal void Add(IEnumerable<string> input){
            foreach(var p in input.Where(s=>!String.IsNullOrWhiteSpace(s)&&Path.IsPathRooted(s))){
                if(paths.Count>=500&&!paths.Contains(p,StringComparer.OrdinalIgnoreCase)){Persist();throw new IOException("已达到 500 项，请先移除部分引用。");}
                paths.RemoveAll(s=>String.Equals(s,p,StringComparison.OrdinalIgnoreCase));paths.Insert(0,p);
            }
            Persist();
        }
        string[] Selected(){return rows.SelectedItems.Cast<Entry>().Where(i=>i.path!=null).Select(i=>i.path).ToArray();}
        string[] CurrentFiles(){return Selected().Where(p=>File.Exists(p)||Directory.Exists(p)).ToArray();}
        void Remove(){foreach(var s in Selected())paths.Remove(s);Persist();}
        void Copy(){
            var files=CurrentFiles();if(files.Length==0)return;
            var group=new System.Collections.Specialized.StringCollection();group.AddRange(files);Clipboard.SetFileDropList(group);hint.Text="已复制 "+files.Length+" 项。";
        }
        void Paste(){
            if(Clipboard.ContainsFileDropList()){Add(Clipboard.GetFileDropList().Cast<string>());return;}
            if(shelf&&Clipboard.ContainsImage()){
                using(var img=Clipboard.GetImage()){
                    if(img==null)return;
                    string folder=Directory.CreateDirectory(Path.Combine(App.Root,"中转图片")).FullName;
                    string f=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".png");
                    using(var stream=new FileStream(f,FileMode.CreateNew))img.Save(stream,ImageFormat.Png);
                    Add(new[]{f});
                }
            }
        }
        static void Start(string path){
            if(String.IsNullOrEmpty(path)||(!File.Exists(path)&&!Directory.Exists(path)))throw new IOException("找不到原文件，可能已移动。");
            Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
        }
        void OpenSelected(){
            var item=rows.SelectedItem as Entry;if(item==null)return;
            if(item.run!=null){Hide();item.run();return;}
            Start(item.path);if(!shelf)Hide();
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key){
            if(key==Keys.Escape){Hide();return true;}
            if(key==Keys.Enter){Guard(OpenSelected);return true;}
            if(key==(Keys.Control|Keys.V)&&shelf){Guard(Paste);return true;}
            if(rows.Focused&&key==(Keys.Control|Keys.C)){Guard(Copy);return true;}
            if(rows.Focused&&key==(Keys.Control|Keys.A)&&shelf){for(int i=0;i<rows.Items.Count;i++)rows.SetSelected(i,true);return true;}
            if(rows.Focused&&key==Keys.Delete){Guard(Remove);return true;}
            if(search.Focused&&(key==Keys.Down||key==Keys.Up)&&rows.Items.Count>0){
                int i=rows.SelectedIndex;rows.ClearSelected();rows.SelectedIndex=(i+(key==Keys.Down?1:-1)+rows.Items.Count)%rows.Items.Count;return true;
            }
            return base.ProcessCmdKey(ref m,key);
        }
    }
}
