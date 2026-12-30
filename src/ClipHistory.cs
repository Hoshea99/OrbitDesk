using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace OrbitDesk {
    sealed class ClipEntry : IDisposable {
        internal string Text;
        internal byte[] Png;
        internal DateTime Created = DateTime.Now;
        internal Bitmap Thumb;
        internal Size Dimensions;
        internal bool Pinned;
        internal int Length { get { return Text == null ? Png.Length : Encoding.UTF8.GetByteCount(Text); } }
        internal string Kind {
            get {
                if (Text == null) return "图片";
                string head = Text.Substring(0,Math.Min(1024,Text.Length)).TrimStart();
                return head.Contains("=>") || head.Contains("();") || head.Contains("://") == false &&
                    (head.StartsWith("{") || head.StartsWith("#!") || head.StartsWith("SELECT ",StringComparison.OrdinalIgnoreCase)
                    || head.Contains(" = ") || head.Contains("</") || head.Contains("  ") && head.Contains("\n")
                    || new[]{"sudo ","ssh ","git ","cd ","ls ","curl ","docker ","import ","def ","function ","const ","public ","using "}.Any(t=>head.StartsWith(t)))
                    ? "代码" : "文本";
            }
        }
        internal string Caption { get { return Text == null ? Dimensions.Width+" × "+Dimensions.Height : Text.Substring(0,Math.Min(220,Text.Length)).Replace('\t',' ').Replace('\r',' ').Replace('\n',' ').Trim(); } }
        internal Bitmap BitmapCopy() {
            using(var data = new MemoryStream(Png,false))
            using(var image=Image.FromStream(data))return new Bitmap(image);
        }
        internal static ClipEntry FromImage(Image image,byte[] source=null) {
            if((long)image.Width * image.Height > 20000000) return null;
            if(source==null) {
                using(var stream=new MemoryStream()){
                    image.Save(stream,ImageFormat.Png);
                    if(stream.Length>ClipHistory.MaxImage)return null;
                    source=stream.ToArray();
                }
            }
            if(source.Length>ClipHistory.MaxImage)return null;
            Size size=ClipUI.Fit(image.Size,new Size(120,90));
            var thumb=new Bitmap(size.Width,size.Height);
            using(var g=Graphics.FromImage(thumb)){g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(image,0,0,size.Width,size.Height);}
            return new ClipEntry{Png=source,Thumb=thumb,Dimensions=image.Size};
        }
        internal bool Same(ClipEntry other) {
            return Text!=null ? Text==other.Text : other.Png!=null && Png.Length==other.Png.Length && Png.SequenceEqual(other.Png);
        }
        public void Dispose() { if(Thumb!=null){Thumb.Dispose();Thumb=null;} }
    }

    // The listener is only created on opt-in. Transient history never goes to disk.
    sealed class ClipHistory : IDisposable {
        internal const int MaxImage=12*1024*1024, MaxText=512*1024;
        const int MaxPins=40, PinBytes=24*1024*1024, MaxHistory=80, HistoryBytes=48*1024*1024;
        internal readonly List<ClipEntry> Items=new List<ClipEntry>();
        readonly string pins, flag;
        ClipListener watch;
        internal bool Enabled {get{return watch!=null;}}
        internal event Action Updated;
        internal string Warning;
        bool damaged;
        internal ClipHistory(string root){
            string dir=Path.Combine(root,"Clipboard");
            flag=Path.Combine(dir,"enabled");
            pins=Path.Combine(dir,"pins.bin");
            if(File.Exists(pins)){
                try{LoadPins();}
                catch(Exception){
                    foreach(var entry in Items)entry.Dispose(); Items.Clear();
                    Warning="置顶文件无法读取，已保留原文件。确认清空全部后可重新置顶。"; damaged=true;
                }
            }
#if !QA
            if(File.Exists(flag)) {
                try{watch=new ClipListener(Add);}
                catch(Exception){Warning="剪贴板监听未能启动，请重新开启。";}
            }
#endif
        }
        internal void Enable(bool on) {
            if(on==Enabled)return;
            if(on){
                var created=new ClipListener(Add);
                try{
                    Directory.CreateDirectory(Path.GetDirectoryName(flag));
                    File.WriteAllText(flag,"1"); watch=created;
                }catch{created.Dispose();throw;}
            }else{
                if(File.Exists(flag))File.Delete(flag);
                watch.Dispose();watch=null;
            }
            Changed();
        }
        void Changed(){if(Updated!=null)Updated();}
        internal void Add(ClipEntry entry){
            if(entry==null)return;
            var old=Items.FirstOrDefault(x=>x.Same(entry));
            if(old!=null){
                entry.Dispose();Items.Remove(old);old.Created=DateTime.Now;entry=old;
            }
            Items.Insert(0,entry);
            while(Items.Count(i=>!i.Pinned)>MaxHistory || Items.Where(i=>!i.Pinned).Sum(i=>i.Length)>HistoryBytes){
                var stale=Items.Last(i=>!i.Pinned);Items.Remove(stale);stale.Dispose();
            }
            Changed();
        }
        internal void Snippet(string text){
            if(String.IsNullOrWhiteSpace(text))throw new InvalidOperationException("请先输入常用文本。");
            if(text.Length>MaxText)throw new InvalidOperationException("常用文本最多 512 K 个字符。");
            var entry=Items.FirstOrDefault(x=>x.Text==text)??new ClipEntry{Text=text};
            if(!entry.Pinned)Pin(entry,true);else Add(new ClipEntry{Text=text});
        }
        internal void Pin(ClipEntry entry,bool value){
            if(value==entry.Pinned)return;
            var next=Items.Where(e=>e.Pinned&&e!=entry).ToList();
            if(value)next.Insert(0,entry);
            SavePins(next);
            entry.Pinned=value;
            if(!Items.Contains(entry)) Items.Insert(0,entry);
            if(!value){Items.Remove(entry);Add(entry);}else Changed();
        }
        internal void Remove(ClipEntry entry){
            if(entry.Pinned)SavePins(Items.Where(e=>e.Pinned&&e!=entry).ToList());
            Items.Remove(entry);entry.Dispose();Changed();
        }
        internal void Clear(bool all){
            if(all){if(File.Exists(pins))File.Delete(pins);damaged=false;Warning=null;}
            if(watch!=null)watch.DiscardPending();
            foreach(var e in Items.Where(e=>all||!e.Pinned).ToArray()){Items.Remove(e);e.Dispose();}
            Changed();
        }
        void SavePins(List<ClipEntry> next){
            if(damaged)throw new InvalidOperationException(Warning);
            if(next.Count>MaxPins||next.Sum(e=>e.Length)>PinBytes)throw new InvalidOperationException("置顶最多 40 项、共 24 MB。请先取消部分置顶。");
            if(next.Count==0){if(File.Exists(pins))File.Delete(pins);return;}
            Directory.CreateDirectory(Path.GetDirectoryName(pins));
            byte[] encrypted;
            using(var mem=new MemoryStream())using(var writer=new BinaryWriter(mem)){
                writer.Write(1);writer.Write(next.Count);
                foreach(var e in next){
                    writer.Write(e.Text!=null);writer.Write(e.Created.ToBinary());
                    var data=e.Png??Encoding.UTF8.GetBytes(e.Text);
                    writer.Write(data.Length);writer.Write(data);
                }
                writer.Flush();encrypted=ProtectedData.Protect(mem.ToArray(),null,DataProtectionScope.CurrentUser);
            }
            string temp=pins+".new";
            try{
                File.WriteAllBytes(temp,encrypted);
                if(File.Exists(pins))File.Replace(temp,pins,null);else File.Move(temp,pins);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        void LoadPins(){
            if(new FileInfo(pins).Length>PinBytes+65536)throw new InvalidDataException();
            var bytes=ProtectedData.Unprotect(File.ReadAllBytes(pins),null,DataProtectionScope.CurrentUser);
            using(var mem=new MemoryStream(bytes,false))using(var reader=new BinaryReader(mem)){
                if(reader.ReadInt32()!=1)throw new InvalidDataException();
                int count=reader.ReadInt32();
                if(count<0||count>MaxPins)throw new InvalidDataException();
                for(int i=0;i<count;i++){
                    bool text=reader.ReadBoolean();
                    DateTime stamp=DateTime.FromBinary(reader.ReadInt64());
                    int n=reader.ReadInt32();
                    if(n<=0||n>MaxImage||n>mem.Length-mem.Position)throw new InvalidDataException();
                    byte[] data=reader.ReadBytes(n);
                    ClipEntry entry;
                    if(text)entry=new ClipEntry{Text=Encoding.UTF8.GetString(data)};
                    else using(var stream=new MemoryStream(data,false))using(var image=Image.FromStream(stream))entry=ClipEntry.FromImage(image,data);
                    if(entry==null)throw new InvalidDataException();
                    entry.Created=stamp;entry.Pinned=true; Items.Add(entry);
                }
            }
        }
        public void Dispose(){
            if(watch!=null){watch.Dispose();watch=null;}
            foreach(var entry in Items)entry.Dispose();
            Items.Clear();
        }
    }

    // Read only native Unicode/bitmap/PNG data, never deserialize a clipboard data object.
    sealed class ClipListener : NativeWindow, IDisposable {
        [DllImport("user32.dll",SetLastError=true)]static extern bool AddClipboardFormatListener(IntPtr hWnd);
        [DllImport("user32.dll")]static extern bool RemoveClipboardFormatListener(IntPtr hWnd);
        [DllImport("user32.dll")]static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")]static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")]static extern bool CloseClipboard();
        [DllImport("user32.dll")]static extern IntPtr GetClipboardData(uint format);
        [DllImport("kernel32.dll")]static extern UIntPtr GlobalSize(IntPtr handle);
        [DllImport("kernel32.dll")]static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")]static extern bool GlobalUnlock(IntPtr handle);
        static readonly string[] Excluded={"ExcludeClipboardContentFromMonitorProcessing","Clipboard Viewer Ignore","application/x-kde-passwordManagerHint","org.nspasteboard.ConcealedType","Password","KeePass","1Password"};
        static readonly string[] Permission={"CanIncludeInClipboardHistory","CanUploadToCloudClipboard"};
        const uint UnicodeText=13,BitmapFormat=2;
        readonly Dictionary<string,uint> formats;
        readonly Timer retry=new Timer{Interval=95};
        readonly Action<ClipEntry> accept;
        int attempts,revision;
        bool reading;
        volatile bool stopped;
        internal ClipListener(Action<ClipEntry> accept){
            this.accept=accept;
            formats=Excluded.Concat(Permission).Concat(new[]{"PNG"}).ToDictionary(s=>s,RegisterClipboardFormat);
            if(formats.Values.Any(id=>id==0))throw new InvalidOperationException("Windows 未能注册剪贴板格式。");
            CreateHandle(new CreateParams{Parent=new IntPtr(-3), Caption="OrbitDesk.Clip"});
            if(!AddClipboardFormatListener(Handle)){Dispose();throw new InvalidOperationException("Windows 未能打开剪贴板监听。");}
            retry.Tick+=(s,e)=>Read();
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x031D&&!stopped){attempts=0;retry.Stop();retry.Start();}
            base.WndProc(ref m);
        }
        internal static bool CanRecord(Func<string,bool> present,Func<string,byte[]> readFlag){
            if(Excluded.Any(present))return false;
            foreach(var f in Permission){
                if(!present(f))continue;
                var flag=readFlag(f);
                if(flag==null||flag.Length<4||BitConverter.ToUInt32(flag,0)!=1)return false;
            }
            return true;
        }
        static byte[] GetBytes(uint format,int maxBytes){
            var handle=GetClipboardData(format);
            if(handle==IntPtr.Zero)return null;
            ulong size=GlobalSize(handle).ToUInt64();
            if(size==0||size>(ulong)maxBytes)return null;
            var src=GlobalLock(handle);
            if(src==IntPtr.Zero)return null;
            try{var data=new byte[(int)size];Marshal.Copy(src,data,0,data.Length);return data;}
            finally{GlobalUnlock(handle);}
        }
        internal static ClipEntry UnicodeEntry(byte[] bytes){
            if(bytes==null||bytes.Length<2)return null;
            var text=Encoding.Unicode.GetString(bytes,0,bytes.Length&~1);
            int zero=text.IndexOf('\0');
            if(zero>=0)text=text.Substring(0,zero);
            return String.IsNullOrWhiteSpace(text)||text.Length>ClipHistory.MaxText?null:new ClipEntry{Text=text};
        }
        ClipEntry CaptureEntry(){
            // Delayed rendering (especially remote desktop) and PNG encoding must not block the desktop UI.
            if(stopped)return null;
            if(!OpenClipboard(IntPtr.Zero))throw new ExternalException();
            byte[] png=null;
            Bitmap picture=null;
            try{
                if(!CanRecord(f=>IsClipboardFormatAvailable(formats[f]),f=>GetBytes(formats[f],64)))return null;
                if(IsClipboardFormatAvailable(UnicodeText)){
                    var entry=UnicodeEntry(GetBytes(UnicodeText,ClipHistory.MaxText*2+32));
                    if(entry!=null)return entry;
                }
                if(IsClipboardFormatAvailable(formats["PNG"]))png=GetBytes(formats["PNG"],ClipHistory.MaxImage);
                if(png==null&&IsClipboardFormatAvailable(BitmapFormat)){
                    IntPtr handle=GetClipboardData(BitmapFormat);
                    if(handle!=IntPtr.Zero)picture=Image.FromHbitmap(handle);
                }
            }finally{CloseClipboard();}
            if(png!=null){
                if(png.Length<24||png[0]!=137||png[1]!=80||png[2]!=78||png[3]!=71)return null;
                int w=System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(png,16));
                int h=System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(png,20));
                if(w<=0||h<=0||(long)w*h>20000000)return null;
                using(var stream=new MemoryStream(png,false))using(var img=Image.FromStream(stream))return ClipEntry.FromImage(img,png);
            }
            if(picture==null)return null;
            using(picture)return ClipEntry.FromImage(picture);
        }
        async void Read(){
            if(reading)return;
            retry.Stop();
            if(stopped)return;
            int before=revision;
            reading=true;
            try{
                var entry=await System.Threading.Tasks.Task.Run(()=>CaptureEntry());
                if(entry==null)return;
                if(!stopped&&revision==before)accept(entry);else entry.Dispose();
            }catch(ExternalException){if(++attempts<4&&!stopped&&revision==before)retry.Start();}
            catch(Exception){/* Ignore invalid payloads; never log clipboard content. */}
            finally{reading=false;}
        }
        internal void DiscardPending(){retry.Stop();revision++;}
        public void Dispose(){
            stopped=true;retry.Dispose();
            if(Handle!=IntPtr.Zero){RemoveClipboardFormatListener(Handle);DestroyHandle();}
        }
    }
}
