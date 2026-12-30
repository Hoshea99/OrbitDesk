using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OrbitDesk
{
    public sealed partial class FenceManager
    {
        bool suspended;
        internal Action OpenGroups;

        // A temporary clean desktop must not change saved visibility, active tabs
        // or the set of items owned by Explorer's grouped-icon filter.
        internal void SuspendPanels(bool hide)
        {
            if (disposed || suspended == hide) return;
            suspended = hide;
            if (!started) return;
            if (hide) {
                placement.Stop();
                foreach (var frame in frames.Values) frame.Hide();
            } else Sync();
        }

        Group Container(Group g) { return g.IsTab ? Find(g.parent) : g; }
        List<Group> Tabs(Group host) { return new[]{host}.Concat(groups.Where(g=>g.parent == host.id)).ToList(); }
        static int Limit(int v,int min,int max) { return Math.Max(min,Math.Min(max,v)); }
        static int Number(Dictionary<string,object> args,string key,int min,int max)
        {
            int v;
            if (!Int32.TryParse(Arg(args,key),out v) || v<min || v>max)
                throw new ArgumentException("请输入 "+min+" 到 "+max+" 之间的整数。");
            return v;
        }
        static bool Flag(Dictionary<string,object> args,string key) {
            return String.Equals(Arg(args,key),"true",StringComparison.OrdinalIgnoreCase);
        }

        static void Sanitize(Group g)
        {
            g.background = NormalizeColor(g.background);
            g.opacity=Limit(g.opacity,35,100);
            g.radius=Limit(g.radius,0,28);
            g.days=Limit(g.days,0,3650);
            g.extensions = g.extensions ?? ""; g.contains = g.contains ?? "";
            if(g.Mapped)
            {
                g.folder = AbsolutePath(g.folder);
                g.paths.Clear(); g.collectDocuments=false;
                g.days=0; g.contains=g.extensions="";
            }
        }

        static string Extensions(string value)
        {
            string[] parts=Regex.Split(value.Trim(),@"[\s,，;；、]+");
            var result=new List<string>();
            foreach (var part in parts.Where(t=>t!=""))
            {
                string ext=part.StartsWith("*.")?part.Substring(2):part.TrimStart('.');
                if(!Regex.IsMatch(ext,@"^[\p{L}\p{N}_+\-]{1,30}$"))
                    throw new ArgumentException("扩展名格式有误。多个类型请用空格或逗号分隔，例如 png, jpg。");
                result.Add("."+ext.ToLowerInvariant());
            }
            return String.Join(" ", result.Distinct(PathComparer));
        }

        void Configure(Group target,Dictionary<string,object> args)
        {
            Group host=Container(target);
            if(!target.Mapped)
            {
                if(args.ContainsKey("extensions")) target.extensions=Extensions(Arg(args,"extensions"));
                if(args.ContainsKey("contains")) target.contains=Arg(args,"contains").Trim();
                if(args.ContainsKey("days")) target.days=Number(args,"days",0,3650);
                if(Flag(args,"resetExcluded")) target.excludedDocuments.Clear();
            }
            if(args.ContainsKey("background")) host.background=NormalizeColor(Arg(args,"background"));
            if(args.ContainsKey("opacity")) host.opacity=Number(args,"opacity",35,100);
            if(args.ContainsKey("radius")) host.radius=Number(args,"radius",0,28);
            if(args.ContainsKey("glass")) host.glass=Flag(args,"glass");
            if(args.ContainsKey("hover")) {
                host.hover=Flag(args,"hover");
                if(host.hover)host.compact=false;
            }
        }

        object ExportGroup(Group g)
        {
            var host=Container(g);
            var paths=Contents(g);
            var data = g.Mapped ? paths.Take(48) : paths;
            string status;
            mappedStatus.TryGetValue(g.id,out status);
            return new {g.id,g.parent,g.name,g.color,host.visible,host.active,g.collectDocuments,
                g.extensions,g.contains,g.days,excluded=g.excludedDocuments.Count,
                host.opacity,host.background,host.radius,host.hover,host.glass,
                folder=PathCodec.Display(g.folder??""),status=status??"",count=paths.Count,
                items=data.Select(p=>IconFor(p).Export()).ToArray()};
        }

        // A mapping has no persisted memberships. Neither the recycle operation
        // nor drag-to-restore can resolve these display-only entries as members.
        const int MappingLimit=500;
        readonly Timer mappingTimer = new Timer();
        readonly Dictionary<string,List<string>> mappedItems=new Dictionary<string,List<string>>();
        readonly Dictionary<string,string> mappedStatus=new Dictionary<string,string>();
        readonly HashSet<string> pendingFolders=new HashSet<string>();
        List<string> Contents(Group g)
        {
            List<string> result;
            return g.Mapped && mappedItems.TryGetValue(g.id,out result) ? result : g.paths;
        }

        bool PickMapping(Group host,IWin32Window parent)
        {
            using (var picker = new FolderBrowserDialog { Description="选择映射到新标签的文件夹。只读显示当前层，不移动或删除原文件。",
                ShowNewFolderButton=false })
            {
                if(picker.ShowDialog(parent)!=DialogResult.OK) return false;
                Mount(host,picker.SelectedPath);
                return true;
            }
        }

        void Mount(Group host,string selected)
        {
            string folder=AbsolutePath(selected);
            if(disposed || !groups.Contains(host) || folder==null || !Directory.Exists(folder))
                throw new IOException("所选文件夹不可用。");
            if(DocumentRoots().Contains(folder,PathComparer))
                throw new IOException("请使用「选桌面图标」收纳桌面项目，避免重复显示。");
            var existing=groups.Find(t=>t.Mapped && PathComparer.Equals(t.folder,folder));
            if(existing!=null)throw new IOException("此文件夹已映射到「"+Container(existing).name+"」的「"+existing.name+"」。");
            var tab=new Group { id=Guid.NewGuid().ToString("N"),parent=host.id,folder=folder,
                name=NormalizeName(ItemName(folder)),color=host.color,visible=host.visible };
            Change(delegate { groups.Add(tab); host.active=tab.id; });
        }

        void OpenMapping(Group tab)
        {
            if(!groups.Contains(tab) || !tab.Mapped || !Directory.Exists(tab.folder))
                throw new IOException("映射文件夹暂不可用。");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tab.folder) {UseShellExecute=true});
        }

        void UpdateMappings()
        {
            foreach(string key in mappedItems.Keys.Where(k=>!groups.Any(g=>g.id==k)).ToArray()){
                var abandoned=mappedItems[key];
                mappedItems.Remove(key); mappedStatus.Remove(key);
                foreach(string p in abandoned)Forget(p);
            }
            var list=groups.Where(g=>g.Mapped).ToList();
            if(list.Count==0){mappingTimer.Stop();return;}
            if(!mappingTimer.Enabled){
                mappingTimer.Interval=5000;
                mappingTimer.Tick-=RefreshMappings;
                mappingTimer.Tick+=RefreshMappings;
                mappingTimer.Start();
            }
            foreach(var tab in list.Where(g=>!mappedItems.ContainsKey(g.id)))ReadMapping(tab);
        }
        void RefreshMappings(object sender,EventArgs args)
        {
            foreach(var tab in groups.Where(g=>g.Mapped).ToArray()) ReadMapping(tab);
        }
        async void ReadMapping(Group tab)
        {
            if(disposed || !pendingFolders.Add(tab.id))return;
            try{
                string status="";
                var files=await Task.Run(delegate {
                    try{
                        var items=new DirectoryInfo(tab.folder).EnumerateFileSystemInfos()
                            .Where(f=>(f.Attributes&(FileAttributes.Hidden|FileAttributes.System))==0)
                            .Take(MappingLimit+1).OrderByDescending(f=>f is DirectoryInfo)
                            .ThenBy(f=>f.Name,StringComparer.CurrentCultureIgnoreCase).Select(f=>f.FullName).ToList();
                        if(items.Count>MappingLimit) {
                            status="仅显示前 "+MappingLimit+" 项，打开文件夹可查看全部。";
                            items.RemoveAt(MappingLimit);
                        }
                        return items;
                    }catch(Exception){status="文件夹暂不可用，将自动重试。";return new List<string>();}
                });
                if(disposed || !groups.Contains(tab) || dragGroup!=null || Control.MouseButtons!=MouseButtons.None)return;
                List<string> old;
                if(mappedItems.TryGetValue(tab.id,out old)){
                    if(old.SequenceEqual(files) && mappedStatus[tab.id]==status)return;
                    foreach(var path in old.Except(files,PathComparer))Forget(path);
                }
                mappedItems[tab.id]=files; mappedStatus[tab.id]=status;
                Frame frame;
                if(frames.TryGetValue(Container(tab).id,out frame))frame.MappingChanged(tab);
                if(changed!=null)changed();
            }catch(Exception ex){ System.Diagnostics.Trace.TraceError(ex.ToString()); }
            finally{pendingFolders.Remove(tab.id);}
        }

        // Layouts intentionally store no file memberships. Restoring an old
        // arrangement must not undo moves, restore deleted groups or revive paths.
        internal sealed class Placement
        {
            public string id,active,background,color;
            public int x,y,width,height,opacity,radius;
            public bool visible,compact,locked,glass,hover;
            public Placement() {}
        }
        internal sealed class Layout
        {
            public string id,name,time;
            public List<Placement> positions;
            public Layout(){}
        }
        string LayoutFile {get{return Path.Combine(Path.GetDirectoryName(filename),"fences-layouts.json");}}
        List<Layout> ReadLayouts()
        {
            if(!File.Exists(LayoutFile))return new List<Layout>();
            try {
                var data=json.Deserialize<List<Layout>>(File.ReadAllText(LayoutFile,Encoding.UTF8));
                if(data==null || data.Any(x=>x==null || x.positions==null))throw new InvalidDataException();
                return data;
            }catch(Exception){throw new IOException("布局快照无法读取，原文件已保留。");}
        }
        void StoreLayouts(List<Layout> data)
        {
            string tmp=LayoutFile+".tmp";
            File.WriteAllText(tmp,json.Serialize(data),new UTF8Encoding(false));
            if(File.Exists(LayoutFile))File.Replace(tmp,LayoutFile,LayoutFile+".bak",true);
            else File.Move(tmp,LayoutFile);
        }
        object LayoutList()
        {
            return ReadLayouts().Select(l=>new{l.id,l.name,l.time,count=l.positions.Count,
                matched=l.positions.Count(p=>groups.Any(g=>!g.IsTab && g.id==p.id))}).ToArray();
        }
        bool SaveLayout(string name)
        {
            if(groups.Count==0)throw new InvalidOperationException("请先新建桌面分组。");
            if(String.IsNullOrWhiteSpace(name))throw new ArgumentException("请输入快照名称。");
            var data=ReadLayouts();
            data.Insert(0,new Layout {id=Guid.NewGuid().ToString("N"),name=NormalizeName(name),
                time=DateTime.Now.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture),
                positions=groups.Where(g=>!g.IsTab).Select(g=>new Placement {id=g.id,active=g.active,
                    x=g.x,y=g.y,width=g.width,height=g.height,visible=g.visible,compact=g.compact,
                    locked=g.locked,hover=g.hover,background=g.background,glass=g.glass,opacity=g.opacity,
                    color=g.color,radius=g.radius}).ToList()});
            StoreLayouts(data);
            return true;
        }
        bool DeleteLayout(string id)
        {
            var data=ReadLayouts();
            if(data.RemoveAll(s=>s.id==id)>0)StoreLayouts(data);
            return true;
        }
        int ApplyLayout(string id)
        {
            var layout=ReadLayouts().Find(s=>s.id==id);
            if(layout==null)throw new IOException("快照不存在。");
            int count=0;
            Change(delegate {
                foreach(var p in layout.positions){
                    var g=groups.Find(t=>!t.IsTab && t.id==p.id);
                    if(g==null)continue;
                    g.active=p.active;g.x=p.x;g.y=p.y;g.width=p.width;g.height=p.height;
                    g.visible=p.visible;g.compact=p.compact;g.locked=p.locked;g.hover=p.hover;
                    g.glass=p.glass;g.opacity=Limit(p.opacity,35,100);g.radius=Limit(p.radius,0,28);
                    g.background=NormalizeColor(p.background);g.color=NormalizeColor(p.color);
                    count++;
                }
            });
            return count;
        }

        // The frosted surface is rendered from the current wallpaper only.
        // This keeps application windows and desktop file names out of the blur.
        [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]class BackgroundSource{}
        [StructLayout(LayoutKind.Sequential)]struct MonitorArea{public int left,top,right,bottom;}
        [ComImport,Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IBackground
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)]string monitor,[MarshalAs(UnmanagedType.LPWStr)]string path);
            [PreserveSig]int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)]string monitor,[MarshalAs(UnmanagedType.LPWStr)]out string path);
            void GetMonitorDevicePathAt(uint i,[MarshalAs(UnmanagedType.LPWStr)]out string monitor);
            void GetMonitorDevicePathCount(out uint count);
            [PreserveSig]int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)]string monitor,out MonitorArea rc);
            void SetBackgroundColor(uint color);void GetBackgroundColor(out uint color);
            void SetPosition(int pos);void GetPosition(out int pos);
        }
        sealed class Backdrop : IDisposable
        {
            public Rectangle area; public Bitmap surface; public string key;
            public void Dispose(){if(surface!=null)surface.Dispose();}
            public static Backdrop Read(string old)
            {
                var all=SystemInformation.VirtualScreen;
                var source=(IBackground)new BackgroundSource();
                var images=new Dictionary<Rectangle,string>();
                int fit;
                try{
                    uint count; source.GetMonitorDevicePathCount(out count);source.GetPosition(out fit);
                    for(uint i=0;i<count;i++){
                        string id,path;MonitorArea rc;
                        source.GetMonitorDevicePathAt(i,out id);
                        if(source.GetMonitorRECT(id,out rc)!=0 || source.GetWallpaper(id,out path)!=0 || String.IsNullOrEmpty(path))continue;
                        var rect=Rectangle.FromLTRB(rc.left,rc.top,rc.right,rc.bottom);
                        if(rect.Width<1 || rect.Height<1)continue;
                        images[fit==5?all:rect]=path;
                    }
                }finally{Marshal.FinalReleaseComObject(source);}
                string key=all.ToString()+fit+String.Join("|",images.Select(p=>p.Key+p.Value+File.GetLastWriteTimeUtc(p.Value).Ticks));
                if(key==old)return null;
                var result=new Backdrop{ area=all, key=key, surface=new Bitmap(Math.Max(1,all.Width/24),Math.Max(1,all.Height/24)) };
                try{
                    using(var dc=Graphics.FromImage(result.surface)){
                        dc.Clear(Color.FromArgb(26,32,48));
                        dc.InterpolationMode=InterpolationMode.HighQualityBilinear;
                        dc.ScaleTransform((float)result.surface.Width/all.Width,(float)result.surface.Height/all.Height);
                        dc.TranslateTransform(-all.Left,-all.Top);
                        foreach(var pair in images){
                            var rc=pair.Key;
                            dc.SetClip(rc);
                            try{
                                using(var input=new FileStream(pair.Value,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                                using(var img=Image.FromStream(input,false,false)){
                                    if(fit==2){dc.DrawImage(img,rc);continue;}
                                    if(fit==1){using(var tile=new TextureBrush(img))dc.FillRectangle(tile,rc);continue;}
                                    float x=(float)rc.Width/img.Width, y=(float)rc.Height/img.Height;
                                    float ratio=fit==0?1:fit==3?Math.Min(x,y):Math.Max(x,y);
                                    float w=img.Width*ratio,h=img.Height*ratio;
                                    dc.DrawImage(img,rc.X+(rc.Width-w)/2,rc.Y+(rc.Height-h)/2,w,h);
                                }
                            }catch(Exception){/* A solid tint still provides legibility. */}
                        }
                    }
                    return result;
                }catch{result.Dispose();throw;}
            }
        }
        Backdrop frost;
        bool readingFrost;
        DateTime nextFrost;
        async void RefreshFrost()
        {
            if(readingFrost || DateTime.UtcNow<nextFrost || !groups.Any(g=>!g.IsTab && g.visible && g.glass))return;
            nextFrost=DateTime.UtcNow.AddSeconds(8);readingFrost=true;
            try{
                string prior=frost==null?"":frost.key;
                var result=await Task.Run(()=>Backdrop.Read(prior));
                if(result==null)return;
                if(disposed){result.Dispose();return;}
                if(frost!=null)frost.Dispose();
                frost=result;
                foreach(var frame in frames.Values)frame.Invalidate();
            }catch(Exception ex){System.Diagnostics.Trace.TraceError(ex.ToString());}
            finally{readingFrost=false;}
        }

        sealed partial class Frame
        {
            Group host;
            List<Group> tabs=new List<Group>();
            List<string> Paths {get{return owner.Contents(group);}}
            const int TabBase=-100,TabMenu=-12;
            int TitleHeight {get{return D(44);}}
            int StripHeight {get{return tabs.Count>1 && !Folded ? D(33):0;}}
            bool expanded;
            DateTime leftAt;
            bool Folded {get{return host!=null && (host.hover?!expanded:host.compact);}}
            int Slots {get{return Math.Max(1,(Width-D(52))/D(76));}}
            int ShownTabs {get{return Math.Min(tabs.Count,Slots);}}
            int TabStart {get{return Clamp(tabs.IndexOf(group)-Slots/2,0,Math.Max(0,tabs.Count-Slots));}}
            Rectangle TabRect(int index){
                if(index==TabMenu)return new Rectangle(Width-D(40),TitleHeight,D(30),D(26));
                int w=(Width-D(54))/Math.Max(1,ShownTabs);
                return new Rectangle(D(10)+(index-TabStart)*w,TitleHeight,w-D(4),D(26));
            }
            int TabHit(Point p)
            {
                if(TabRect(TabMenu).Contains(p))return TabMenu;
                for(int i=TabStart;i<TabStart+ShownTabs;i++)if(TabRect(i).Contains(p))return TabBase-i;
                return None;
            }
            void DrawTabs(Graphics g)
            {
                if(StripHeight==0)return;
                for(int i=TabStart;i<TabStart+ShownTabs;i++){
                    var tab=tabs[i];var rc=TabRect(i);
                    bool selected=group==tab;
                    if(selected || hover==TabBase-i)Fill(g,rc,7,selected?Color.FromArgb(39,accent):Color.FromArgb(18,Color.White));
                    Label(g,tab.name,labelFont,selected?Fore:Secondary,Rectangle.Inflate(rc,-D(5),0),true);
                }
                Label(g,"⌄",titleFont,hover==TabMenu?Fore:Secondary,TabRect(TabMenu),true);
            }

            void SelectTab(Group tab){
                if(!owner.groups.Contains(tab) || owner.Container(tab)!=host)return;
                owner.Change(()=>host.active=tab.id);
            }
            ToolStripMenuItem Submenu(ToolStripItemCollection items,string name)
            {
                var item=Option(items,name,delegate{});
                item.DropDown.BackColor=BackColor;
                item.DropDown.Renderer=menu.Renderer;
                ((ToolStripDropDownMenu)item.DropDown).ShowImageMargin=false;
                return item;
            }
            void FillTabs(ToolStripItemCollection items)
            {
                foreach(var tab in tabs){
                    var target=tab;
                    Option(items,(target==group?"✓  ":"     ")+target.name.Replace("&","&&")+(target.Mapped?"   ·   只读":""),
                        ()=>SelectTab(target)).ForeColor=target==group?accent:Fore;
                }
                items.Add(new ToolStripSeparator());
                Option(items,"新建标签…",()=>EditGroup(true,true));
                Option(items,"映射文件夹到新标签…",()=>owner.PickMapping(host,this));
                if(group.IsTab){
                    var current=group;
                    Option(items,current.Mapped?"取消映射…":"移除此标签…",delegate {
                        if(MessageBox.Show(this,"移除「"+current.name+"」标签？文件和文件夹都会保留。",
                            "移除标签",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                            owner.Handle("fences.delete",new Dictionary<string,object>{{"id",current.id}});
                    });
                }
            }
            void ShowTabMenu()
            {
                if(menu!=null)menu.Dispose();
                menu=new ContextMenuStrip {ShowImageMargin=false,BackColor=BackColor,Renderer=new ToolStripProfessionalRenderer(new MenuColors())};
                FillTabs(menu.Items);
                menu.Show(this,new Point(Width-D(38),Header-D(6)));
            }
            public void MappingChanged(Group tab){
                if(group!=tab)return;
                scroll=Clamp(scroll,0,MaxScroll);
                Hover(None);Invalidate();
            }
            void StyleRegion(){
                if(host==null || Width<2 || Height<2)return;
                if(host.radius==0)Region=null;
                else using(var path=Rounded(ClientRectangle,D(host.radius)))Region=new Region(path);
            }
            void DrawFrost(Graphics g)
            {
                var paper=owner.frost;
                if(!host.glass || paper==null || paper.surface==null || paper.area.IsEmpty)return;
                var area=paper.area;
                area.Offset(-Left,-Top);
                var before=g.InterpolationMode;
                g.InterpolationMode=InterpolationMode.Bilinear;
                g.DrawImage(paper.surface,area);
                g.InterpolationMode=before;
                using(var shade=new SolidBrush(Color.FromArgb(82+(host.opacity-35)*2,BackColor)))g.FillRectangle(shade,ClientRectangle);
            }
            protected override void OnLocationChanged(EventArgs e){
                base.OnLocationChanged(e);
                if(host!=null && host.glass)Invalidate();
            }
            void ExpandOnEnter(){
                if(host==null || !host.hover || expanded || owner.suspended || !Visible)return;
                expanded=true;
                Bounds=Constrain(new Rectangle(host.x,host.y,host.width,host.height));
                Invalidate();
            }
            protected override void OnMouseEnter(EventArgs e){
                base.OnMouseEnter(e);
                ExpandOnEnter();
            }
            void CollapseOnLeave(){
                if(!host.hover || !expanded)return;
                if(Bounds.Contains(Cursor.Position) || dragging || drop || (menu!=null && menu.Visible) || pressed!=None){
                    leftAt=DateTime.MinValue;return;
                }
                if(leftAt==DateTime.MinValue){leftAt=DateTime.UtcNow;return;}
                if((DateTime.UtcNow-leftAt).TotalMilliseconds<350)return;
                expanded=false;leftAt=DateTime.MinValue;
                Bounds=Constrain(new Rectangle(host.x,host.y,host.width,host.height));Invalidate();
            }
        }
    }
}

