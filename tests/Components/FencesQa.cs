using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace OrbitDesk {
    static class App {
        public static string Root=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"qa-fence-"+Guid.NewGuid().ToString("N"))).FullName, Library=Root;
    }
    sealed class Desk {
        public static string TestDocuments=App.Root;
        [STAThread]
        public static void Main(){
            Application.EnableVisualStyles();
            var ctx=new ApplicationContext();
            EventHandler start=null;
            start=async (sender,e)=>{
                Application.Idle-=start;
                try{using(var mgr=new FenceManager(App.Root,null){OpenGroups=delegate{},OpenManager=delegate{},ExitApplication=delegate{}}) await mgr.Test();}
                catch(Exception ex){Console.WriteLine(ex);Environment.ExitCode=1;}
                finally{ctx.ExitThread();}
            };
            Application.Idle+=start;Application.Run(ctx);
        }
    }
    public sealed partial class FenceManager {
        static void Assert(bool condition,string name){
            Console.WriteLine((condition?"OK ":"FAIL ")+name);
            if(!condition)throw new Exception(name);
        }
        static Dictionary<string,object> Param(params object[] data){
            var r=new Dictionary<string,object>();
            for(int i=0;i<data.Length;i+=2)r[(string)data[i]]=data[i+1];
            return r;
        }
        internal async Task Test(){
            string desk=Directory.CreateDirectory(Path.Combine(App.Root,"testDesktop")).FullName;
            string docs=Directory.CreateDirectory(Path.Combine(App.Root,"testPublic")).FullName;
            string mapped=Directory.CreateDirectory(Path.Combine(App.Root,"downloads")).FullName;
            string pdf=Path.Combine(docs,"dept.PDF");
            string png=Path.Combine(desk,"img-1.PNG");
            string old=Path.Combine(desk,"img-old.png");
            string other=Path.Combine(desk,"random.png");
            string item=Path.Combine(mapped,"read.pdf");
            foreach(string p in new[]{pdf,png,old,other,item})File.WriteAllText(p,"test");
            File.SetCreationTimeUtc(old,DateTime.UtcNow.AddDays(-3));
            SuspendPanels(true);
            Start();
            Handle("fences.create",Param("name","Documents","collectDocuments",true));
            Group root=groups.First();
            Handle("fences.newTab",Param("name","Shots","id",root.id,"extensions","*.png, jpg","contains","IMG-","days",1));
            Group custom=groups.Last();
            Assert(root.active==custom.id && custom.extensions==".png .jpg","custom tab selected");
            Mount(root,mapped);
            var map=groups.Last();
            await Task.Delay(1600);
            Assert(root.paths.SequenceEqual(new[]{pdf}) && custom.paths.SequenceEqual(new[]{png}),"specific rules and standard documents");
            Assert(map.paths.Count==0 && Contents(map).SequenceEqual(new[]{item}),"folder entries not members");
            Assert(!File.ReadAllText(filename).Contains("read.pdf"),"folder paths never stored individually");
            bool denied=false;
            try{Add(map,new[]{other});}catch(InvalidOperationException){ denied=true; }
            Assert(denied,"cannot add to folder");
            bool recycle=false;
            try{RecycleMember(map.id,item,t=>{recycle=true;return false;});}catch(IOException){}
            Assert(!recycle && File.ReadAllText(item)=="test","no recycle on read-only mapping");
            var frm=frames[root.id];
            Assert(!frm.Visible && frames.Count==1,"suspended and one frame");
            var args=Param("id",root.id,"opacity",72,"radius",12,"glass",true,"background","#143444","hover",true);
            Handle("fences.edit",args);
            SaveLayout("A"); var snapshot=ReadLayouts().First();
            Handle("fences.edit",Param("id",root.id,"opacity",90,"hover",false));
            Handle("fences.selectTab",Param("id",custom.id));
            Handle("fences.remove",Param("id",custom.id,"path",png));
            File.WriteAllText(Path.Combine(mapped,"second.txt"),"a");
            RefreshMappings(null,EventArgs.Empty);
            int count=ApplyLayout(snapshot.id);
            Assert(count==1 && root.opacity==72 && root.hover && root.active==map.id && custom.paths.Count==0,"snapshot restores appearance and tab without old paths");
            var prev=File.ReadAllBytes(filename);
            SuspendPanels(false);
            Assert(frm.Visible && frm.Height<100,"hover folded");
            SuspendPanels(true);
            Assert(!frm.Visible && File.ReadAllBytes(filename).SequenceEqual(prev),"suspension preserves settings");
            await Task.Delay(2700);
            Assert(Contents(map).Count==2,"mapping refresh");
            Assert(custom.paths.Count==0 && custom.excludedDocuments.Contains(png),"manual restores remain excluded");
            Assert(frost!=null,"backdrop loaded");
            Assert(((object[])Handle("fences.list",null)).Length==3,"export groups and tabs");
            Handle("fences.edit",Param("id",root.id,"hover",false));
            SuspendPanels(false);
            SuspendPanels(true);
            var options=frm.BuildOptions(0);
            Assert(options.Items.Cast<ToolStripItem>().Any(i=>i.Text=="打开映射文件夹") && !options.Items.Cast<ToolStripItem>().Any(i=>i.Text.Contains("回收站")),"read-only menu");
            using(var shot=new Bitmap(frm.Width,frm.Height)){
                frm.DrawToBitmap(shot,frm.ClientRectangle);
                shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"FencesPreview.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            var header=frm.BuildOptions(-1);
            Assert(header.Items.Cast<ToolStripItem>().Any(i=>i.Text=="标签与映射"),"native tab menu");
            Handle("fences.selectTab",Param("id",root.id));
            var normal=frm.BuildOptions(0);
            Assert(normal.Items.Cast<ToolStripItem>().Any(i=>i.Text.Contains("回收站")),"standard menu");
            Handle("fences.delete",Param("id",root.id));
            Assert(groups.Count==0 && File.Exists(item) && File.Exists(png),"delete tree safely");
        }
    }
}
