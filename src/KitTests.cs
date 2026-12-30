#if QA
using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Web.WebView2.Core;
namespace OrbitDesk{
 sealed partial class Desk{
    async Task CheckKit(){
        await Check("go('kit')");
        CheckDesktop(await WaitData("document.querySelectorAll('.kit-card').length===8"),"all utility cards");
        await Task.Delay(350);
        using(var snap=File.Create(Path.Combine(App.Root,"kit.png")))await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,snap);
        await Check("document.querySelector('[data-kit=gallery]').click()");
        CheckDesktop(await WaitData("document.querySelector('dialog[open]')?.getAttribute('aria-label')==='轮换与双屏'"),"wallpaper plan direct access");
        await Check("document.querySelector('dialog[open]').close()");
        await Check("go('kit')");
        CheckDesktop(await WaitData("document.querySelectorAll('.kit-card').length===8"),"return from plan");
        await Check("document.querySelector('[data-section=keys]').click()");
        CheckDesktop(await WaitData("document.querySelectorAll('[data-bind]').length===6"),"keyboard and desktop gesture preferences");
        await Check("document.querySelector('[data-section=windows]').click()");
        CheckDesktop(await WaitData("!!document.querySelector('#saveLayout')"),"workspace capture control");
        await Check("document.querySelector('[data-section=pins]').click()");
        CheckDesktop(await WaitData("!!document.querySelector('#refreshWindows')"),"pin and opacity panel");
        await Check("go('home')");
        await Check("document.querySelector('#focusOptions').click()");
        CheckDesktop(await WaitData("document.querySelectorAll('.kit-history div').length===7"),"week focus stats");
        var prev=File.ReadAllText(layoutFile);
        await Check("document.querySelector('#quietFocus').click()");
        await Check("document.querySelector('dialog').close()");
        await Check("document.querySelector('#timerStart').click()");
        await Task.Delay(650);
        CheckDesktop(quietDesktop&&panels.Values.All(p=>!p.Visible)&&File.ReadAllText(layoutFile)==prev,"focus hides panels without persisting changes");
        await Check("document.querySelector('#timerStart').click()");
        await Task.Delay(650);
        CheckDesktop(!quietDesktop&&panels.Values.All(p=>p.Visible),"pause restores panels");
        RunKit("quiet");
        KitCommand("focus",new Dictionary<string,object>{{"active",true}});
        KitCommand("focus",new Dictionary<string,object>{{"active",false}});
        CheckDesktop(quietDesktop&&panels.Values.All(p=>!p.Visible),"focus preserves manually hidden desktop");
        RunKit("quiet");
        await Check("Object.assign(state.timer,{end:Date.now()-10})");
        await Check("timerTick()");
        CheckDesktop(await WaitData("state.focusHistory[ymd()]===25"),"completed focus credited once");
        var target=Path.Combine(App.Root,"shelf-check.txt");
        File.WriteAllText(target,"keep");
        using(var shelf=new QuickPanel(true,new List<QuickPanel.Entry>())){
            shelf.Add(new[]{target,target,App.Root});
            shelf.Opacity=0;shelf.Location=new Point(-22000,-22000);shelf.Show();shelf.PerformLayout();
            using(var img=new Bitmap(shelf.Width,shelf.Height)){
                shelf.DrawToBitmap(img,new Rectangle(Point.Empty,shelf.Size));
                var tools=shelf.Controls.OfType<Panel>().First().Controls.OfType<FlowLayoutPanel>().Single();
                CheckDesktop(tools.Left>=0&&tools.Right<=shelf.ClientSize.Width&&tools.Controls.Count==4,"file shelf buttons inside window");
                img.Save(Path.Combine(App.Root,"shelf.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            var files=KitStorage.Read<List<string>>(Path.Combine(App.Root,"shelf.json"));
            CheckDesktop(files.Count==2&&File.ReadAllText(target)=="keep","shelf dedup and no move");
        }
        using(var quick=new QuickPanel(false,Commands())){
            quick.Add(new[]{App.Root});
            quick.Opacity=0;quick.Location=new Point(-22000,-22000);quick.Show();quick.PerformLayout();
            using(var img=new Bitmap(quick.Width,quick.Height)){
                quick.DrawToBitmap(img,new Rectangle(Point.Empty,quick.Size));
                var tools=quick.Controls.OfType<Panel>().First().Controls.OfType<FlowLayoutPanel>().Single();
                CheckDesktop(tools.Left>=0&&tools.Right<=quick.ClientSize.Width&&tools.Controls.Count==4,"launcher buttons inside window");
                img.Save(Path.Combine(App.Root,"launch.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            CheckDesktop(Commands().Count>=10,"launcher commands and pinned folders");
        }
        var test=new Workspace.Slot{app="app",kind="test",pid=11,handle=22,hash="A",x=.5,y=.25,w=.5,h=.75};
        var test2=new Workspace.Slot{app="app",kind="test",pid=13,handle=23,hash="B"};
        CheckDesktop(Workspace.Fit(test,new Rectangle(-2560,0,2560,1440))==new Rectangle(-1280,360,1280,1080),"relative placement on negative monitor");
        var pairs=Workspace.Match(new List<Workspace.Slot>{test,test2},new List<Workspace.Item>{
            new Workspace.Item{slot=new Workspace.Slot{app="app",kind="test",pid=13,handle=23,hash="C"}},
            new Workspace.Item{slot=new Workspace.Slot{app="app",kind="test",pid=14,handle=24,hash="A"}}},false);
        CheckDesktop(pairs.Count==2&&pairs.Any(x=>x.Key==test&&x.Value.slot.handle==24),"window identity and title matching");
        var sampler=new MonitorWidget.Sampler();
        await Task.Run(()=>sampler.Read());await Task.Delay(200);
        var sample=await Task.Run(()=>sampler.Read());
        CheckDesktop(sample.pct[0]>=0&&sample.pct[1]>=0&&sample.pct[3]>=0,"monitor readings: "+String.Join(" | ",sample.text));
    }
 }
}
#endif
