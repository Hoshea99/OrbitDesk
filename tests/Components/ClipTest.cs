using System;
using System.Linq;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Collections.Generic;
namespace OrbitDesk {
 static class App { internal static string Root=AppDomain.CurrentDomain.BaseDirectory; }
 sealed partial class Desk:Form {bool closed=false;}
 static class Test{
 static void Assert(bool val,string msg){if(!val)throw new Exception("FAIL "+msg);Console.WriteLine("PASS "+msg);}
 [STAThread]static void Main(){
 try{
 Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
 string test=Path.Combine(App.Root,Guid.NewGuid().ToString("N"));
 using(var h=new ClipHistory(test)){
  Assert(!h.Enabled,"default off");
  var snippet=ClipListener.UnicodeEntry(System.Text.Encoding.Unicode.GetBytes("git status\0filler"));Assert(snippet!=null&&snippet.Kind=="代码"&&snippet.Text=="git status","decode code");h.Add(snippet);
  Assert(!ClipListener.CanRecord(f=>f=="ExcludeClipboardContentFromMonitorProcessing",f=>null),"exclude marker");
  Assert(!ClipListener.CanRecord(f=>f=="CanIncludeInClipboardHistory",f=>new byte[4]),"history block marker");
  Assert(!ClipListener.CanRecord(f=>f=="CanUploadToCloudClipboard",f=>null),"unknown deny marker");
  Assert(ClipListener.CanRecord(f=>f=="CanIncludeInClipboardHistory",f=>new byte[]{1,0,0,0}),"permitted history");
  h.Snippet("Term 端口检查");h.Snippet("Term 端口检查");Assert(h.Items.Count==2,"snippet dedupe");
  for(int i=0;i<90;i++)h.Add(new ClipEntry{Text="temp "+i});
  Assert(h.Items.Count==81 && h.Items.Last().Text=="Term 端口检查","history cap");
  h.Clear(false);Assert(h.Items.Count==1,"clear recent");
  using(var b=new Bitmap(600,270)){
  using(var g=Graphics.FromImage(b))using(var font=ClipUI.Face(26,true)){
   g.Clear(Color.White);g.DrawString("Hello 2026 你好世界",font,Brushes.Black,30,30);
  }
  var item=ClipEntry.FromImage(b);h.Pin(item,true);
  Assert(h.Items.Count==2 && item.Dimensions==b.Size,"pinned image");
  h.Add(new ClipEntry{Text="sudo apt update"});h.Add(new ClipEntry{Text="打开日志，查看今天的记录"});
  using(var window=new ClipWindow(h))using(var output=new Bitmap(window.Width,window.Height)){
   typeof(Control).GetMethod("SetState",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(window,new object[]{2,true});window.CreateControl();window.DrawToBitmap(output,new Rectangle(0,0,output.Width,output.Height));
   output.Save(Path.Combine(App.Root,"clip-preview.png"),ImageFormat.Png);
   typeof(Control).GetMethod("SetState",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(window,new object[]{2,false});Assert(window.Controls.OfType<ClipList>().First().Items.Count==4,"history window");
   window.Controls.OfType<Panel>().First().Controls.OfType<TextBox>().First().Text="日志";
   Assert(window.Controls.OfType<ClipList>().First().Items.Count==1,"search");
  }
  var crop=new Rectangle(100,50,300,180);
  using(var part=ShotOverlay.Render(b,crop,new[]{new ShotMark{Kind=ShotMode.Cover,A=new Point(2,2),B=new Point(295,175)}})){
   Assert(part.Size==crop.Size && part.GetPixel(160,93).ToArgb()==Color.Black.ToArgb(),"redaction and crop");
  }
  using(var pin=new ShotPin(new Bitmap(b)))Assert(pin.Width>0,"pin window");
  using(var overlay=new ShotOverlay(new Bitmap(b),new Rectangle(-300,0,b.Width,b.Height)))Assert(overlay.Left==-300&&overlay.Width==b.Width,"negative screen coordinates");
  var vs=SystemInformation.VirtualScreen;
  using(var sim=new ShotOverlay(new Bitmap(vs.Width,vs.Height),vs)){
   var handle=sim.Handle;
   Console.WriteLine("desktop bounds "+vs+" overlay "+sim.Bounds);
   Assert(sim.Bounds==vs,"virtual screen fit");
  }
  using(var demo=new ShotOverlay(new Bitmap(1250,650),new Rectangle(0,0,1250,650)))
  using(var art=new Bitmap(1250,650)){
   var f=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
   typeof(ShotOverlay).GetField("selection",f).SetValue(demo,new Rectangle(240,100,890,310));
   typeof(ShotOverlay).GetMethod("PlaceTools",f).Invoke(demo,new object[]{new Point(1120,390)});
   using(var g=Graphics.FromImage(art)){
    typeof(ShotOverlay).GetMethod("OnPaint",f).Invoke(demo,new object[]{new PaintEventArgs(g,new Rectangle(0,0,art.Width,art.Height))});
   }
   art.Save(Path.Combine(App.Root,"shot-preview.png"),ImageFormat.Png);
  }
  string ocr=System.Threading.Tasks.Task.Run(()=>ShotOcr.Read(b)).GetAwaiter().GetResult();
  Console.WriteLine(ocr);Assert(ocr.Replace(" ","").Contains("2026"),"Windows offline OCR");
  }
 }
 using(var h=new ClipHistory(test)){
  Assert(h.Items.Count==2&&h.Items.All(e=>e.Pinned),"persist pins only");
  Assert(h.Items.Any(e=>e.Text=="Term 端口检查")&&h.Items.Any(e=>e.Thumb!=null),"DPAPI restore text and image");
  h.Clear(true);Assert(h.Items.Count==0,"clear all");
 }
 }catch(Exception ex){Console.WriteLine(ex.ToString());Environment.Exit(1);}
 }
 }
}
