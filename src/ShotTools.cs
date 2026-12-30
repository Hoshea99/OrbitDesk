using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OrbitDesk {
    // Late binding keeps the executable independent of the Windows SDK. No disk files or network calls.
    static class ShotOcr {
        static Type WinType(string name){
            return Type.GetType(name+", "+name.Substring(0,name.LastIndexOf('.'))+", ContentType=WindowsRuntime",true);
        }
        static object Get(object obj,string name){return obj.GetType().GetProperty(name).GetValue(obj,null);}
        static byte[] Pixels(Bitmap src,int width,int height){
            using(var work=new Bitmap(width,height,PixelFormat.Format32bppArgb)){
                using(var g=Graphics.FromImage(work)){
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.Clear(Color.White);g.DrawImage(src,new Rectangle(0,0,width,height));
                }
                byte[] bytes=new byte[width*height*4];
                var view=work.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try{Marshal.Copy(view.Scan0,bytes,0,bytes.Length);}finally{work.UnlockBits(view);}
                return bytes;
            }
        }
        internal static string Read(Bitmap snapshot){
            var runtime=Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
            var engine=WinType("Windows.Media.Ocr.OcrEngine");
            var ocr=engine.GetMethod("TryCreateFromUserProfileLanguages").Invoke(null,null);
            if(ocr==null){
                var lang=((IEnumerable)engine.GetProperty("AvailableRecognizerLanguages").GetValue(null,null)).Cast<object>().FirstOrDefault();
                if(lang!=null)ocr=engine.GetMethod("TryCreateFromLanguage").Invoke(null,new[]{lang});
            }
            if(ocr==null)throw new InvalidOperationException("未找到 Windows OCR 语言包，请在系统的语言设置中安装文字识别功能。");
            int max=(int)Math.Min(6000u,Convert.ToUInt32(engine.GetProperty("MaxImageDimension").GetValue(null,null)));
            int span=Math.Max(snapshot.Width,snapshot.Height);
            double scale=Math.Min(span<1900?1.6:1,(double)max/span);
            int w=Math.Max(1,(int)(snapshot.Width*scale)),h=Math.Max(1,(int)(snapshot.Height*scale));
            var bytes=Pixels(snapshot,w,h);
            var buffer=runtime.GetType("System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions").GetMethod("AsBuffer",new[]{typeof(byte[])}).Invoke(null,new object[]{bytes});
            var create=WinType("Windows.Graphics.Imaging.SoftwareBitmap").GetMethods().Single(a=>a.Name=="CreateCopyFromBuffer"&&a.GetParameters().Length==5);
            var fmt=Enum.Parse(WinType("Windows.Graphics.Imaging.BitmapPixelFormat"),"Bgra8");
            var alpha=Enum.Parse(WinType("Windows.Graphics.Imaging.BitmapAlphaMode"),"Ignore");
            using(var bmp=(IDisposable)create.Invoke(null,new[]{buffer,fmt,w,h,alpha})){
                var pending=engine.GetMethod("RecognizeAsync").Invoke(ocr,new object[]{bmp});
                var convert=runtime.GetType("System.WindowsRuntimeSystemExtensions").GetMethods().Single(a=>
                    a.Name=="AsTask"&&a.IsGenericMethod&&a.GetGenericArguments().Length==1&&a.GetParameters().Length==1&&
                    a.GetParameters()[0].ParameterType.Name=="IAsyncOperation`1").MakeGenericMethod(WinType("Windows.Media.Ocr.OcrResult"));
                var done=(Task)convert.Invoke(null,new[]{pending});
                done.GetAwaiter().GetResult();
                var result=Get(done,"Result");
                var lines=((IEnumerable)Get(result,"Lines")).Cast<object>().Select(line=>Convert.ToString(Get(line,"Text")));
                // Windows' Chinese recognizer inserts a space between individual ideographs.
                return Regex.Replace(string.Join(Environment.NewLine,lines),@"(?<=[\u3400-\u9FFF]) (?=[\u3400-\u9FFF])","");
            }
        }
        internal static async Task<bool> Recognize(Form owner,Bitmap snapshot){
            try{
                string text;
                using(snapshot)text=await Task.Run(()=>Read(snapshot));
                if(owner.IsDisposed)return false;
                if(String.IsNullOrWhiteSpace(text)){ClipUI.Error(owner,"未识别到文字。请框选清晰文字，并确认已安装对应的 Windows OCR 语言包。");return false;}
                string value=ClipEdit.Ask(owner,"离线文字识别 · 可编辑",text,"复制文字");
                return !string.IsNullOrWhiteSpace(value)&&ClipUI.Copy(owner,()=>Clipboard.SetText(value));
            }catch(Exception ex){
                if(!owner.IsDisposed)ClipUI.Error(owner,"Windows 离线识别未完成。"+ex.GetBaseException().Message);
                return false;
            }
        }
    }

    static class ShotSave {
        internal static bool Choose(IWin32Window owner,Bitmap image){
            using(var d=new SaveFileDialog{Filter="PNG 图片|*.png|JPEG 图片|*.jpg",AddExtension=true,DefaultExt="png",OverwritePrompt=true,FileName="OrbitDesk-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")}){
                if(d.ShowDialog(owner)!=DialogResult.OK)return false;
                try{
                    image.Save(d.FileName,d.FilterIndex==2?ImageFormat.Jpeg:ImageFormat.Png);return true;
                }catch(Exception ex){ClipUI.Error(owner,"保存失败。"+ex.GetBaseException().Message);return false;}
            }
        }
    }

    sealed class ShotPin : Form {
        readonly Bitmap image;
        readonly ContextMenuStrip menu=new ContextMenuStrip();
        Point offset;
        bool moving,reading;
        double zoom=1;
        internal ShotPin(Bitmap source):this(source,Cursor.Position){}
        internal ShotPin(Bitmap source,Point start){
            image=source;
            FormBorderStyle=FormBorderStyle.None;AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.Manual;BackColor=ClipUI.Base;ShowInTaskbar=false;TopMost=true;DoubleBuffered=true;Text="OrbitDesk · 贴图";
            var wa=Screen.FromPoint(start).WorkingArea;
            double ratio=Math.Min(1,Math.Min(wa.Width*.95/image.Width,wa.Height*.95/image.Height));
            ResizeTo(ratio,start,wa);
            menu.Items.Add("复制原图     Ctrl+C",null,(s,e)=>Copy());
            menu.Items.Add("另存为…     Ctrl+S",null,(s,e)=>ShotSave.Choose(this,image));
            menu.Items.Add("识别文字     Ctrl+R",null,(s,e)=>ReadText());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("原始大小",null,(s,e)=>ResizeTo(1,Location,Screen.FromControl(this).WorkingArea));
            var top=new ToolStripMenuItem("保持置顶"){Checked=true,CheckOnClick=true};
            top.CheckedChanged+=(s,e)=>TopMost=top.Checked;menu.Items.Add(top);
            menu.Items.Add("切换半透明",null,(s,e)=>Opacity=Opacity<1?1:.65);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("关闭贴图     Esc",null,(s,e)=>Close());
            ContextMenuStrip=menu;Cursor=Cursors.SizeAll;
            MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left){moving=true;offset=e.Location;Capture=true;}};
            MouseMove+=(s,e)=>{if(moving&&Capture)Location=new Point(Cursor.Position.X-offset.X,Cursor.Position.Y-offset.Y);};
            MouseUp+=(s,e)=>{moving=false;Capture=false;};
            MouseDoubleClick+=(s,e)=>{if(e.Button==MouseButtons.Left)Close();};
            MouseWheel+=(s,e)=>{
                double factor=e.Delta>0?1.12:1/1.12;
                var anchor=PointToScreen(e.Location);
                ResizeTo(zoom*factor,new Point(anchor.X-(int)(e.X*factor),anchor.Y-(int)(e.Y*factor)),Screen.FromPoint(anchor).WorkingArea);
            };
            KeyDown+=(s,e)=>{
                if(e.KeyCode==Keys.Escape)Close();
                else if(e.Control&&e.KeyCode==Keys.C)Copy();
                else if(e.Control&&e.KeyCode==Keys.S)ShotSave.Choose(this,image);
                else if(e.Control&&e.KeyCode==Keys.R)ReadText();
            };
        }
        void ResizeTo(double value,Point start,Rectangle wa){
            zoom=Math.Max(.04,Math.Min(8,value));
            var goal=new Size(Math.Max(44,(int)Math.Round(image.Width*zoom)),Math.Max(20,(int)Math.Round(image.Height*zoom)));
            Bounds=new Rectangle(ClipUI.Within(wa,goal,start),goal);Invalidate();
        }
        void Copy(){ClipUI.Copy(this,()=>Clipboard.SetImage(image));}
        async void ReadText(){
            if(reading)return;
            reading=true;Cursor=Cursors.WaitCursor;
            try{await ShotOcr.Recognize(this,new Bitmap(image));}finally{reading=false;if(!IsDisposed)Cursor=Cursors.SizeAll;}
        }
        protected override void OnPaint(PaintEventArgs e){
            e.Graphics.InterpolationMode=zoom>=2?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(image,ClientRectangle);
            using(var p=new Pen(ClipUI.Accent))e.Graphics.DrawRectangle(p,0,0,Width-1,Height-1);
        }
        protected override void Dispose(bool disposing){if(disposing){menu.Dispose();image.Dispose();}base.Dispose(disposing);}
    }
}
