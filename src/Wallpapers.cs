using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OrbitDesk
{
    // The browser gets opaque image IDs, never arbitrary read/delete paths.
    public sealed partial class Wallpapers
    {
        readonly object gate = new object();
        readonly string builtin, panoramas, user, cache, history, windows;
        readonly Dictionary<string, Picture> byPath =
            new Dictionary<string, Picture>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Picture> byId = new Dictionary<string, Picture>();

        static readonly string[] fitNames = { "center", "tile", "stretch", "fit", "fill", "span" };
        static readonly string[] extensions = { ".jpg", ".jpeg", ".png", ".bmp" };
        static readonly string[] titles = {
            "紫霞", "深蓝光晕", "日落余辉", "绿野极光",
            "彩绸", "烈焰", "流动光谱", "琥珀",
            "清晨湖畔", "雪松倒影", "暮色山川", "静谧沙丘",
            "冰川蓝", "松针绿", "樱花粉", "雾银"
        };

        sealed class Picture
        {
            public string Id, Path, Name, Category, Thumb;
            public int Width, Height, Orientation;
            public bool Custom, Panorama;
            public string Style;
            public long Size;
            public DateTime Stamp;
        }

        sealed class WallpaperError : Exception
        {
            public WallpaperError(string message) : base(message) { }
        }

        public Wallpapers(string dataFolder)
        {
            builtin = Path.Combine(dataFolder, "Builtin");
            panoramas = Path.Combine(builtin, "Dual4K");
            windows = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Web\Wallpaper");
            user = Path.Combine(dataFolder, "Wallpapers");
            cache = Path.Combine(dataFolder, "WallpaperCache");
            history = Path.Combine(dataFolder, "wallpaper-history.json");
            Directory.CreateDirectory(user);
            Directory.CreateDirectory(cache);
            LoadSchedule(dataFolder);
        }

        public object Handle(string command, Dictionary<string, object> args)
        {
            try
            {
                // Don't hold the lock during the nested message loop of a file picker.
                if (command == "wall.import")
                {
                    using (var dialog = new OpenFileDialog {
                        Title = "导入桌面图片", Multiselect = true, CheckFileExists = true, RestoreDirectory = true,
                        Filter = "桌面图片 (*.jpg, *.jpeg, *.png, *.bmp)|*.jpg;*.jpeg;*.png;*.bmp"
                    })
                    {
                        if (dialog.ShowDialog() != DialogResult.OK) return "";
                        lock (gate) return Import(dialog.FileNames);
                    }
                }
                lock (gate)
                {
                    if (command == "wall.list") return Gallery(ReadDesktop());
                    if (command == "wall.restore") return Restore();
                    if (command == "wall.planStart") return StartSchedule(Arg(args,"spec"));
                    if (command == "wall.planStop") return StopSchedule();
                    if (command == "wall.pair") return ApplyPair(Lookup(Arg(args,"first")),Lookup(Arg(args,"second")));
                    Picture picture = Lookup(Arg(args, "id"));
                    switch (command)
                    {
                        case "wall.preview": return DataUrl(Encode(picture, picture.Panorama ? 2880 : 1800));
                        case "wall.apply": return Apply(picture, Arg(args, "fit"));
                        case "wall.delete": return Delete(picture);
                        default: throw new WallpaperError("无法识别此壁纸操作。");
                    }
                }
            }
            catch (WallpaperError) { throw; }
            catch (COMException ex)
            {
                throw new WallpaperError("Windows 无法完成壁纸操作，请检查系统个性化设置。错误码 " +
                    ex.ErrorCode.ToString("X8"));
            }
            catch (UnauthorizedAccessException) { throw new WallpaperError("没有权限访问图片或本地图库。"); }
            catch (IOException) { throw new WallpaperError("无法读写图片，请确认文件仍然存在并检查可用空间。"); }
            catch (Exception) { throw new WallpaperError("无法处理这张图片，请换一张 JPG、PNG 或 BMP 图片。"); }
        }

        static string Arg(Dictionary<string, object> args, string key)
        {
            object val;
            return args != null && args.TryGetValue(key, out val) ? Convert.ToString(val) : "";
        }

        static bool Supported(string path)
        {
            return extensions.Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        static string HashFile(string path)
        {
            using (var input = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        }

        static string DataUrl(byte[] bytes)
        {
            return "data:image/jpeg;base64," + Convert.ToBase64String(bytes);
        }

        static string Inspect(Picture p)
        {
            var f = new FileInfo(p.Path);
            if (!f.Exists || f.Length == 0 || f.Length > 100L * 1024 * 1024)
                throw new WallpaperError("请选择不超过 100 MB 的有效图片。");
            p.Size = f.Length;
            p.Stamp = f.LastWriteTimeUtc;
            p.Orientation = 1;
            string format;
            using (var input = f.OpenRead())
            {
                var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                if (!(decoder is JpegBitmapDecoder || decoder is PngBitmapDecoder || decoder is BmpBitmapDecoder))
                    throw new WallpaperError("仅支持 JPG、PNG 或 BMP 格式的图片。");
                format = decoder is JpegBitmapDecoder ? ".jpg" : decoder is PngBitmapDecoder ? ".png" : ".bmp";
                BitmapFrame frame = decoder.Frames[0];
                int w = frame.PixelWidth, h = frame.PixelHeight;
                if (w < 1 || h < 1 || w > 32768 || h > 32768 || (long)w * h > 100000000)
                    throw new WallpaperError("图片尺寸超出范围，请选择一亿像素以内的图片。");
                if (decoder is JpegBitmapDecoder)
                {
                    try
                    {
                        var meta = frame.Metadata as BitmapMetadata;
                        if (meta != null)
                        {
                            int orientation = Convert.ToInt32(meta.GetQuery("/app1/ifd/{ushort=274}"));
                            if (orientation >= 1 && orientation <= 8) p.Orientation = orientation;
                        }
                    }
                    catch { /* Some JPEGs have incomplete EXIF metadata. */ }
                }
                p.Width = p.Orientation >= 5 ? h : w;
                p.Height = p.Orientation >= 5 ? w : h;
            }
            p.Id = HashFile(p.Path);
            return format;
        }

        // WIC can decode JPEGs directly at reduced resolution. Always detach
        // pixels from the stream so gallery previews never lock a user's file.
        static byte[] Encode(Picture p, int edge)
        {
            var image = new BitmapImage();
            using (var input = File.OpenRead(p.Path))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.StreamSource = input;
                int w = p.Orientation >= 5 ? p.Height : p.Width;
                int h = p.Orientation >= 5 ? p.Width : p.Height;
                if (w > edge || h > edge)
                {
                    if (w >= h) image.DecodePixelWidth = edge;
                    else image.DecodePixelHeight = edge;
                }
                switch (p.Orientation)
                {
                    case 3: case 4: image.Rotation = Rotation.Rotate180; break;
                    case 5: case 6: image.Rotation = Rotation.Rotate90; break;
                    case 7: case 8: image.Rotation = Rotation.Rotate270; break;
                }
                image.EndInit();
                image.Freeze();
            }
            BitmapSource source = image;
            if (p.Orientation == 2 || p.Orientation == 4 || p.Orientation == 5 || p.Orientation == 7)
                source = new TransformedBitmap(image, new ScaleTransform(-1, 1));
            var encoder = new JpegBitmapEncoder { QualityLevel = edge > 600 ? 92 : 86 };
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                return stream.ToArray();
            }
        }

        string ThumbFile(Picture p) { return Path.Combine(cache, p.Id + ".jpg"); }

        void LoadThumb(Picture p, bool cacheOnDisk)
        {
            if (p.Thumb != null) return;
            string dest = ThumbFile(p);
            if (cacheOnDisk)
            {
                try
                {
                    var info = new FileInfo(dest);
                    if (info.Exists && info.Length > 4 && info.Length < 1024 * 1024)
                    {
                        byte[] raw = File.ReadAllBytes(dest);
                        if (raw[0] == 255 && raw[1] == 216 && raw[raw.Length - 2] == 255 && raw[raw.Length - 1] == 217)
                        {
                            p.Thumb = DataUrl(raw);
                            return;
                        }
                    }
                }
                catch (IOException) { }
            }
            byte[] bytes = Encode(p, p.Panorama ? 1152 : 560);
            p.Thumb = DataUrl(bytes);
            if (cacheOnDisk)
            {
                try { File.WriteAllBytes(dest, bytes); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        static IEnumerable<string> Files(string folder, bool recursive)
        {
            if (!Directory.Exists(folder)) return new string[0];
            try
            {
                return Directory.GetFiles(folder, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                    .Where(Supported).OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
            }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        // Only files written by our importer are managed, even in the custom folder.
        static bool Managed(string path)
        {
            string file = Path.GetFileNameWithoutExtension(path);
            Guid key;
            return file.Length > 33 && file[32] == '_' && Guid.TryParseExact(file.Substring(0, 32), "N", out key);
        }

        static void AssignName(Picture p, bool custom, bool system)
        {
            string name = Path.GetFileNameWithoutExtension(p.Path);
            p.Custom = custom;
            p.Name = custom ? name.Substring(33) : name;
            p.Category = custom ? "我的" : system ? "系统" : "风景";
            if (!system) return;
            int n;
            if (name.StartsWith("img", StringComparison.OrdinalIgnoreCase) && Int32.TryParse(name.Substring(3), out n))
            {
                if (n >= 20 && n <= 35)
                {
                    p.Name = titles[n - 20];
                    p.Category = n >= 28 && n <= 31 ? "风景" : "抽象";
                }
                else if (n == 0 || n == 14) p.Name = "绽放 · 浅色";
                else if (n == 19) p.Name = "绽放 · 深色";
                else p.Name = "Windows 风光 " + n;
            }
        }

        static bool Fresh(Picture p)
        {
            var f = new FileInfo(p.Path);
            return f.Exists && f.LastWriteTimeUtc == p.Stamp && f.Length == p.Size;
        }

        void Scan()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            byId.Clear();
            var files = Files(builtin, false).Concat(Files(panoramas, false)).Concat(Files(windows, true))
                .Concat(Files(user, false).Where(Managed));
            foreach (string path in files)
            {
                try
                {
                    Picture p;
                    if (!byPath.TryGetValue(path, out p) || !Fresh(p))
                    {
                        bool custom = Path.GetDirectoryName(path).Equals(user, StringComparison.OrdinalIgnoreCase);
                        bool system = path.StartsWith(windows + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                        p = new Picture { Path = path };
                        AssignName(p, custom, system);
                        Inspect(p);
                        if (String.Equals(Path.GetDirectoryName(path), panoramas, StringComparison.OrdinalIgnoreCase))
                        {
                            string[] parts = p.Name.Split(new[]{'-'}, 3);
                            if (parts.Length != 3 || p.Width != 7680 || p.Height != 2160) continue;
                            p.Name = parts[2];
                            p.Panorama = true;
                            p.Style = parts[1];
                            p.Category = "双屏 4K";
                        }
                        if (system && (p.Width < 800 || p.Height < 450)) continue;
                    }
                    if (byId.ContainsKey(p.Id)) p.Thumb = byId[p.Id].Thumb;
                    else
                    {
                        LoadThumb(p, true);
                        byId.Add(p.Id, p);
                    }
                    seen.Add(path);
                    byPath[path] = p;
                }
                catch (Exception) { /* Bad or disappearing files shouldn't block the rest of the gallery. */ }
            }
            foreach (string stale in byPath.Keys.Where(path => !seen.Contains(path)).ToList()) byPath.Remove(stale);
        }

        Picture Lookup(string id)
        {
            Picture p;
            if (!byId.TryGetValue(id, out p) || !Fresh(p)) Scan();
            if (!byId.TryGetValue(id, out p) || !Fresh(p))
                throw new WallpaperError("图片已被移动或删除，请刷新图库。");
            return p;
        }

        object Gallery(DesktopState desktop)
        {
            Scan();
            string current = "", currentThumb = "";
            string path = desktop == null ? null : desktop.Paths.FirstOrDefault();
            if (!String.IsNullOrEmpty(path))
            {
                try
                {
                    Picture currentPicture;
                    if (!byPath.TryGetValue(path, out currentPicture) && File.Exists(path))
                    {
                        currentPicture = new Picture { Path = path };
                        Inspect(currentPicture);
                        LoadThumb(currentPicture, false);
                    }
                    if (currentPicture != null)
                    {
                        currentThumb = currentPicture.Thumb;
                        if (byId.ContainsKey(currentPicture.Id)) current = currentPicture.Id;
                    }
                }
                catch (Exception) { /* A missing current image does not prevent choosing a new one. */ }
            }
            var items = byId.Values.OrderBy(p => p.Custom ? 1 : p.Path.StartsWith(builtin, StringComparison.OrdinalIgnoreCase) ? 0 :
                    p.Category == "风景" ? 2 : p.Category == "抽象" ? 3 : 4)
                .ThenByDescending(p => p.Custom ? p.Stamp : DateTime.MinValue)
                .ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase)
                .Select(p => new { id = p.Id, name = p.Name, category = p.Category, width = p.Width,
                    height = p.Height, thumb = p.Thumb, custom = p.Custom, panorama = p.Panorama, style = p.Style }).ToArray();
            return new { items, current, currentThumb, canRestore = Restorable(ReadHistory()), displays=DisplayInfo(), plan=PlanInfo(),
                currentFit = desktop == null ? "fill" : fitNames[desktop.Position] };
        }

        string Import(string[] paths)
        {
            Scan();
            var added = new List<Picture>();
            string first = "";
            try
            {
                foreach (string src in paths)
                {
                    if (!Supported(src)) throw new WallpaperError("请选择 JPG、PNG 或 BMP 格式的图片。");
                    string name = Path.GetFileNameWithoutExtension(src);
                    if (String.IsNullOrWhiteSpace(name)) name = "未命名";
                    if (name.Length > 64) name = name.Substring(0, 64).TrimEnd();
                    var p = new Picture { Path = src };
                    string format = Inspect(p);
                    if (first == "") first = p.Id;
                    if (byId.ContainsKey(p.Id) || added.Any(other => other.Id == p.Id)) continue;
                    LoadThumb(p, false);
                    string target = Path.Combine(user, Guid.NewGuid().ToString("N") + "_" + name + format);
                    // Copy bytes, not source attributes such as read-only. Never alter the source itself.
                    using (var source = File.OpenRead(src))
                    using (var dest = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        p.Path = target;
                        added.Add(p);
                        source.CopyTo(dest);
                    }
                    if (HashFile(target) != p.Id) throw new WallpaperError("导入时图片发生了变化，请重试。");
                    p.Stamp = File.GetLastWriteTimeUtc(target);
                    AssignName(p, true, false);
                }
            }
            catch
            {
                foreach (Picture p in added)
                {
                    try { File.Delete(p.Path); } catch (IOException) { }
                }
                throw;
            }
            foreach (Picture p in added)
            {
                byPath[p.Path] = p;
                byId[p.Id] = p;
                try { File.WriteAllBytes(ThumbFile(p), Convert.FromBase64String(p.Thumb.Substring(p.Thumb.IndexOf(',') + 1))); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return first;
        }

        bool Delete(Picture p)
        {
            if (!p.Custom || !Managed(p.Path) || !String.Equals(Path.GetDirectoryName(p.Path), user, StringComparison.OrdinalIgnoreCase))
                throw new WallpaperError("只能移除自己导入的图片。");
            if (Scheduled(p.Id)) throw new WallpaperError("轮换计划正在使用这张图片，请先停用轮换或修改计划。");
            var current = Capture();
            var previous = ReadHistory();
            if (current.Paths.Contains(p.Path, StringComparer.OrdinalIgnoreCase))
                throw new WallpaperError("这张图片正在使用，请先更换桌面壁纸。");
            if (previous != null && previous.Paths.Contains(p.Path, StringComparer.OrdinalIgnoreCase))
                throw new WallpaperError("这张图片用于恢复上一张壁纸，请再更换一次壁纸后移除。");
            File.Delete(p.Path);
            byId.Remove(p.Id);
            byPath.Remove(p.Path);
            try { File.Delete(ThumbFile(p)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return true;
        }

        // IDesktopWallpaper is available on Windows 8+. Its monitor IDs let us
        // undo a global change even if several displays used different images.
        [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")]
        class DesktopWallpaper { }

        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDesktopWallpaper
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string path);
            [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] out string path);
            void GetMonitorDevicePathAt(uint index, [MarshalAs(UnmanagedType.LPWStr)] out string monitor);
            void GetMonitorDevicePathCount(out uint count);
            [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out MonitorRect rect);
            void SetBackgroundColor(uint color);
            void GetBackgroundColor(out uint color);
            void SetPosition(int position);
            void GetPosition(out int position);
        }

        sealed class DesktopState
        {
            public int Position { get; set; }
            public string[] Monitors { get; set; }
            public string[] Paths { get; set; }
        }

        public static string[] MonitorImages()
        {
            var desktop=(IDesktopWallpaper)new DesktopWallpaper();
            try
            {
                uint count;
                desktop.GetMonitorDevicePathCount(out count);
                var values=new List<string>();
                for(uint index=0;index<count;index++){
                    string monitor,path;
                    desktop.GetMonitorDevicePathAt(index,out monitor);
                    int hr=desktop.GetWallpaper(monitor,out path);
                    if(hr<0)Marshal.ThrowExceptionForHR(hr);
                    values.Add(path??"");
                }
                return values.ToArray();
            }
            finally { Marshal.FinalReleaseComObject(desktop); }
        }

        static DesktopState Capture()
        {
            var desktop = (IDesktopWallpaper)new DesktopWallpaper();
            try
            {
                int position;
                desktop.GetPosition(out position);
                string path;
                int result = desktop.GetWallpaper(null, out path);
                if (result < 0) Marshal.ThrowExceptionForHR(result);
                if (result == 0)
                    return new DesktopState { Position = position, Paths = new[] { path ?? "" }, Monitors = new string[] { null } };
                var paths = new List<string>();
                var monitors = new List<string>();
                foreach (var screen in ActiveDisplays(desktop))
                {
                    string monitor=screen.Id;
                    result = desktop.GetWallpaper(monitor, out path);
                    if (result < 0) Marshal.ThrowExceptionForHR(result);
                    monitors.Add(monitor);
                    paths.Add(path ?? "");
                }
                if (paths.Count==0) throw new WallpaperError("无法识别活动显示器，请稍后重试。");
                return new DesktopState { Position = position, Paths = paths.ToArray(), Monitors = monitors.ToArray() };
            }
            finally { Marshal.FinalReleaseComObject(desktop); }
        }

        static DesktopState ReadDesktop()
        {
            try { return Capture(); }
            catch (COMException) { return null; }
        }

        static void SetDesktop(DesktopState next, DesktopState old)
        {
            var desktop = (IDesktopWallpaper)new DesktopWallpaper();
            int changed = 0;
            try
            {
                desktop.SetPosition(next.Position);
                for (; changed < next.Paths.Length; ++changed)
                    desktop.SetWallpaper(next.Monitors[changed], next.Paths[changed]);
            }
            catch
            {
                try
                {
                    desktop.SetPosition(old.Position);
                    if (changed > 0 && Restorable(old))
                        for (int i = 0; i < old.Paths.Length; ++i) desktop.SetWallpaper(old.Monitors[i], old.Paths[i]);
                }
                catch (COMException) { }
                throw;
            }
            finally { Marshal.FinalReleaseComObject(desktop); }
        }

        static bool Restorable(DesktopState s)
        {
            return s != null && s.Position >= 0 && s.Position < fitNames.Length
                && s.Monitors != null && s.Paths != null && s.Paths.Length > 0
                && s.Monitors.Length == s.Paths.Length && s.Paths.All(File.Exists);
        }

        DesktopState ReadHistory()
        {
            try
            {
                if (!File.Exists(history)) return null;
                var value = new JavaScriptSerializer().Deserialize<DesktopState>(File.ReadAllText(history));
                return value != null && value.Paths != null ? value : null;
            }
            catch (Exception) { return null; }
        }

        void SaveHistory(DesktopState s)
        {
            string pending = history + ".tmp";
            File.WriteAllText(pending, new JavaScriptSerializer().Serialize(s));
            if (File.Exists(history)) File.Replace(pending, history, null);
            else File.Move(pending, history);
        }

        // Windows Themes and Spotlight sometimes expose their own mutable
        // cache as the current image. Preserve those pixels before SetWallpaper
        // rewrites the cache. Ordinary user photos stay at their original paths.
        void SnapshotTemporaryImages(DesktopState state)
        {
            string themes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Windows\Themes") + Path.DirectorySeparatorChar;
            string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Packages") + Path.DirectorySeparatorChar;
            for (int i = 0; i < state.Paths.Length; ++i)
            {
                string path = state.Paths[i];
                if (String.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                if (Supported(path) && !path.StartsWith(themes, StringComparison.OrdinalIgnoreCase) &&
                    !path.StartsWith(packages, StringComparison.OrdinalIgnoreCase)) continue;
                var picture = new Picture { Path = path };
                string format;
                try { format = Inspect(picture); }
                catch (WallpaperError) { continue; }
                catch (NotSupportedException) { continue; }
                string copy = Path.Combine(cache, "restore-" + picture.Id + format);
                if (!File.Exists(copy)) File.Copy(path, copy);
                if (HashFile(copy) != picture.Id) throw new WallpaperError("无法保存上一张壁纸，请重试。");
                state.Paths[i] = copy;
            }
        }

        void CollectSnapshots(DesktopState stale, DesktopState keep)
        {
            if (stale == null) return;
            foreach (string path in stale.Paths)
            {
                if (String.IsNullOrEmpty(path) || (keep != null && keep.Paths.Contains(path, StringComparer.OrdinalIgnoreCase))) continue;
                try
                {
                    if (!String.Equals(Path.GetDirectoryName(path), cache, StringComparison.OrdinalIgnoreCase)
                        || !Supported(path) || !Path.GetFileName(path).StartsWith("restore-", StringComparison.Ordinal)
                        || !File.Exists(path)) continue;
                    if (Path.GetFileNameWithoutExtension(path) == "restore-" + HashFile(path)) File.Delete(path);
                }
                catch (Exception) { /* A locked old cache entry need not block an otherwise successful change. */ }
            }
        }

        bool Apply(Picture p, string fit)
        {
            int position = Array.IndexOf(fitNames, String.IsNullOrEmpty(fit) ? (p.Panorama ? "span" : "fill") : fit);
            if (position < 0) throw new WallpaperError("请选择有效的图片显示方式。");
            var before = Capture();
            if (before.Position == position && before.Paths.Length > 0 &&
                before.Paths.All(path => String.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase))) return true;
            return CommitDesktop(new DesktopState { Position = position, Paths = new[] { p.Path }, Monitors = new string[] { null } }, before);
        }

        bool CommitDesktop(DesktopState next, DesktopState before)
        {
            var previous = ReadHistory();
            SnapshotTemporaryImages(before);
            SaveHistory(before);
            try
            {
                SetDesktop(next, before);
            }
            catch
            {
                SaveHistory(previous);
                throw;
            }
            CollectSnapshots(previous, before);
            return true;
        }

        bool Restore()
        {
            var previous = ReadHistory();
            if (!Restorable(previous)) throw new WallpaperError("找不到上一张壁纸，可能已被移动或删除。");
            var current = Capture();
            SetDesktop(previous, current);
            SaveHistory(null);
            return true;
        }
    }
}
