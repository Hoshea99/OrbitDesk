using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Web.WebView2.Core;
namespace OrbitDesk{
 public sealed partial class FenceManager{
    internal ContextMenuStrip TestTitleMenu(string id){return frames[id].BuildOptions(-1);}
 }
 sealed partial class Desk{
    internal static readonly string TestDocuments = Path.Combine(App.Root, Guid.NewGuid().ToString("N"));
    List<FenceManager.Group> ReadGroups(){
        return Json().Deserialize<List<FenceManager.Group>>(File.ReadAllText(Path.Combine(App.Root,"fences.json")))
            .Select(g=>g.MapPaths(PathCodec.Decode)).ToList();
    }
    async Task CheckCollection(){
        string desktop=Directory.CreateDirectory(Path.Combine(TestDocuments,"testDesktop")).FullName;
        string common=Directory.CreateDirectory(Path.Combine(TestDocuments,"testPublic")).FullName;
        string folder=Directory.CreateDirectory(Path.Combine(desktop,"folder.pdf")).FullName;
        foreach(string name in new[]{"a.PDF","表格.csv","~$word.docx","program.h","sample.html",".draft.md","hidden.xlsx","manual.txt"})
            File.WriteAllText(Path.Combine(desktop,name),"test");
        File.SetAttributes(Path.Combine(desktop,"hidden.xlsx"),FileAttributes.Hidden);
        File.WriteAllText(Path.Combine(folder,"sub.txt"),"test");
        string manual=Path.Combine(desktop,"manual.txt"), pdf=Path.Combine(desktop,"a.PDF"), csv=Path.Combine(desktop,"表格.csv");
        string md=Path.Combine(common,"public.md"), docx=Path.Combine(desktop,"new.docx");
        string special=Path.Combine(desktop,"unpaired\ud98b-\ud83d\udcdd.csv");
        File.WriteAllText(md,"test");
        var a=new Dictionary<string,object>{{"name","手动"}};
        fences.Handle("fences.create",a);
        a["id"]=ReadGroups().Single().id;
        a["paths"]=new[]{manual};
        fences.Handle("fences.add",a);
        await Check("go('groups')");
        CheckDesktop(await WaitData("document.querySelectorAll('.g-card').length===1"),"groups manager");
        await Check("document.querySelector('#makeGroup').click()");
        await Check("document.querySelector('#gCollect').click()");
        CheckDesktop(await WaitData("document.querySelector('#gName').value==='文档'"),"document group name and switch");
        await Check("document.querySelector('#gSave').click()");
        CheckDesktop(await WaitData("document.querySelector('.g-auto')!==null && document.querySelectorAll('.g-item').length===4"),"collection enabled through manager");
        var group=ReadGroups().Single(g=>g.collectDocuments);
        CheckDesktop(new HashSet<string>(group.paths).SetEquals(new[]{pdf,md,csv}),"two roots, skip manual, temporary, hidden and nested files");
        string before=File.ReadAllText(Path.Combine(App.Root,"fences.json"));
        bool canceled=!fences.RecycleMember(group.id,pdf,t=>false);
        CheckDesktop(canceled&&File.Exists(pdf)&&before==File.ReadAllText(Path.Combine(App.Root,"fences.json")),
            "cancel recycle preserves file and group");
        bool refused=false;
        try { fences.RecycleMember(group.id,manual,t=>{throw new Exception("wrong group reached confirmation");}); }
        catch (IOException) { refused=true; }
        CheckDesktop(refused&&File.Exists(manual),"reject other group before confirmation");
        bool changed=false;
        try {
            fences.RecycleMember(group.id,pdf,t=>{
                File.Move(pdf,pdf+".previous");
                File.WriteAllText(pdf,"replacement");
                return true;
            });
        } catch (IOException) { changed=true; }
        CheckDesktop(changed&&File.ReadAllText(pdf)=="replacement"&&File.ReadAllText(pdf+".previous")=="test"&&
            before==File.ReadAllText(Path.Combine(App.Root,"fences.json")),"refuse replacement at same path during confirmation");
        File.Move(pdf,pdf+".replacement");
        File.Move(pdf+".previous",pdf);
        var b=new Dictionary<string,object>{{"id",group.id},{"path",pdf}};
        fences.Handle("fences.remove",b);
        File.Move(csv,Path.Combine(desktop,"renamed.xlsx"));
        File.WriteAllText(docx,"test");
        File.WriteAllText(special,"test");
        File.Delete(md);
        // A scan is deferred while dragging or while a recycle confirmation
        // is open. Wait for the next committed scan, not a particular tick.
        for (int attempt=0;attempt<55;attempt++) {
            await Task.Delay(200);
            group=ReadGroups().Single(g=>g.collectDocuments);
            if(group.paths.Contains(docx)&&!group.paths.Contains(csv))break;
        }
        CheckDesktop(group.excludedDocuments.Contains(pdf)&&File.ReadAllText(pdf)=="test"&&new HashSet<string>(group.paths)
            .SetEquals(new[]{docx,special,Path.Combine(desktop,"renamed.xlsx")}),"restore retained, new/renamed/deleted documents reconciled");
        CheckDesktop(PathCodec.Encode(special).Contains("|uD98B|") && PathCodec.Encode(special).Contains("\ud83d\udcdd") &&
            File.Exists(group.paths.Single(p=>p==special)),"NTFS filename preserved without rewriting valid surrogate pairs");
        fences.Dispose();
        fences=CreateFenceManager();
        fences.Start();
        File.WriteAllText(md,"test");
        for (int attempt=0;attempt<40;attempt++) {
            await Task.Delay(200);
            group=ReadGroups().Single(g=>g.collectDocuments);
            if(group.paths.Contains(md))break;
        }
        CheckDesktop(!group.paths.Contains(pdf)&&group.paths.Contains(md),"restore exclusion survives restart");
        CheckDesktop(group.paths.Contains(special)&&group.paths.Count==4,"NTFS filename preserved after restart");
        b["path"]=PathCodec.Encode(special);
        fences.Handle("fences.remove",b);
        CheckDesktop(ReadGroups().Single(g=>g.collectDocuments).excludedDocuments.Contains(special),"restore NTFS name by manager token");
        b["paths"]=new[]{pdf};
        fences.Handle("fences.add",b);
        group=ReadGroups().Single(g=>g.collectDocuments);
        CheckDesktop(group.paths.Contains(pdf)&&!group.excludedDocuments.Contains(pdf),"manual re-add");
        a["collectDocuments"]=true;
        fences.Handle("fences.edit",a);
        CheckDesktop(ReadGroups().Single(g=>g.collectDocuments).id==(string)a["id"]&&ReadGroups().Single(g=>g.id==group.id).paths.Count==4,
            "switch collector without taking existing icons");
        a["collectDocuments"]=false;
        fences.Handle("fences.edit",a);
        CheckDesktop(!ReadGroups().Any(g=>g.collectDocuments),"disable collector");
        fences.Handle("fences.delete",b);
        fences.Handle("fences.delete",a);
    }
    void CheckDesktop(bool condition,string test){
        File.AppendAllText(Path.Combine(App.Root,"desktop-tests.log"),(condition?"PASS ":"FAIL ")+test+Environment.NewLine);
        if(!condition)throw new Exception(test);
    }
    async Task<bool> WaitData(string expression){
        for(int i=0;i<40;i++){
            if(await view.CoreWebView2.ExecuteScriptAsync(expression)=="true")return true;
            await Task.Delay(120);
        }
        return false;
    }
    async Task CheckGallery(){
        string[] files=Directory.GetFiles(Path.Combine(App.Library,"Builtin","Dual4K"),"*.jpg");
        CheckDesktop(files.Length==10,"ten bundled panoramas");
        foreach(string file in files) using(var image=Image.FromFile(file)){
            CheckDesktop(image.Width==7680&&image.Height==2160,"dual UHD "+Path.GetFileNameWithoutExtension(file));
        }
        string[] before=Wallpapers.MonitorImages();
        await Check("go('gallery')");
        CheckDesktop(await WaitData("document.querySelectorAll('.ga-panorama').length===10 && !!document.querySelector('.ga-photo:not(.ga-panorama)')"),"panoramas and original gallery");
        await Check("document.querySelector('[data-tab=\"双屏 4K\"]').click()");
        CheckDesktop(await WaitData("document.querySelectorAll('.ga-photo').length===10 && new Set([...document.querySelectorAll('.ga-panorama .ga-cover')].map(b=>b.dataset.preview)).size===10"),"ten unique dual display cards");
        CheckDesktop(await WaitData("[...document.querySelectorAll('.ga-panorama small')].every(s=>s.textContent==='7680 × 2160') && !document.querySelector('.ga-styles').hidden"),"gallery dimensions and filters");
        foreach(string style in new[]{"暗黑极简","赛博朋克","自然风景","太空宇宙","程序员"}){
            await Check("document.querySelector('[data-style=\""+style+"\"]').click()");
            CheckDesktop(await WaitData("document.querySelectorAll('.ga-photo').length===2 && [...document.querySelectorAll('.ga-genre')].every(el=>el.textContent==='"+style+"')"),"two titles for "+style);
        }
        await Check("document.querySelector('[data-style=\"\"]').click()");
        await Check("document.querySelector('.ga-panorama .ga-cover').click()");
        CheckDesktop(await WaitData("document.querySelector('.ga-preview select').value==='span' && !!document.querySelector('.ga-picture.ga-divided')"),"span preview default and seam");
        await Check("document.querySelector('.ga-guide').click()");
        CheckDesktop(await WaitData("!document.querySelector('.ga-picture.ga-divided') && document.querySelector('.ga-discard').hidden"),"seam can be hidden and builtin cannot be removed");
        await Check("document.querySelector('.ga-cross').click()");
        CheckDesktop(before.SequenceEqual(Wallpapers.MonitorImages()),"browsing never applies wallpaper");
    }
    async void RunDesktopTests(){
        try{
            await Task.Delay(1200);
            File.WriteAllText(Path.Combine(App.Root,"desktop-tests.log"),"");
            CheckDesktop(!Visible,"manager is hidden");
            DesktopIconFilter.TestDisplaySwap(CheckDesktop);
            CheckDesktop(panels.Count==5,"five native widgets");
            foreach(var pair in panels){
                var p=pair.Value;
                CheckDesktop(p.Visible&&!p.TopMost&&!p.ShowInTaskbar&&p.IsHandleCreated,pair.Key+" ready "+p.Bounds);
            }
            CheckDesktop(await WaitData("page==='widgets' && document.querySelectorAll('#widgetList .pref').length===5"),"all widget management switches");
            await Check("Object.assign(state,{scratch:'',tasks:[],notes:[]})");
            WidgetInput("quickToday","排查接口超时 #后端 14:00 !3");
            WidgetInput("quickToday","补充单元测试 #前端 16:30 !2");
            WidgetInput("quickToday","整理迭代记录 #文档 !1");
            WidgetInput("quickToday","同步开发环境 #基建");
            CheckDesktop(await WaitData("state.tasks.length===4 && state.tasks[3].priority===3"),"desktop capture and project/priority parser");
            string id=Json().Deserialize<string>(await view.CoreWebView2.ExecuteScriptAsync("state.tasks[0].id"));
            WidgetInput("toggleTask",id);
            CheckDesktop(await WaitData("state.tasks[0].done"),"toggle from desktop");
            WidgetInput("scratch","本地调试\n\npnpm test --watch\n\n记得对照服务端日志。");
            await Task.Delay(1300);
            CheckDesktop(File.Exists(dataFile)&&File.ReadAllText(dataFile).Contains("本地调试"),"desktop note persisted");
            await Task.Delay(800);
            foreach(var pair in panels){
                var p=pair.Value;
                using(var bmp=new Bitmap(p.Width,p.Height)){
                    p.DrawToBitmap(bmp,p.ClientRectangle);
                    bmp.Save(Path.Combine(App.Root,pair.Key+".png"),System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            WidgetInput("keepScratch",null);
            CheckDesktop(await WaitData("state.notes.length===1&&!state.scratch"),"save scratch to note");
            string note=Json().Deserialize<string>(await view.CoreWebView2.ExecuteScriptAsync("state.notes[0].id"));
            WidgetInput("noteBody",new{id=note,body="编辑后的第一行\n第二行"});
            CheckDesktop(await WaitData("state.notes[0].body.includes('第二行')"),"edit existing note");
            await Task.Delay(700);
            CheckDesktop(File.ReadAllText(dataFile).Contains("编辑后的第一行"),"note data on disk");
            var task=panels["tasks"];int previous=task.Height;
            task.Collapse();CheckDesktop(task.Height<previous,"collapse");
            task.Collapse();CheckDesktop(task.Height==previous,"expand");
            ToggleWidgets(false);CheckDesktop(!task.Visible,"hide all");
            ToggleWidgets(true);CheckDesktop(task.Visible,"show all");
            ResetWidgets();CheckDesktop(File.Exists(layoutFile),"layout reset and persistence");
            var args=new System.Collections.Generic.Dictionary<string,object>{{"name","测试分组"},{"color","#54dfbd"}};
            var groups=(object[])fences.Handle("fences.list",null);
            if(groups.Length==0)fences.Handle("fences.create",args);
            var list=(object[])fences.Handle("fences.list",null);var g=list[0];
            args["id"]=g.GetType().GetProperty("id").GetValue(g,null);
            args["paths"]=new[]{App.Root,Path.Combine(App.Root,"Builtin","极光海岸.png")};
            fences.Handle("fences.add",args);
            CheckDesktop(((object[])fences.Handle("fences.list",null)).Length==1,"native icon group");
            fences.Handle("fences.delete",args);
            await CheckCollection();
            await CheckGallery();
            await CheckKit();
            CheckDesktop(tray.ContextMenuStrip.Items.Cast<ToolStripItem>().Any(i=>i.Text=="退出 OrbitDesk"),"tray exit command");
            foreach(var p in panels.Values)
                CheckDesktop(p.BuildOptions().Items.Cast<ToolStripItem>().Any(i=>i.Text=="退出 OrbitDesk"),p.Text+" exit command");
            await Check("go('settings')");
            CheckDesktop(await WaitData("!!document.querySelector('.page-h [data-action=quit]') && !!document.querySelector('#traySettings')"),"settings exit and taskbar controls");
            await Check("window.errors");
            CheckDesktop(await WaitData("window.errors.length===0"),"no JS errors");
            CheckDesktop(!Visible,"manager still hidden");
            fences.Handle("fences.create",new Dictionary<string,object>{{"name","退出测试"}});
            var menu=fences.TestTitleMenu(ReadGroups().Single().id);
            CheckDesktop(menu.Items.Cast<ToolStripItem>().Any(i=>i.Text=="打开组件管理器"),"group manager command");
            var exit=menu.Items.Cast<ToolStripItem>().Single(i=>i.Text=="退出 OrbitDesk");
            await Check("state.scratch='退出前保存测试'");
            FormClosed+=delegate {
                CheckDesktop(File.ReadAllText(dataFile).Contains("退出前保存测试")&&panels.Count==0,
                    "group exit saved pending work and closed widgets");
                File.WriteAllText(Path.Combine(App.Root,"desktop-done.txt"),"ok");
            };
            exit.PerformClick();
            return;
        }catch(Exception ex){File.AppendAllText(Path.Combine(App.Root,"error.txt"),ex.ToString());}
        Quit();
    }
    async Task Check(string script){
        string result=await view.CoreWebView2.ExecuteScriptAsync("(()=>{try{return "+script+"}catch(e){return e.stack}})()");
        File.AppendAllText(Path.Combine(App.Root,"log.txt"),result+"\n");
    }
 }
}
