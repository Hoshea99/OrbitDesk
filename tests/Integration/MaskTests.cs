#if QA
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
namespace OrbitDesk {
    internal sealed partial class DesktopIconFilter {
        bool testSurface;
        // Only acts on a fresh, invisible WinForms window in the test process.
        internal static void TestDisplaySwap(Action<bool,string> check){
            using(var host=new Form{FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,
                                     Location=new Point(-18000,-18000),Size=new Size(800,320),ShowInTaskbar=false})
            using(var d=new DesktopIconFilter()){
                IntPtr h=host.Handle;
                d.testSurface=true;d.list=h;
                var left=new List<Rectangle>{new Rectangle(10,10,75,70),new Rectangle(10,90,75,70)};
                var right=new List<Rectangle>{new Rectangle(410,10,75,70),new Rectangle(410,90,75,70)};
                var others=new List<Rectangle>{new Rectangle(110,10,75,70)};
                var copy=CreateRectRgn(0,0,1,1);
                var old=CreateRectRgn(0,0,1,1);
                try{
                    d.ApplyMask(800,320,left,others);
                    check(GetWindowRgn(h,old)==3&&!PtInRegion(old,32,48)&&PtInRegion(old,432,48),"baseline on private desktop fixture");
                    RemoveProp(h,Lease);
                    d.ApplyMask(800,320,right,others);
                    check(GetWindowRgn(h,copy)==3&&GetProp(h,Lease)==token&&PtInRegion(copy,32,48)&&!PtInRegion(copy,432,48)&&PtInRegion(copy,120,48),"recover lost owner while swapping primary monitor");
                    d.ReleaseMask();
                    check(GetWindowRgn(h,copy)==0&&GetProp(h,Lease)==IntPtr.Zero,"release after display swap");
                    if(SetWindowRgn(h,old,false)==0)throw new InvalidOperationException();
                    old=IntPtr.Zero;
                    d.ApplyMask(800,320,right,others);
                    check(GetWindowRgn(h,copy)==3&&GetProp(h,Lease)==token&&!PtInRegion(copy,432,48),"recover prior exact shape after temporary disconnect");
                    d.ApplyMask(800,320,left,others);
                    host.Size=new Size(400,320);
                    var clipped=CreateRectRgn(0,0,400,320);
                    CombineRgn(clipped,clipped,d.lastMask,1);
                    if(SetWindowRgn(h,clipped,false)==0)throw new InvalidOperationException();
                    d.ApplyMask(400,320,new List<Rectangle>{new Rectangle(210,10,75,70)},others);
                    check(GetWindowRgn(h,copy)==3&&PtInRegion(copy,32,48)&&!PtInRegion(copy,232,48),"recover clipped geometry while display disconnected");
                    d.ReleaseMask();
                    host.Size=new Size(800,320);
                    d.ApplyMask(800,320,left,others);
                    var foreign=(IntPtr)(token.ToInt64()+1);
                    SetProp(h,Lease,foreign);
                    bool denied=false;
                    try{d.ApplyMask(800,320,right,others);}catch(InvalidOperationException){denied=true;}
                    d.ReleaseMask();
                    check(denied&&GetProp(h,Lease)==foreign&&GetWindowRgn(h,copy)==3&&!PtInRegion(copy,32,48),"another owner's region remains untouched");
                    RemoveProp(h,Lease);
                    var unknown=CreateRectRgn(42,41,387,313);
                    if(SetWindowRgn(h,unknown,false)==0)throw new InvalidOperationException();
                    denied=false;
                    try{d.ApplyMask(800,320,right,others);}catch(InvalidOperationException){denied=true;}
                    check(denied&&GetWindowRgn(h,copy)==2&&PtInRegion(copy,100,190)&&!PtInRegion(copy,400,190),"unrecognized unowned mask stays untouched");
                    SetWindowRgn(h,IntPtr.Zero,false);
                    for(int i=0;i<25;i++){
                        d.ApplyMask(800,320,new List<Rectangle>{new Rectangle(300+i*4,10,75,70)},others);
                        if(i%2==0)RemoveProp(h,Lease);
                    }
                    d.ReleaseMask();
                    check(GetWindowRgn(h,copy)==0&&GetProp(h,Lease)==IntPtr.Zero&&d.previousMasks.Count<=6,"bounded display history and clean shutdown after repeated changes");
                }finally{
                    if(copy!=IntPtr.Zero)DeleteObject(copy);
                    if(old!=IntPtr.Zero)DeleteObject(old);
                }
            }
        }
    }
}
#endif
