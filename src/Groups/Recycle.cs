using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace OrbitDesk
{
    // Single-item recycle only. The shell interface has a separate RemoveItem
    // method for permanent deletion, which is deliberately not exposed here.
    internal sealed class RecycleTarget : IDisposable
    {
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,out ITransferSource transfer);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint kind,out IntPtr name);
        }

        [ComImport, Guid("00ADB003-BDE9-45C6-8E29-D09F9353E108"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITransferSource
        {
            void Advise(); void Unadvise(); void SetProperties(); void OpenItem(); void MoveItem();
            [PreserveSig] int RecycleItem(IShellItem source,IShellItem bin,uint flags,out IShellItem result);
        }

        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
        static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IShellItem item);
        [DllImport("shell32.dll",PreserveSig=false)]
        static extern void SHGetKnownFolderItem(ref Guid folder,uint flags,IntPtr token,ref Guid iid,out IShellItem item);

        [StructLayout(LayoutKind.Sequential)]
        struct FileInfo
        {
            public FileAttributes attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME created,accessed,written;
            public uint volume,sizeHigh,sizeLow,links,indexHigh,indexLow;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path,uint access,FileShare share,IntPtr security,
            FileMode mode,uint attributes,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileInfo info);

        readonly SafeFileHandle original;
        readonly FileInfo initial;
        internal readonly string FullPath;
        internal bool Folder { get { return (initial.attributes & FileAttributes.Directory)!=0; } }
        internal bool Shortcut
        {
            get
            {
                string ext=Path.GetExtension(FullPath);
                return !Folder && new[]{".lnk",".url",".appref-ms"}.Contains(ext,StringComparer.OrdinalIgnoreCase);
            }
        }
        internal string Kind { get { return Folder ? "文件夹" : Shortcut ? "快捷方式" : "文件"; } }

        internal RecycleTarget(string path)
        {
            FullPath=Path.GetFullPath(path);
            if (FullPath.StartsWith(@"\\") || FullPath.Length<=3 || FullPath.IndexOf(':',2)>=0 ||
                !string.Equals(path,FullPath,StringComparison.Ordinal) ||
                new DriveInfo(Path.GetPathRoot(FullPath)).DriveType!=DriveType.Fixed)
                throw new IOException("只支持将本地固定磁盘上的项目移到回收站。");
            original=Inspect(out initial);
            try
            {
                if (Folder)
                {
                    var protectedPaths=new[]{Application.ExecutablePath,App.Root,App.Library,
                        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)};
                    if (protectedPaths.Any(p=>!string.IsNullOrEmpty(p) &&
                        (p+@"\").StartsWith(FullPath+@"\",StringComparison.OrdinalIgnoreCase)))
                        throw new IOException("不能从分组中回收桌面目录或工具箱正在使用的目录。");
                }
            }
            catch { original.Dispose(); throw; }
        }

        SafeFileHandle Inspect(out FileInfo info)
        {
            // Open the entry itself, including a shortcut, without reading its contents.
            const uint openReparsePoint=0x00200000, backupSemantics=0x02000000;
            var file=CreateFile(FullPath,0,FileShare.ReadWrite|FileShare.Delete,IntPtr.Zero,FileMode.Open,
                openReparsePoint|backupSemantics,IntPtr.Zero);
            try
            {
                if (file.IsInvalid || !GetFileInformationByHandle(file,out info))
                    throw new IOException("无法访问这个项目，请检查原路径和访问权限。",new Win32Exception(Marshal.GetLastWin32Error()));
                if ((info.attributes & (FileAttributes.ReparsePoint | FileAttributes.System))!=0)
                    throw new IOException("为保护原文件，系统项目、符号链接及云端占位文件请在资源管理器中处理。");
                return file;
            }
            catch { file.Dispose(); throw; }
        }

        internal void MoveToBin()
        {
            Guid itemId=typeof(IShellItem).GUID, transferId=typeof(ITransferSource).GUID;
            Guid binId=new Guid("B7534046-3ECB-4C18-BE4E-64CD4CB7D6AC");
            Guid handler=new Guid("D5E346A1-F753-4932-B403-4574800E2498");
            IShellItem source=null, parent=null, bin=null, recycled=null;
            ITransferSource transfer=null;
            try
            {
                SHCreateItemFromParsingName(FullPath,IntPtr.Zero,ref itemId,out source);
                IntPtr name;
                source.GetDisplayName(0x80058000,out name); // SIGDN_FILESYSPATH
                try
                {
                    if (!string.Equals(FullPath,Marshal.PtrToStringUni(name),StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Windows 返回的路径与选中项不一致，操作已取消。");
                }
                finally { Marshal.FreeCoTaskMem(name); }
                SHGetKnownFolderItem(ref binId,0,IntPtr.Zero,ref itemId,out bin);
                source.GetParent(out parent);
                parent.BindToHandler(IntPtr.Zero,ref handler,ref transferId,out transfer);
                // The user might have replaced the file while confirmation was open.
                FileInfo current;
                using (Inspect(out current))
                {
                    if (original.IsClosed || initial.volume!=current.volume || initial.indexHigh!=current.indexHigh ||
                        initial.indexLow!=current.indexLow || initial.created.dwLowDateTime!=current.created.dwLowDateTime ||
                        initial.created.dwHighDateTime!=current.created.dwHighDateTime)
                        throw new IOException("选中的项目已被替换，请重新确认文件。");
                }
                const uint recycle=0x80;
                int hr=transfer.RecycleItem(source,bin,recycle,out recycled);
                if (hr<0) Marshal.ThrowExceptionForHR(hr);
                if (recycled==null) throw new IOException("Windows 未确认回收成功，请检查原位置和回收站。");
            }
            catch (COMException ex)
            {
                throw new IOException("无法移到回收站。请检查文件是否被占用、访问权限和回收站设置。\n\n"+ex.Message,ex);
            }
            finally
            {
                foreach (object obj in new object[]{recycled,transfer,parent,bin,source})
                    if (obj!=null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
            }
        }
        public void Dispose() { original.Dispose(); }
    }

    public sealed partial class FenceManager
    {
        bool recycling;
        int recycleRevision;

        // Only called from the native item menu. No destructive WebView command.
        internal bool RecycleMember(string groupId,string path,Func<RecycleTarget,bool> confirm)
        {
            if (disposed || recycling) return false;
            Group group=Find(groupId);
            string member=group.paths.Find(p=>string.Equals(p,path,StringComparison.Ordinal));
            if (member==null) throw new IOException("此图标已离开分组，请重新选择。");
            recycling=true;
            recycleRevision++;
            try
            {
                using (var target=new RecycleTarget(member))
                {
                    if (!confirm(target)) return false;
                    if (disposed || !groups.Contains(group) || !group.paths.Contains(member))
                        throw new IOException("此分组已更改，操作已取消。");
                    target.MoveToBin();
                }
                Forget(member);
                try
                {
                    Change(delegate
                    {
                        group.paths.Remove(member);
                        group.autoDocuments.RemoveAll(p=>PathComparer.Equals(p,member));
                    });
                }
                catch (Exception ex)
                {
                    throw new IOException("项目已移到回收站，但分组更新失败。请移除失效的图标引用。",ex);
                }
                return true;
            }
            finally { recycling=false; }
        }
    }
}
