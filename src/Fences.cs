using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace OrbitDesk
{
    // Windows permits isolated UTF-16 code units in NTFS names. JSON parsers and
    // encoders replace these with U+FFFD. A pipe cannot occur in a Win32 file
    // name, so use it to protect just those units across storage and WebView.
    internal static class PathCodec
    {
        static readonly Regex isolated = new Regex(@"[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]");
        static readonly Regex encoded = new Regex(@"\|u(D[89A-F][A-F0-9]{2})\|");
        internal static string Encode(string path)
        {
            return isolated.Replace(path, m => "|u" + ((int)m.Value[0]).ToString("X4") + "|");
        }
        internal static string Decode(string path)
        {
            if (path == null || path.IndexOf('|') < 0) return path;
            return encoded.Replace(path, m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
        }
        internal static string Display(string path) { return isolated.Replace(path, "\uFFFD"); }
    }

    /// <summary>
    /// Each group contains references only. Moving an item between groups updates
    /// our JSON, never the corresponding filesystem object or its attributes.
    /// </summary>
    public sealed partial class FenceManager : IDisposable
    {
        internal sealed class Group
        {
            public string id, name, color;
            public bool visible, compact, locked;
            public int x, y, width, height;
            public List<string> paths = new List<string>();
            public bool collectDocuments;
            public string parent = "", active = "", folder = "";
            public string extensions = "", contains = "", background = "#131822";
            public int days, opacity = 94, radius = 14;
            public bool glass, hover;
            internal bool IsTab { get { return !String.IsNullOrEmpty(parent); } }
            internal bool Mapped { get { return !String.IsNullOrEmpty(folder); } }
            internal bool Smart { get { return !String.IsNullOrEmpty(extensions) || !String.IsNullOrEmpty(contains) || days > 0; } }
            public List<string> autoDocuments = new List<string>();
            public List<string> excludedDocuments = new List<string>();
            public Group() {}
            internal Group MapPaths(Func<string, string> convert)
            {
                Group copy = (Group)MemberwiseClone();
                copy.folder = convert(folder ?? "");
                copy.paths = (paths ?? new List<string>()).Select(convert).ToList();
                copy.autoDocuments = (autoDocuments ?? new List<string>()).Select(convert).ToList();
                copy.excludedDocuments = (excludedDocuments ?? new List<string>()).Select(convert).ToList();
                return copy;
            }
        }

        sealed class Entry : IDisposable
        {
            public string path, name, icon;
            public bool missing;
            public Bitmap bitmap;
            public object Export() { return new { path = PathCodec.Encode(path), display = PathCodec.Display(path),
                name = PathCodec.Display(name), icon, missing, desktop = DesktopIconFilter.IsDesktopFile(path) }; }
            public void Dispose() { if (bitmap != null) bitmap.Dispose(); }
        }

        const string DefaultColor = "#38CFAD";
        static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
        readonly Dictionary<string, Frame> frames = new Dictionary<string, Frame>();
        readonly Dictionary<string, Entry> icons = new Dictionary<string, Entry>(PathComparer);
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
        readonly Action changed;
        internal Action OpenManager, ExitApplication;
        readonly string filename;
        readonly Timer placement = new Timer { Interval = 400 };
        readonly DesktopIconFilter desktopIcons = new DesktopIconFilter();
        internal void DisplayChanged(){
            if(started&&!disposed)desktopIcons.DisplayChanged();
        }
        List<Group> groups = new List<Group>();
        bool started, disposed;
        readonly string dragFormat = "OrbitDesk." + Guid.NewGuid().ToString("N");
        string dragGroup, dragPath;
        int tick;

        public FenceManager(string dataFolder, Action changed)
        {
            filename = Path.Combine(dataFolder, "fences.json");
            this.changed = changed;
        }

        public void Start()
        {
            if (started || disposed) return;
            Directory.CreateDirectory(Path.GetDirectoryName(filename));
            foreach (string path in new[] { filename, filename + ".bak" })
            {
                if (!File.Exists(path)) continue;
                try
                {
                    var data = json.Deserialize<List<Group>>(File.ReadAllText(path, Encoding.UTF8));
                    if (data == null) throw new InvalidDataException();
                    var seen = new HashSet<string>();
                    foreach (Group stored in data)
                    {
                        if (stored == null || string.IsNullOrWhiteSpace(stored.id) || !seen.Add(stored.id)) continue;
                        Group g = stored.MapPaths(PathCodec.Decode);
                        Sanitize(g);
                        g.name = NormalizeName(g.name);
                        g.color = NormalizeColor(g.color);
                        g.paths = (g.paths ?? new List<string>()).Select(AbsolutePath)
                            .Where(p => p != null).Distinct(PathComparer).ToList();
                        groups.Add(g);
                    }
                    foreach (Group g in groups.Where(t => t.IsTab).ToArray())
                    {
                        if (!groups.Any(h => !h.IsTab && h.id == g.parent)) g.parent = "";
                    }
                    // Older versions allowed duplicate references. Prefer a visible
                    // group, maintaining the existing order within each group.
                    var assigned = new HashSet<string>(PathComparer);
                    bool hasCollector = false;
                    foreach (Group g in groups.OrderByDescending(g => g.visible))
                    {
                        g.paths.RemoveAll(p => !assigned.Add(p));
                        g.collectDocuments &= !hasCollector;
                        hasCollector |= g.collectDocuments;
                        g.autoDocuments = g.paths.Intersect(g.autoDocuments ?? new List<string>(), PathComparer).ToList();
                        g.excludedDocuments = (g.excludedDocuments ?? new List<string>()).Select(AbsolutePath)
                            .Where(p => p != null).Except(g.paths, PathComparer).ToList();
                    }
                    break;
                }
                catch (Exception)
                {
                    groups.Clear();
                    // Preserve invalid data for manual recovery before a later save.
                    try { File.Copy(path, path + ".invalid-" + DateTime.UtcNow.Ticks); } catch { }
                }
            }
            started = true;
            placement.Tick += PlaceFrames;
            documentTimer.Tick += CheckDocuments;
            Sync();
        }

        void Save()
        {
            string temp = filename + ".tmp";
            File.WriteAllText(temp, json.Serialize(groups.Select(g => g.MapPaths(PathCodec.Encode)).ToList()), new UTF8Encoding(false));
            if (File.Exists(filename)) File.Replace(temp, filename, filename + ".bak", true);
            else File.Move(temp, filename);
        }

        void Change(Action action, Action afterSave = null)
        {
            var before = groups.Select(g => g.MapPaths(p => p)).ToList();
            try { action(); Save(); }
            catch
            {
                groups = before;
                Sync();
                throw;
            }
            try { if (afterSave != null) afterSave(); }
            finally
            {
                Sync();
                if (changed != null) changed();
            }
        }

        static string NormalizeName(string value)
        {
            string text = (value ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (text.Length == 0) return "新分组";
            if (text.Length <= 64) return text;
            return text.Substring(0, char.IsHighSurrogate(text[63]) ? 63 : 64);
        }

        static string NormalizeColor(string value)
        {
            int rgb;
            return value != null && value.Length == 7 && value[0] == '#' &&
                int.TryParse(value.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb)
                ? value : DefaultColor;
        }

        static string AbsolutePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                // Shell verbs, URI schemes and device names are not file references.
                if (path.StartsWith(@"\\?\") || path.StartsWith(@"\\.\")) return null;
                if (!(path.StartsWith(@"\\") || (path.Length > 2 && path[1] == ':' &&
                    (path[2] == '\\' || path[2] == '/')))) return null;
                string full = Path.GetFullPath(path);
                return full.Length > Path.GetPathRoot(full).Length ? full.TrimEnd('\\') : full;
            }
            catch { return null; }
        }

        static string ItemName(string path)
        {
            string name = Path.GetFileName(path);
            string ext = Path.GetExtension(path);
            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".url", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(path);
            return string.IsNullOrWhiteSpace(name) ? path : name;
        }

        static bool Exists(string path) { return File.Exists(path) || Directory.Exists(path); }

        Entry IconFor(string path)
        {
            Entry item;
            if (icons.TryGetValue(path, out item)) return item;
            bool missing = !Exists(path);
            Bitmap bmp = missing ? SystemIcons.Warning.ToBitmap() : Native.FileIcon(path);
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                item = new Entry { path = path, name = ItemName(path), bitmap = bmp, missing = missing,
                    icon = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray()) };
            }
            icons.Add(path, item);
            return item;
        }

        void Forget(string path)
        {
            Entry item;
            if (icons.TryGetValue(path, out item)) { icons.Remove(path); item.Dispose(); }
        }

        void RefreshMissing()
        {
            foreach (string path in groups.SelectMany(g => g.paths).Distinct(PathComparer))
            {
                Entry item;
                if (icons.TryGetValue(path, out item) && item.missing == Exists(path)) Forget(path);
            }
        }

        object[] DesktopItems()
        {
            var paths = new HashSet<string>(PathComparer);
            foreach (var root in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            {
                try
                {
                    string folder = Environment.GetFolderPath(root);
                    if (string.IsNullOrWhiteSpace(folder)) continue;
                    foreach (string path in Directory.EnumerateFileSystemEntries(folder))
                    {
                        try
                        {
                            if ((File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System)) != 0 ||
                                Path.GetFileName(path).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                            paths.Add(path);
                        }
                        catch { }
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return paths.OrderBy(ItemName, StringComparer.CurrentCultureIgnoreCase).Select(p => IconFor(p).Export()).ToArray();
        }

        Group Find(string id)
        {
            Group group = groups.Find(g => g.id == id);
            if (group == null) throw new ArgumentException("找不到该分组，请刷新后重试。");
            return group;
        }

        static string Arg(Dictionary<string, object> args, string key)
        {
            object value;
            return args != null && args.TryGetValue(key, out value) ? Convert.ToString(value) : "";
        }

        void Locate(Group group)
        {
            // Leave space for the productivity widgets and Explorer's left icon grid.
            // This is only an initial layout. Users can drag frames anywhere.
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            float scale = Native.DesktopScale();
            if (area.Width >= 1130 * scale) area.Width -= (int)Math.Round(400 * scale);
            int step = (int)Math.Round(16 * scale);
            int width = Math.Min(area.Width, (int)Math.Round(378 * scale));
            int height = Math.Min(area.Height, (int)Math.Round(240 * scale));
            int cols = Math.Max(1, (area.Width - step) / (width + step));
            int rows = Math.Max(1, (area.Height - step) / (height + step));
            int bestOverlap = int.MaxValue;
            Rectangle best = Rectangle.Empty;
            for (int i = 0; i < cols * rows; i++)
            {
                int x = area.Right - (width + step) * (i / rows + 1);
                int y = area.Top + step + (height + step) * (i % rows);
                Rectangle rect = new Rectangle(x, y, width, height);
                int overlap = 0;
                foreach (var other in groups.Where(o => o != group && !o.IsTab && o.visible))
                {
                    Rectangle cross = Rectangle.Intersect(rect, new Rectangle(other.x, other.y, other.width, other.height));
                    overlap += cross.Width * cross.Height;
                }
                if (overlap < bestOverlap) { best = rect; bestOverlap = overlap; }
                if (overlap == 0) break;
            }
            if (bestOverlap > 0) best.Offset(-step, step);
            group.x = best.Left; group.y = best.Top; group.width = width; group.height = height;
            group.visible = true; group.compact = false;
        }

        void Add(Group group, IEnumerable paths)
        {
            if (group.Mapped) throw new InvalidOperationException("这是只读文件夹映射。请切换到普通标签后再添加。");
            if (paths == null || paths is string) throw new ArgumentException("请选择文件或文件夹。");
            var input = paths.Cast<object>().Select(p => AbsolutePath(PathCodec.Decode(p as string)))
                .Where(p => p != null && Exists(p)).Distinct(PathComparer).ToList();
            if (input.Count == 0) throw new ArgumentException("所选路径不可用，请选择本地文件或文件夹。");
            Change(delegate
            {
                var incoming = new HashSet<string>(input, PathComparer);
                AssignDocuments(incoming);
                foreach (Group other in groups.Where(g => g != group)) other.paths.RemoveAll(incoming.Contains);
                foreach (var path in input)
                    if (!group.paths.Contains(path, PathComparer)) group.paths.Add(path);
            });
        }

        void RemoveReference(Group from, string path)
        {
            if (disposed || !groups.Contains(from)) return;
            string member = from.paths.Find(p => PathComparer.Equals(p, path));
            if (member == null) return;
            Change(delegate
            {
                RestoreDocuments(from, new[] { member });
                from.paths.Remove(member);
            });
        }

        void Reorder(Group from, string path, Group to, int insert)
        {
            if (to.Mapped || from.Mapped || !from.paths.Contains(path, PathComparer)) return;
            Change(delegate
            {
                int old = to.paths.FindIndex(p => PathComparer.Equals(p, path));
                if (old >= 0) { to.paths.RemoveAt(old); if (old < insert) insert--; }
                if (from != to)
                {
                    AssignDocuments(new HashSet<string>(new[] { path }, PathComparer));
                    from.paths.RemoveAll(p => PathComparer.Equals(p, path));
                }
                to.paths.Insert(Math.Max(0, Math.Min(insert, to.paths.Count)), path);
            });
        }

        void Launch(Group group, string path, bool select)
        {
            string trusted = Contents(group).Find(p => PathComparer.Equals(p, path));
            if (trusted == null || !Exists(trusted)) throw new FileNotFoundException("路径不可用。请确认原文件是否已移动或删除。");
            if (select)
            {
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    "/select,\"" + trusted + "\"") { UseShellExecute = true });
            }
            else
            {
                var info = new ProcessStartInfo(trusted) { UseShellExecute = true };
                string folder = Path.GetDirectoryName(trusted);
                if (!string.IsNullOrEmpty(folder)) info.WorkingDirectory = folder;
                Process.Start(info);
            }
        }

        public object Handle(string command, Dictionary<string, object> args)
        {
            if (disposed) throw new ObjectDisposedException("FenceManager");
            if (!started) Start();
            bool visible = string.Equals(Arg(args, "visible"), "true", StringComparison.OrdinalIgnoreCase);
            bool collect = string.Equals(Arg(args, "collectDocuments"), "true", StringComparison.OrdinalIgnoreCase);
            switch (command)
            {
                case "fences.status": return (desktopIcons.Status + " " + documentStatus).Trim();
                case "fences.list":
                    RefreshMissing();
                    return groups.Select(ExportGroup).ToArray();
                case "fences.layouts": return LayoutList();
                case "fences.snapshot": return SaveLayout(Arg(args, "name"));
                case "fences.restoreLayout": return ApplyLayout(Arg(args, "layout"));
                case "fences.forgetLayout": return DeleteLayout(Arg(args, "layout"));
                case "fences.desktop": return DesktopItems();
                case "fences.all":
                    Change(() => groups.ForEach(g => g.visible = visible));
                    return true;
                case "fences.create":
                case "fences.newTab":
                    Group parent = command == "fences.create" ? null : Container(Find(Arg(args,"id")));
                    Group added = new Group { id = Guid.NewGuid().ToString("N"),
                        name = NormalizeName(Arg(args, "name")), color = NormalizeColor(Arg(args, "color")) };
                    if (parent == null) Locate(added);
                    else { added.parent = parent.id; added.visible = parent.visible; }
                    Change(delegate {
                        groups.Add(added);
                        if (parent != null) parent.active = added.id;
                        Configure(added, args);
                        SetCollection(added, collect);
                    });
                    return true;
            }
            Group target = Find(Arg(args, "id"));
            Group host = Container(target);
            string path = PathCodec.Decode(Arg(args, "path"));
            switch (command)
            {
                case "fences.edit":
                    Change(delegate
                    {
                        if (args.ContainsKey("name")) target.name = NormalizeName(Arg(args, "name"));
                        if (args.ContainsKey("color")) target.color = NormalizeColor(Arg(args, "color"));
                        if (args.ContainsKey("collectDocuments") && !target.Mapped) SetCollection(target, collect);
                        Configure(target, args);
                    });
                    break;
                case "fences.show": Change(() => host.visible = visible); break;
                case "fences.locate": Change(() => Locate(host)); break;
                case "fences.selectTab": Change(() => host.active = target.id); break;
                case "fences.map": return PickMapping(host,Form.ActiveForm);
                case "fences.openFolder": OpenMapping(target); break;
                case "fences.delete":
                    Change(delegate
                    {
                        foreach (var removed in groups.Where(t => t == target || t.parent == target.id).ToList())
                        {
                            RestoreDocuments(removed, removed.paths);
                            groups.Remove(removed);
                        }
                        if (host.active == target.id) host.active = "";
                    });
                    break;
                case "fences.remove": RemoveReference(target, path); break;
                case "fences.add": Add(target, args.ContainsKey("paths") ? args["paths"] as IEnumerable : null); break;
                case "fences.open": Launch(target, path, false); break;
                case "fences.reveal": Launch(target, path, true); break;
                default: throw new ArgumentException("未知分组操作。");
            }
            return true;
        }

        void Sync()
        {
            UpdateCollectionTimer();
            UpdateMappings();
            foreach (string key in frames.Keys.Where(k => !groups.Any(g => g.id == k)).ToList())
            {
                frames[key].Dispose();
                frames.Remove(key);
            }
            foreach (Group group in groups.Where(g => !g.IsTab))
            {
                Frame frame;
                if (!frames.TryGetValue(group.id, out frame))
                {
                    if (!group.visible) continue;
                    frame = new Frame(this);
                    frames.Add(group.id, frame);
                }
                frame.Bind(group);
            }
            desktopIcons.Sync(groups.Where(g => Container(g).visible).SelectMany(g => g.paths));
            placement.Enabled = !suspended && groups.Any(g => !g.IsTab && g.visible);
            PlaceFrames(null, EventArgs.Empty);
        }

        void PlaceFrames(object sender, EventArgs e)
        {
            if (!placement.Enabled) return;
            RefreshFrost();
            IntPtr desktop = Native.Desktop();
            bool checkBounds = (++tick % 8 == 0);
            foreach (Frame frame in frames.Values) frame.Place(desktop, checkBounds);
            if (sender != null && tick % 3 == 0)
            {
                string status = desktopIcons.Status;
                desktopIcons.Refresh();
                if (changed != null && desktopIcons.Status != status) changed();
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            documentTimer.Stop(); documentTimer.Dispose();
            mappingTimer.Dispose();
            if(frost != null) frost.Dispose();
            placement.Stop(); placement.Dispose();
            desktopIcons.Dispose();
            foreach (Frame frame in frames.Values) frame.Dispose();
            foreach (Entry item in icons.Values) item.Dispose();
            frames.Clear(); icons.Clear();
        }

        internal static class Native
        {
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            struct ShellInfo
            {
                public IntPtr hIcon;
                public int iconIndex;
                public uint attributes;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string displayName;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string typeName;
            }

            [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
            static extern IntPtr SHGetFileInfo(string path, uint attrs, out ShellInfo info, uint size, uint flags);
            [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
            [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
            [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, int cmd);
            [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
            [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
            [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
            [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
            [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point screen);
            [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr window);
            [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(
                IntPtr window, uint id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out Accessibility.IAccessible result);
            [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
            [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int cmd);
            [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
            [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
            [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

            internal static void DarkTitle(IntPtr window)
            {
                int on = 1;
                DwmSetWindowAttribute(window, 20, ref on, sizeof(int));
            }

            public static Bitmap FileIcon(string path)
            {
                ShellInfo info = new ShellInfo();
                try
                {
                    SHGetFileInfo(path, 0, out info, (uint)Marshal.SizeOf(typeof(ShellInfo)), 0x100);
                    if (info.hIcon != IntPtr.Zero)
                    {
                        using (var icon = Icon.FromHandle(info.hIcon)) return icon.ToBitmap();
                    }
                }
                catch (Exception) { }
                finally { if (info.hIcon != IntPtr.Zero) DestroyIcon(info.hIcon); }
                return SystemIcons.Application.ToBitmap();
            }

            public static float DesktopScale()
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f);
            }

            public static float WindowScale(IntPtr window, float fallback)
            {
                try
                {
                    uint dpi = GetDpiForWindow(window);
                    if (dpi != 0) return dpi / 96f;
                }
                catch (EntryPointNotFoundException) { }
                return fallback;
            }

            static IntPtr desktop;
            internal static IntPtr Desktop()
            {
                if (desktop != IntPtr.Zero && IsWindow(desktop) &&
                    FindWindowEx(desktop, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return desktop;
                desktop = GetShellWindow();
                if (desktop == IntPtr.Zero || FindWindowEx(desktop, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                    return desktop;
                IntPtr worker = IntPtr.Zero;
                while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
                    if (FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                    { desktop = worker; break; }
                return desktop;
            }

            internal static IntPtr WindowAt(Point screen) { return WindowFromPoint(screen); }

            static IntPtr DesktopListAt(Point screen)
            {
                IntPtr shell = GetShellWindow(), host = Desktop();
                if (shell == IntPtr.Zero || host == IntPtr.Zero) return IntPtr.Zero;
                IntPtr view = FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (view == IntPtr.Zero) return IntPtr.Zero;
                IntPtr list = FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
                if (list == IntPtr.Zero || WindowFromPoint(screen) != list || !IsWindowVisible(list)) return IntPtr.Zero;
                uint pid, hostPid, viewPid, listPid;
                GetWindowThreadProcessId(shell, out pid);
                GetWindowThreadProcessId(host, out hostPid);
                GetWindowThreadProcessId(view, out viewPid);
                GetWindowThreadProcessId(list, out listPid);
                if (pid == 0 || pid != hostPid || pid != viewPid || pid != listPid) return IntPtr.Zero;
                return list;
            }

            // Fail closed if the desktop is covered, an icon is under the pointer,
            // or Explorer cannot confirm a background hit. No remote memory access.
            internal static bool BlankDesktop(Point screen)
            {
                IntPtr list = DesktopListAt(screen);
                if (list == IntPtr.Zero || IsHungAppWindow(list)) return false;
                Accessibility.IAccessible client = null;
                object hit = null;
                try
                {
                    Guid iid = typeof(Accessibility.IAccessible).GUID;
                    const uint ObjIdClient = 0xfffffffc;
                    if (AccessibleObjectFromWindow(list, ObjIdClient, ref iid, out client) != 0 || client == null)
                        return false;
                    if (Convert.ToInt32(client.get_accRole(0)) != (int)AccessibleRole.List) return false;
                    hit = client.accHitTest(screen.X, screen.Y);
                    // MSAA's CHILDID_SELF means the list background. An item returns
                    // either a nonzero ID or an IDispatch object, never CHILDID_SELF.
                    return hit is int && (int)hit == 0 && WindowFromPoint(screen) == list;
                }
                catch (Exception) { return false; }
                finally
                {
                    if (hit != null && Marshal.IsComObject(hit)) Marshal.ReleaseComObject(hit);
                    if (client != null && Marshal.IsComObject(client)) Marshal.ReleaseComObject(client);
                }
            }

            // Keep our independent tool windows immediately above the desktop icon
            // surface. Do not parent anything into Explorer or change its settings.
            internal static void Place(IntPtr window, IntPtr shell, bool force, bool check)
            {
                if (shell == IntPtr.Zero || window == IntPtr.Zero || shell == window || !IsWindow(window)) return;
                if (IsIconic(window) || !IsWindowVisible(window)) { ShowWindow(window, 4); force = true; }
                if (!force && !check) return;
                IntPtr above = GetWindow(shell, 3); // GW_HWNDPREV
                if (above == window) return;
                if (!force)
                {
                    IntPtr w = GetWindow(shell, 2); // GW_HWNDNEXT
                    // Show Desktop can raise Explorer over every normal and hidden
                    // window, including hundreds of offscreen IDE utility windows.
                    int limit = GetForegroundWindow() == shell ? 4096 : 512;
                    while (w != IntPtr.Zero && w != window && limit-- > 0) w = GetWindow(w, 2);
                    if (w != window) return;
                }
                if (above != IntPtr.Zero && (GetWindowLong(above, -20) & 8) != 0) above = IntPtr.Zero;
                SetWindowPos(window, above, 0, 0, 0, 0, 0x0013 | 0x0200);
            }
        }

        sealed partial class Frame : Form
        {
            const int None = -1, Title = -2, AddButton = -3, MoreButton = -4, FoldButton = -5,
                Grip = -6, ScrollTrack = -7, Empty = -8;
            const TextFormatFlags Txt = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            static readonly Color Fore = Color.FromArgb(242, 246, 251);
            static readonly Color Secondary = Color.FromArgb(166, 178, 195);
            readonly FenceManager owner;
            readonly ToolTip tip = new ToolTip { ShowAlways = true, InitialDelay = 450, ReshowDelay = 80 };
            Group group;
            Color accent;
            float scale = Native.DesktopScale();
            Font titleFont, labelFont, counterFont;
            int hover = None, pressed = None, scroll, insert = -1;
            bool drop, useNewPlacement;
            Point pressAt;
            bool dragging, blankFeedback;
            int lastFeedback;
            Point? returnPoint;
            Rectangle initial;
            int initialScroll;
            ContextMenuStrip menu;

            protected override bool ShowWithoutActivation { get { return true; } }
            protected override void WndProc(ref Message m)
            {
                // A frame has its own fold/hide controls. It should not minimize
                // alongside application windows during Show Desktop.
                if (m.Msg == 0x0112 && (m.WParam.ToInt64() & 0xfff0) == 0xf020) return;
                base.WndProc(ref m);
            }
            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x80 | 0x08000000; // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                    return cp;
                }
            }

            public Frame(FenceManager owner)
            {
                this.owner = owner;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                AutoScaleMode = AutoScaleMode.None;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = MinimizeBox = MaximizeBox = ControlBox = false;
                AllowDrop = true;
                Opacity = 0.94;
                BackColor = Color.FromArgb(19, 24, 34);
                MakeFonts();
            }

            void MakeFonts()
            {
                if (titleFont != null) { titleFont.Dispose(); labelFont.Dispose(); counterFont.Dispose(); }
                titleFont = new Font("Microsoft YaHei UI", 14 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
                labelFont = new Font("Microsoft YaHei UI", 12 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
                counterFont = new Font("Consolas", 13 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && !IsDisposed)
                {
                    if (menu != null) menu.Dispose();
                    tip.Dispose();
                    titleFont.Dispose(); labelFont.Dispose(); counterFont.Dispose();
                }
                base.Dispose(disposing);
            }

            int D(float units) { return (int)Math.Round(units * scale); }
            int Header { get { return TitleHeight + StripHeight; } }
            int Cols { get { return Math.Max(1, (Width - D(18)) / D(82)); } }
            int Rows { get { return Math.Max(1, (Height - Header - D(16)) / D(82)); } }
            int CellW { get { return (Width - D(18)) / Cols; } }
            int CellH { get { return Math.Min(D(100), (Height - Header - D(16)) / Rows); } }
            int MaxScroll { get { return Math.Max(0, (Paths.Count + Cols - 1) / Cols - Rows); } }
            int First { get { return scroll * Cols; } }
            int Last { get { return Math.Min(Paths.Count, First + Cols * Rows); } }
            Rectangle Cell(int index)
            {
                return new Rectangle(D(9) + index % Cols * CellW, Header + D(5) + (index / Cols - scroll) * CellH, CellW, CellH);
            }

            Rectangle Button(int hit)
            {
                int col = hit == FoldButton ? 1 : hit == MoreButton ? 2 : 3;
                return new Rectangle(Width - D(col * 31 + 7), D(7), D(30), D(30));
            }

            Rectangle ScrollBar()
            {
                int h = Height - Header - D(19);
                int thumb = Math.Max(D(16), h * Rows / (Rows + MaxScroll));
                int y = Header + D(6) + (h - thumb) * scroll / Math.Max(1, MaxScroll);
                return new Rectangle(Width - D(7), y, D(3), thumb);
            }

            int Hit(Point p)
            {
                if (!ClientRectangle.Contains(p)) return None;
                if (p.Y < TitleHeight)
                {
                    if (Button(AddButton).Contains(p)) return AddButton;
                    if (Button(MoreButton).Contains(p)) return MoreButton;
                    if (Button(FoldButton).Contains(p)) return FoldButton;
                    return Title;
                }
                if (p.Y < Header) return TabHit(p);
                if (!host.locked && p.X > Width - D(20) && p.Y > Height - D(20)) return Grip;
                if (MaxScroll > 0 && p.X >= Width - D(10)) return ScrollTrack;
                if (Paths.Count == 0) return Empty;
                for (int i = First; i < Last; i++) if (Cell(i).Contains(p)) return i;
                return None;
            }

            static int Clamp(int value, int low, int high) { return Math.Max(low, Math.Min(value, high)); }
            Rectangle Constrain(Rectangle b)
            {
                Rectangle area = Screen.FromRectangle(b).WorkingArea;
                int w = Clamp(b.Width, Math.Min(D(222), area.Width), area.Width);
                int h = Folded ? Header : Clamp(b.Height, Math.Min(D(146)+StripHeight, area.Height), area.Height);
                return new Rectangle(Clamp(b.X, area.Left, area.Right - w), Clamp(b.Y, area.Top, area.Bottom - h), w, h);
            }

            public void Bind(Group value)
            {
                var previous = group;
                host = value;
                tabs = owner.Tabs(host);
                group = tabs.Find(t=>t.id == host.active) ?? host;
                if (previous != group) { scroll=0; Hover(None); pressed=None; }
                if (!host.hover || !host.visible || owner.suspended) expanded=false;
                Text = host.name;
                BackColor = ColorTranslator.FromHtml(host.background);
                Opacity = host.glass ? 1 : host.opacity/100.0;
                StyleRegion();
                accent = ColorTranslator.FromHtml(group.color);
                if (!host.visible || owner.suspended) { Hide(); return; }
                if (pressed != Title && pressed != Grip)
                    Bounds = Constrain(new Rectangle(host.x, host.y, host.width, host.height));
                scroll = Clamp(scroll, 0, MaxScroll);
                if (!Visible) { useNewPlacement = true; Show(); }
                Invalidate();
            }

            public void Place(IntPtr desktop, bool checkBounds)
            {
                if (group == null || !host.visible || owner.suspended) return;
                CollapseOnLeave();
                if (pressed == Title || pressed == Grip || IsDisposed || !IsHandleCreated) return;
                if (!Visible) { useNewPlacement = true; Show(); }
                Native.Place(Handle, desktop, useNewPlacement, true);
                if (checkBounds || useNewPlacement)
                {
                    float next = Native.WindowScale(Handle, scale);
                    if (next != scale) { scale = next; MakeFonts(); StyleRegion(); Invalidate(); }
                    Rectangle b = Constrain(Bounds);
                    if (b != Bounds) Bounds = b;
                }
                useNewPlacement = false;
            }

            static GraphicsPath Rounded(Rectangle rc, int radius)
            {
                int d = Math.Max(1, Math.Min(Math.Min(rc.Width, rc.Height), radius * 2));
                var path = new GraphicsPath();
                path.AddArc(rc.Left, rc.Top, d, d, 180, 90);
                path.AddArc(rc.Right - d, rc.Top, d, d, 270, 90);
                path.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90);
                path.AddArc(rc.Left, rc.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                if (Width <= 1 || Height <= 1 || WindowState == FormWindowState.Minimized) return;
                StyleRegion();
                if (group != null) scroll = Clamp(scroll, 0, MaxScroll);
            }

            void Fill(Graphics g, Rectangle rc, int radius, Color color)
            {
                using (var fill = new SolidBrush(color))
                using (var p = Rounded(rc, D(radius))) g.FillPath(fill, p);
            }

            void Label(Graphics g, string text, Font font, Color color, Rectangle rc, bool center)
            {
                if (rc.Width <= 0 || rc.Height <= 0) return;
                TextRenderer.DrawText(g, text, font, rc, color, Txt | (center ? TextFormatFlags.HorizontalCenter : 0));
            }

            void PaintButton(Graphics g, int hit)
            {
                var rc = Button(hit);
                bool over = hit == hover;
                if (over) Fill(g, rc, 7, Color.FromArgb(25, Color.White));
                Color icon = over ? Fore : Secondary;
                int x = rc.X + rc.Width / 2, y = rc.Y + rc.Height / 2;
                using (var pen = new Pen(icon, 1.55f * scale))
                using (var brush = new SolidBrush(icon))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    if (hit == AddButton)
                    {
                        g.DrawLine(pen, x - D(5), y, x + D(5), y);
                        g.DrawLine(pen, x, y - D(5), x, y + D(5));
                    }
                    else if (hit == FoldButton)
                    {
                        int dy = Folded ? D(2) : -D(2);
                        g.DrawLines(pen, new Point[] { new Point(x - D(4), y - dy),
                            new Point(x, y + dy), new Point(x + D(4), y - dy) });
                    }
                    else
                    {
                        for (int n = -1; n <= 1; n++)
                            g.FillEllipse(brush, x + D(5) * n - scale * 1.25f, y - scale * 1.25f, scale * 2.5f, scale * 2.5f);
                    }
                }
            }

            void PaintHeader(Graphics g)
            {
                Fill(g, new Rectangle(D(16), D(18), D(8), D(8)), 4, accent);
                string count = Paths.Count.ToString(CultureInfo.InvariantCulture);
                int counterW = Math.Max(D(24), D(10 + count.Length * 8));
                int titleW = Math.Min(TextRenderer.MeasureText(g, host.name, titleFont,
                    new Size(16384, TitleHeight), Txt & ~TextFormatFlags.EndEllipsis).Width + D(4),
                    Button(AddButton).X - D(44) - counterW);
                Label(g, host.name, titleFont, Fore, new Rectangle(D(32), 0, titleW, TitleHeight), false);
                Rectangle number = new Rectangle(D(37) + titleW, D(12), counterW, D(20));
                Fill(g, number, 7, Color.FromArgb(16, Color.White));
                Label(g, count, counterFont, Secondary, number, true);
                if ((group.collectDocuments || group.Smart || group.Mapped) && number.Right + D(71) < Button(AddButton).X)
                {
                    var badge = new Rectangle(number.Right + D(7), D(12), D(62), D(20));
                    Fill(g, badge, 7, Color.FromArgb(24, accent));
                    Label(g, group.Mapped?"只读映射":group.Smart?"智能规则":"自动收集", labelFont, Fore, badge, true);
                }
                PaintButton(g, AddButton); PaintButton(g, MoreButton); PaintButton(g, FoldButton);
                if (Folded) return;
                DrawTabs(g);
                using (var line = new Pen(Color.FromArgb(22, Color.White)))
                    g.DrawLine(line, D(13), Header - 1, Width - D(13), Header - 1);
            }

            void PaintItem(Graphics g, int index)
            {
                Entry item = owner.IconFor(Paths[index]);
                Rectangle cell = Cell(index);
                if (hover == index) Fill(g, Rectangle.Inflate(cell, -D(2), -D(2)), 10, Color.FromArgb(24, Color.White));
                int size = D(36);
                int top = cell.Top + (cell.Height - D(62)) / 2;
                g.DrawImage(item.bitmap, new Rectangle(cell.Left + (cell.Width - size) / 2, top, size, size));
                Label(g, item.name, labelFont, item.missing ? Color.FromArgb(247, 156, 142) : Fore,
                    new Rectangle(cell.Left + D(4), top + size + D(6), cell.Width - D(8), D(20)), true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (group == null || Width < D(80) || Height < D(30)) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(BackColor);
                DrawFrost(g);
                using (var tint = new LinearGradientBrush(ClientRectangle, Color.FromArgb(17, accent),
                    Color.FromArgb(0, accent), 38f)) g.FillRectangle(tint, ClientRectangle);
                PaintHeader(g);
                if (!Folded && Height > Header + D(56))
                {
                    if (Paths.Count == 0)
                    {
                        var box = new Rectangle(D(14), Header + D(12), Width - D(28), Height - Header - D(26));
                        if (hover == Empty) Fill(g, box, 10, Color.FromArgb(10, accent));
                        using (var p = Rounded(box, D(10)))
                        using (var pen = new Pen(Color.FromArgb(66, accent), scale))
                        { pen.DashPattern = new float[] { 4, 4 }; g.DrawPath(pen, p); }
                        int mid = box.Top + box.Height / 2;
                        Label(g, group.Mapped ? "文件夹为空或暂不可用" : group.Smart ? "符合规则的新文件会出现在这里" : group.collectDocuments ? "新放到桌面的文档会出现在这里" : "拖入文件、文件夹或快捷方式", labelFont, Fore,
                            new Rectangle(box.Left, mid - D(22), box.Width, D(20)), true);
                        Label(g, group.Mapped ? "打开文件夹" : "点击选择文件", labelFont, accent,
                            new Rectangle(box.Left, mid + D(2), box.Width, D(20)), true);
                    }
                    else
                    {
                        for (int i = First; i < Last; i++) PaintItem(g, i);
                        if (MaxScroll > 0)
                            Fill(g, ScrollBar(), 2, Color.FromArgb(hover == ScrollTrack ? 172 : 80, Color.White));
                    }
                    if (!host.locked)
                    {
                        using (var pen = new Pen(hover == Grip ? accent : Color.FromArgb(100, Secondary), 1.4f * scale))
                            for (int n = 0; n < 2; n++)
                                g.DrawLine(pen, Width - D(8), Height - D(12 + 4 * n), Width - D(12 + 4 * n), Height - D(8));
                    }
                    if (drop && insert >= 0)
                    {
                        int index = Clamp(insert, First, Last);
                        bool after = index == Last && Last > First;
                        Rectangle cell = Cell(after ? index - 1 : index);
                        Fill(g, new Rectangle((after ? cell.Right : cell.Left) - D(1), cell.Top + D(7), D(3), cell.Height - D(14)), 2, accent);
                    }
                    else if (drop)
                    {
                        var cover = new Rectangle(D(6), Header + D(3), Width - D(12), Height - Header - D(10));
                        Fill(g, cover, 10, Color.FromArgb(235, BackColor));
                        Label(g, "松开以添加到分组", titleFont, accent, cover, true);
                    }
                }
                using (var edge = Rounded(new Rectangle(1, 1, Width - 2, Height - 2), D(Math.Max(0,host.radius-1))))
                using (var stroke = new Pen(drop ? accent : Color.FromArgb(32, Color.White), drop ? D(2) : 1))
                    g.DrawPath(stroke, edge);
            }

            void Run(Action action)
            {
                try { action(); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "桌面分组", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }

            void Hover(int hit)
            {
                if (hover == hit) return;
                hover = hit;
                Cursor = hit == Grip ? Cursors.SizeNWSE : hit == Title && !host.locked ? Cursors.SizeAll :
                    hit == None || hit == Title ? Cursors.Default : Cursors.Hand;
                string text = "";
                switch (hit)
                {
                    case Title: text = group.name + (group.collectDocuments ? " · 自动收集桌面文档" : "") +
                        (host.locked ? " · 位置已锁定" : " · 拖动移动") + " · 右键新建或编辑分组"; break;
                    case FoldButton: text = Folded ? "展开" : "折叠"; break;
                    case MoreButton: text = "分组选项、打开管理器或退出 OrbitDesk"; break;
                    case TabMenu: text = "标签列表、添加标签与文件夹映射"; break;
                    case AddButton: text = group.Mapped ? "新建标签" : "添加文件或快捷方式"; break;
                    case Grip: text = "拖动调整大小"; break;
                    case ScrollTrack: text = "滚动浏览"; break;
                    default:
                        if (hit <= TabBase && TabBase-hit<tabs.Count) text=tabs[TabBase-hit].name;
                        else if (hit >= 0 && hit < Paths.Count)
                        {
                            string path = Paths[hit];
                            text = group.Mapped ? path + "\n只读映射" : path + (DesktopIconFilter.IsDesktopFile(path)
                                ? "\n拖到桌面空白处还原图标" : "\n拖到桌面空白处可移除引用，原文件位置不变");
                        }
                        break;
                }
                tip.SetToolTip(this, text);
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (pressed == None) Hover(None);
            }

            void ScrollTo(int row)
            {
                scroll = Clamp(row, 0, MaxScroll);
                Hover(None);
                Invalidate();
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                if (!Folded && e.Y>=TitleHeight && e.Y<Header)
                    Run(()=>SelectTab(tabs[(tabs.IndexOf(group)+tabs.Count-Math.Sign(e.Delta))%tabs.Count]));
                else if (!Folded) ScrollTo(scroll - Math.Sign(e.Delta));
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                pressed = Hit(e.Location);
                pressAt = Cursor.Position;
                initial = Bounds;
                if (pressed == ScrollTrack)
                {
                    Rectangle bar = ScrollBar();
                    if (e.Y < bar.Top) ScrollTo(scroll - Rows);
                    else if (e.Y >= bar.Bottom) ScrollTo(scroll + Rows);
                    initialScroll = scroll;
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (e.Button != MouseButtons.Left || pressed == None) { Hover(Hit(e.Location)); return; }
                int dx = Cursor.Position.X - pressAt.X, dy = Cursor.Position.Y - pressAt.Y;
                if (pressed == Title && !host.locked)
                {
                    Rectangle b = initial;
                    b.Offset(dx, dy);
                    var area = Screen.FromRectangle(b).WorkingArea;
                    if (Math.Abs(b.Left - area.Left) < D(9)) b.X = area.Left;
                    if (Math.Abs(b.Top - area.Top) < D(9)) b.Y = area.Top;
                    if (Math.Abs(b.Right - area.Right) < D(9)) b.X = area.Right - b.Width;
                    if (Math.Abs(b.Bottom - area.Bottom) < D(9)) b.Y = area.Bottom - b.Height;
                    Location = b.Location;
                }
                else if (pressed == Grip && !host.locked)
                {
                    Rectangle area = Screen.FromPoint(initial.Location).WorkingArea;
                    Width = Clamp(initial.Width + dx, D(222), area.Right - initial.Left);
                    Height = Clamp(initial.Height + dy, D(146)+StripHeight, area.Bottom - initial.Top);
                }
                else if (pressed == ScrollTrack)
                {
                    int extent = Math.Max(1, Height - Header - D(19) - ScrollBar().Height);
                    ScrollTo(initialScroll + (int)Math.Round((double)dy * MaxScroll / extent));
                }
                else if (!group.Mapped && pressed >= 0 && pressed < Paths.Count && (Math.Abs(dx) >= D(5) || Math.Abs(dy) >= D(5)))
                {
                    Group source = group;
                    string reference = source.paths[pressed];
                    pressed = None;
                    Capture = false;
                    Run(() => DragReference(source, reference));
                }
            }

            void DragReference(Group source, string reference)
            {
                owner.dragGroup = source.id;
                owner.dragPath = reference;
                dragging = true;
                returnPoint = null;
                blankFeedback = false;
                lastFeedback = unchecked(Environment.TickCount - 100);
                tip.Active = false;
                try
                {
                    // Private marker only. Do not expose FileDrop, a filesystem
                    // path or a Shell IDList to Explorer or any other application.
                    var data = new DataObject();
                    data.SetData(owner.dragFormat, false, "move");
                    DoDragDrop(data, DragDropEffects.Move);
                }
                finally
                {
                    owner.dragGroup = owner.dragPath = null;
                    dragging = false;
                    if (!IsDisposed) { Hover(None); tip.Active = true; }
                }
                if (!returnPoint.HasValue || IsDisposed || !source.visible ||
                    !source.paths.Contains(reference, PathComparer)) return;
                returnPoint = null;
                if (!DesktopIconFilter.IsDesktopFile(reference))
                {
                    string prompt = "从分组移除“" + ItemName(reference) + "”的引用？\n\n"
                        + "此文件不在桌面上。原文件会保留在原位置，不会移动或复制到桌面。";
                    if (MessageBox.Show(this, prompt, "移除分组引用", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                }
                owner.RemoveReference(source, reference);
            }

            protected override void OnQueryContinueDrag(QueryContinueDragEventArgs e)
            {
                base.OnQueryContinueDrag(e);
                if (!dragging) return;
                returnPoint = null;
                const int left = 1, otherButtons = 2 | 16 | 32 | 64;
                if (e.EscapePressed || e.Action == DragAction.Cancel || (e.KeyState & otherButtons) != 0)
                {
                    e.Action = DragAction.Cancel;
                    return;
                }
                if ((e.KeyState & left) != 0) return;
                Point cursor = Cursor.Position;
                IntPtr target = Native.WindowAt(cursor);
                if (owner.frames.Values.Any(f => f.Visible && f.IsHandleCreated && f.Handle == target))
                {
                    e.Action = DragAction.Drop; // The destination frame owns reordering.
                    return;
                }
                // Cancel the OLE transfer before Explorer can act. Only a deliberate
                // left release on verified background can trigger local restoration.
                e.Action = DragAction.Cancel;
                if (Native.BlankDesktop(cursor)||owner.desktopIcons.IsVacatedCell(cursor)) returnPoint = cursor;
            }

            protected override void OnGiveFeedback(GiveFeedbackEventArgs e)
            {
                base.OnGiveFeedback(e);
                if (!dragging || e.Effect != DragDropEffects.None) return;
                int now = Environment.TickCount;
                if (unchecked(now - lastFeedback) >= 60)
                {
                    lastFeedback = now;
                    blankFeedback = Native.BlankDesktop(Cursor.Position)||owner.desktopIcons.IsVacatedCell(Cursor.Position);
                }
                if (blankFeedback)
                {
                    e.UseDefaultCursors = false;
                    Cursor.Current = Cursors.Hand;
                }
            }

            void StoreBounds()
            {
                Bounds = Constrain(Bounds);
                if (Bounds == initial) return;
                owner.Change(delegate
                {
                    host.x = Left; host.y = Top; host.width = Width;
                    if (!Folded) host.height = Height;
                });
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                int hit = Hit(e.Location);
                int down = pressed;
                pressed = None;
                if (e.Button == MouseButtons.Right) { ShowOptions(hit, e.Location); return; }
                if (e.Button != MouseButtons.Left) return;
                if (down == Title || down == Grip) { Run(StoreBounds); return; }
                if (down != hit) return;
                switch (hit)
                {
                    case AddButton: if(group.Mapped) ShowTabMenu(); else Run(PickFiles); break;
                    case Empty: if(group.Mapped) Run(()=>owner.OpenMapping(group)); else Run(PickFiles); break;
                    case TabMenu: ShowTabMenu();break;
                    default: if(hit<=TabBase && TabBase-hit<tabs.Count) Run(()=>SelectTab(tabs[TabBase-hit])); break;
                    case FoldButton: Run(Fold); break;
                    case MoreButton: ShowOptions(None, e.Location); break;
                }
            }

            void Fold() { owner.Change(delegate { host.compact=!Folded; host.hover=false; }); }

            protected override void OnMouseDoubleClick(MouseEventArgs e)
            {
                base.OnMouseDoubleClick(e);
                if (e.Button != MouseButtons.Left) return;
                int hit = Hit(e.Location);
                pressed = None;
                if (hit == Title) Run(Fold);
                else if (hit >= 0) Run(() => owner.Launch(group, Paths[hit], false));
            }

            bool Internal(DragEventArgs e)
            {
                return owner.dragPath != null && e.Data != null && e.Data.GetDataPresent(owner.dragFormat, false);
            }

            void CheckDrop(DragEventArgs e)
            {
                int at = -1;
                e.Effect = DragDropEffects.None;
                if (group.Mapped) return;
                if (Internal(e))
                {
                    Point p = PointToClient(new Point(e.X, e.Y));
                    int index = Hit(p);
                    at = index < 0 ? Paths.Count : index + (p.X >= Cell(index).X + CellW / 2 ? 1 : 0);
                    e.Effect = DragDropEffects.Move;
                }
                else if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    // Never advertise Move to Explorer. Even a cancelled operation
                    // must not cause a source to delete the original files.
                    if ((e.AllowedEffect & DragDropEffects.Link) != 0) e.Effect = DragDropEffects.Link;
                    else if ((e.AllowedEffect & DragDropEffects.Copy) != 0) e.Effect = DragDropEffects.Copy;
                }
                bool active = e.Effect != DragDropEffects.None;
                if (drop != active || insert != at) { drop = active; insert = at; Invalidate(); }
            }

            protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); ExpandOnEnter(); CheckDrop(e); }
            protected override void OnDragOver(DragEventArgs e) { base.OnDragOver(e); CheckDrop(e); }
            protected override void OnDragLeave(EventArgs e)
            {
                base.OnDragLeave(e); drop = false; insert = -1; Invalidate();
            }

            protected override void OnDragDrop(DragEventArgs e)
            {
                base.OnDragDrop(e);
                CheckDrop(e);
                int at = insert;
                drop = false; insert = -1; Invalidate();
                if (e.Effect == DragDropEffects.None) return;
                Run(delegate
                {
                    if (Internal(e)) owner.Reorder(owner.Find(owner.dragGroup), owner.dragPath, group, at);
                    else
                    {
                        var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                        if (paths != null) owner.Add(group, paths);
                    }
                });
            }

            void PickFiles()
            {
                using (var dialog = new OpenFileDialog { Title = "添加到「" + group.name + "」",
                    DereferenceLinks = false, Multiselect = true, Filter = "所有文件 (*.*)|*.*",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
                    if (dialog.ShowDialog(this) == DialogResult.OK) owner.Add(group, dialog.FileNames);
            }

            void PickFolder()
            {
                using (var dialog = new FolderBrowserDialog { Description = "选择要加入分组的文件夹", ShowNewFolderButton = false })
                    if (dialog.ShowDialog(this) == DialogResult.OK) owner.Add(group, new[] { dialog.SelectedPath });
            }

            // Direct desktop editor, independent of the manager window's visibility.
            void EditGroup(bool create, bool newTab = false)
            {
                string[] palette = { "#54dfbd", "#66adff", "#a996ff", "#f09fd2",
                    "#f78980", "#f4bb63", "#97da7a", "#9aabc6" };
                string chosen = create ? palette[owner.groups.Count % palette.Length] : group.color.ToLowerInvariant();
                if (!palette.Contains(chosen)) palette[0] = chosen;
                using (var font = new Font("Microsoft YaHei UI", 13 * scale, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var dialog = new Form {
                    Text = newTab ? "新建标签" : create ? "新建桌面分组" : group.IsTab ? "编辑标签" : "编辑桌面分组",
                    AutoScaleMode = AutoScaleMode.None, StartPosition = FormStartPosition.Manual,
                    FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                    ShowInTaskbar = false, ShowIcon = false, BackColor = BackColor, ForeColor = Fore,
                    Font = font, ClientSize = new Size(D(360), D(271))
                })
                {
                    Rectangle area = Screen.FromControl(this).WorkingArea;
                    dialog.Location = new Point(
                        Clamp(Left + (Width - dialog.Width) / 2, area.Left, area.Right - dialog.Width),
                        Clamp(Top + (Height - dialog.Height) / 2, area.Top, area.Bottom - dialog.Height));
                    dialog.Controls.Add(new Label { Text = "分组名称", AutoSize = true, ForeColor = Secondary,
                        Location = new Point(D(18), D(15)) });
                    var entry = new Panel { BackColor = Color.FromArgb(38, 47, 61),
                        Bounds = new Rectangle(D(20), D(40), D(320), D(34)) };
                    var name = new TextBox {
                        Text = newTab ? "新标签" : create ? "新分组" : group.name, MaxLength = 64, BorderStyle = BorderStyle.None,
                        BackColor = entry.BackColor, ForeColor = Fore, Bounds = new Rectangle(D(9), D(8), D(301), D(20))
                    };
                    entry.Controls.Add(name);
                    dialog.Controls.Add(entry);
                    dialog.Controls.Add(new Label { Text = "标识颜色", AutoSize = true, ForeColor = Secondary,
                        Location = new Point(D(18), D(89)) });
                    var swatches = new List<Button>();
                    for (int i = 0; i < palette.Length; i++)
                    {
                        string color = palette[i];
                        var swatch = new Button {
                            AccessibleName = "颜色 " + color, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                            Bounds = new Rectangle(D(18 + i * 41), D(111), D(36), D(36))
                        };
                        swatch.FlatAppearance.BorderSize = 0;
                        swatch.Click += delegate { chosen = color; foreach (var b in swatches) b.Invalidate(); };
                        swatch.Paint += delegate(object sender, PaintEventArgs e)
                        {
                            Graphics g = e.Graphics;
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            using (var fill = new SolidBrush(ColorTranslator.FromHtml(color)))
                                g.FillEllipse(fill, D(4), D(4), D(28), D(28));
                            if (chosen != color) return;
                            using (var pen = new Pen(BackColor, 2.2f * scale))
                            {
                                pen.StartCap = pen.EndCap = LineCap.Round;
                                g.DrawLines(pen, new[] { new Point(D(12),D(18)), new Point(D(16),D(22)), new Point(D(24),D(14)) });
                            }
                        };
                        swatches.Add(swatch);
                        dialog.Controls.Add(swatch);
                    }
                    var collect = new CheckBox { Enabled = create || !group.Mapped, Text = "自动收集桌面文档", Checked = !create && group.collectDocuments,
                        ForeColor = Fore, Cursor = Cursors.Hand, AutoSize = true, Location = new Point(D(20), D(154)) };
                    var hint = new Label { ForeColor = Secondary, Font = labelFont,
                        Bounds = new Rectangle(D(18), D(181), D(325), D(34)) };
                    Action explain = delegate
                    {
                        bool transfer = owner.collecting != null && (create || owner.collecting != group);
                        hint.Text = collect.Checked && transfer ? "原分组将停止自动收集，已有图标留在原框内。" :
                            "收集未分组的 PDF、Word、表格等。拖回桌面可排除。";
                    };
                    collect.CheckedChanged += delegate
                    {
                        if (create && collect.Checked && (name.Text == "新分组" || string.IsNullOrWhiteSpace(name.Text)))
                            name.Text = "文档";
                        explain();
                    };
                    explain();
                    dialog.Controls.Add(collect); dialog.Controls.Add(hint);
                    var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel,
                        FlatStyle = FlatStyle.Flat, BackColor = entry.BackColor, Cursor = Cursors.Hand,
                        Bounds = new Rectangle(D(152), D(218), D(84), D(34)) };
                    var save = new Button { Text = newTab ? "创建标签" : create ? "创建分组" : "保存修改", DialogResult = DialogResult.OK,
                        FlatStyle = FlatStyle.Flat, BackColor = ColorTranslator.FromHtml("#54dfbd"),
                        ForeColor = BackColor, Cursor = Cursors.Hand, Bounds = new Rectangle(D(246), D(218), D(94), D(34)) };
                    cancel.FlatAppearance.BorderSize = save.FlatAppearance.BorderSize = 0;
                    dialog.Controls.Add(cancel); dialog.Controls.Add(save);
                    dialog.AcceptButton = save; dialog.CancelButton = cancel;
                    name.TextChanged += delegate { save.Enabled = !string.IsNullOrWhiteSpace(name.Text); };
                    dialog.Shown += delegate { name.Focus(); name.SelectAll(); };
                    Native.DarkTitle(dialog.Handle);
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    owner.Handle(newTab ? "fences.newTab" : create ? "fences.create" : "fences.edit",
                        new Dictionary<string, object> { { "id", group.id }, { "name", name.Text }, { "color", chosen },
                            { "collectDocuments", collect.Checked } });
                }
            }

            bool ConfirmRecycle(RecycleTarget target)
            {
                string detail = target.Folder ? "整个文件夹及其全部内容都会移到 Windows 回收站。" :
                    target.Shortcut ? "只回收快捷方式，目标文件或应用会保留。" :
                    "原文件将移到 Windows 回收站，可在回收站里还原。";
                if (!DesktopIconFilter.IsDesktopFile(target.FullPath)) detail += "\r\n请注意，此项目位于桌面以外。";
                using (var dialog = new Form {
                    Text = "移到回收站", AutoScaleMode = AutoScaleMode.None, Font = labelFont,
                    FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                    StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, ShowIcon = false,
                    BackColor = BackColor, ForeColor = Fore, ClientSize = new Size(D(434), D(266))
                })
                {
                    var area = Screen.FromControl(this).WorkingArea;
                    dialog.Location = new Point(Clamp(Left+(Width-dialog.Width)/2,area.Left,area.Right-dialog.Width),
                        Clamp(Top+(Height-dialog.Height)/2,area.Top,area.Bottom-dialog.Height));
                    dialog.Controls.Add(new Label { Text = "将这个" + target.Kind + "移到回收站？", Font = titleFont,
                        Bounds = new Rectangle(D(20), D(18), D(394), D(26)) });
                    dialog.Controls.Add(new Label { Text = PathCodec.Display(Path.GetFileName(target.FullPath)),
                        AutoEllipsis = true, UseMnemonic = false, ForeColor = accent,
                        Bounds = new Rectangle(D(20), D(53), D(394), D(23)) });
                    dialog.Controls.Add(new TextBox { Text = PathCodec.Display(target.FullPath), Multiline = true,
                        BorderStyle = BorderStyle.None, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
                        BackColor = BackColor, ForeColor = Secondary, TabStop = false,
                        Bounds = new Rectangle(D(22), D(79), D(390), D(65)) });
                    dialog.Controls.Add(new Label { Text = detail, ForeColor = Fore,
                        Bounds = new Rectangle(D(20), D(151), D(394), D(54)) });
                    var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel,
                        FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(43,52,66), Cursor = Cursors.Hand,
                        Bounds = new Rectangle(D(196), D(213), D(92), D(34)) };
                    var move = new Button { Text = "移到回收站", DialogResult = DialogResult.OK, ForeColor = BackColor,
                        FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(249,158,144), Cursor = Cursors.Hand,
                        Bounds = new Rectangle(D(298), D(213), D(116), D(34)) };
                    cancel.FlatAppearance.BorderSize = move.FlatAppearance.BorderSize = 0;
                    dialog.Controls.Add(cancel); dialog.Controls.Add(move);
                    dialog.CancelButton = cancel; dialog.AcceptButton = cancel;
                    dialog.Shown += delegate { cancel.Focus(); };
                    Native.DarkTitle(dialog.Handle);
                    return dialog.ShowDialog(this) == DialogResult.OK;
                }
            }

            ToolStripMenuItem Option(ToolStripItemCollection items, string name, Action action)
            {
                var item = new ToolStripMenuItem(name) { ForeColor = Fore, BackColor = BackColor, Padding = new Padding(6, 4, 12, 4) };
                item.Click += delegate { Run(action); };
                items.Add(item);
                return item;
            }

            sealed class MenuColors : ProfessionalColorTable
            {
                readonly Color selected = Color.FromArgb(49, 61, 76);
                public override Color MenuItemSelected { get { return selected; } }
                public override Color MenuItemBorder { get { return selected; } }
                public override Color MenuBorder { get { return Color.FromArgb(60, 72, 90); } }
                public override Color SeparatorDark { get { return Color.FromArgb(51, 62, 75); } }
                public override Color SeparatorLight { get { return SeparatorDark; } }
                public override Color ToolStripDropDownBackground { get { return Color.FromArgb(19, 24, 34); } }
            }

            internal ContextMenuStrip BuildOptions(int hit)
            {
                if (menu != null) menu.Dispose();
                menu = new ContextMenuStrip { ShowImageMargin = false, BackColor = BackColor,
                    Renderer = new ToolStripProfessionalRenderer(new MenuColors()) };
                var items = menu.Items;
                if (hit >= 0 && hit < Paths.Count)
                {
                    string path = Paths[hit];
                    Option(items, "打开", () => owner.Launch(group, path, false));
                    Option(items, "打开所在位置", () => owner.Launch(group, path, true));
                    Option(items, "复制路径", () => Clipboard.SetText(path));
                    if(group.Mapped){ Option(items,"打开映射文件夹",()=>owner.OpenMapping(group)); return menu; }
                    items.Add(new ToolStripSeparator());
                    if (hit != 0) Option(items, "移到最前", () => { owner.Reorder(group, path, group, 0); ScrollTo(0); });
                    if (owner.groups.Any(t=>t!=group && !t.Mapped))
                    {
                        var move = Option(items, "移到其他分组", delegate { });
                        move.DropDown.BackColor = BackColor;
                        move.DropDown.Renderer = menu.Renderer;
                        ((ToolStripDropDownMenu)move.DropDown).ShowImageMargin = false;
                        foreach (Group other in owner.groups.Where(g => g != group && !g.Mapped))
                        {
                            Group dest = other;
                            Option(move.DropDownItems, ((dest.IsTab?owner.Container(dest).name+" / ":"")+dest.name).Replace("&", "&&"), () => owner.Reorder(group, path, dest, dest.paths.Count));
                        }
                    }
                    bool desktop = DesktopIconFilter.IsDesktopFile(path);
                    Option(items, desktop ? "还原到桌面" : "移除引用（保留原文件）",
                        () => owner.RemoveReference(group, path)).ForeColor = accent;
                    items.Add(new ToolStripSeparator());
                    string groupId = group.id;
                    var recycle = Option(items, "移到回收站…", () => owner.RecycleMember(groupId, path, ConfirmRecycle));
                    recycle.ForeColor = Color.FromArgb(249, 158, 144);
                    recycle.Enabled = Exists(path);
                    recycle.ToolTipText = "确认后回收原项目。快捷方式只回收自身。";
                }
                else
                {
                    if(group.Mapped) Option(items,"打开映射文件夹",()=>owner.OpenMapping(group));
                    else {
                        Option(items, "添加文件…", PickFiles);
                        Option(items, "添加文件夹…", PickFolder);
                    }
                    FillTabs(Submenu(items,"标签与映射").DropDownItems);
                    items.Add(new ToolStripSeparator());
                    Option(items, "新建桌面分组…", () => EditGroup(true));
                    Option(items, group.IsTab?"编辑当前标签…":"编辑桌面分组…", () => EditGroup(false));
                    if(owner.OpenGroups!=null) Option(items,"智能规则、外观与布局…",owner.OpenGroups);
                    if(!group.Mapped){
                    var rule = Option(items, group.collectDocuments ? "停止自动收集文档" : "自动收集桌面文档",
                        () => owner.Change(() => owner.SetCollection(group, !group.collectDocuments)));
                    rule.ToolTipText = group.collectDocuments ? "保留已经收集的图标" :
                        owner.collecting != null ? "已有图标留在原框内，今后由此框收集" : "收集桌面上未分组的文档，拖出后可排除";
                    }
                    items.Add(new ToolStripSeparator());
                    Option(items, Folded ? "展开分组" : "折叠分组", Fold);
                    Option(items, host.hover?"关闭悬停展开":"启用悬停展开",()=>owner.Change(delegate {host.hover=!host.hover;host.compact=false;}));
                    Option(items, host.locked ? "解锁位置" : "锁定位置", () => owner.Change(() => host.locked = !host.locked));
                    Option(items, "刷新图标", delegate
                    {
                        if(group.Mapped)owner.ReadMapping(group);
                        foreach (string path in Paths) owner.Forget(path);
                        Invalidate();
                        if (owner.changed != null) owner.changed();
                    });
                    items.Add(new ToolStripSeparator());
                    Option(items, "隐藏分组", () => owner.Change(() => host.visible = false));
                    if (owner.OpenManager != null || owner.ExitApplication != null) items.Add(new ToolStripSeparator());
                    if (owner.OpenManager != null) Option(items, "打开组件管理器", owner.OpenManager);
                    if (owner.ExitApplication != null) Option(items, "退出 OrbitDesk", owner.ExitApplication);
                }
                return menu;
            }
            void ShowOptions(int hit, Point at)
            {
                BuildOptions(hit).Show(this, at);
            }
        }
    }
}
