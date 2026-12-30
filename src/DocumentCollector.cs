using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OrbitDesk
{
    public sealed partial class FenceManager
    {
        // Use the shell's desktop locations, including redirected desktops. Never
        // traverse a folder or open the contents of a document to classify it.
        static readonly HashSet<string> DocumentExtensions = new HashSet<string>(
            (".doc .docx .docm .dot .dotx .dotm .wps .wpt .odt .rtf .pdf " +
             ".xls .xlsx .xlsm .xlsb .xlt .xltx .xltm .et .ett .ods .csv .tsv " +
             ".ppt .pptx .pptm .pps .ppsx .ppsm .pot .potx .potm .dps .dpt .odp " +
             ".txt .md .markdown").Split(' '), StringComparer.OrdinalIgnoreCase);

        static string[] DocumentRoots()
        {
#if QA
            return new[] { Path.Combine(Desk.TestDocuments, "testDesktop"), Path.Combine(Desk.TestDocuments, "testPublic") };
#else
            return new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) };
#endif
        }

        sealed class Snapshot
        {
            public readonly Dictionary<string,DateTime> files = new Dictionary<string,DateTime>(PathComparer);
            public readonly HashSet<string> scanned = new HashSet<string>(PathComparer);
            public bool incomplete;
        }

        static Snapshot ReadDocuments()
        {
            var result = new Snapshot();
            foreach (string dir in DocumentRoots().Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(PathComparer))
            {
                try
                {
                    foreach (FileInfo file in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                    {
                        if (file.Name.StartsWith("~", StringComparison.Ordinal) ||
                            file.Name.StartsWith(".", StringComparison.Ordinal) ||
                            (file.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Directory)) != 0)
                            continue;
                        result.files[file.FullName] = file.CreationTimeUtc;
                    }
                    // A failed directory listing must not drop entries from that root.
                    result.scanned.Add(dir);
                }
                catch (IOException) { result.incomplete = true; }
                catch (UnauthorizedAccessException) { result.incomplete = true; }
                catch (System.Security.SecurityException) { result.incomplete = true; }
            }
            return result;
        }

        readonly Timer documentTimer = new Timer();
        Group collecting;
        bool readingDocuments;
        string documentStatus = "";

        void SetCollection(Group group, bool enabled)
        {
            if (enabled)
            {
                foreach (Group other in groups.Where(g => g != group && g.collectDocuments))
                {
                    group.excludedDocuments = group.excludedDocuments.Union(other.excludedDocuments, PathComparer).ToList();
                    other.collectDocuments = false;
                }
            }
            group.collectDocuments = enabled;
        }

        void UpdateCollectionTimer()
        {
            Group next = groups.FirstOrDefault(g => g.collectDocuments);
            bool required = next != null || groups.Any(g => g.Smart);
            if (collecting == next && required == documentTimer.Enabled) return;
            collecting = next;
            documentStatus = "";
            documentTimer.Stop();
            if (!required) return;
            documentTimer.Interval = 100;
            documentTimer.Start();
        }

        // Reconcile on the UI thread with the latest membership, including edits
        // that happened while a redirected desktop was being enumerated.
        async void CheckDocuments(object sender, EventArgs args)
        {
            documentTimer.Interval = 3000;
            Group prior = collecting;
            if (disposed || !documentTimer.Enabled || readingDocuments || dragGroup != null || recycling) return;
            int revision = recycleRevision;
            readingDocuments = true;
            string status = "";
            try
            {
                Snapshot snapshot = await Task.Run(() => ReadDocuments());
                if (disposed || prior != collecting || dragGroup != null || recycling || revision != recycleRevision ||
                    Control.MouseButtons != MouseButtons.None) return;
                if (snapshot.incomplete) status = "部分桌面目录暂时无法读取，将自动重试。";
                var unavailable = new HashSet<string>(groups.Where(g=>g.Smart || g.collectDocuments)
                    .SelectMany(g=>g.autoDocuments).Where(p => snapshot.scanned.Contains(Path.GetDirectoryName(p)) &&
                    !snapshot.files.ContainsKey(p)), PathComparer);
                var free = new HashSet<string>(snapshot.files.Keys, PathComparer);
                free.ExceptWith(groups.SelectMany(g => g.paths));
                var assigned = new Dictionary<string,Group>(PathComparer);
                // Specific rules get first choice. A broad document collector
                // then takes leftover documents. Existing memberships always win.
                foreach (var target in groups.Where(g => g.Smart))
                {
                    var extensions = new HashSet<string>(target.extensions.Split(new[]{' '},
                        StringSplitOptions.RemoveEmptyEntries),PathComparer);
                    DateTime threshold = target.days > 0 ? DateTime.UtcNow.AddDays(-target.days) : DateTime.MinValue;
                    foreach (var p in free.Except(target.excludedDocuments,PathComparer).ToArray())
                    {
                        if (extensions.Count > 0 && !extensions.Contains(Path.GetExtension(p))) continue;
                        if (!String.IsNullOrEmpty(target.contains) &&
                            Path.GetFileName(p).IndexOf(target.contains,StringComparison.OrdinalIgnoreCase)<0) continue;
                        if (snapshot.files[p]<threshold) continue;
                        assigned.Add(p,target);
                        free.Remove(p);
                    }
                }
                if(collecting!=null)
                    foreach (var p in free.Except(collecting.excludedDocuments,PathComparer))
                        if(DocumentExtensions.Contains(Path.GetExtension(p)))assigned.Add(p,collecting);
                if(unavailable.Count!=0 || assigned.Count!=0)
                {
                    Change(delegate {
                        foreach(Group g in groups)
                        {
                            g.paths.RemoveAll(unavailable.Contains);
                            g.autoDocuments.RemoveAll(unavailable.Contains);
                        }
                        foreach(string p in assigned.Keys.OrderBy(ItemName,StringComparer.CurrentCultureIgnoreCase)){
                            assigned[p].paths.Add(p);
                            assigned[p].autoDocuments.Add(p);
                        }
                    }, delegate {
                        foreach(string p in unavailable.Concat(assigned.Keys))Forget(p);
                    });
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(ex.ToString());
                status = "无法更新文档分组，将自动重试。";
            }
            finally { readingDocuments = false; }
            if (!disposed && collecting == prior && documentStatus != status)
            {
                documentStatus = status;
                if (changed != null) changed();
            }
        }

        // A manual restore wins over the next scan, even for a document restored
        // from another group. Persist the exception in the same save as removal.
        void RestoreDocuments(Group source, IEnumerable<string> paths)
        {
            var roots = new HashSet<string>(DocumentRoots(), PathComparer);
            var restored = new HashSet<string>(paths.Where(p => roots.Contains(Path.GetDirectoryName(p))),PathComparer);
            if (restored.Count == 0) return;
            var automatic = source.autoDocuments.Where(restored.Contains).ToList();
            source.autoDocuments.RemoveAll(restored.Contains);
            if (automatic.Count > 0 && source != collecting)
                source.excludedDocuments = source.excludedDocuments.Union(automatic, PathComparer).ToList();
            foreach (var g in groups.Where(t=>t.Smart || t.collectDocuments))
                g.excludedDocuments = g.excludedDocuments.Union(restored, PathComparer).ToList();
        }

        void AssignDocuments(HashSet<string> paths)
        {
            foreach (Group g in groups)
            {
                g.autoDocuments.RemoveAll(paths.Contains);
                g.excludedDocuments.RemoveAll(paths.Contains);
            }
        }
    }
}
