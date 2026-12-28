using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SnapMeasure
{
    /// <summary>1.4.4: the recent files list, the last closed drawings (editable copies) and unfinished saves.</summary>
    internal static class Recent
    {
        public const int MaxFiles = 10, MaxClosed = 5;

        /// <summary>Settings → Output: off = nothing new is remembered.</summary>
        public static bool On { get { return Settings.GetBool("Remember", true); } }

        // ---------- recent files ----------
        public static List<string> Files()
        {
            List<string> r = new List<string>();
            for (int i = 0; i < MaxFiles; i++)
            {
                string p = Settings.Get("Recent" + i, "");
                if (p.Length > 0) r.Add(p);
            }
            return r;
        }

        static void Store(List<string> files)
        {
            Dictionary<string, string> changed = new Dictionary<string, string>();
            for (int i = 0; i < MaxFiles; i++)
            {
                string v = i < files.Count ? files[i] : "";
                if (Settings.Get("Recent" + i, "") != v) changed["Recent" + i] = v;
            }
            if (changed.Count > 0) Settings.SetMany(changed);      // one write of the settings file
        }

        public static void Add(string path)
        {
            if (!On || string.IsNullOrEmpty(path)) return;
            try
            {
                string full = Output.PlainPath(Path.GetFullPath(path));
                List<string> f = Files();
                f.RemoveAll(x => string.Equals(x, full, StringComparison.OrdinalIgnoreCase));
                f.Insert(0, full);
                Store(f);
            }
            catch (Exception ex) { ErrorLog.Write("recent files", ex); }
        }

        public static void Forget(string path)
        {
            path = Output.PlainPath(path);
            List<string> f = Files();
            f.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
            Store(f);
        }

        // ---------- closed drawings ----------
        // never beside the program: a portable folder that is zipped or shared must not carry the user's drawings
        internal static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnapMeasure");
        public static string ClosedFolder { get { return Path.Combine(Root, "Closed drawings"); } }

        /// <summary>Copies that an earlier version kept beside the settings file move to the private folder.</summary>
        public static void MoveOld(string settingsDir)
        {
            try
            {
                string old = Path.Combine(settingsDir, "Closed drawings");
                if (!Directory.Exists(old) || string.Equals(Path.GetFullPath(old), Path.GetFullPath(ClosedFolder), StringComparison.OrdinalIgnoreCase)) return;
                Directory.CreateDirectory(ClosedFolder);
                foreach (string f in Directory.GetFiles(old, "*.snapm"))
                {
                    string to = Path.Combine(ClosedFolder, Path.GetFileName(f));
                    if (!File.Exists(to)) File.Move(f, to);
                }
                if (Directory.GetFileSystemEntries(old).Length == 0) Directory.Delete(old);
            }
            catch (Exception ex) { ErrorLog.Write("closed drawings", ex); }
        }

        /// <summary>After a good save of a project: its cut-off .saving copies are done with. Set-aside (.kept) copies stay.</summary>
        public static void RemoveSpares(string project)
        {
            try
            {
                string full = Path.GetFullPath(project);
                Regex spare = new Regex("^" + Regex.Escape(Path.GetFileName(full)) + @"(\.[0-9a-f]{8})?\.saving$", RegexOptions.IgnoreCase);
                foreach (string f in Directory.GetFiles(Path.GetDirectoryName(full), "*.saving"))
                    if (spare.IsMatch(Path.GetFileName(f))) File.Delete(f);
            }
            catch (Exception ex) { ErrorLog.Write("spare copies", ex); }
        }

        /// <summary>Newest first.</summary>
        public static List<string> Closed()
        {
            List<string> r = new List<string>();
            try { if (Directory.Exists(ClosedFolder)) r.AddRange(Directory.GetFiles(ClosedFolder, "*.snapm")); }
            catch (Exception ex) { ErrorLog.Write("closed drawings", ex); }
            r.Sort((a, b) => string.CompareOrdinal(Path.GetFileName(b), Path.GetFileName(a)));
            return r;
        }

        /// <summary>Unsaved work that Windows closed (its name has a ! after the time): nobody chose to close it, so newer
        /// closed drawings do not push it out; it stays 30 days.</summary>
        static bool Guarded(string path)
        {
            string n = Path.GetFileName(path);
            return n.Length > 20 && n[19] == '!';
        }

        /// <summary>True once after Windows closed unsaved drawings: the tray then says where they are.</summary>
        public static bool KeptNews()
        {
            string newest = Path.GetFileName(Closed().Find(Guarded) ?? "");
            if (string.CompareOrdinal(newest, Settings.Get("KeptTold", "")) <= 0) return false;
            Settings.Set("KeptTold", newest);
            return true;
        }

        /// <summary>A file name for a closing drawing: the time first (it sorts), then its title.</summary>
        public static string ClosedName(string title, DateTime when, bool guard = false)
        {
            string t = Output.MakeName("${title}", when, title ?? "", 0);
            if (t.Length > 60) t = t.Substring(0, 60).Trim();
            return when.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + (guard ? "!" : " ") + t + ".snapm";
        }

        public static void Trim()
        {
            List<string> all = Closed();
            List<string> old = all.FindAll(f => Guarded(f) && File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-30));
            all.RemoveAll(Guarded);
            if (all.Count > MaxClosed) old.AddRange(all.GetRange(MaxClosed, all.Count - MaxClosed));
            foreach (string f in old)
                try { File.Delete(f); } catch (Exception ex) { ErrorLog.Write("closed drawings", ex); }
            DeleteUnfinished(DateTime.UtcNow.AddHours(-1));      // not a copy another window is writing right now
        }

        /// <summary>Copies cut off while being written (they hold pictures too).</summary>
        static void DeleteUnfinished(DateTime olderThan)
        {
            try
            {
                if (!Directory.Exists(ClosedFolder)) return;
                foreach (string f in Directory.GetFiles(ClosedFolder, "*.saving"))
                    if (File.GetLastWriteTimeUtc(f) < olderThan) File.Delete(f);
            }
            catch (Exception ex) { ErrorLog.Write("closed drawings", ex); }
        }

        public static void Clear()
        {
            Store(new List<string>());
            foreach (string f in Closed())
                try { File.Delete(f); } catch (Exception ex) { ErrorLog.Write("closed drawings", ex); }
            DeleteUnfinished(DateTime.MaxValue);
        }

        static string ClosedTitle(string path)
        {
            string n = Path.GetFileNameWithoutExtension(path);
            return n.Length > 20 ? n.Substring(20) : n;
        }

        /// <summary>Once the user has chosen the saved file: the newer copies are kept, under a name that is not asked about again.</summary>
        public static void SetAside(string project)
        {
            string f;
            for (int i = 0; i < 20 && (f = UnfinishedSave(project)) != null; i++)
                try { File.Move(f, f + "." + DateTime.Now.Ticks + ".kept"); }
                catch (Exception ex) { ErrorLog.Write("unfinished save", ex); return; }
        }

        // ---------- menus ----------
        static ToolStripMenuItem Add(ToolStripItemCollection items, string text, string tip, Action click)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text.Replace("&", "&&"));
            it.ToolTipText = tip;
            if (click == null) it.Enabled = false;
            else it.Click += (s, e) => click();
            items.Add(it);
            return it;
        }

        public static void FillFiles(ToolStripItemCollection items)
        {
            items.Clear();
            foreach (string p in Files())
            {
                string path = p;
                Add(items, Path.GetFileName(path), path, () =>
                {
                    if (File.Exists(Output.LongPath(path))) App.OpenFile(path);
                    else { Forget(path); MessageBox.Show(Lang.T("The file is no longer there:") + "\n" + path, "SnapMeasure"); }
                });
            }
            if (items.Count == 0) Add(items, Lang.T("(none)"), "", null);
        }

        public static void FillClosed(ToolStripItemCollection items)
        {
            items.Clear();
            foreach (string p in Closed())
            {
                string path = p;
                Add(items, ClosedTitle(path) + "   " + File.GetLastWriteTime(path).ToString("g"), "", () =>
                {
                    try { EditorForm f = EditorForm.Reopen(path, ClosedTitle(path)); f.Show(); f.Activate(); }
                    catch (Exception ex) { MessageBox.Show(Lang.T("Could not open the drawing:") + " " + ex.Message, "SnapMeasure"); }
                });
            }
            if (items.Count == 0) Add(items, Lang.T("(none)"), "", null);
        }

        // ---------- unfinished saves ----------
        /// <summary>A "….saving" copy beside the project that is newer than the project itself, or null.</summary>
        public static string UnfinishedSave(string project)
        {
            try
            {
                string full = Path.GetFullPath(project), name = Path.GetFileName(full);
                DateTime best = File.GetLastWriteTimeUtc(full);
                string found = null;
                Regex shape = new Regex("^" + Regex.Escape(name) + @"(\.[0-9a-f]{8})?\.saving$", RegexOptions.IgnoreCase);
                foreach (string f in Directory.GetFiles(Path.GetDirectoryName(full), "*.saving"))
                    if (shape.IsMatch(Path.GetFileName(f)) && File.GetLastWriteTimeUtc(f) > best) { best = File.GetLastWriteTimeUtc(f); found = f; }
                return found;
            }
            catch (Exception) { return null; }
        }
    }

    public partial class EditorForm
    {
        /// <summary>A closed drawing opened again: new, unsaved work – Ctrl+S never writes into the kept copy.</summary>
        internal static EditorForm Reopen(string path, string title)
        {
            EditorForm f = FromProject(path);
            f.projectPath = null;
            f.lastSaved = null;
            f.quickBase = null;
            f.captureTitle = title;
            f.keptCopy = path;
            f.Text = "SnapMeasure – " + title;
            f.editablePath = null;
            f.dirty = true;
            return f;
        }

        /// <summary>Opens a project; when a newer unfinished save lies beside it, asks which one. Null = cancelled.</summary>
        internal static EditorForm OpenProject(string path)
        {
            string newer = Recent.UnfinishedSave(path);
            if (newer != null)
            {
                int r = Dialogs.Choose(null, "SnapMeasure",
                    string.Format(Lang.T("A newer, unfinished save of {0} was found ({1}). Which one do you want to open?"), Path.GetFileName(path), File.GetLastWriteTime(newer).ToString("g")),
                    "Newer copy", "Saved file", "Cancel");
                if (r == 2 || r < 0) return null;
                if (r == 0)
                {
                    try { return FromUnfinished(newer, path); }
                    catch (Exception ex)
                    {
                        MessageBox.Show(Lang.T("The unfinished copy could not be read, so the saved file is opened.") + "\n" + ex.Message, "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
                Recent.SetAside(path);
            }
            return FromProject(path);
        }

        /// <summary>The content of the unfinished copy under the project's own name: Ctrl+S saves it there.</summary>
        internal static EditorForm FromUnfinished(string copy, string project)
        {
            EditorForm f = FromProject(copy);
            if (f.lost == 0) f.projectPath = Path.GetFullPath(project);
            f.projectStamp = File.GetLastWriteTimeUtc(Output.LongPath(project));
            f.lastSaved = project;
            f.editablePath = null;
            f.Text = "SnapMeasure – " + Path.GetFileName(project);
            f.dirty = true;
            return f;
        }

        string keptCopy;        // the closed-drawing copy of this drawing: reopened from it, or made at a shutdown that was called off
        bool guardedHere;

        /// <summary>On close: an editable copy of a drawing, kept for "Reopen closed drawing".</summary>
        /// <param name="windowsCloses">Windows closes the app and nobody was asked: unsaved work is kept even with
        /// Recent files off, and even when an older save of it is on disk.</param>
        internal void KeepClosed(bool windowsCloses = false)
        {
            bool guard = windowsCloses && UnsavedWork;
            if (cv.Image == null) return;
            if (!Recent.On && !guard)
            {
                // a copy from a shutdown that was called off: the user has now closed the drawing, and nothing is to be remembered
                try { if (guardedHere && File.Exists(keptCopy)) File.Delete(keptCopy); } catch (Exception ex) { ErrorLog.Write("keep closed drawing", ex); }
                return;
            }
            // saved as an editable project: it is on disk and under Recent files, so it takes none of the five places
            bool onDisk = editablePath != null && File.Exists(editablePath);
            try
            {
                if ((onDisk && !guard) || (cv.Shapes.Count == 0 && !UnsavedWork))
                {
                    if (onDisk && keptCopy != null && File.Exists(keptCopy)) File.Delete(keptCopy);
                    return;
                }
                Directory.CreateDirectory(Recent.ClosedFolder);
                string title = projectPath != null ? Path.GetFileNameWithoutExtension(projectPath) : captureTitle;
                string to = Path.Combine(Recent.ClosedFolder, Recent.ClosedName(title, DateTime.Now, guard));
                ProjectFile.SaveQuiet(to, cv.Image, cv.Shapes, cv.Scale, Extras());
                if (keptCopy != null && File.Exists(keptCopy)) File.Delete(keptCopy);      // replaced by the new copy
                keptCopy = to; guardedHere = guard;      // the shutdown may be called off: the next close replaces this copy
                if (!windowsCloses) Recent.Trim();
            }
            catch (Exception ex) { ErrorLog.Write("keep closed drawing", ex); }       // never keeps the window open
        }

        ProjectExtras Extras()
        {
            ProjectExtras ex = new ProjectExtras();
            ex.Crop = cv.CropRect;
            ex.AddedRoom = (int[])cv.AddedRoom.Clone();
            ex.HGuides.AddRange(cv.HGuides);
            ex.VGuides.AddRange(cv.VGuides);
            return ex;
        }
    }
}
