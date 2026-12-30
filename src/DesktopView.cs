using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace OrbitDesk {
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"),InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IWindows {
        void Count();void Item();void NewEnum();void Register();void RegisterPending();void Revoke();void Navigate();void Activated();
        [PreserveSig]int Find([In,MarshalAs(UnmanagedType.Struct)]ref object loc,[In,MarshalAs(UnmanagedType.Struct)]ref object root,int type,out int hwnd,int options,[MarshalAs(UnmanagedType.IDispatch)]out object disp);
    }
    [ComImport,Guid("6D5140C1-7436-11CE-8034-00AA006009FA"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IProvider {
        [PreserveSig]int QueryService(ref Guid service,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IBrowser browser);
    }
    [ComImport,Guid("000214E2-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IBrowser {
        void Window();void ContextHelp();void InsertMenus();void SetMenu();void RemoveMenus();void SetStatusText();
        void EnableModeless();void TranslateAccelerator();void BrowseObject();void GetViewStateStream();void GetControlWindow();void SendControlMsg();
        [PreserveSig]int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)]out IView view);
    }
    [ComImport,Guid("000214E3-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IView {
        [PreserveSig]int GetWindow(out IntPtr window);
        void ContextHelp();void TranslateAccelerator();void EnableModeless();void UIActivate();
        [PreserveSig]int Refresh();
    }
    [ComImport,Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFolder {
        void GetCurrentViewMode();void SetCurrentViewMode();void GetFolder();
        [PreserveSig]int Item(int index,out IntPtr id);
        [PreserveSig]int ItemCount(uint flags,out int count);
        void Items();void GetSelectionMarkedItem();void GetFocusedItem();
        [PreserveSig]int GetItemPosition(IntPtr id,out Point at);
        [PreserveSig]int GetSpacing(out Point at);
        [PreserveSig]int GetDefaultSpacing(out Point at);
        [PreserveSig]int GetAutoArrange();
        [PreserveSig]int SelectItem(int index,uint flags);
    }
    sealed class DesktopView:IDisposable {
        IWindows windows;
        object dispatch;
        IBrowser browser;
        public IView view;
        public IFolder folder;
        public IntPtr hwnd;
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        static extern int SHGetNameFromIDList(IntPtr pidl,uint sigdn,out IntPtr result);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        internal static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string text);
        public DesktopView(){
            try{
                windows=(IWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
                object loc=0,root=null;int handle;
                Check(windows.Find(ref loc,ref root,8,out handle,1,out dispatch));
                Guid service=new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"),iid=typeof(IBrowser).GUID;
                Check(((IProvider)dispatch).QueryService(ref service,ref iid,out browser));
                Check(browser.QueryActiveShellView(out view));
                folder=(IFolder)view;
                Check(view.GetWindow(out hwnd));
                if(hwnd==IntPtr.Zero)throw new InvalidOperationException();
            }catch{Dispose();throw;}
        }
        static void Check(int h){if(h<0)Marshal.ThrowExceptionForHR(h);if(h!=0)throw new InvalidOperationException("桌面尚未就绪。");}
        public int Count(){int n;Check(folder.ItemCount(2,out n));return n;}
        public string PathOf(IntPtr id){
            IntPtr p=IntPtr.Zero;
            if(id==IntPtr.Zero||SHGetNameFromIDList(id,0x80058000,out p)!=0||p==IntPtr.Zero)return null;
            try{return Marshal.PtrToStringUni(p);}finally{Marshal.FreeCoTaskMem(p);}
        }
        public void Enumerate(Action<int,string,IntPtr> fn){
            int count=Count();
            for(int i=count-1;i>=0;i--){
                IntPtr pidl=IntPtr.Zero;
                if(folder.Item(i,out pidl)!=0||pidl==IntPtr.Zero)continue;
                try{
                    var path=PathOf(pidl);
                    if(!String.IsNullOrEmpty(path))fn(i,path,pidl);
                }finally{Marshal.FreeCoTaskMem(pidl);}
            }
        }
        public void Dispose(){
            foreach(object v in new object[]{view,browser,dispatch,windows})
                if(v!=null&&Marshal.IsComObject(v))Marshal.ReleaseComObject(v);
            view=null;folder=null;browser=null;dispatch=null;windows=null;
        }
    }
}
