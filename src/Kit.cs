using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace OrbitDesk {
    static class KitStorage {
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=16777216};}
        internal static T Read<T>(string path) where T:class,new(){
            if(File.Exists(path)){
                try{return Json().Deserialize<T>(File.ReadAllText(path))??new T();}
                catch{try{File.Copy(path,path+"."+DateTime.UtcNow.Ticks+".invalid");}catch{}}
            }
            return new T();
        }
        internal static void Write(string path,object obj){
            string temp=path+".tmp";File.WriteAllText(temp,Json().Serialize(obj));
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }
    }
    public sealed partial class FenceManager {
        internal bool EmptyPoint(Point p){return desktopIcons.IsVacatedCell(p)||Native.BlankDesktop(p);}
        internal void CheckConcealment(){desktopIcons.Refresh();}
        internal void QuietDesktop(bool value){
#if !QA
            desktopIcons.Conceal(value);
#endif
            SuspendPanels(value);
        }
    }
    // A message-only window keeps global shortcuts registered across manager handle recreation.
    sealed class KitInput:NativeWindow,IDisposable {
        [StructLayout(LayoutKind.Sequential)] struct Device{public ushort page,usage; public uint flags;public IntPtr target;}
        [DllImport("user32.dll")]static extern bool RegisterRawInputDevices(Device[] d,uint n,int size);
        [DllImport("user32.dll")]static extern uint GetRawInputData(IntPtr data,uint type,IntPtr buf,ref uint bytes,uint header);
        [DllImport("user32.dll")]static extern int GetMessageTime();
        internal Action<int> command;internal Action doubleClick;internal Func<Point,bool> empty;
        int last;Point pos;bool armed,pressed,raw;
        readonly IntPtr buffer=Marshal.AllocHGlobal(128);
        internal KitInput(){CreateHandle(new CreateParams{Parent=(IntPtr)(-3),Caption="OrbitDesk.LocalTools"});}
        internal bool Listen(bool enable){
            if(enable==raw)return true;
            var d=new Device{page=1,usage=2,flags=enable?0x100u:1u,target=enable?Handle:IntPtr.Zero};
            if(!RegisterRawInputDevices(new[]{d},1,Marshal.SizeOf(typeof(Device))))return false;
            raw=enable;armed=false;pressed=false;return true;
        }
        void Mouse(IntPtr input){
            if(!raw)return;
            uint n=128,head=(uint)(8+2*IntPtr.Size);
            uint bytes=GetRawInputData(input,0x10000003,buffer,ref n,head);
            if(bytes>128||bytes<head+8||Marshal.ReadInt32(buffer)!=0)return;
            int action=Marshal.ReadInt16(buffer,(int)head+4);
            if((action&3)==0){if((action&0x3fc)!=0)armed=false;return;}
            if((action&1)!=0){
                int when=GetMessageTime();Point at=Cursor.Position;Size d=SystemInformation.DoubleClickSize;
                bool stay=Math.Abs(pos.X-at.X)<=d.Width/2&&Math.Abs(pos.Y-at.Y)<=d.Height/2;
                bool twice=armed&&stay&&unchecked((uint)(when-last))<=SystemInformation.DoubleClickTime;
                armed=false;pressed=false;
                if(Control.ModifierKeys!=Keys.None||empty==null||!empty(at))return;
                if(twice){doubleClick();return;}
                last=when;pos=at;pressed=true;
            }
            if((action&2)!=0&&pressed){
                Point at=Cursor.Position;pressed=false;
                armed=Math.Abs(pos.X-at.X)<=SystemInformation.DragSize.Width/2&&Math.Abs(pos.Y-at.Y)<=SystemInformation.DragSize.Height/2;
            }
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x312&&command!=null)command(m.WParam.ToInt32());
            if(m.Msg==255)try{Mouse(m.LParam);}catch{armed=pressed=false;}
            base.WndProc(ref m);
        }
        public void Dispose(){Listen(false);DestroyHandle();Marshal.FreeHGlobal(buffer);}
    }
    sealed partial class Desk {
        sealed class Binding {
            internal string name,label;internal uint mod,key;
            internal Binding(string n,string l,uint m,uint k){name=n;label=l;mod=m|0x4000;key=k;}
        }
        readonly Binding[] bindings={
            new Binding("launch","Alt + Space",1,0x20),new Binding("clipboard","Ctrl + Alt + V",3,86),
            new Binding("shelf","Ctrl + Alt + B",3,66),new Binding("shot","Ctrl + Alt + S",3,83),
            new Binding("pin","Ctrl + Alt + P",3,80)
        };
        readonly string optionsFile=Path.Combine(App.Root,"tools.json");
        Dictionary<string,bool> options;
        readonly HashSet<string> registered=new HashSet<string>();
        Workspace spaces;QuickPanel launcher,bin;
        KitInput inputWindow;
        bool quietDesktop,focusActive,focusOwnsHide,kitReady;
        bool EnabledOption(string name){bool value;return !options.TryGetValue(name,out value)||value;}
        void UpdateBindings(){
#if !QA
            for(int i=0;i<bindings.Length;i++){
                var b=bindings[i];int id=2100+i;
                if(!EnabledOption(b.name)){
                    if(registered.Remove(b.name))UnregisterHotKey(inputWindow.Handle,id);
                }else if(!registered.Contains(b.name)&&RegisterHotKey(inputWindow.Handle,id,b.mod,b.key))registered.Add(b.name);
            }
            bool enabled=EnabledOption("double");
            if(inputWindow.Listen(enabled)&&enabled)registered.Add("double");else registered.Remove("double");
#endif
        }
        void InitKit(){
            if(kitReady)return;
            options=KitStorage.Read<Dictionary<string,bool>>(optionsFile);
            spaces=new Workspace();
            inputWindow=new KitInput{command=i=>KitKey(i),empty=p=>!closed&&fences.EmptyPoint(p),
                doubleClick=()=>{if(!closed&&ready)BeginInvoke((Action)(()=>RunKit("quiet")));}};
            InitClipboardTool();kitReady=true;
            UpdateBindings();
        }
        void CloseKit(){
            if(!kitReady)return;kitReady=false;
            for(int i=0;i<bindings.Length;i++)if(registered.Contains(bindings[i].name))UnregisterHotKey(inputWindow.Handle,2100+i);
            inputWindow.Dispose();spaces.Dispose();
            if(launcher!=null)launcher.Dispose();if(bin!=null)bin.Dispose();
            DisposeClipboardTool();
        }
        void DesktopMode(bool hide){
            if(quietDesktop==hide)return;
            fences.QuietDesktop(hide);
            foreach(var p in panels.Values){p.suspended=hide;p.Bind(p.layout);}
            quietDesktop=hide;Signal("quiet",hide);
        }
        bool KitKey(int id){
            int index=id-2100;
            if(index<0||index>=bindings.Length)return false;
            if(kitReady&&ready&&!closed)RunKit(bindings[index].name);
            return true;
        }
        void AddKitMenu(ContextMenuStrip menu){
            var group=new ToolStripMenuItem("效率工具");
            group.DropDownItems.Add("效率工具与快捷键",null,(s,e)=>Reveal("kit"));
            group.DropDownItems.Add(new ToolStripSeparator());
            var labels=new[]{"快速启动","超级剪贴板","文件中转站","截图与贴图","窗口置顶与透明度"};
            for(int i=0;i<bindings.Length;i++){
                var b=bindings[i];var item=new ToolStripMenuItem(labels[i]);
                item.Click+=(s,e)=>{if(b.name=="pin")Reveal("kit");else BeginInvoke((Action)(()=>RunKit(b.name)));};
                group.DropDownOpening+=(s,e)=>item.ShortcutKeyDisplayString=registered.Contains(b.name)?b.label:"";
                group.DropDownItems.Add(item);
            }
            group.DropDownItems.Add("双屏工作区",null,(s,e)=>Reveal("kit"));
            group.DropDownItems.Add("专注计时",null,(s,e)=>Reveal("home"));
            menu.Items.Add(group);
            var toggle=menu.Items.Add("临时收起桌面",null,(s,e)=>RunKit("quiet"));
            menu.Opening+=(s,e)=>toggle.Text=quietDesktop?"恢复桌面图标与组件":"临时收起桌面";
        }
        List<QuickPanel.Entry> Commands(){
            return new List<QuickPanel.Entry>{
                new QuickPanel.Entry("文件中转站","shelf 暂存文件与图片",()=>RunKit("shelf")),
                new QuickPanel.Entry("截图与贴图","screenshot 截图 标注 OCR",()=>RunKit("shot")),
                new QuickPanel.Entry("超级剪贴板","clipboard 历史 常用文本",()=>RunKit("clipboard")),
                new QuickPanel.Entry("新建待办","task 任务",()=>Reveal("newTask")),
                new QuickPanel.Entry("新建备忘录","note 笔记",()=>Reveal("newNote")),
                new QuickPanel.Entry("专注计时","focus 番茄钟 工作台",()=>Reveal("home")),
                new QuickPanel.Entry("效率工具","双屏工作区 窗口置顶 快捷键",()=>Reveal("kit")),
                new QuickPanel.Entry("切换桌面显隐","隐藏 恢复 图标 桌面组件",()=>RunKit("quiet")),
                new QuickPanel.Entry("壁纸图库","换壁纸 定时 轮换",()=>Reveal("gallery")),
                new QuickPanel.Entry("图标分组","桌面 文件夹 映射",()=>Reveal("groups")),
                new QuickPanel.Entry("桌面组件","日历 系统监控",()=>Reveal("widgets")),
                new QuickPanel.Entry("设置","settings 登录启动",()=>Reveal("settings"))
            };
        }
        void RunKit(string action){
            if(!kitReady||closed)return;
            try{
                switch(action){
                    case "launch":
                        if(launcher==null)launcher=new QuickPanel(false,Commands());
                        if(launcher.Visible&&launcher.ContainsFocus)launcher.Hide();else launcher.OpenPanel();break;
                    case "shelf":
                        if(bin==null)bin=new QuickPanel(true,new List<QuickPanel.Entry>());
                        if(bin.Visible&&bin.ContainsFocus)bin.Hide();else bin.OpenPanel();break;
                    case "clipboard":OpenClipboardTool();break;
                    case "shot":StartScreenshot();break;
                    case "pin":Notify("窗口置顶",spaces.ToggleActive(),"kit");Signal("kitRefresh",null);break;
                    case "quiet":focusOwnsHide=false;DesktopMode(!quietDesktop);break;
                }
            }catch(Exception ex){Notify("效率工具",ex.GetBaseException().Message,"kit");}
        }
        object KitStatus(bool windows=false){
            return new{hidden=quietDesktop,workspace=spaces.Profiles(),windows=windows?spaces.ListWindows():null,
                shortcuts=bindings.Select(b=>new {key=b.name,label=b.label}).Concat(new[]{new{key="double",label="双击桌面空白处"}})
                .Select(b=>new{key=b.key,label=b.label,on=EnabledOption(b.key),active=registered.Contains(b.key)}).ToArray()};
        }
        object KitCommand(string cmd,Dictionary<string,object> a){
            if(!kitReady)return null;
            var key=Arg(a,"key");
            switch(cmd){
                case "list":return KitStatus(a.ContainsKey("windows")&&Convert.ToBoolean(a["windows"]));
                case "toggle":
                    if(key!="double"&&!bindings.Any(b=>b.name==key))throw new IOException("快捷键不存在。");
                    options[key]=!EnabledOption(key);KitStorage.Write(optionsFile,options);UpdateBindings();return KitStatus();
                case "open":
                    if(key=="shot")Hide();
                    if(key!="pin")RunKit(key);return null;
                case "focus":
                    bool enabled=Convert.ToBoolean(a["active"]);
                    if(enabled!=focusActive){
                        focusActive=enabled;
                        if(enabled){focusOwnsHide=!quietDesktop;if(focusOwnsHide)DesktopMode(true);}
                        else if(focusOwnsHide){focusOwnsHide=false;DesktopMode(false);}
                    }
                    return null;
                case "pin":return spaces.Toggle(Workspace.Windows().FirstOrDefault(i=>i.Key==key));
                case "opacity":spaces.Opacity(key,Convert.ToInt32(a["value"]));return null;
                case "capture":spaces.Save(Arg(a,"name"),new HashSet<string>(((System.Collections.IEnumerable)a["selected"]).Cast<string>()));return null;
                case "remove":spaces.Remove(key);return null;
                case "restore":return spaces.Restore(key);
                default:throw new IOException("无法识别的工具操作。");
            }
        }
    }
}
