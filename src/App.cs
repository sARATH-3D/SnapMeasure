using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml;

[assembly: System.Reflection.AssemblyTitle("SnapMeasure")]
[assembly: System.Reflection.AssemblyProduct("SnapMeasure")]
[assembly: System.Reflection.AssemblyDescription("Screenshot tool with dimensions, area and scale")]
[assembly: System.Reflection.AssemblyVersion("1.6.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.6.1.0")]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 sARATH – MIT licence – github.com/sARATH-3D/SnapMeasure")]
// P/Invoke DLLs (user32, gdi32, dwmapi, kernel32) only from System32, never from the exe's folder
// Tells .NET this program targets 4.6.2, the first version with long-path (\\?\) support (newer ones would change more); without it paths over 259 characters fail everywhere.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.6.2", FrameworkDisplayName = ".NET Framework 4.6.2")]
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace SnapMeasure
{
    internal static class Program
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool SetDllDirectory(string path);

        [STAThread]
        static void Main(string[] args)
        {
            // DLL-planting protection: never load DLLs from the current folder (e.g. Downloads)
            try { SetDllDirectory(""); } catch { }
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                Exception ex = e.ExceptionObject as Exception;
                ErrorLog.Write("fatal", ex);
                try { MessageBox.Show(Lang.T("SnapMeasure hit an unexpected problem and has to close:") + "\n\n" + (ex != null ? ex.Message : "unknown error") + "\n\n" + Lang.T("Details:") + " " + ErrorLog.FilePath, "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
            };
            if (args.Length == 2 && args[0] == "--write-icon") { AppIcon.WriteIco(args[1]); return; }
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Lang.WriteDump();    // SNAPMEASURE_LANG_DUMP: list the texts with no translation
            // Settings → Output → preview pane: the part that needs administrator rights (registers for the machine)
            if (args.Length >= 2 && args[0] == ShellPreview.ElevatedArg) { Environment.ExitCode = ShellPreview.MachineRegister(args); return; }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
#if SELFTEST
            if (args.Length == 2 && args[0] == "--selftest")
            {
                Settings.FilePath = Path.Combine(args[1], "selftest.ini");   // never the user's own settings
                Recent.Root = args[1];                                       // nor their closed drawings
                try { SelfTest.Run(args[1]); }
                catch (Exception ex) { File.WriteAllText(Path.Combine(args[1], "selftest_error.txt"), SelfTest.log + Environment.NewLine + ex.ToString()); }
                return;
            }
#endif
            Application.ThreadException += (s, e) =>
            {
                ErrorLog.Write("error", e.Exception);
                if (ErrorLog.Showing) return;          // never stack error boxes on top of each other
                ErrorLog.Showing = true;
                try
                {
                    MessageBox.Show(Lang.T("Something went wrong, but your work is still open:") + "\n\n" + e.Exception.Message +
                        "\n\n" + Lang.T("Save your work (Ctrl+S). Details were written to:") + "\n" + ErrorLog.FilePath, Lang.T("SnapMeasure – unexpected error"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally { ErrorLog.Showing = false; }
            };
            Settings.Load();
            Recent.MoveOld(Path.GetDirectoryName(Settings.FilePath));
            Theme.Init();
            Theme.FollowWindows();
            try { StartJitProfile(); } catch { }
            App.TidyPaintCopies();

            // started at sign-in ("Start with Windows"): stay quiet in the tray
            bool atStartup = Array.IndexOf(args, Startup.Arg) >= 0;
            if (atStartup) args = Array.FindAll(args, a => a != Startup.Arg);
            if (!atStartup && AppInfo.IsStoreApp) atStartup = StartedByStartupTask();
            App.QuietStart = atStartup;

            bool first;
            using (Mutex m = OnlyOne("SnapMeasure.SingleInstance.v1", out first))
            {
                if (!first)
                {
                    if (args.Length > 0)
                    {
                        // until the last window is gone: not just the first, which would take the others' work with it
                        Application.Idle += (s, e) => { if (Application.OpenForms.Count == 0) Application.ExitThread(); };
                        foreach (string a in args) App.OpenFile(a);
                        if (Application.OpenForms.Count > 0) Application.Run();
                    }
                    else if (!atStartup)
                        MessageBox.Show(Lang.T("SnapMeasure is already running.") + "\n\n" + Lang.T("Look for its icon in the system tray (bottom-right, maybe under the ^ arrow), or press Print Screen."),
                            "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                TrayContext tray = new TrayContext();
                foreach (string a in args) App.OpenFile(a);
                Application.Run(tray);
            }
        }

        /// <summary>The lock that says SnapMeasure is running. A copy started as administrator may refuse us its lock (null):
        /// it is running then, too.</summary>
        internal static Mutex OnlyOne(string name, out bool first)
        {
            try { return new Mutex(true, name, out first); }
            catch (UnauthorizedAccessException) { first = false; return null; }
        }

        /// <summary>Multicore JIT: Windows remembers which code the app needed last time and compiles it on a
        /// spare core while starting, so the tray and the first editor are ready sooner. The profile is a small
        /// file in the temp folder; if it is missing it is simply made again.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void StartJitProfile()
        {
            string dir = Path.Combine(Path.GetTempPath(), "SnapMeasure");
            Directory.CreateDirectory(dir);
            System.Runtime.ProfileOptimization.SetProfileRoot(dir);
            System.Runtime.ProfileOptimization.StartProfile("SnapMeasure.jitprofile");
        }

        /// <summary>Store package: true when Windows started us through the StartupTask at sign-in.</summary>
        static bool StartedByStartupTask()
        {
            try
            {
                return WinRt.Run(() =>
                {
                    var a = Windows.ApplicationModel.AppInstance.GetActivatedEventArgs();
                    return a != null && a.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask;
                });
            }
            catch (Exception) { return false; }
        }
    }

    /// <summary>Unexpected errors go to %TEMP%\SnapMeasure-error.log (kept small) so a problem can be reported.</summary>
    internal static class ErrorLog
    {
        public static bool Showing;
        public static string FilePath = Path.Combine(Path.GetTempPath(), "SnapMeasure-error.log");      // the self-test writes to its own

        public static void Write(string what, Exception ex)
        {
            try
            {
                string p = FilePath;
                if (File.Exists(p) && new FileInfo(p).Length > 256 * 1024) File.Delete(p);
                File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + what + " (SnapMeasure " +
                    Application.ProductVersion + ")" + Environment.NewLine + (ex != null ? ex.ToString() : "(no details)") + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }
    }

    internal static class App
    {
        static bool busy;

        public static void Later(int ms, Action a)
        {
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = Math.Max(1, ms);
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); a(); };
            t.Start();
        }

        /// <summary>Windows closes the app (every window was asked before this, so the drawings are kept): nothing may hold it open.</summary>
        public static void WindowsEnds()
        {
            if (WinRt.Ending) return;
            WinRt.Ending = ErrorLog.Showing = true;      // Showing: an error now is logged, no box waits for an answer
            // Windows' own Open window can take long to let go; after 30 s Windows would record a hang
            Thread t = new Thread(() => { Thread.Sleep(5000); if (WinRt.Ending) Environment.Exit(0); });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>Builds one hidden editor and throws it away, a few seconds after the tray starts, so its code is
        /// compiled and loaded before the first capture: the first editor then opens as fast as later ones.
        /// Nothing is shown and nothing is saved.</summary>
        public static void WarmUp()
        {
            try
            {
                Bitmap pic = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
                using (EditorForm f = new EditorForm(pic, "warm-up"))
                {
                    TouchHandles(f);       // create the windows of every bar and box, without showing them
                    using (Bitmap shot = new Bitmap(Math.Max(1, f.Width), Math.Max(1, f.Height)))
                        f.DrawToBitmap(shot, new Rectangle(0, 0, shot.Width, shot.Height));
                }       // the editor disposes pic
            }
            catch (Exception ex) { ErrorLog.Write("warm-up", ex); }
        }

        static void TouchHandles(Control c)
        {
            IntPtr h = c.Handle;
            foreach (Control child in c.Controls) TouchHandles(child);
        }

        /// <summary>The captured app's window title (e.g. "Autodesk AutoCAD LT 2026 - [plan.dwg]"), or a fallback name.</summary>
        static string Named(string windowTitle, string fallback)
        {
            string t = (windowTitle ?? "").Trim();
            if (t.Length == 0 || t.StartsWith("SnapMeasure")) return fallback;
            return t.Length > 120 ? t.Substring(0, 120) : t;
        }

        /// <summary>Opens the optional "buy me a coffee" page.</summary>
        public static void OpenSupport() { AppInfo.OpenUrl(AppInfo.SupportUrl); }

        /// <summary>Tray notification (set by the tray icon).</summary>
        public static Action<string> Notify;
        /// <summary>Started by Windows at sign-in: no welcome balloon.</summary>
        public static bool QuietStart;

        static void Tell(string msg)
        {
            if (Notify != null && Settings.GetBool("Notify", true)) Notify(msg);
        }

        /// <summary>After a capture: the choice menu (Settings → Capture), or the one fixed action chosen there.</summary>
        static void Deliver(Bitmap b, string title) { Deliver(b, title, Rectangle.Empty); }

        /// <summary>Without the menu: 0 = open the editor, 1 = copy, 2 = save, 3 = copy and save.</summary>
        public const int DefaultAfter = 1;

        /// <summary>The choices the menu after a capture can offer, in menu order (Settings → Capture picks which).</summary>
        public static readonly string[] MenuKeys = { "editor", "copy", "save", "saveas", "copysave", "paint", "print" };
        public static readonly string[] MenuNames = { "Open in the SnapMeasure editor", "Copy to clipboard", "Save", "Save as…", "Copy and save", "Open in Paint", "Print…" };

        /// <summary>Settings → Capture → "Show a menu after each capture" (on unless switched off).</summary>
        public static bool CaptureMenuOn { get { return Settings.GetBool("CaptureMenu", true); } }

        /// <summary>The menu's choices until Settings → Capture says otherwise.</summary>
        public const string DefaultMenuItems = "editor,copy,saveas,copysave";

        /// <summary>Whether this choice is in the menu.</summary>
        public static bool MenuHas(string key)
        {
            string list = Settings.Get("CaptureMenuItems", null);
            if (string.IsNullOrEmpty(list)) list = DefaultMenuItems;
            return Array.IndexOf(list.Split(','), key) >= 0;
        }

        /// <summary>Set at capture 100, 200 …: the next editor that opens shows the thank-you line.</summary>
        public static bool NoteForEditor;

        /// <summary>Set while the editor's New capture runs: that capture always opens in a new editor.</summary>
        static bool forceEditor;

        /// <summary>The editor's New capture: a region, always into a new editor whatever Settings → Capture says.</summary>
        public static void CaptureRegionToEditor()
        {
            // the capture itself runs later (after the screen settles): the flag is set and cleared inside it
            CaptureRegion(true);
        }

        static void Deliver(Bitmap b, string title, Rectangle area)
        {
            if (b == null) { ScreenCapture.ForgetCursor(); return; }
            Usage.Bump();
            if (Usage.NoteDue)
            {
                // capture 100, 200 …: one thank-you in the tray, and the next editor shows it in its status bar
                Usage.NoteShown();
                NoteForEditor = true;
                if (Notify != null)
                    Notify("☕ " + Usage.CountText + " – " + Lang.T("thank you for using SnapMeasure! Optional: buy me a coffee (tray menu → Buy me a coffee)"));
            }
            ScreenCapture.CursorShot cur = ScreenCapture.TakeCursor();
            Point curAt = Point.Empty;
            if (cur != null)
            {
                curAt = new Point(cur.ScreenPos.X - area.X, cur.ScreenPos.Y - area.Y);
                if (area.IsEmpty || !new Rectangle(0, 0, b.Width, b.Height).IntersectsWith(new Rectangle(curAt, cur.Image.Size))) { cur.Image.Dispose(); cur = null; }
            }
            if (Settings.GetBool("CameraSound", false)) Shutter.Play();
            if (forceEditor) { OpenCaptureInEditor(b, title, cur, curAt); return; }
            if (CaptureMenuOn && Array.Exists(MenuKeys, MenuHas)) { ShowCaptureMenu(b, title, cur, curAt); return; }
            int mode = Settings.GetInt("AfterCapture", DefaultAfter);
            string key = mode == 1 ? "copy" : mode == 2 ? "save" : mode == 3 ? "copysave" : "editor";
            RunCaptureChoice(key, b, title, cur, curAt);
        }

        static void OpenCaptureInEditor(Bitmap b, string title, ScreenCapture.CursorShot cur, Point curAt)
        {
            if (Settings.GetBool("CopyOnCapture", true)) TrySetClipboardImage(b);
            EditorForm f = new EditorForm(b, title);
            if (cur != null) f.CanvasControl.AddPointerPicture(cur.Image, curAt);   // a picture on top: move it or press Delete
            f.Show();
            f.Activate();
        }

        /// <summary>Does one of the after-capture choices. Everything but the editor puts the mouse pointer (if captured)
        /// into the picture itself, and is done with the picture afterwards.</summary>
        internal static void RunCaptureChoice(string key, Bitmap b, string title, ScreenCapture.CursorShot cur, Point curAt)
        {
            if (key == "editor") { OpenCaptureInEditor(b, title, cur, curAt); return; }
            bool done = false;
            try
            {
                if (cur != null)
                    using (Graphics g = Graphics.FromImage(b)) g.DrawImage(cur.Image, curAt.X, curAt.Y, cur.Image.Width, cur.Image.Height);
                string path;
                switch (key)
                {
                    case "copy":
                        done = TrySetClipboardImage(b);
                        Tell(done ? Lang.T("Capture copied to the clipboard") + " (" + b.Width + " × " + b.Height + ")" : Lang.T(ClipboardBusy));
                        break;
                    case "save":
                        path = SaveCapture(b, title);
                        done = path != null;
                        if (done)
                        {
                            if (Output.CopyPath) TrySetClipboardText(path);
                            Tell(Lang.T("Saved:") + " " + Path.GetFileName(path));
                        }
                        break;
                    case "saveas":
                        path = SaveCaptureAs(b, title);
                        done = path != null;
                        if (done) Tell(Lang.T("Saved:") + " " + Path.GetFileName(path));
                        break;
                    case "copysave":
                        bool copied = TrySetClipboardImage(b);
                        path = SaveCapture(b, title);
                        done = path != null;
                        if (done) Tell(Lang.T(copied ? "Copied and saved:" : "Saved:") + " " + Path.GetFileName(path) + (copied ? "" : "\n" + Lang.T(ClipboardBusy)));
                        break;
                    case "paint": done = OpenInPaint(b); break;
                    case "print": done = PrintPicture(null, b, title); break;
                }
            }
            catch (Exception ex) { ErrorLog.Write("capture " + key, ex); MessageBox.Show(ex.Message, "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            if (cur != null) cur.Image.Dispose();
            // cancelled or failed: the picture (the pointer is in it by now) is kept, in the editor
            if (done) b.Dispose(); else OpenCaptureInEditor(b, title, null, Point.Empty);
        }

        const string ClipboardBusy = "The clipboard is busy (another program has it open). Try again.";

        /// <summary>Saves a capture to the save folder with the file-name pattern; returns the path (null on failure, after saying so).</summary>
        static string SaveCapture(Bitmap b, string title)
        {
            try
            {
                string dir = Settings.SaveFolder;
                Directory.CreateDirectory(Output.LongPath(dir));
                string ext = Output.Format;
                string name = Output.MakeName(Output.Pattern, DateTime.Now, title, Output.Pattern.Contains("${n") ? Output.NextNumber() : 0);
                string path = Output.UniqueBase(dir, name, ext, false) + "." + ext;
                Output.SaveBitmap(b, path);
                return path;
            }
            catch (Exception ex) { MessageBox.Show(Lang.T("Could not save the capture:") + " " + ex.Message, "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Error); return null; }
        }

        /// <summary>
        /// The menu after a capture (1.4), like Greenshot's "select destination dynamically": the choices ticked in
        /// Settings → Capture, next to the pointer. Esc or a click elsewhere closes it and keeps nothing.
        /// </summary>
        internal static ContextMenuStrip ShowCaptureMenu(Bitmap b, string title, ScreenCapture.CursorShot cur, Point curAt)
        {
            float k = Native.ScaleAt(Cursor.Position);
            int ic = (int)Math.Round(16 * k);
            ContextMenuStrip m = new ContextMenuStrip();
            m.Font = Native.UiFont("Segoe UI", 9f, k);
            m.ImageScalingSize = new Size(ic, ic);
            bool taken = false;
            Font bold = null;
            for (int i = 0; i < MenuKeys.Length; i++)
            {
                string key = MenuKeys[i];
                if (!MenuHas(key)) continue;
                if (key == "paint" && m.Items.Count > 0) m.Items.Add(new ToolStripSeparator());     // other programs below the line
                ToolStripMenuItem it = new ToolStripMenuItem(Lang.T(MenuNames[i]));
                it.Image = Icons.Cmd(key == "editor" ? "edit" : key, ic);
                if (key == "editor") it.Font = bold = new Font(m.Font, FontStyle.Bold);
                it.Click += (s, e) => { taken = true; RunCaptureChoice(key, b, title, cur, curAt); };
                m.Items.Add(it);
            }
            if (m.Items.Count > 0 && m.Items[m.Items.Count - 1] is ToolStripSeparator) m.Items.RemoveAt(m.Items.Count - 1);
            m.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem close = new ToolStripMenuItem(Lang.T("Close (keep nothing)"));
            close.Image = Icons.Cmd("close", ic);
            m.Items.Add(close);           // its click just closes the menu: the picture goes below, like Esc
            System.Diagnostics.Stopwatch openFor = System.Diagnostics.Stopwatch.StartNew();
            m.Closed += (s, e) =>
            {
                // closed without a choice (Close, Esc, a click elsewhere): wait a moment, an item's click may still be on its way
                string why = e.CloseReason + " after " + openFor.ElapsedMilliseconds + " ms, window in front: " + Native.ProcessNameOf(Native.GetForegroundWindow());
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                t.Interval = 300;
                t.Tick += (s2, e2) =>
                {
                    t.Stop(); t.Dispose();
                    if (captureMenu == m)
                    {
                        captureMenu = null;
                        Action back = captureMenuClosed;
                        captureMenuClosed = null;
                        if (back != null) back();
                    }
                    foreach (ToolStripItem it in m.Items) if (it.Image != null) it.Image.Dispose();
                    Font mf = m.Font;
                    m.Dispose();
                    mf.Dispose();
                    if (bold != null) bold.Dispose();
                    if (taken) return;
                    // Esc, Close and a click elsewhere are the user's own; losing the focus is how it vanished over CAD
                    if (e.CloseReason == ToolStripDropDownCloseReason.AppFocusChange) ErrorLog.Write("capture menu closed without a choice: " + why, null);
                    b.Dispose();
                    if (cur != null) cur.Image.Dispose();
                };
                t.Start();
            };
            captureMenu = m;
            m.Show(Cursor.Position);
            try { Native.SetForegroundWindow(m.Handle); } catch (Exception) { }     // so Esc and a click elsewhere close it
            m.Focus();
            return m;
        }
        /// <summary>Save as for a capture: the save folder and pattern suggested, the format from the file type.</summary>
        static string SaveCaptureAs(Bitmap b, string title)
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = Lang.T("Save the capture as");
                d.Filter = Output.PictureFilter;
                d.FilterIndex = Array.IndexOf(Output.Formats, Output.Format) + 1;
                try { d.InitialDirectory = Settings.SaveFolder; } catch (Exception) { }
                d.FileName = Output.MakeName(Output.Pattern, DateTime.Now, title, 0);
                d.AddExtension = true;
                d.OverwritePrompt = true;
                if (d.ShowDialog() != DialogResult.OK) return null;
                try { Output.SaveBitmap(b, d.FileName); return d.FileName; }
                catch (Exception ex) { MessageBox.Show(Lang.T("Could not save the capture:") + " " + ex.Message, "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Error); return null; }
            }
        }

        /// <summary>Paint by its full path: a bare "mspaint.exe" is looked for in the current folder first.
        /// Windows 10 has it in System32, Windows 11 as an app alias.</summary>
        internal static string PaintPath
        {
            get
            {
                string p = Path.Combine(Environment.SystemDirectory, "mspaint.exe");
                return File.Exists(p) ? p : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\mspaint.exe");
            }
        }

        /// <summary>A copy older than two days that is still as SnapMeasure made it (its name says when). Ctrl+S in Paint saves
        /// into the copy itself: one written again later holds the user's work and stays.</summary>
        internal static bool PaintCopyDone(string file, DateTime written, DateTime now)
        {
            // all in UTC, so a trip to another time zone changes nothing; names without the Z are from before 1.6, in local time
            DateTime made;
            string name = Path.GetFileNameWithoutExtension(file);
            return (DateTime.TryParseExact(name, "'Paint-'yyyyMMdd-HHmmss-fff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out made)
                 || DateTime.TryParseExact(name, "'Paint-'yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out made))
                && Math.Abs((written - made).TotalSeconds) < 5 && written < now.AddDays(-2);
        }

        /// <summary>Deletes the Open in Paint copies from earlier days (at start-up, and before a new one).</summary>
        internal static void TidyPaintCopies()
        {
            try
            {
                foreach (string old in Directory.GetFiles(Path.Combine(Path.GetTempPath(), "SnapMeasure"), "Paint-*.png"))
                    if (PaintCopyDone(old, File.GetLastWriteTimeUtc(old), DateTime.UtcNow)) File.Delete(old);
            }
            catch (Exception) { }       // no folder yet, or Paint still has one open
        }

        /// <summary>Opens a picture in Windows Paint (a PNG copy in the temp folder; Save in Paint writes into that copy).</summary>
        public static bool OpenInPaint(Bitmap b)
        {
            string dir = Path.Combine(Path.GetTempPath(), "SnapMeasure");
            Directory.CreateDirectory(dir);
            TidyPaintCopies();
            DateTime made = DateTime.UtcNow;
            string path = Path.Combine(dir, "Paint-" + made.ToString("yyyyMMdd-HHmmss-fff'Z'", CultureInfo.InvariantCulture) + ".png");
            b.Save(path, ImageFormat.Png);
            try { File.SetLastWriteTimeUtc(path, made); } catch (Exception) { }      // however long saving took: see PaintCopyDone
            try { System.Diagnostics.Process.Start(PaintPath, "\"" + path + "\""); return true; }
            catch (Exception ex) { MessageBox.Show(Lang.T("Could not open Paint:") + " " + ex.Message, "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
        }

        /// <summary>Prints a picture, as large as fits the page (never enlarged past 1 picture pixel = 1/96 inch… unless it is small: then up to the page).</summary>
        public static bool PrintPicture(IWin32Window owner, Bitmap b, string title)
        {
            using (System.Drawing.Printing.PrintDocument doc = new System.Drawing.Printing.PrintDocument())
            using (PrintDialog dlg = new PrintDialog())
            {
                doc.DocumentName = string.IsNullOrEmpty(title) ? "SnapMeasure" : title;
                dlg.Document = doc;
                dlg.UseEXDialog = true;
                if (b.Width > b.Height) doc.DefaultPageSettings.Landscape = true;
                if ((owner == null ? dlg.ShowDialog() : dlg.ShowDialog(owner)) != DialogResult.OK) return false;
                doc.PrintPage += (s, e) =>
                {
                    Rectangle mb = e.MarginBounds;               // hundredths of an inch
                    float sc = Math.Min(mb.Width / (float)b.Width, mb.Height / (float)b.Height);
                    float w = b.Width * sc, h = b.Height * sc;
                    e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    e.Graphics.DrawImage(b, mb.X + (mb.Width - w) / 2f, mb.Y + (mb.Height - h) / 2f, w, h);
                    e.HasMorePages = false;
                };
                doc.Print();
                return true;
            }
        }
        /// <summary>Settings → Capture: wait a moment (lets menus close) and decide whether to include the mouse pointer.</summary>
        static int PreCapture()
        {
            ScreenCapture.IncludeCursor = Settings.GetBool("CaptureCursor", false);
            ScreenCapture.ForgetCursor();
            return Math.Max(0, Math.Min(10000, Settings.GetInt("CaptureDelay", 0)));
        }

        /// <summary>Time AutoCAD needs to erase its crosshair after losing the focus (measured: gone within 30 ms).</summary>
        const int CadCrosshairWait = 60;
        static Form focusSink;

        /// <summary>AutoCAD and other CAD programs draw their own crosshair into the drawing, so it lands in any screen
        /// grab (the Windows pointer setting can't remove it). They erase it as soon as they lose the focus: take the
        /// focus with an invisible 1×1 window for a moment (like Greenshot, whose own window is in front when it grabs).
        /// Only for CAD programs: taking the focus would close an open menu in other apps.</summary>
        static bool HideCadCrosshair(IntPtr target)
        {
            if (target == IntPtr.Zero || !ScreenCapture.IsCadApp(Native.ProcessNameOf(target))) return false;
            // a drop-down or menu is open (e.g. an AutoCAD ribbon drop-down): taking the focus would close it before the grab.
            // The pointer is on the drop-down then, so there is no crosshair to hide anyway.
            if (Native.PopupOpenIn(target)) return false;
            if (focusSink == null || focusSink.IsDisposed)
            {
                focusSink = new Form();
                focusSink.FormBorderStyle = FormBorderStyle.None;
                focusSink.ShowInTaskbar = false;
                focusSink.StartPosition = FormStartPosition.Manual;
                focusSink.Bounds = new Rectangle(-32000, -32000, 1, 1);
                focusSink.Text = "SnapMeasure";
            }
            focusSink.Show();
            return Native.SetForegroundWindow(focusSink.Handle);
        }

        static ContextMenuStrip captureMenu;       // the after-capture menu while it is open
        static Action captureMenuClosed;

        static void GiveFocusBack(IntPtr target)
        {
            try
            {
                if (focusSink == null || focusSink.IsDisposed) return;
                bool ours = Native.GetForegroundWindow() == focusSink.Handle;
                focusSink.Dispose();      // not just hidden: a second SnapMeasure ends when no window is left
                if (ours && target != IntPtr.Zero) Native.SetForegroundWindow(target);
            }
            catch (Exception) { }
        }

        /// <summary>Runs one capture at a time. The capture delay is a timer, so the tray, editors and overlays keep
        /// working while it counts down; 'busy' stays set until the delayed capture has finished.</summary>
        static void Guard(Action a)
        {
            if (busy || WinRt.IsWaiting) return;
            busy = true;
            ScreenCapture.Target = Native.GetForegroundWindow();
            bool tookFocus = false;
            Action run = () =>
            {
                try { a(); }
                catch (Exception ex) { MessageBox.Show(Lang.T("Capture failed:") + " " + ex.Message, "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                finally
                {
                    // nothing of ours took over (cancelled, or copied to the clipboard): back to the app you were in
                    // with the menu after a capture still open, only once it has closed: handing it back now closes the menu
                    if (tookFocus)
                    {
                        IntPtr back = ScreenCapture.Target;
                        if (captureMenu != null) captureMenuClosed = () => GiveFocusBack(back);
                        else GiveFocusBack(back);
                    }
                    ScreenCapture.Target = IntPtr.Zero;
                    ScreenCapture.ForgetCursor();       // a cancelled capture (Esc) never used the pointer picture
                    busy = false;
                }
            };
            int ms;
            try
            {
                ms = PreCapture();
                tookFocus = HideCadCrosshair(ScreenCapture.Target);
                if (tookFocus) ms = Math.Max(ms, CadCrosshairWait);
            }
            catch { busy = false; ScreenCapture.Target = IntPtr.Zero; throw; }
            if (ms > 0)
            {
                try { Later(ms, run); }
                catch { busy = false; throw; }
            }
            else run();
        }

        public static void CaptureRegion() { CaptureRegion(false); }

        static void CaptureRegion(bool toEditor)
        {
            Guard(() =>
            {
                Rectangle r;
                string title;
                Bitmap b = ScreenCapture.SelectRegion(out r, out title);
                if (b == null) return;
                Settings.Set("LastRegion", r.X + "," + r.Y + "," + r.Width + "," + r.Height);
                forceEditor = toEditor;
                try { Deliver(b, Named(title, "Region " + r.Width + "×" + r.Height), r); }
                finally { forceEditor = false; }
            });
        }

        public static void CaptureActiveWindow()
        {
            Guard(() =>
            {
                IntPtr h = ScreenCapture.TargetOrForeground;
                Rectangle r = h == IntPtr.Zero ? Rectangle.Empty : Native.GetWindowBounds(h);
                r.Intersect(ScreenCapture.VirtualBounds);
                if (r.Width < 2 || r.Height < 2) return;
                Deliver(ScreenCapture.Grab(r), Named(Native.WindowTitle(h), "Window " + r.Width + "×" + r.Height), r);
            });
        }

        public static void CaptureScreenUnderCursor()
        {
            Guard(() =>
            {
                Rectangle r = Screen.FromPoint(Cursor.Position).Bounds;
                Deliver(ScreenCapture.Grab(r), Named(Native.WindowTitle(ScreenCapture.TargetOrForeground), "Screen " + r.Width + "×" + r.Height), r);
            });
        }

        public static void CaptureAllScreens()
        {
            Guard(() =>
            {
                Rectangle r = ScreenCapture.VirtualBounds;
                Deliver(ScreenCapture.Grab(r), "All screens " + r.Width + "×" + r.Height, r);
            });
        }

        public static void CaptureLastRegion()
        {
            string[] p = Settings.Get("LastRegion", "").Split(',');
            int x, y, w, h;
            if (p.Length != 4 || !int.TryParse(p[0], out x) || !int.TryParse(p[1], out y) || !int.TryParse(p[2], out w) || !int.TryParse(p[3], out h))
            {
                CaptureRegion();
                return;
            }
            Guard(() =>
            {
                Rectangle r = new Rectangle(x, y, w, h);
                r.Intersect(ScreenCapture.VirtualBounds);
                if (r.Width < 2 || r.Height < 2) return;
                List<string> titles = new List<string>();
                List<Rectangle> wins = Native.GetVisibleWindowRects(titles);
                string t = ScreenCapture.TitleFor(r, wins, titles, Native.WindowTitle(ScreenCapture.TargetOrForeground));
                Deliver(ScreenCapture.Grab(r), Named(t, "Last region " + r.Width + "×" + r.Height), r);
            });
        }

        public static void OpenFromClipboard()
        {
            try
            {
                // only read: the clipboard (and Windows clipboard history) is left exactly as it was
                Bitmap b = ClipboardPicture();
                if (b == null) { MessageBox.Show(Lang.T("The clipboard doesn't contain an image."), "SnapMeasure"); return; }
                try { ProjectFile.CheckImageSize(b.Width, b.Height); }
                catch { b.Dispose(); throw; }
                EditorForm f = new EditorForm(b, "Clipboard");
                f.Show();
                f.Activate();
            }
            catch (Exception ex) { MessageBox.Show(Lang.T("Could not read the clipboard:") + " " + ex.Message, "SnapMeasure"); }
        }

        /// <summary>The picture on the clipboard at full quality, or null. The PNG copy is taken first when there is one
        /// (browsers, Office, Snipping Tool put it there): it keeps transparency and every pixel exactly; otherwise the
        /// bitmap copy, which holds the same pixels for a screenshot.</summary>
        public static Bitmap ClipboardPicture()
        {
            IDataObject d = Clipboard.GetDataObject();
            if (d == null) return null;
            if (d.GetDataPresent("PNG"))
            {
                try
                {
                    System.IO.Stream st = d.GetData("PNG") as System.IO.Stream;
                    if (st != null)
                        using (st)
                        using (Bitmap png = new Bitmap(st))
                        {
                            Bitmap copy = new Bitmap(png.Width, png.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                            using (Graphics g = Graphics.FromImage(copy)) g.DrawImageUnscaled(png, 0, 0);
                            copy.SetResolution(96, 96);
                            return copy;
                        }
                }
                catch (Exception) { }
            }
            if (!Clipboard.ContainsImage()) return null;
            using (Image img = Clipboard.GetImage())
                return img == null ? null : new Bitmap(img);
        }

        public static string FailedHotkeys = "";

        /// <summary>About = the About tab of the settings window.</summary>
        public static void ShowAbout(IWin32Window owner)
        {
            Dialogs.ShowSettings(owner, 5);       // tabs: General, Capture, Output, Styles, Festivals, About
        }

        /// <summary>Empty canvas to draw and scribble on.</summary>
        public static void NewBlankCanvas(IWin32Window owner)
        {
            int w, h; string paper;
            if (!Dialogs.NewCanvas(owner, out w, out h, out paper)) return;
            Bitmap b = Canvas.BlankImage(w, h, Papers.BackColor(paper));
            Papers.Decorate(b, paper);
            EditorForm f = new EditorForm(b, "Blank " + w + "×" + h);
            f.Show();
            f.Activate();
        }

        /// <summary>Opens one page of a PDF (Windows' own PDF renderer). The page's paper size makes drawing scales exact.</summary>
        static Form LoadPdf(string path)
        {
            PdfImport.Info info = PdfImport.Read(path);
            if (info.Pages < 1) throw new InvalidDataException(Lang.T("The PDF has no pages."));
            int page, dpi;
            if (!Dialogs.PdfPage(null, path, info.Pages, out page, out dpi)) return null;
            double useDpi = dpi;
            SizeF mm;
            Bitmap b = PdfImport.Render(path, page - 1, ref useDpi, out mm);
            string title = Path.GetFileNameWithoutExtension(path) + (info.Pages > 1 ? " – page " + page : "");
            EditorForm f = new EditorForm(b, title);
            f.PaperMmPerPx = 25.4 / useDpi;
            return f;
        }

        /// <summary>Scrolling capture: pick the area, then SnapMeasure scrolls it and joins the pieces.</summary>
        public static void CaptureScrolling()
        {
            Guard(() =>
            {
                Rectangle r;
                string title;
                Bitmap sel = ScreenCapture.SelectRegion(out r, out title);
                if (sel == null) return;
                sel.Dispose();
                ScreenCapture.IncludeCursor = false;      // the pointer sits in the middle while scrolling
                Thread.Sleep(150);
                Bitmap b = ScrollCapture.Capture(r);
                if (b == null) return;
                Deliver(b, Named(title, "Scrolling " + b.Width + "×" + b.Height));
            });
        }

        /// <summary>Puts text on the clipboard, retrying briefly if another program has it open. False = still locked.</summary>
        public static bool TrySetClipboardText(string t)
        {
            for (int i = 0; i < 5; i++)
            {
                try { Clipboard.SetText(t); return true; }
                catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(60); }
            }
            return false;
        }

        /// <summary>Same for a picture.</summary>
        public static bool TrySetClipboardImage(Image img)
        {
            for (int i = 0; i < 5; i++)
            {
                try { Clipboard.SetImage(img); return true; }
                catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(60); }
            }
            return false;
        }

        /// <summary>Capture text: pick an area of the screen, the text in it goes to the clipboard.
        /// 'done' gets the status message (after the capture delay, if one is set).</summary>
        public static void CaptureText(Action<string> done)
        {
            Guard(() =>
            {
                string msg = null;
                Rectangle r;
                string title;
                Bitmap b = ScreenCapture.SelectRegion(out r, out title);
                if (b == null) return;
                using (b)
                {
                    if (!TextRecognition.Available) msg = Lang.T("Windows has no text-recognition language installed (Settings → Time & language → Language).");
                    else
                    {
                        string t = TextRecognition.Read(b, null, true).Text;
                        if (t.Trim().Length == 0) msg = Lang.T("No text found in that area.");
                        else if (!TrySetClipboardText(t)) msg = Lang.T("The clipboard is busy (another program has it open). Try again.");
                        else
                        {
                            string one = t.Replace("\r", "").Replace("\n", " · ");
                            msg = Lang.T("Text copied:") + " " + (one.Length > 120 ? one.Substring(0, 120) + "…" : one);
                        }
                    }
                }
                if (done != null) done(msg);
            });
        }

        public static Form LoadEditor(string path)
        {
            try
            {
                path = Output.LongPath(path);
                if (Path.GetExtension(path).ToLowerInvariant() == ".snapm")
                {
                    Form project = EditorForm.OpenProject(path);
                    if (project != null) Recent.Add(path);
                    return project;
                }
                if (Path.GetExtension(path).ToLowerInvariant() == ".pdf")
                {
                    Form pdf = LoadPdf(path);
                    if (pdf != null) Recent.Add(path);
                    return pdf;
                }
                Bitmap b;
                using (FileStream fs = File.OpenRead(path))
                using (Image tmp = Image.FromStream(fs, false, true))
                {
                    ProjectFile.CheckImageSize(tmp.Width, tmp.Height);
                    Canvas.Upright(tmp);
                    b = new Bitmap(tmp);
                }
                EditorForm opened = new EditorForm(b, Path.GetFileNameWithoutExtension(path));
                Recent.Add(path);
                return opened;
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format(Lang.T("Could not open {0}:"), Path.GetFileName(path)) + "\n" + ex.Message, "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return null;
            }
        }

        public static void OpenFile(string path)
        {
            Form f = LoadEditor(path);
            if (f != null) { f.Show(); f.Activate(); }
        }
    }

    internal class HotkeyWindow : NativeWindow, IDisposable
    {
        public event Action<int> Pressed;
        public event Action Ending;         // Windows ends the app: shutdown, sign-out, a Store update
        readonly List<int> ids = new List<int>();

        public HotkeyWindow() { CreateHandle(new CreateParams()); }

        public bool Register(int id, uint mods, Keys key)
        {
            bool ok = Native.RegisterHotKey(Handle, id, mods | Native.MOD_NOREPEAT, (uint)key);
            if (ok) ids.Add(id);
            return ok;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && Pressed != null) Pressed(m.WParam.ToInt32());
            if (m.Msg == Native.WM_ENDSESSION && m.WParam != IntPtr.Zero && Ending != null) Ending();      // 0 = the shutdown was called off
            base.WndProc(ref m);
        }

        public void UnregisterAll()
        {
            foreach (int id in ids) Native.UnregisterHotKey(Handle, id);
            ids.Clear();
        }

        public void Dispose()
        {
            UnregisterAll();
            DestroyHandle();
        }
    }

    /// <summary>The capture keys, two per capture (Settings → General). Stored as numbers in SnapMeasure.ini.</summary>
    internal static class Hotkeys
    {
        public static readonly string[] Ids = { "Region", "Window", "Screen", "LastRegion", "Scrolling", "Text", "Clipboard" };
        public static readonly string[] Labels = { "Capture region / window", "Capture active window", "Capture screen under mouse",
                                                   "Capture last region again", "Scrolling capture (long page)", "Capture text (OCR)",
                                                   "Open clipboard picture in the editor" };
        const Keys CS = Keys.Control | Keys.Shift;
        static readonly Keys[] DefMain = { Keys.PrintScreen, Keys.Alt | Keys.PrintScreen, Keys.Control | Keys.PrintScreen, Keys.Shift | Keys.PrintScreen, Keys.None, CS | Keys.T, CS | Keys.PrintScreen };
        // Ctrl+Shift+7, not Ctrl+Shift+V: a capture key works in every app, and Ctrl+Shift+V is "paste as plain text" there
        static readonly Keys[] DefAlt = { CS | Keys.D1, CS | Keys.D2, CS | Keys.D3, CS | Keys.D4, CS | Keys.D5, CS | Keys.D6, CS | Keys.D7 };

        /// <summary>Set by the tray: true = let go of every capture key (while a key box is being filled in), false = take them again.</summary>
        public static Action<bool> Pause;

        static string Key(int i, int slot) { return "Hotkey" + Ids[i] + (slot == 0 ? "" : "2"); }

        public static Keys Default(int i, int slot) { return slot == 0 ? DefMain[i] : DefAlt[i]; }

        public static Keys Get(int i, int slot)
        {
            string v = Settings.Get(Key(i, slot), null);
            int n;
            if (v == null || !int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return Default(i, slot);
            return (Keys)n;
        }

        public static void Set(int i, int slot, Keys k) { Settings.Set(Key(i, slot), ((int)k).ToString(CultureInfo.InvariantCulture)); }

        public static string Signature()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < Ids.Length; i++) sb.Append((int)Get(i, 0)).Append(',').Append((int)Get(i, 1)).Append(';');
            return sb.ToString();
        }

        public static uint Mods(Keys k)
        {
            uint m = 0;
            if ((k & Keys.Alt) != 0) m |= Native.MOD_ALT;
            if ((k & Keys.Control) != 0) m |= Native.MOD_CONTROL;
            if ((k & Keys.Shift) != 0) m |= Native.MOD_SHIFT;
            return m;
        }

        /// <summary>A key on its own may only be one that never types text (PrtSc, F1–F24, Pause …).</summary>
        public static bool Usable(Keys k)
        {
            Keys code = k & Keys.KeyCode;
            if (code == Keys.None || code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu || code == Keys.LWin || code == Keys.RWin) return false;
            if ((k & (Keys.Control | Keys.Alt)) != 0) return true;
            return code == Keys.PrintScreen || code == Keys.Pause || code == Keys.Scroll || (code >= Keys.F1 && code <= Keys.F24);
        }

        public static string Text(Keys k)
        {
            if (k == Keys.None) return "";
            List<string> p = new List<string>();
            if ((k & Keys.Control) != 0) p.Add("Ctrl");
            if ((k & Keys.Shift) != 0) p.Add("Shift");
            if ((k & Keys.Alt) != 0) p.Add("Alt");
            Keys code = k & Keys.KeyCode;
            string name;
            if (code == Keys.PrintScreen) name = "PrtSc";
            else if (code >= Keys.D0 && code <= Keys.D9) name = ((int)(code - Keys.D0)).ToString(CultureInfo.InvariantCulture);
            else if (code >= Keys.NumPad0 && code <= Keys.NumPad9) name = "Num " + (int)(code - Keys.NumPad0);
            else if (code == Keys.Scroll) name = "Scroll Lock";
            else name = code.ToString();
            p.Add(name);
            return string.Join("+", p.ToArray());
        }
    }

    /// <summary>Windows 11 can give Print Screen to Snipping Tool (Settings → Accessibility → Keyboard). SnapMeasure cannot change
    /// that (and a Store app's registry changes stay private). It only speaks up when Windows really refused the key at start-up,
    /// and then points the user to the page. State in the ini: none, "seen" (the start-up message was shown), "hidden" (Hide).</summary>
    internal static class PrtScHint
    {
        const string Page = "ms-settings:easeofaccess-keyboard";
        internal static bool Force = false;        // self-test only: show the hint whatever Windows says

        /// <summary>'taken' = the plain Print Screen key could not be registered (another app, usually Snipping Tool, has it).</summary>
        internal static bool Needed(bool taken, string state) { return taken && state != "hidden"; }

        public static bool Check()
        {
            return Force || Needed(Array.IndexOf(App.FailedHotkeys.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries), "PrtSc") >= 0,
                SnapMeasure.Settings.Get("PrtScHint", null));
        }

        /// <summary>Opens the Windows page and says which switch to turn off.</summary>
        public static void OpenSetting()
        {
            try { Process.Start(Page); } catch (Exception) { return; }
            if (App.Notify != null) App.Notify("In Windows Settings, turn off “Use the Print screen key to open screen capture”.");
        }
    }

    /// <summary>A box that records a key combination: click it and press the keys; Delete or Backspace clears it.</summary>
    internal class HotkeyBox : TextBox
    {
        Keys value;
        public Label Note;                   // where a refused combination is explained

        public HotkeyBox()
        {
            ReadOnly = true;
            BackColor = SystemColors.Window;
            Cursor = Cursors.Hand;
            ShortcutsEnabled = false;
        }

        public Keys Value { get { return value; } set { this.value = value; Text = value == Keys.None ? Lang.T("(none)") : Hotkeys.Text(value); } }

        protected override void OnEnter(EventArgs e) { base.OnEnter(e); if (Hotkeys.Pause != null) Hotkeys.Pause(true); BackColor = Theme.MapBack(Color.FromArgb(255, 250, 220)); }
        protected override void OnLeave(EventArgs e) { base.OnLeave(e); if (Hotkeys.Pause != null) Hotkeys.Pause(false); BackColor = Theme.MapBack(Color.White); }

        protected override bool IsInputKey(Keys keyData) { return (keyData & Keys.KeyCode) != Keys.Tab || (keyData & (Keys.Control | Keys.Alt)) != 0; }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            e.SuppressKeyPress = true; e.Handled = true;
            Take(e.KeyData);
        }

        // Print Screen only sends key-up
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.PrintScreen) Take(e.KeyData);
            e.Handled = true;
        }

        void Take(Keys k)
        {
            Keys code = k & Keys.KeyCode;
            if ((code == Keys.Delete || code == Keys.Back) && (k & Keys.Modifiers) == 0) { Value = Keys.None; Say(""); return; }
            if (code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu) return;     // still choosing modifiers
            if (!Hotkeys.Usable(k)) { Say(string.Format(Lang.T("{0} would block typing – add Ctrl or Alt, or use PrtSc / F-keys."), Hotkeys.Text(k))); return; }
            Value = k; Say("");
        }

        void Say(string s) { if (Note != null) Note.Text = s; }
    }

    internal class TrayContext : ApplicationContext
    {
        readonly NotifyIcon ni;
        readonly HotkeyWindow hk;
        readonly Dictionary<int, Action> actions = new Dictionary<int, Action>();
        readonly List<string> okKeys = new List<string>(), failedKeys = new List<string>();

        public TrayContext()
        {
            ni = new NotifyIcon();
            ShowIcon();
            ni.Visible = true;

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem region = Item(menu, "Capture region / window", "", () => App.CaptureRegion());
            region.Font = new Font(region.Font, FontStyle.Bold);
            region.Image = Icons.Cmd("region", 16);
            ToolStripMenuItem win = Item(menu, "Capture active window", "", () => App.CaptureActiveWindow(), false);
            win.Image = Icons.Cmd("window", 16);
            ToolStripMenuItem scr = Item(menu, "Capture screen under mouse", "", () => App.CaptureScreenUnderCursor());
            scr.Image = Icons.Cmd("screen", 16);
            Item(menu, "Capture all screens", "", () => App.CaptureAllScreens()).Image = Icons.Cmd("allscreens", 16);
            ToolStripMenuItem last = Item(menu, "Capture last region again", "", () => App.CaptureLastRegion());
            last.Image = Icons.Cmd("lastregion", 16);
            Item(menu, "Capture region in 3 seconds", "", () => App.Later(3000, App.CaptureRegion)).Image = Icons.Cmd("timer", 16);
            ToolStripMenuItem scroll = Item(menu, "Scrolling capture (long page)", "", () => App.CaptureScrolling());
            scroll.Image = Icons.Cmd("scroll", 16);
            ToolStripMenuItem text = Item(menu, "Capture text (OCR) to clipboard", "", CaptureTextNow);
            text.Image = Icons.Cmd("textcap", 16);
            menu.Items.Add(new ToolStripSeparator());
            Item(menu, "New blank canvas…", "", () => App.NewBlankCanvas(null), false).Image = Icons.Cmd("blank", 16);
            Item(menu, "Open image, PDF or project…", "", OpenDialog, false).Image = Icons.Cmd("open", 16);
            ToolStripMenuItem clip = Item(menu, "Open image from clipboard", "", () => App.OpenFromClipboard(), false);
            clip.Image = Icons.Cmd("clipboard", 16);
            keyItems = new ToolStripMenuItem[] { region, win, scr, last, scroll, text, clip };
            ToolStripMenuItem recent = new ToolStripMenuItem("Recent files"), closed = new ToolStripMenuItem("Reopen closed drawing");
            recent.DropDownItems.Add(new ToolStripMenuItem("(none)"));
            closed.DropDownItems.Add(new ToolStripMenuItem("(none)"));
            recent.DropDownOpening += (s, e) => Recent.FillFiles(recent.DropDownItems);
            closed.DropDownOpening += (s, e) => Recent.FillClosed(closed.DropDownItems);
            menu.Items.Add(recent);
            menu.Items.Add(closed);
            menu.Items.Add(new ToolStripSeparator());
            Item(menu, "On-screen ruler", "", Overlays.ShowRuler, false).Image = Icons.Cmd("ruler", 16);
            Item(menu, "On-screen protractor", "", Overlays.ShowProtractor, false).Image = Icons.Cmd("protractor", 16);
            Item(menu, "Close rulers && protractors", "", Overlays.CloseAll, false).Image = Icons.Cmd("close", 16);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem copy = new ToolStripMenuItem("Copy every capture to clipboard");
            copy.Checked = Settings.GetBool("CopyOnCapture", true);
            copy.Click += (s, e) => { copy.Checked = !copy.Checked; Settings.Set("CopyOnCapture", copy.Checked ? "1" : "0"); };
            menu.Items.Add(copy);
            ToolStripMenuItem boot = new ToolStripMenuItem("Start with Windows");
            boot.ToolTipText = "Start SnapMeasure in the tray when you sign in, so the capture keys always work";
            boot.Click += (s, e) =>
            {
                string note;
                boot.Checked = Startup.Set(!boot.Checked, out note);
                if (note != null) MessageBox.Show(note, "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            menu.Items.Add(boot);
            // read the state each time the menu opens (it can also be changed in Windows Settings → Apps → Startup)
            menu.Opening += (s, e) => { if (WinRt.IsWaiting) e.Cancel = true; else boot.Checked = Startup.IsOn; };      // no Exit or capture while Windows works
            Startup.RefreshPath();
            Item(menu, "Settings (capture, output)…", "", () => Dialogs.ShowSettings(null, 0), false).Image = Icons.Cmd("settings", 16);
            Item(menu, "Open save folder", "", OpenFolder, false).Image = Icons.Cmd("folderopen", 16);
            menu.Items.Add(new ToolStripSeparator());
            Item(menu, "About SnapMeasure && shortcuts…", "", ShowAbout, false).Image = Icons.Cmd("help", 16);
            ToolStripMenuItem support = Item(menu, "Buy me a coffee", "", () => App.OpenSupport(), false);
            support.Image = Icons.Cmd("coffee", 16);
            support.ToolTipText = "Optional. Nothing in SnapMeasure is locked.";
            Item(menu, "Exit", "", ExitApp, false).Image = Icons.Cmd("exit", 16);
            ni.ContextMenuStrip = menu;
            Lang.Apply(menu.Items);
            App.Notify = m => { try { openOnClick = false; ni.ShowBalloonTip(3000, "SnapMeasure", Lang.T(m), ToolTipIcon.Info); } catch { } };
            ni.BalloonTipClicked += (s, e) => { if (openOnClick) { openOnClick = false; PrtScHint.OpenSetting(); } };
            ni.BalloonTipClosed += (s, e) => openOnClick = false;
            // a click on the tray icon takes a region (1.4): it never opens the last file or the clipboard picture
            ni.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left && !WinRt.IsWaiting) App.CaptureRegion(); };

            hk = new HotkeyWindow();
            hk.Pressed += id => { Action a; if (!WinRt.IsWaiting && actions.TryGetValue(id, out a)) a(); };      // not in the middle of a Windows PDF / text call
            // the editors keep their drawings and close by themselves; without this the tray part stayed, and Windows recorded a hang after 30 s
            hk.Ending += () => { App.WindowsEnds(); ni.Visible = false; ExitThread(); };
            // closed for an update: Windows starts it again, quietly in the tray, so the capture keys go on working
            try { Native.RegisterApplicationRestart(Startup.Arg, Native.RESTART_ONLY_UPDATES); } catch (Exception ex) { ErrorLog.Write("restart after update", ex); }
            RegisterKeys();
            // compile the editor in the background of start-up, unless a capture or window is already open
            App.Later(3000, () => { if (Application.OpenForms.Count == 0) App.WarmUp(); });
            App.Later(5000, ShellPreview.Refresh);      // .snapm thumbnails in File Explorer follow the exe if it was moved
            App.Later(8000, Recent.Trim);      // the 30 days also end when nothing is closed, or with Recent files off
            // a key box in Settings needs the keys itself; another SnapMeasure window may change them in the settings file
            Hotkeys.Pause = p => { if (p) hk.UnregisterAll(); else RegisterKeys(); };
            keyWatch = new System.Windows.Forms.Timer();
            keyWatch.Interval = 2000;
            keyWatch.Tick += (s, e) => { if (Hotkeys.Signature() != keySig) RegisterKeys(); ShowIcon(); };
            keyWatch.Start();

            string first = Hotkeys.Text(Hotkeys.Get(0, 0)), alt = Hotkeys.Text(Hotkeys.Get(0, 1));
            string msg = failedKeys.Count == 0
                ? string.Format(Lang.T("Press {0} to capture. Right-click this icon for more."), first.Length > 0 ? first : alt)
                : string.Format(Lang.T("Ready. These keys are taken by another app (e.g. Windows Snipping Tool or Greenshot): {0}."), string.Join(", ", failedKeys.ToArray())) +
                  "\n" + Lang.T("Pick other keys in Settings → General.");
            if (!App.QuietStart && PrtScHint.Check() && SnapMeasure.Settings.Get("PrtScHint", null) == null)
            {
                // once: a click on this message opens the Windows page; the About tab keeps a link
                SnapMeasure.Settings.Set("PrtScHint", "seen");
                openOnClick = true;
                ni.ShowBalloonTip(10000, Lang.T("Print Screen is taken by another app"),
                    string.Format(Lang.T("SnapMeasure captures with {0}. If it is Snipping Tool, click here to open the Windows setting."), alt.Length > 0 ? alt : Lang.T("a click on this icon")), ToolTipIcon.Info);
            }
            else if (Recent.KeptNews())      // also on a quiet start: the windows are gone and nobody chose that
                ni.ShowBalloonTip(10000, Lang.T("Your unsaved drawings were kept"),
                    Lang.T("Windows closed SnapMeasure. Right-click this icon → Reopen closed drawing.") + (failedKeys.Count > 0 ? "\n" + msg : ""), ToolTipIcon.Info);
            else if (!App.QuietStart || failedKeys.Count > 0)
                ni.ShowBalloonTip(5000, Lang.T("SnapMeasure is running"), msg, failedKeys.Count == 0 ? ToolTipIcon.Info : ToolTipIcon.Warning);
        }

        Icon windowIcon;

        /// <summary>The icon and its hover text for today. Also runs on the timer: the app stays open for days, and the switch in
        /// Settings works at once.</summary>
        void ShowIcon()
        {
            Icon tray = AppIcon.Tray(), win = AppIcon.Get();
            string tip = TrayTip();
            if (ni.Icon != tray) ni.Icon = tray;
            if (ni.Text != tip) ni.Text = tip;
            if (windowIcon != null && windowIcon != win)
                foreach (Form f in Application.OpenForms) if (f.Icon == windowIcon) f.Icon = win;
            windowIcon = win;
        }

        internal static string TrayTip()
        {
            List<Festival> now = Festivals.Now();
            if (now.Count == 0) return Lang.T("SnapMeasure – Print Screen to capture");
            // Windows takes 63 characters: the capture key goes first when a name is long, then the end of the names
            const string app = "SnapMeasure – ";
            string names = app + Festivals.Names(now), all = Lang.T(app + "Print Screen to capture").Replace(app, names + " · ");
            return all.Length <= 63 ? all : names.Length <= 63 ? names : names.Substring(0, 62) + "…";
        }

        bool openOnClick;               // the balloon on screen is the Print Screen hint: a click on it opens the Windows page
        ToolStripMenuItem[] keyItems;
        System.Windows.Forms.Timer keyWatch;
        string keySig = "";

        /// <summary>(Re)registers the capture keys from Settings → General and shows them in the tray menu.</summary>
        void RegisterKeys()
        {
            hk.UnregisterAll();
            actions.Clear(); okKeys.Clear(); failedKeys.Clear();
            Action[] runs = { App.CaptureRegion, App.CaptureActiveWindow, App.CaptureScreenUnderCursor, App.CaptureLastRegion, App.CaptureScrolling, CaptureTextNow, App.OpenFromClipboard };
            int id = 1;
            // the tray menu stays plain (no key texts): the keys are in Settings → General and About & shortcuts
            for (int i = 0; i < Hotkeys.Ids.Length; i++)
                for (int slot = 0; slot < 2; slot++)
                {
                    Keys k = Hotkeys.Get(i, slot);
                    if (k == Keys.None || !Hotkeys.Usable(k)) continue;
                    Reg(id++, Hotkeys.Mods(k), k & Keys.KeyCode, Hotkeys.Text(k), runs[i]);
                }
            // the keys show as a tooltip when the mouse rests on an item (the menu itself stays plain)
            for (int i = 0; i < keyItems.Length && i < Hotkeys.Ids.Length; i++)
            {
                List<string> ks = new List<string>();
                for (int slot = 0; slot < 2; slot++)
                {
                    Keys k = Hotkeys.Get(i, slot);
                    if (k != Keys.None && Hotkeys.Usable(k)) ks.Add(Hotkeys.Text(k));
                }
                keyItems[i].ToolTipText = ks.Count == 0 ? "" : string.Join("   or   ", ks.ToArray());
            }
            keySig = Hotkeys.Signature();
            App.FailedHotkeys =string.Join(", ", failedKeys.ToArray());
        }

        ToolStripMenuItem Item(ContextMenuStrip m, string text, string keys, Action a, bool delayed = true)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text);
            if (!string.IsNullOrEmpty(keys)) it.ShortcutKeyDisplayString = keys;
            // let the menu fade out before the screen is frozen
            it.Click += (s, e) => { if (delayed) App.Later(250, a); else a(); };
            m.Items.Add(it);
            return it;
        }

        void Reg(int id, uint mods, Keys key, string name, Action a)
        {
            actions[id] = a;
            if (hk.Register(id, mods, key)) okKeys.Add(name); else failedKeys.Add(name);
        }

        void CaptureTextNow()
        {
            App.CaptureText(msg =>
            {
                if (!string.IsNullOrEmpty(msg)) ni.ShowBalloonTip(4000, "SnapMeasure – text", msg, ToolTipIcon.Info);
            });
        }

        void OpenDialog()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Images, PDF and projects|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.pdf;*.snapm|All files|*.*";
                if (d.ShowDialog() == DialogResult.OK) App.OpenFile(d.FileName);
            }
        }

        void OpenFolder()
        {
            try
            {
                string dir = Settings.SaveFolder;
                Directory.CreateDirectory(dir);
                // the shell opens the folder itself: no quoting, so a trailing \ (e.g. D:\Shots\) can't break the path
                ProcessStartInfo psi = new ProcessStartInfo(Path.GetFullPath(dir));
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "SnapMeasure"); }
        }

        void ShowAbout()
        {
            App.FailedHotkeys = string.Join(", ", failedKeys.ToArray());
            App.ShowAbout(null);
        }

        void ExitApp()
        {
            List<Form> open = new List<Form>();
            foreach (Form f in Application.OpenForms) open.Add(f);
            foreach (Form f in open)
            {
                f.Close();
                if (!f.IsDisposed && f.Visible) return;   // user cancelled closing an unsaved editor
            }
            keyWatch.Stop(); keyWatch.Dispose();
            Hotkeys.Pause = null;
            hk.Dispose();
            ni.Visible = false;
            ni.Dispose();
            ExitThread();
        }
    }

    internal static class AboutText
    {
        public static string Shortcuts(string failed)
        {
            // one shortcut per line, keys in a column of their own: the box is narrow and must not wrap a line
            // in the middle (that broke the columns); grouped like the editor's tool column
            StringBuilder sb = new StringBuilder();
            // keys too long for their column (two long capture keys) get a line of their own, so the columns never run together
            Action<string, string> row = (key, what) =>
            {
                key = Lang.T(key); what = Lang.T(what);          // "Double-click" and the descriptions
                if (key.Length < KeyCol) sb.AppendLine("  " + key.PadRight(KeyCol) + what);
                else { sb.AppendLine("  " + key); sb.AppendLine("  " + "".PadRight(KeyCol) + what); }
            };
            sb.AppendLine(Lang.T("Capture – your keys, set in Settings → General"));
            for (int i = 0; i < Hotkeys.Ids.Length; i++)
            {
                string a = Hotkeys.Text(Hotkeys.Get(i, 0)), b = Hotkeys.Text(Hotkeys.Get(i, 1));
                string keys = a.Length > 0 && b.Length > 0 ? a + " / " + b : (a + b);
                row(keys.Length > 0 ? keys : Lang.T("(no key)"), Hotkeys.Labels[i]);
            }
            row("Esc", "finish a scrolling capture");
            if (!string.IsNullOrEmpty(failed)) sb.AppendLine("  " + Lang.T("Not available (used by another app):") + " " + failed);
            sb.AppendLine();
            sb.AppendLine(Lang.T("Measure"));
            row("K", "calibrate the scale");
            row("D", "dimension");
            row("Shift+D", "quick distance (draws nothing)");
            row("W  /  Q", "path length  /  perimeter");
            row("M", "area");
            row("X", "cut-out: an opening, or a hollow in a polygon");
            row("G", "angle (Shift = 45° steps)");
            row("Shift+R", "radius / diameter / arc length");
            row("I", "coordinates");
            row("Double-click", "value box: label  ·  side: add a node");
            sb.AppendLine();
            sb.AppendLine(Lang.T("Count"));
            row("N  /  Shift+N", "number markers  /  letter markers");
            row("Shift+M", "symbol marker (any character, doesn't count up)");
            sb.AppendLine();
            sb.AppendLine(Lang.T("Draw"));
            row("A  /  L", "arrow  /  line");
            row("Shift+A", "leader (arrow with a text)");
            row("Shift+P", "polyline");
            row("Shift+L", "arc");
            row("F", "freehand");
            row("R  /  E", "rectangle  /  ellipse");
            row("P", "polygon");
            row("U", "revision cloud");
            sb.AppendLine();
            sb.AppendLine(Lang.T("Highlight"));
            row("H", "focus: highlight, spotlight, gray, magnify");
            row("B", "pixelate");
            row("Shift+H", "highlighter pen");
            sb.AppendLine();
            sb.AppendLine(Lang.T("Text"));
            row("T", "text");
            row("S", "speech bubble");
            row("Shift+Z", "stamp");
            row("Shift+F", "fill a closed area (paint bucket)");
            row("O", "note (not printed)");
            row("Shift+T", "copy text from an area (OCR)");
            sb.AppendLine();
            sb.AppendLine(Lang.T("Edit"));
            row("C", "crop (Delete = remove the crop)");
            row("Ctrl+Plus / Minus", "extend / shrink the added room by 10 px a side");
            row("Ctrl+Plus + arrow", "extend one side (Ctrl+Minus + arrow: shrink it)");
            row("Enter", "zoom to the selected item (Home: whole picture)");
            row("Ctrl+I / Ctrl+G", "invert colours / grayscale");
            row("Ctrl+F / Ctrl+H", "find / replace text, labels and tools");
            row("Ctrl+A", "select all");
            row("Ctrl+C / X / V", "copy, cut, paste shapes");
            row("Ctrl+D", "duplicate");
            row("Ctrl+] / Ctrl+[", "forward / backward (+Shift = front / back)");
            row("Ctrl+Shift+M", "match properties");
            row("Alt+1 … 9", "line colour (Alt+Shift = fill colour)");
            row("Alt+L / Alt+F", "line / fill colour picker");
            row("Ctrl+Shift+C", "pick a colour from the screen");
            sb.AppendLine();
            sb.AppendLine(Lang.T("View and save"));
            row("Home", "fit and centre");
            row("Z", "zoom to area (drag a box)");
            row("Ctrl+wheel", "zoom");
            row("Space+drag", "pan (or the middle mouse button)");
            row("Space", "last tool again; once more = back to Select");
            row("Shift", "level or upright; squares and circles");
            row("Alt", "no snapping, no magnifier");
            row("F3", "snap on / off");
            row("F8", "ortho on / off");
            row("F12", "dynamic input on / off");
            row("Ctrl+R", "rulers");
            row("F4", "scale panel");
            row("Ctrl+L", "keep inside the picture (lock)");
            row("Ctrl+S", "save the picture (and the .snapm)");
            row("Ctrl+Shift+S", "save as");
            row("Ctrl+P", "pin to the screen");
            row("R / H / V / C", "in a pin: rotate, mirror, flip, crop");
            sb.AppendLine();
            sb.AppendLine(Lang.T("Settings file:") + " " + Settings.FilePath);
            return sb.ToString();
        }

        /// <summary>Width of the keys column (characters): the longest capture keys, "Shift+PrtSc / Ctrl+Shift+4".</summary>
        const int KeyCol = 28;
    }

    /// <summary>Portable settings: SnapMeasure.ini next to the exe (falls back to %APPDATA% if that folder is read-only).</summary>
    internal static class Settings
    {
        static readonly Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static string FilePath;
        const string Header = "; SnapMeasure settings";
        static readonly List<string> kept = new List<string>();      // lines that are not settings (a note typed into the ini)

        public static void Load()
        {
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            if (CanWrite(exeDir)) FilePath = Path.Combine(exeDir, "SnapMeasure.ini");
            else
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnapMeasure");
                Directory.CreateDirectory(dir);
                FilePath = Path.Combine(dir, "SnapMeasure.ini");
            }
            ReadFile();
        }

        static DateTime readStamp = DateTime.MinValue;

        static void ReadFile()
        {
            try
            {
                if (FilePath == null || !File.Exists(FilePath)) return;
                DateTime t = File.GetLastWriteTimeUtc(FilePath);
                string[] lines = File.ReadAllLines(FilePath);
                kept.Clear(); d.Clear();
                foreach (string line in lines)
                {
                    int i = line.IndexOf('=');
                    if (i > 0 && !line.StartsWith(";")) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    else if (line.Trim().Length > 0 && line != Header) kept.Add(line);
                }
                readStamp = t;
            }
            catch (Exception) { }
        }

        /// <summary>Another SnapMeasure window (e.g. an editor opened from Explorer runs as its own program) may have
        /// changed the settings file: read it again so every window uses the latest settings and none overwrites another's.</summary>
        static int lastLook;

        /// <summary>The settings file is not the one read or written last.</summary>
        static bool Stale { get { return FilePath != null && File.Exists(FilePath) && File.GetLastWriteTimeUtc(FilePath) != readStamp; } }

        static void Refresh(bool force)
        {
            try
            {
                // every Lang.T() asks for the language: a file look each time (about 40 us) made windows open slowly
                int now = Environment.TickCount;
                if (!force && lastLook != 0 && unchecked((uint)(now - lastLook)) < 500u) return;     // TickCount wraps after 24.9 days
                lastLook = now == 0 ? 1 : now;
                if (Stale) ReadFile();
                // before saving: a file that could not be read (locked by a backup or virus scanner) gets a few more tries
                for (int i = 0; force && i < 5 && Stale; i++) { Thread.Sleep(40); ReadFile(); }
            }
            catch (Exception) { }
        }

        static bool CanWrite(string dir)
        {
            try
            {
                string t = Path.Combine(dir, ".snapmeasure_write_test");
                File.WriteAllText(t, "x");
                File.Delete(t);
                return true;
            }
            catch { return false; }
        }

        static void Save()
        {
            try
            {
                if (Stale) throw new IOException("the settings file could not be read, so it is not written over");
                List<string> lines = new List<string>();
                lines.Add(Header);
                lines.AddRange(kept);
                foreach (KeyValuePair<string, string> kv in d) lines.Add(kv.Key + "=" + kv.Value);
                // write a temporary file next to it and swap it in, so another SnapMeasure process never reads half a file
                int pid; using (Process me = Process.GetCurrentProcess()) pid = me.Id;
                string tmp = FilePath + "." + pid + ".tmp";
                try
                {
                    File.WriteAllLines(tmp, lines.ToArray());
                    for (int attempt = 0; ; attempt++)
                    {
                        try
                        {
                            // .NET 4: File.Replace needs an existing target and File.Move can't overwrite
                            if (File.Exists(FilePath))
                            {
                                try { File.Replace(tmp, FilePath, null, true); }
                                catch (PlatformNotSupportedException) { File.Copy(tmp, FilePath, true); }   // e.g. FAT USB stick
                            }
                            else File.Move(tmp, FilePath);
                            break;
                        }
                        catch (IOException)
                        {
                            // some network shares never allow the swap: copy over the old file instead (as picture saving does)
                            if (attempt >= 4) { File.Copy(tmp, FilePath, true); break; }
                            Thread.Sleep(40);      // another SnapMeasure is swapping the file in right now
                        }
                    }
                }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
                readStamp = File.GetLastWriteTimeUtc(FilePath);
            }
            catch (Exception ex) { ErrorLog.Write("settings save", ex); }     // e.g. a read-only ini
        }

        static Dictionary<string, string> waiting;       // set while Together runs

        /// <summary>Everything 'save' sets is written to the file once, at the end.</summary>
        public static void Together(Action save)
        {
            if (waiting != null) { save(); return; }       // a second Settings window, while the first one still shows a message: one write for both
            waiting = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try { save(); }
            finally { Dictionary<string, string> w = waiting; waiting = null; if (w.Count > 0) SetMany(w); }
        }

        public static string Get(string key, string def) { string v; if (waiting != null && waiting.TryGetValue(key, out v)) return v; Refresh(false); return d.TryGetValue(key, out v) ? v : def; }
        public static void Set(string key, string val) { SetMany(new Dictionary<string, string> { { key, val } }); }
        public static void SetMany(IEnumerable<KeyValuePair<string, string>> values) { if (waiting != null) { foreach (KeyValuePair<string, string> kv in values) waiting[kv.Key] = kv.Value; return; } Refresh(true); foreach (KeyValuePair<string, string> kv in values) d[kv.Key] = kv.Value; Save(); }
        public static bool GetBool(string key, bool def) { string v = Get(key, null); return v == null ? def : v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); }
        public static int GetInt(string key, int def) { int v; return int.TryParse(Get(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def; }
        public static double GetDouble(string key, double def) { double v; return double.TryParse(Get(key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0 ? v : def; }

        public static string SaveFolder
        {
            get
            {
                string f = Get("SaveFolder", "");
                if (string.IsNullOrEmpty(f)) f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "SnapMeasure");
                return f;
            }
        }
    }

    /// <summary>Always-on-top floating copy of an image. Drag to move, drag an edge or corner to resize (keeps proportions),
    /// right-click → Crop to keep just a part, wheel = opacity, Ctrl+wheel = size, double-click/Esc = close.</summary>
    internal class PinForm : Form
    {
        readonly Bitmap img;
        Rectangle src;          // the part of the image that is shown (crop)
        float z;
        bool cropping;
        Point cropA, cropB;
        bool cropDragging;
        const int Grip = 8;
        readonly int B;         // the magenta frame round the pinned picture

        public PinForm(Bitmap b)
        {
            img = b;
            B = Math.Max(2, (int)Math.Round(2 * Native.ScaleAt(Cursor.Position)));
            src = new Rectangle(0, 0, img.Width, img.Height);
            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = true;
            Text = "SnapMeasure pin";
            Icon = AppIcon.Get();
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            KeyPreview = true;
            MinimumSize = new Size(24, 24);
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            z = Math.Min(1f, Math.Min(wa.Width * 0.8f / img.Width, wa.Height * 0.8f / img.Height));
            ApplySize();
            Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);

            ContextMenuStrip m = new ContextMenuStrip();
            m.Font = Native.UiFont("Segoe UI", 9f, Native.ScaleAt(Cursor.Position));
            m.Items.Add("Copy", Icons.Cmd("copy", 16), (s, e) => CopyShown());
            m.Items.Add("Open in editor", Icons.Cmd("open", 16), (s, e) => { new EditorForm(ShownImage(), "Pinned image").Show(); });
            m.Items.Add(new ToolStripSeparator());
            m.ShowItemToolTips = true;
            m.Items.Add("Crop – drag the part to keep", Icons.Make(Tool.Crop, 16), (s, e) => StartCrop()).ToolTipText = "C";
            ToolStripItem reset = m.Items.Add("Undo crop", null, (s, e) => { src = new Rectangle(0, 0, img.Width, img.Height); ApplySize(); });
            ToolStripMenuItem size = new ToolStripMenuItem("Size");
            foreach (int p in new int[] { 25, 50, 75, 100, 150, 200 })
            {
                int pp = p;
                size.DropDownItems.Add(p + "%", null, (s, e) => { z = pp / 100f; ApplySize(); });
            }
            ToolStripMenuItem turn = new ToolStripMenuItem("Rotate / mirror");
            turn.DropDown.ShowItemToolTips = true;
            turn.DropDownItems.Add("Rotate right 90°", null, (s, e) => Turn(RotateFlipType.Rotate90FlipNone)).ToolTipText = "R";
            turn.DropDownItems.Add("Rotate left 90°", null, (s, e) => Turn(RotateFlipType.Rotate270FlipNone)).ToolTipText = "Shift+R";
            turn.DropDownItems.Add("Rotate 180°", null, (s, e) => Turn(RotateFlipType.Rotate180FlipNone));
            turn.DropDownItems.Add(new ToolStripSeparator());
            turn.DropDownItems.Add("Mirror left ↔ right", null, (s, e) => Turn(RotateFlipType.RotateNoneFlipX)).ToolTipText = "H";
            turn.DropDownItems.Add("Flip upside down", null, (s, e) => Turn(RotateFlipType.RotateNoneFlipY)).ToolTipText = "V";
            m.Items.Add(turn);
            m.Items.Add(size);
            ToolStripMenuItem op = new ToolStripMenuItem("Opacity");
            foreach (int p in new int[] { 100, 80, 60, 40, 25 })
            {
                int pp = p;
                op.DropDownItems.Add(p + "%", null, (s, e) => Opacity = pp / 100.0);
            }
            m.Items.Add(op);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Unpin – back to the editor", Icons.Cmd("close", 16), (s, e) => Close()).ToolTipText = "Ctrl+P / Esc";
            m.Opening += (s, e) => reset.Enabled = src.Width != img.Width || src.Height != img.Height;
            Lang.Apply(m.Items);
            ContextMenuStrip = m;
        }

        /// <summary>Rotates or mirrors the pinned picture (and its crop) about the pin's centre; the size stays the same.</summary>
        public void Turn(RotateFlipType t)
        {
            if (cropping) return;
            int W = img.Width, H = img.Height;
            Rectangle r = src;
            switch (t)
            {
                case RotateFlipType.Rotate90FlipNone: r = new Rectangle(H - src.Bottom, src.X, src.Height, src.Width); break;
                case RotateFlipType.Rotate270FlipNone: r = new Rectangle(src.Y, W - src.Right, src.Height, src.Width); break;
                case RotateFlipType.Rotate180FlipNone: r = new Rectangle(W - src.Right, H - src.Bottom, src.Width, src.Height); break;
                case RotateFlipType.RotateNoneFlipX: r = new Rectangle(W - src.Right, src.Y, src.Width, src.Height); break;
                case RotateFlipType.RotateNoneFlipY: r = new Rectangle(src.X, H - src.Bottom, src.Width, src.Height); break;
                default: return;
            }
            Point c = new Point(Left + Width / 2, Top + Height / 2);
            img.RotateFlip(t);
            src = r;
            ApplySize();
            Location = new Point(c.X - Width / 2, c.Y - Height / 2);
        }

        /// <summary>For the self-test: the pinned picture's size and the shown part.</summary>
        public string Describe() { return img.Width + "x" + img.Height + " " + src.X + "," + src.Y + "," + src.Width + "," + src.Height; }

        /// <summary>The part of the picture shown (as after a crop).</summary>
        public Rectangle ShownPart { get { return src; } set { src = Rectangle.Intersect(value, new Rectangle(0, 0, img.Width, img.Height)); ApplySize(); } }

        /// <summary>For the self-test: the colour of a pixel of the shown part.</summary>
        public Color ShownPixel(int x, int y) { return img.GetPixel(src.X + x, src.Y + y); }

        Bitmap ShownImage()
        {
            Bitmap b = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b)) g.DrawImage(img, new Rectangle(0, 0, src.Width, src.Height), src, GraphicsUnit.Pixel);
            return b;
        }

        void CopyShown()
        {
            using (Bitmap b = ShownImage())
                if (!App.TrySetClipboardImage(b))
                    MessageBox.Show(this, Lang.T("The clipboard is busy (another program has it open). Try again."), "SnapMeasure", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void ApplySize()
        {
            ClientSize = new Size(Math.Max(16, (int)(src.Width * z)) + 2 * B, Math.Max(16, (int)(src.Height * z)) + 2 * B);
            Invalidate();
        }

        void StartCrop()
        {
            cropping = true;
            cropDragging = false;
            Cursor = Cursors.Cross;
            Invalidate();
        }

        Rectangle ScreenCropRect { get { return Rectangle.FromLTRB(Math.Min(cropA.X, cropB.X), Math.Min(cropA.Y, cropB.Y), Math.Max(cropA.X, cropB.X), Math.Max(cropA.Y, cropB.Y)); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Color.White);
            g.InterpolationMode = Math.Abs(z - 1f) < 0.001f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(img, new Rectangle(B, B, ClientSize.Width - 2 * B, ClientSize.Height - 2 * B), src, GraphicsUnit.Pixel);
            g.PixelOffsetMode = PixelOffsetMode.Default;
            using (SolidBrush mb = new SolidBrush(Color.Magenta))
            using (Region fr = new Region(ClientRectangle))
            {
                fr.Exclude(new Rectangle(B, B, ClientSize.Width - 2 * B, ClientSize.Height - 2 * B));
                g.FillRegion(mb, fr);
            }
            if (cropping)
            {
                Rectangle r = cropDragging ? ScreenCropRect : Rectangle.Empty;
                using (Region rg = new Region(ClientRectangle))
                using (SolidBrush dim = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                {
                    if (r.Width > 0) rg.Exclude(r);
                    g.FillRegion(dim, rg);
                }
                if (r.Width > 0) using (Pen p = new Pen(Color.White, 1.5f)) { p.DashStyle = DashStyle.Dash; g.DrawRectangle(p, r); }
                g.DrawString(Lang.T("Drag the part to keep · Esc = cancel"), Renderer.GetFont(12f, false), Brushes.White, 6, 6);
            }
        }

        // resize from the edges and corners, like a normal window
        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84, WM_SIZING = 0x214;
            if (m.Msg == WM_NCHITTEST && !cropping)
            {
                base.WndProc(ref m);
                Point p = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
                bool l = p.X < Grip, r = p.X >= ClientSize.Width - Grip, t = p.Y < Grip, b = p.Y >= ClientSize.Height - Grip;
                if (t && l) m.Result = (IntPtr)13; else if (t && r) m.Result = (IntPtr)14;
                else if (b && l) m.Result = (IntPtr)16; else if (b && r) m.Result = (IntPtr)17;
                else if (l) m.Result = (IntPtr)10; else if (r) m.Result = (IntPtr)11;
                else if (t) m.Result = (IntPtr)12; else if (b) m.Result = (IntPtr)15;
                return;
            }
            if (m.Msg == WM_SIZING)
            {
                // keep the picture's proportions while resizing
                Native.RECT rc = (Native.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                int edge = m.WParam.ToInt32();
                int w = rc.Right - rc.Left - 2 * B, h = rc.Bottom - rc.Top - 2 * B;
                float ratio = (float)src.Width / src.Height;
                if (edge == 1 || edge == 2) h = (int)Math.Round(w / ratio);          // left / right
                else if (edge == 3 || edge == 6) w = (int)Math.Round(h * ratio);     // top / bottom
                else { if (w / ratio > h) h = (int)Math.Round(w / ratio); else w = (int)Math.Round(h * ratio); }
                w = Math.Max(16, w); h = Math.Max(16, h);
                if (edge == 1 || edge == 4 || edge == 7) rc.Left = rc.Right - w - 2 * B; else rc.Right = rc.Left + w + 2 * B;
                if (edge == 3 || edge == 4 || edge == 5) rc.Top = rc.Bottom - h - 2 * B; else rc.Bottom = rc.Top + h + 2 * B;
                System.Runtime.InteropServices.Marshal.StructureToPtr(rc, m.LParam, false);
                z = (float)w / src.Width;
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (cropping)
            {
                if (e.Button == MouseButtons.Left) { cropA = cropB = e.Location; cropDragging = true; Invalidate(); }
                return;
            }
            if (e.Button == MouseButtons.Left && e.Clicks == 1)
            {
                Native.ReleaseCapture();
                Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (cropping && cropDragging)
            {
                cropB = new Point(Math.Max(B, Math.Min(ClientSize.Width - B - 1, e.X)), Math.Max(B, Math.Min(ClientSize.Height - B - 1, e.Y)));
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (cropping && cropDragging)
            {
                cropDragging = false;
                cropping = false;
                Cursor = Cursors.Default;
                Rectangle r = ScreenCropRect;
                if (r.Width >= 4 && r.Height >= 4)
                {
                    float sx = (float)src.Width / (ClientSize.Width - 2 * B), sy = (float)src.Height / (ClientSize.Height - 2 * B);
                    Point oldTopLeft = PointToScreen(r.Location);
                    Rectangle ns = Rectangle.Round(new RectangleF(src.X + (r.X - B) * sx, src.Y + (r.Y - B) * sy, r.Width * sx, r.Height * sy));
                    ns.Intersect(src);
                    if (ns.Width >= 2 && ns.Height >= 2)
                    {
                        src = ns;
                        ApplySize();
                        Location = new Point(oldTopLeft.X - B, oldTopLeft.Y - B);   // the kept part stays where it was
                    }
                }
                Invalidate();
                return;
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e) { if (!cropping) Close(); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) != 0) { z = Math.Max(0.05f, Math.Min(8f, z * (e.Delta > 0 ? 1.1f : 0.9f))); ApplySize(); }
            else Opacity = Math.Max(0.15, Math.Min(1.0, Opacity + (e.Delta > 0 ? 0.1 : -0.1)));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                if (cropping) { cropping = cropDragging = false; Cursor = Cursors.Default; Invalidate(); }
                else Close();
            }
            else if (e.Control && e.KeyCode == Keys.P) Close();          // unpin: back to the editor
            else if (e.Control && e.KeyCode == Keys.C) CopyShown();
            else if (e.KeyCode == Keys.C && !e.Control && !e.Alt) StartCrop();
            else if (e.KeyCode == Keys.R && !e.Control && !e.Alt) Turn(e.Shift ? RotateFlipType.Rotate270FlipNone : RotateFlipType.Rotate90FlipNone);
            else if (e.KeyCode == Keys.H && !e.Control && !e.Alt) Turn(RotateFlipType.RotateNoneFlipX);
            else if (e.KeyCode == Keys.V && !e.Control && !e.Alt) Turn(RotateFlipType.RotateNoneFlipY);
        }

        /// <summary>The editor this pin came from: it was minimized when pinning and comes back when the pin closes.</summary>
        public Form Source;
        public FormWindowState SourceState = FormWindowState.Normal;

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (Source != null && !Source.IsDisposed)
            {
                if (Source.WindowState == FormWindowState.Minimized) Source.WindowState = SourceState;
                Source.Activate();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                img.Dispose();
                ContextMenuStrip m = ContextMenuStrip;
                if (m != null)
                {
                    ContextMenuStrip = null;
                    List<Image> icons = new List<Image>();
                    foreach (ToolStripItem i in m.Items) if (i.Image != null) icons.Add(i.Image);
                    Font mf = m.Font;
                    m.Dispose();
                    foreach (Image ic in icons) ic.Dispose();
                    mf.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }


    /// <summary>A dialog that follows the display scaling of the monitor it is on. Moved to a monitor with other scaling,
    /// Windows makes the window itself bigger or smaller, but not what is in it (the Settings tabs stayed small in a
    /// big window): scale the boxes, buttons and text by the same amount.</summary>
    internal class DpiDialog : Form
    {
        float k;
        public DpiDialog(float k) { this.k = k; }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_DPICHANGED)
            {
                float nk = (m.WParam.ToInt64() & 0xFFFF) / 96f;
                Native.RECT r = (Native.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
                if (nk >= 0.5f)
                {
                    // Windows' suggested size assumes the dialog was made for the screen it was created on; grow or
                    // shrink only by as much as the contents do (not at all when they already fit the new screen)
                    float f = Math.Abs(nk - k) > 0.01f ? nk / k : 1f;
                    Size was = Size;
                    if (f != 1f) { k = nk; Rescale(f); }
                    Size size = new Size((int)Math.Round(was.Width * f), (int)Math.Round(was.Height * f));
                    Bounds = new Rectangle(shown ? new Point(r.Left, r.Top) : Location, size);
                }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        bool shown;

        protected override void OnShown(EventArgs e)
        {
            if (StartPosition == FormStartPosition.CenterParent && Owner != null) CenterToParent();   // after any change of screen
            else if (StartPosition == FormStartPosition.CenterScreen) CenterToScreen();
            shown = true;
            base.OnShown(e);
        }

        void Rescale(float f)
        {
            // note which controls have a font of their own (bold titles, the language list) before the form's font changes
            List<KeyValuePair<Control, Font>> own = new List<KeyValuePair<Control, Font>>();
            List<KeyValuePair<Control, Size>> most = new List<KeyValuePair<Control, Size>>();      // Windows Forms scales a label's limit twice from the second change on
            Action<Control> walk = null;
            walk = c =>
            {
                foreach (Control ch in c.Controls)
                {
                    if (!ch.Font.Equals(c.Font)) own.Add(new KeyValuePair<Control, Font>(ch, ch.Font));
                    if (!ch.MaximumSize.IsEmpty) most.Add(new KeyValuePair<Control, Size>(ch, ch.MaximumSize));
                    walk(ch);
                }
            };
            walk(this);
            SuspendLayout();
            try
            {
                Font = new Font(Font.FontFamily, Font.Size * f, Font.Style, Font.Unit);
                foreach (KeyValuePair<Control, Font> kv in own)
                    kv.Key.Font = new Font(kv.Value.FontFamily, kv.Value.Size * f, kv.Value.Style, kv.Value.Unit);
                foreach (Control c in Controls) c.Scale(new SizeF(f, f));
                foreach (KeyValuePair<Control, Size> kv in most) kv.Key.MaximumSize = new Size((int)Math.Round(kv.Value.Width * f), (int)Math.Round(kv.Value.Height * f));
                Action<Control> tabs = null;
                tabs = c =>
                {
                    TabControl tc = c as TabControl;
                    if (tc != null && tc.SizeMode == TabSizeMode.Fixed)
                        tc.ItemSize = new Size((int)Math.Round(tc.ItemSize.Width * f), (int)Math.Round(tc.ItemSize.Height * f));
                    foreach (Control ch in c.Controls) tabs(ch);
                };
                tabs(this);
            }
            finally { ResumeLayout(true); }
            Invalidate(true);
        }
    }

    internal static class Dialogs
    {
        static float K(IWin32Window owner)
        {
            // the screen the dialog will be centred on (the owner's), not the one the pointer happens to be on
            Control c = owner as Control;
            if (c != null && c.IsHandleCreated && c.Visible)
            {
                float s = Native.WindowScale(c.Handle);
                if (s > 0) return s;
            }
            return Native.ScaleAt(Cursor.Position);
        }

        static Form Base(string title, float k, int w, int h)
        {
            Form f = new DpiDialog(k);
            f.Text = title;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MinimizeBox = false; f.MaximizeBox = false; f.ShowInTaskbar = false;
            f.StartPosition = FormStartPosition.CenterParent;
            f.AutoScaleMode = AutoScaleMode.None;
            f.Font = Native.UiFont("Segoe UI", 9f, k);
            f.ClientSize = new Size((int)(w * k), (int)(h * k));
            f.Load += (s, e) => { Lang.Apply(f, null); Theme.Apply(f); };       // translated, then dark if wanted, once all its boxes and buttons are in
            return f;
        }

        /// <summary>Once translated: a control that a longer text on its left now runs into moves right, and what stands
        /// right of it moves along. Text boxes and lists keep their right edge and get narrower. Only one-line texts push.</summary>
        internal static void MakeRoom(Control page, int gap)
        {
            List<Control> cs = new List<Control>();
            foreach (Control c in page.Controls) cs.Add(c);
            cs.Sort((x, y) => x.Left.CompareTo(y.Left));
            int line = page.Font.Height * 2;
            foreach (Control a in cs)
            {
                if (a.Height > line) continue;
                int right = a.Left + (a.AutoSize ? a.PreferredSize.Width : a.Width);
                foreach (Control b in cs)
                {
                    int mid = b.Top + b.Height / 2;
                    if (b == a || b.Left <= a.Left || mid < a.Top || mid > a.Bottom) continue;
                    int need = right + gap - b.Left;
                    if (need <= 0) continue;
                    b.Left += need;
                    if (b is TextBoxBase || b is ComboBox || b is TrackBar || (b is Label && !b.AutoSize)) b.Width = Math.Max(gap * 6, b.Width - need);
                }
            }
        }

        /// <summary>A tick box with a long text: a fixed box the text wraps in (an auto-sized tick box never wraps,
        /// it runs past the edge of the tab), the tick next to the first line.</summary>
        static void WrapBox(CheckBox c, Rectangle bounds)
        {
            c.AutoSize = false;
            c.CheckAlign = ContentAlignment.TopLeft;
            c.TextAlign = ContentAlignment.TopLeft;
            c.Bounds = bounds;
        }

        /// <summary>
        /// A dialog opened from an always-on-top overlay (on-screen ruler / protractor) must stay above it and
        /// must not cover it, otherwise the overlay hides the input box: place it just below (or above) the overlay.
        /// </summary>
        static void KeepClearOf(Form f, IWin32Window owner)
        {
            Form of = owner as Form;
            if (of == null || !of.TopMost) return;
            f.TopMost = true;
            f.StartPosition = FormStartPosition.Manual;
            Rectangle wa = Screen.FromControl(of).WorkingArea, ob = of.Bounds;
            int gap = 12, w = f.Width, h = f.Height;
            int x = Math.Max(wa.Left, Math.Min(ob.Left + (ob.Width - w) / 2, wa.Right - w));
            int y = ob.Bottom + gap;
            if (y + h > wa.Bottom) y = ob.Top - gap - h;
            if (y < wa.Top) y = Math.Max(wa.Top, Math.Min(ob.Bottom + gap, wa.Bottom - h));
            f.Location = new Point(x, y);
        }

        static void Buttons(Form f, float k)
        {
            Button ok = new Button(), cancel = new Button();
            ok.Text = "OK"; cancel.Text = "Cancel";
            ok.DialogResult = DialogResult.OK; cancel.DialogResult = DialogResult.Cancel;
            ok.Size = cancel.Size = new Size((int)(84 * k), (int)(28 * k));
            cancel.Location = new Point(f.ClientSize.Width - cancel.Width - (int)(12 * k), f.ClientSize.Height - cancel.Height - (int)(12 * k));
            ok.Location = new Point(cancel.Left - ok.Width - (int)(8 * k), cancel.Top);
            f.Controls.Add(ok); f.Controls.Add(cancel);
            f.AcceptButton = ok; f.CancelButton = cancel;
        }

        public static string Ask(IWin32Window owner, string title, string initial, bool multiline) { bool none = false; return Ask(owner, title, initial, multiline, null, ref none); }

        /// <summary>'tick' = the text of a tick box under the text box; null = none.</summary>
        public static string Ask(IWin32Window owner, string title, string initial, bool multiline, string tick, ref bool ticked)
        {
            float k = K(owner);
            using (Form f = Base(title, k, 380, (multiline ? 170 : 96) + (tick != null ? 30 : 0)))
            {
                CheckBox only = new CheckBox { Name = "only", Text = tick, Checked = ticked, AutoSize = true, UseMnemonic = false, Location = new Point((int)(12 * k), (int)(48 * k)) };
                TextBox t = new TextBox();
                t.Multiline = multiline;
                t.ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None;
                t.AcceptsReturn = multiline;
                if (multiline) t.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && e.Control) { e.SuppressKeyPress = true; f.DialogResult = DialogResult.OK; } };
                t.Text = (initial ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
                t.SetBounds((int)(12 * k), (int)(12 * k), f.ClientSize.Width - (int)(24 * k), multiline ? (int)(90 * k) : (int)(26 * k));
                f.Controls.Add(t);
                if (tick != null) f.Controls.Add(only);
                Buttons(f, k);
                KeepClearOf(f, owner);
                f.Shown += (s, e) => { f.Activate(); t.Focus(); t.SelectAll(); };
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                ticked = only.Checked;
                return t.Text;
            }
        }

        /// <summary>1.4.2 symbol picker: engineering symbols for text and symbol markers.</summary>
        public static readonly string[] Symbols = {
            "Ø", "°", "±", "×", "÷", "≈", "≠", "≤", "≥", "√", "∑",
            "Δ", "π", "µ", "²", "³", "½", "¼", "¾", "‰", "∠", "⊥",
            "∥", "⌀", "℄", "m²", "m³", "←", "→", "↑", "↓", "★", "✓" };

        /// <summary>1.4.2: asks for a symbol marker's character – a short text box with the symbol picker under it.</summary>
        public static string AskSymbol(IWin32Window owner, string title, string initial)
        {
            float k = K(owner);
            Func<float, int> S = v => (int)Math.Round(v * k);
            const int perRow = 11;
            int rows = (Symbols.Length + perRow - 1) / perRow;
            using (Form f = Base(title, k, 380, 104 + rows * 30))
            {
                TextBox t = new TextBox();
                t.Text = initial ?? "";
                t.MaxLength = 12;
                t.Font = Native.UiFont("Segoe UI", 12f, k);
                t.SetBounds(S(12), S(10), S(210), S(28));         // room for 12 characters ("Ø125 mm", "Type B-3")
                f.Controls.Add(t);
                Label hint = new Label(); hint.AutoSize = true; hint.ForeColor = Color.FromArgb(100, 100, 100);
                hint.Text = Lang.T("or pick a symbol:"); hint.Location = new Point(S(232), S(16));
                f.Controls.Add(hint);
                for (int i = 0; i < Symbols.Length; i++)
                {
                    string sy = Symbols[i];
                    Button b = new Button();
                    b.Text = sy; b.UseMnemonic = false;
                    b.FlatStyle = FlatStyle.System;
                    b.SetBounds(S(12 + (i % perRow) * 32), S(46 + (i / perRow) * 30), S(30), S(28));
                    // a pick goes in at the caret (replacing only a selection), so "Ø" + typed "12" builds "Ø12"
                    b.Click += (s, e) => { t.Focus(); t.SelectedText = sy; };
                    f.Controls.Add(b);
                }
                Buttons(f, k);
                KeepClearOf(f, owner);
                f.Shown += (s, e) => { f.Activate(); t.Focus(); t.SelectAll(); };
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                string v = t.Text.Trim();
                return v.Length == 0 ? null : v;
            }
        }

        /// <summary>The background for new canvas: 0 white, 1 like the edge, 2 transparent, 3 black, 4 the picked colour.
        /// Never chosen: the picked colour if there is one.</summary>
        internal static int ExtendChoice()
        {
            bool picked = SnapMeasure.Settings.GetInt("PickedColor", -1) >= 0;
            int ci = SnapMeasure.Settings.GetInt("ExtendColour", picked ? 4 : 0);
            return ci < 0 || ci > 4 || (ci == 4 && !picked) ? 0 : ci;
        }
        internal static Color ExtendBack(int ci, Color edge)
        {
            return ci == 1 ? edge : ci == 2 ? Color.Transparent : ci == 3 ? Color.Black
                : ci == 4 ? Color.FromArgb(255, Color.FromArgb(SnapMeasure.Settings.GetInt("PickedColor", 0xFFFFFF))) : Color.White;
        }

        /// <summary>Adjust → Extend canvas: pixels to add on each side and the colour of the new room.
        /// 'edge' = the colour at the picture's corner (offered as "Like the picture's edge").</summary>
        public static bool ExtendCanvas(IWin32Window owner, Color edge, out int left, out int top, out int right, out int bottom, out Color back)
        {
            left = top = right = bottom = 0; back = Color.White;
            float k = K(owner);
            Func<float, int> S = v => (int)Math.Round(v * k);
            using (Form f = Base("Extend canvas", k, 330, 252))
            {
                Label intro = new Label(); intro.Text = "Add space around the picture (pixels):"; intro.AutoSize = true; intro.Location = new Point(S(12), S(12));
                f.Controls.Add(intro);
                string[] names = { "Top", "Bottom", "Left", "Right" };
                NumericUpDown[] n = new NumericUpDown[4];
                int last = Math.Max(0, SnapMeasure.Settings.GetInt("ExtendBy", 50));
                for (int i = 0; i < 4; i++)
                {
                    Label l = new Label(); l.Text = names[i]; l.AutoSize = true; l.Location = new Point(S(24 + (i % 2) * 150), S(44 + (i / 2) * 34));
                    NumericUpDown u = new NumericUpDown(); u.Minimum = 0; u.Maximum = 5000; u.Value = Math.Min(5000, last);
                    u.SetBounds(S(84 + (i % 2) * 150), S(40 + (i / 2) * 34), S(70), S(26));
                    n[i] = u;
                    f.Controls.Add(l); f.Controls.Add(u);
                }
                CheckBox same = new CheckBox(); same.Text = "Same on all sides"; same.AutoSize = true; same.Checked = true; same.Location = new Point(S(24), S(112));
                f.Controls.Add(same);
                bool sync = false;
                for (int i = 0; i < 4; i++)
                {
                    NumericUpDown me = n[i];
                    me.ValueChanged += (s, e) =>
                    {
                        if (sync || !same.Checked) return;
                        sync = true; foreach (NumericUpDown o in n) if (o != me) o.Value = me.Value; sync = false;
                    };
                }
                Label lc = new Label(); lc.Text = "Background"; lc.AutoSize = true; lc.Location = new Point(S(24), S(150));     // same word as New blank canvas
                ComboBox cc = new ComboBox(); cc.DropDownStyle = ComboBoxStyle.DropDownList;
                cc.Items.AddRange(new object[] { "White", "Like the picture's edge", "Transparent", "Black" });
                if (SnapMeasure.Settings.GetInt("PickedColor", -1) >= 0) cc.Items.Add("Picked colour");
                cc.SelectedIndex = Math.Min(cc.Items.Count - 1, ExtendChoice());
                cc.SetBounds(S(110), S(146), S(190), S(26));
                f.Controls.Add(lc); f.Controls.Add(cc);
                Buttons(f, k);
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                top = (int)n[0].Value; bottom = (int)n[1].Value; left = (int)n[2].Value; right = (int)n[3].Value;
                back = ExtendBack(cc.SelectedIndex, edge);
                SnapMeasure.Settings.Set("ExtendBy", ((int)n[0].Value).ToString(CultureInfo.InvariantCulture));
                SnapMeasure.Settings.Set("ExtendColour", cc.SelectedIndex.ToString(CultureInfo.InvariantCulture));
                return top + bottom + left + right > 0;
            }
        }

        /// <summary>A small themed window: labels and values in two columns, or one message (values = null).</summary>
        public static void Report(IWin32Window owner, string title, string[] labels, string[] values)
        {
            float k = K(owner);
            Func<float, int> S = v => (int)Math.Round(v * k);
            using (Form f = Base(title, k, 320, values == null ? 112 : 66 + 26 * labels.Length))
            {
                if (owner == null) f.StartPosition = FormStartPosition.CenterScreen;
                for (int i = 0; i < labels.Length; i++)
                {
                    Label a = new Label(); a.Text = labels[i]; a.AutoSize = true; a.MaximumSize = new Size(S(290), 0); a.Location = new Point(S(16), S(18 + 26 * i));
                    f.Controls.Add(a);
                    if (values == null) continue;
                    Label b = new Label(); b.Text = values[i]; b.AutoSize = true; b.Location = new Point(S(140), a.Top); b.Font = new Font(f.Font, FontStyle.Bold);
                    f.Controls.Add(b);
                }
                Button ok = new Button(); ok.Text = "OK"; ok.DialogResult = DialogResult.OK;
                ok.SetBounds(f.ClientSize.Width - S(96), f.ClientSize.Height - S(40), S(84), S(28));
                f.Controls.Add(ok);
                f.AcceptButton = ok; f.CancelButton = ok;
                f.ShowDialog(owner);
            }
        }

        /// <summary>A question with three plain-worded buttons. Returns 0, 1 or 2 (the button), or -1 if closed.</summary>
        public static int Choose(IWin32Window owner, string title, string message, string b0, string b1, string b2)
        {
            float k = K(owner);
            Func<float, int> S = v => (int)Math.Round(v * k);
            using (Form f = Base(title, k, 400, 112))
            {
                if (owner == null) f.StartPosition = FormStartPosition.CenterScreen;
                // no "?" icon: Windows' own guidance is to leave it off questions; the buttons say what happens
                Label l = new Label(); l.Text = message; l.AutoSize = true; l.MaximumSize = new Size(S(370), 0); l.Location = new Point(S(16), S(22));
                f.Controls.Add(l);
                int result = -1;
                string[] texts = { b0, b1, b2 };
                int x = S(388);
                for (int i = 2; i >= 0; i--)
                {
                    Button b = new Button();
                    b.Text = texts[i];
                    int w = Math.Max(S(84), TextRenderer.MeasureText(Lang.T(texts[i]), f.Font).Width + S(24));
                    x -= w + S(8);
                    b.SetBounds(x + S(8), f.ClientSize.Height - S(40), w, S(28));
                    int idx = i;
                    b.Click += (s, e) => { result = idx; f.Close(); };
                    f.Controls.Add(b);
                    if (i == 0) f.AcceptButton = b;
                    if (i == 2) f.CancelButton = b;
                }
                f.ShowDialog(owner);
                return result;
            }
        }

        /// <summary>Output settings: save folder, file name pattern, format, quality, and what else to do on save.</summary>
        /// <summary>
        /// Settings window: Capture (what PrtSc does, mouse pointer, sound, notifications, magnifier, delay),
        /// Output (folder, file name, format, quality) and About (version, GitHub, updates, shortcuts).
        /// </summary>
        /// <summary>Height of one capture-key row in Settings → General (7 rows fit above the icon size).</summary>
        const int KeyRow = 28;

        public static void ShowSettings(IWin32Window owner, int startTab)
        {
            float k = K(owner);
            Func<float, int> S = v => (int)Math.Round(v * k);
            using (Form f = Base("SnapMeasure settings", k, 560, 584))
            {
                if (owner == null) f.StartPosition = FormStartPosition.CenterScreen;
                f.Icon = AppIcon.Get();
                f.ShowIcon = true;
                TabControl tabs = new TabControl();
                tabs.SetBounds(S(8), S(8), S(544), S(522));
                tabs.Padding = new Point(S(8), S(4));           // room round each tab name (light mode packed them together); more does not fit six Japanese names
                TabPage tGen = new TabPage("General"), tCap = new TabPage("Capture"), tOut = new TabPage("Output"), tSty = new TabPage("Styles"), tAbout = new TabPage("About"), tFest = new TabPage("Festivals");
                tabs.TabPages.Add(tGen); tabs.TabPages.Add(tCap); tabs.TabPages.Add(tOut); tabs.TabPages.Add(tSty); tabs.TabPages.Add(tFest); tabs.TabPages.Add(tAbout);
                f.Controls.Add(tabs);
                f.FormClosed += (s, e) => { if (Hotkeys.Pause != null) Hotkeys.Pause(false); };   // never leave the keys switched off
                ToolTip tip = new ToolTip();          // one for the whole window, freed with it
                f.FormClosed += (s, e) => tip.Dispose();

                Action saveLook;
                Func<bool> saveKeys = GeneralTab(f, tGen, S, out saveLook);
                Action saveCapture = CaptureTab(f, tCap, S);
                Func<bool> saveOutput = OutputTab(f, tOut, S);
                Action saveStyles = StylesTab(f, owner, tSty, S, tip);
                AboutTab(f, tAbout, k, S, tip);
                Action saveFestive = FestivalsTab(f, tFest, k, S, tip);

                tabs.SelectedIndex = Math.Max(0, Math.Min(tabs.TabCount - 1, startTab));
                Buttons(f, k);
                while (f.ShowDialog(owner) == DialogResult.OK)
                {
                    bool done = false;
                    SnapMeasure.Settings.Together(() =>
                    {
                        if (!saveKeys() || !saveOutput()) return;     // a clash or a bad folder: the window stays open
                        saveCapture();
                        saveLook();
                        saveStyles();
                        saveFestive();
                        done = true;
                    });
                    if (done) return;
                }
            }
        }

        static Func<bool> GeneralTab(Form f, TabPage tGen, Func<float, int> S, out Action saveLook)
        {
            // ---------- General: capture keys and icon size ----------
            HotkeyBox[,] keyBox = new HotkeyBox[Hotkeys.Ids.Length, 2];
            ComboBox iconSize = new ComboBox();
            {
                Label intro = new Label(); intro.AutoSize = true; intro.MaximumSize = new Size(S(510), 0); intro.Location = new Point(S(12), S(12));
                intro.Text = "Capture keys – click a box and press the keys you want. Delete or Backspace clears it.";
                Label hk1 = new Label(); hk1.Text = "Key"; hk1.AutoSize = true; hk1.Location = new Point(S(232), S(40)); hk1.Font = new Font(f.Font, FontStyle.Bold);
                Label hk2 = new Label(); hk2.Text = "Also"; hk2.AutoSize = true; hk2.Location = new Point(S(382), S(40)); hk2.Font = new Font(f.Font, FontStyle.Bold);
                Label note = new Label(); note.AutoSize = true; note.MaximumSize = new Size(S(510), 0); note.ForeColor = Color.FromArgb(170, 60, 0);
                note.Location = new Point(S(12), S(62 + Hotkeys.Ids.Length * KeyRow + 4));
                tGen.Controls.AddRange(new Control[] { intro, hk1, hk2, note });
                for (int i = 0; i < Hotkeys.Ids.Length; i++)
                {
                    Label l = new Label(); l.Text = Hotkeys.Labels[i]; l.AutoSize = true; l.Location = new Point(S(12), S(64 + i * KeyRow));
                    tGen.Controls.Add(l);
                    for (int slot = 0; slot < 2; slot++)
                    {
                        HotkeyBox b = new HotkeyBox();
                        b.SetBounds(S(230 + slot * 150), S(60 + i * KeyRow), S(140), S(24));
                        b.Value = Hotkeys.Get(i, slot);
                        b.Note = note;
                        keyBox[i, slot] = b;
                        tGen.Controls.Add(b);
                    }
                }
                Button reset = new Button(); reset.Text = "Default keys"; reset.SetBounds(S(380), S(62 + Hotkeys.Ids.Length * KeyRow + 26), S(140), S(26));
                reset.Click += (s, e) => { for (int i = 0; i < Hotkeys.Ids.Length; i++) for (int slot = 0; slot < 2; slot++) keyBox[i, slot].Value = Hotkeys.Default(i, slot); note.Text = ""; };
                Label sepG = new Label(); sepG.BorderStyle = BorderStyle.Fixed3D; sepG.SetBounds(S(12), S(318), S(510), 2);
                Label li = new Label(); li.Text = "Tool icon size"; li.AutoSize = true; li.Location = new Point(S(12), S(334));
                iconSize.DropDownStyle = ComboBoxStyle.DropDownList;
                iconSize.Items.AddRange(new object[] { "Small (16 px)", "Medium (20 px)", "Large (24 px)" });
                int curIcon = SnapMeasure.Settings.GetInt("IconSize", 20);
                iconSize.SelectedIndex = curIcon <= 16 ? 0 : (curIcon >= 24 ? 2 : 1);
                iconSize.SetBounds(S(230), S(330), S(140), S(26));
                Label lin = new Label(); lin.Text = "(smaller in short windows)"; lin.MaximumSize = new Size(S(150), 0); lin.AutoSize = true;
                lin.ForeColor = Color.FromArgb(90, 90, 90); lin.Location = new Point(S(378), S(334));
                CheckBox cLock = new CheckBox(); cLock.Name = "lock"; cLock.AutoSize = true; cLock.Location = new Point(S(12), S(362));
                cLock.Text = "Editor: start with \"Keep inside\" locked (Ctrl+L switches it in the editor)";
                cLock.Checked = SnapMeasure.Settings.GetBool("LockInside", false);
                Label lLang = new Label(); lLang.Text = "Language"; lLang.AutoSize = true; lLang.Location = new Point(S(12), S(392));
                ComboBox lang = new ComboBox(); lang.Name = "lang"; lang.DropDownStyle = ComboBoxStyle.DropDownList;
                lang.Font = new Font("Malgun Gothic", f.Font.Size, GraphicsUnit.Pixel);     // shows 한국어 in English mode too
                lang.Items.AddRange(Lang.Names);
                lang.SelectedIndex = Math.Max(0, Array.IndexOf(Lang.Codes, Lang.Code));
                lang.SetBounds(S(230), S(388), S(140), S(26));
                Label lTheme = new Label(); lTheme.Text = "Appearance"; lTheme.AutoSize = true; lTheme.Location = new Point(S(12), S(420));
                ComboBox theme = new ComboBox(); theme.Name = "theme"; theme.DropDownStyle = ComboBoxStyle.DropDownList;
                theme.Items.AddRange(new object[] { "Same as Windows", "Light", "Dark" });
                theme.SelectedIndex = Theme.Mode == "Light" ? 1 : Theme.Mode == "Dark" ? 2 : 0;
                theme.SetBounds(S(230), S(416), S(140), S(26));
                // one shared note under both lists (beside them it wrapped into the rows below)
                Label lLangN = new Label(); lLangN.Text = "Language and appearance apply to new windows; the tray menu changes after a restart.";
                lLangN.AutoSize = true; lLangN.MaximumSize = new Size(S(510), 0);
                lLangN.ForeColor = Color.FromArgb(90, 90, 90); lLangN.Location = new Point(S(12), S(446));
                CheckBox cCount = new CheckBox(); cCount.Name = "count"; cCount.AutoSize = true; cCount.Location = new Point(S(12), S(466));
                cCount.Text = "Show the capture count in the editor's status bar";
                cCount.Checked = Usage.ShowCount;
                tGen.Controls.AddRange(new Control[] { reset, sepG, li, iconSize, lin, cLock, lLang, lang, lLangN, lTheme, theme, cCount });
                f.Load += (s, e) => cCount.Top = Math.Max(cCount.Top, lLangN.Bottom + S(4));      // the note may wrap to two lines once translated
            }

            saveLook = () =>
            {
                CheckBox cc = tGen.Controls["count"] as CheckBox;
                if (cc != null) SnapMeasure.Settings.Set("ShowCaptureCount", cc.Checked ? "1" : "0");
                ComboBox thm = tGen.Controls["theme"] as ComboBox;
                if (thm != null)
                {
                    string was = Theme.Mode, now = thm.SelectedIndex == 1 ? "Light" : thm.SelectedIndex == 2 ? "Dark" : "Auto";
                    if (now != was) { SnapMeasure.Settings.Set("Theme", now); Theme.Reset(); }
                }
            };
            return () =>
            {
                // the same key may not start two different captures
                Dictionary<Keys, string> used = new Dictionary<Keys, string>();
                string clash = null;
                for (int i = 0; i < Hotkeys.Ids.Length && clash == null; i++)
                    for (int slot = 0; slot < 2; slot++)
                    {
                        Keys kk = keyBox[i, slot].Value;
                        if (kk == Keys.None) continue;
                        string other;
                        if (used.TryGetValue(kk, out other) && other != Hotkeys.Labels[i]) { clash = string.Format(Lang.T("{0} is set for both \"{1}\" and \"{2}\"."), Hotkeys.Text(kk), Lang.T(other), Lang.T(Hotkeys.Labels[i])); break; }
                        used[kk] = Hotkeys.Labels[i];
                    }
                if (clash != null) { ((TabControl)tGen.Parent).SelectedTab = tGen; MessageBox.Show(f, clash + "\n\n" + Lang.T("Give each capture its own keys."), Lang.T("Settings")); return false; }
                for (int i = 0; i < Hotkeys.Ids.Length; i++)
                    for (int slot = 0; slot < 2; slot++) Hotkeys.Set(i, slot, keyBox[i, slot].Value);
                int iconWas = SnapMeasure.Settings.GetInt("IconSize", 20), iconNow = iconSize.SelectedIndex == 0 ? 16 : iconSize.SelectedIndex == 2 ? 24 : 20;
                SnapMeasure.Settings.Set("IconSize", iconNow.ToString(CultureInfo.InvariantCulture));
                if (iconWas != iconNow)
                {
                    // open editors take the new size at once (not only new windows)
                    List<EditorForm> eds = new List<EditorForm>();
                    foreach (Form of in Application.OpenForms) { EditorForm ef = of as EditorForm; if (ef != null) eds.Add(ef); }
                    foreach (EditorForm ef in eds) ef.RebuildBars();
                }
                CheckBox lockBox = tGen.Controls["lock"] as CheckBox;
                if (lockBox != null) SnapMeasure.Settings.Set("LockInside", lockBox.Checked ? "1" : "0");
                ComboBox langBox = tGen.Controls["lang"] as ComboBox;
                if (langBox != null && langBox.SelectedIndex >= 0) SnapMeasure.Settings.Set("Language", Lang.Codes[langBox.SelectedIndex]);
                return true;
            };
        }

        /// <summary>Windows breaks Korean, Japanese and Chinese lines in the middle of a word: broken here instead, at a space (Korean) or after a comma or full stop (Japanese, Chinese).</summary>
        static string WholeWords(string t, Font f, int width)
        {
            if (!Lang.Korean && !Lang.NoSpaces) return t;
            string all = "", line = "";
            foreach (string part in System.Text.RegularExpressions.Regex.Split(t, Lang.Korean ? "(?<= )" : "(?<=[、，；。])"))
            {
                if (line.Length > 0 && TextRenderer.MeasureText((line + part).TrimEnd(), f).Width > width) { all += line.TrimEnd() + "\n"; line = ""; }
                line += part;
            }
            return all + line;
        }

        /// <summary>The festive icon's switch, and what today's festival (or the next one) is; &lt; and &gt; step through all of them.</summary>
        static Action FestivalsTab(Form f, TabPage page, float k, Func<float, int> S, ToolTip tip)
        {
            CheckBox on = new CheckBox(); on.Name = "festive"; on.Text = "Festive icon"; on.AutoSize = true; on.Location = new Point(S(12), S(14));
            on.Checked = Festivals.Enabled;
            Label what = new Label(); what.AutoSize = true; what.MaximumSize = new Size(S(490), 0); what.Location = new Point(S(30), S(38)); what.ForeColor = Color.FromArgb(90, 90, 90);
            what.Text = Lang.T("On festival days from around the world, SnapMeasure's icon beside the clock and in its windows gets a small decoration. Your captures and files never change.");
            if (Lang.Korean || Lang.NoSpaces) what.Text = what.Text.Replace("。", "。\n").Replace(". ", ".\n").TrimEnd();       // Windows breaks these inside a word: each sentence on its own line
            page.Controls.Add(on); page.Controls.Add(what);

            DateTime day = Festivals.Today(), next = Festivals.Next(day);
            List<KeyValuePair<DateTime, Festival>> round = Festivals.Round(day);
            List<Festival> now = Festivals.On(day);
            int at = now.Count == 0 ? 0 : round.FindIndex(x => x.Value == now[0]);
            Label know = new Label(); know.Text = "Do you know?"; know.AutoSize = true; know.Font = Native.UiFont(Lang.UiFamily, 13f, k, FontStyle.Bold); know.Location = new Point(S(12), S(108));
            Label head = new Label(); head.Name = "head"; head.AutoSize = true; head.MaximumSize = new Size(S(505), 0); head.Location = new Point(S(13), S(142)); head.Font = new Font(f.Font, FontStyle.Bold);
            head.UseMnemonic = false;
            Label region = new Label(); region.Name = "region"; region.AutoSize = true; region.Location = new Point(S(98), S(168)); region.ForeColor = Color.FromArgb(100, 100, 100); region.UseMnemonic = false;
            Label text = new Label(); text.Name = "know"; text.AutoSize = true; text.MaximumSize = new Size(S(420), 0); text.Location = new Point(S(98), S(190)); text.UseMnemonic = false;
            Label greeting = new Label(); greeting.Name = "greeting"; greeting.AutoSize = true; greeting.Left = text.Left; greeting.Font = head.Font; greeting.ForeColor = Theme.Link; greeting.UseMnemonic = false;
            ClickPicture pic = new ClickPicture(); pic.Name = "pic"; pic.SetBounds(S(8), S(162), S(84), S(84));
            // three clicks: the festival over the whole screen for a few seconds (FestiveScene.cs)
            Form scene = null;
            pic.Reached = () =>
            {
                if (scene != null) scene.Close();
                scene = new Festivals.Scene(round[at].Value, Screen.FromControl(f).WorkingArea);
                scene.Show(f);
            };
            Action show = () =>
            {
                pic.Restart();
                Festival x = round[at].Value;
                DateTime d = round[at].Key;
                string name = Lang.T(x.Name);
                head.Text = d <= day ? string.Format(Lang.T("Today: {0}"), name) : d == next ? string.Format(Lang.T("Next: {0} ({1})"), name, Festivals.DateText(d))
                    : d == DateTime.MaxValue ? name : name + " (" + Festivals.DateText(d) + ")";
                region.Text = Lang.T(x.Region);
                text.Text = WholeWords(Lang.T(x.Text), text.Font, text.MaximumSize.Width);
                greeting.Text = Lang.T(x.Greeting); greeting.Top = text.Bottom + region.Top - head.Bottom; greeting.Visible = d <= day;
                Image old = pic.Image; pic.Image = AppIcon.Festive(pic.PictureSize, x.Icon); if (old != null) old.Dispose();
            };
            Button prev = new Button { Name = "prev", Text = "<", FlatStyle = FlatStyle.System }, more = new Button { Name = "next", Text = ">", FlatStyle = FlatStyle.System };
            prev.SetBounds(S(454), S(106), S(32), S(26)); more.SetBounds(S(490), S(106), S(32), S(26));
            prev.AccessibleName = Lang.T("Previous festival"); more.AccessibleName = Lang.T("Next festival");
            tip.SetToolTip(prev, prev.AccessibleName); tip.SetToolTip(more, more.AccessibleName);
            prev.Click += (s, e) => { at = (at + round.Count - 1) % round.Count; show(); };
            more.Click += (s, e) => { at = (at + 1) % round.Count; show(); };
            f.FormClosed += (s, e) => { Image im = pic.Image; pic.Image = null; if (im != null) im.Dispose(); };
            page.Controls.AddRange(new Control[] { know, prev, more, head, region, text, greeting, pic });
            f.Load += (s, e) => show();
            return () => SnapMeasure.Settings.Set("FestiveIcon", on.Checked ? "1" : "0");
        }

        static Action CaptureTab(Form f, TabPage tCap, Func<float, int> S)
        {
            // ---------- Capture ----------
            {
                Label la = new Label(); la.Text = "After a capture (PrtSc, Ctrl+Shift+1 …, a click on the tray icon):"; la.AutoSize = true; la.Location = new Point(S(12), S(12));
                la.Font = new Font(f.Font, FontStyle.Bold);
                tCap.Controls.Add(la);
                // 1.4: a menu next to the pointer asks what to do (like Greenshot's "select destination dynamically"), or one fixed action
                CheckBox cMenu = new CheckBox(); cMenu.Name = "menu"; cMenu.AutoSize = true; cMenu.Location = new Point(S(24), S(36));
                cMenu.Text = "Show a menu to choose what to do with each capture"; cMenu.Checked = App.CaptureMenuOn;
                tCap.Controls.Add(cMenu);
                Label lIn = new Label(); lIn.Text = "In the menu:"; lIn.AutoSize = true; lIn.Location = new Point(S(44), S(62));
                tCap.Controls.Add(lIn);
                List<CheckBox> menuBoxes = new List<CheckBox>();
                for (int i = 0; i < App.MenuKeys.Length; i++)
                {
                    CheckBox mb = new CheckBox(); mb.Name = "menu_" + App.MenuKeys[i]; mb.Text = App.MenuNames[i]; mb.AutoSize = true;
                    mb.Location = new Point(S(i < 4 ? 140 : 340), S(62 + (i % 4) * 22));
                    mb.Checked = App.MenuHas(App.MenuKeys[i]);
                    menuBoxes.Add(mb);
                    tCap.Controls.Add(mb);
                }
                Label lOff = new Label(); lOff.Text = "Without the menu:"; lOff.AutoSize = true; lOff.Location = new Point(S(44), S(158));
                ComboBox cAfter = new ComboBox(); cAfter.Name = "after"; cAfter.DropDownStyle = ComboBoxStyle.DropDownList;
                cAfter.Items.AddRange(new object[] { "Open the editor", "Copy to the clipboard", "Save to the save folder", "Copy and save" });
                cAfter.SelectedIndex = Math.Max(0, Math.Min(3, SnapMeasure.Settings.GetInt("AfterCapture", App.DefaultAfter)));
                cAfter.SetBounds(S(170), S(154), S(200), S(26));
                tCap.Controls.Add(lOff); tCap.Controls.Add(cAfter);
                Action menuState = () =>
                {
                    foreach (CheckBox mb in menuBoxes) mb.Enabled = cMenu.Checked;
                    lIn.Enabled = cMenu.Checked;
                    cAfter.Enabled = lOff.Enabled = !cMenu.Checked;
                };
                cMenu.CheckedChanged += (s, e) => menuState();
                menuState();
                CheckBox cClip = new CheckBox(); cClip.Name = "clip"; cClip.Text = "When the editor opens, also copy the capture to the clipboard";
                cClip.AutoSize = true; cClip.Location = new Point(S(24), S(188)); cClip.Checked = SnapMeasure.Settings.GetBool("CopyOnCapture", true);
                Label sep = new Label(); sep.BorderStyle = BorderStyle.Fixed3D; sep.SetBounds(S(12), S(216), S(510), 2);
                CheckBox cCur = new CheckBox(); cCur.Name = "cursor"; cCur.Text = "Capture the mouse pointer"; cCur.AutoSize = true; cCur.Location = new Point(S(12), S(226));
                cCur.Checked = SnapMeasure.Settings.GetBool("CaptureCursor", false);
                CheckBox cSnd = new CheckBox(); cSnd.Name = "sound"; cSnd.Text = "Play a camera sound"; cSnd.AutoSize = true; cSnd.Location = new Point(S(12), S(250));
                cSnd.Checked = SnapMeasure.Settings.GetBool("CameraSound", false);
                CheckBox cNot = new CheckBox(); cNot.Name = "notify"; cNot.Text = "Show a notification when a capture is copied or saved"; cNot.AutoSize = true; cNot.Location = new Point(S(12), S(274));
                cNot.Checked = SnapMeasure.Settings.GetBool("Notify", true);
                CheckBox cMag = new CheckBox(); cMag.Name = "mag"; cMag.Text = "Show the magnifier while picking an area"; cMag.AutoSize = true; cMag.Location = new Point(S(12), S(298));
                cMag.Checked = SnapMeasure.Settings.GetBool("Magnifier", true);
                NumericUpDown nd = new NumericUpDown(); nd.Name = "delay"; nd.Minimum = 0; nd.Maximum = 10000; nd.Increment = 100;
                nd.Value = Math.Max(0, Math.Min(10000, SnapMeasure.Settings.GetInt("CaptureDelay", 0)));
                nd.SetBounds(S(12), S(324), S(80), S(26));
                Label ld = new Label(); ld.Text = "milliseconds to wait before capturing (lets menus close)"; ld.AutoSize = true; ld.Location = new Point(S(98), S(327));
                Label sep2 = new Label(); sep2.BorderStyle = BorderStyle.Fixed3D; sep2.SetBounds(S(12), S(360), S(510), 2);
                CheckBox cMatch = new CheckBox(); cMatch.Name = "match"; cMatch.Text = "Size the editor window to fit the capture";
                WrapBox(cMatch, new Rectangle(S(12), S(370), S(510), S(40)));
                cMatch.Checked = SnapMeasure.Settings.GetBool("MatchCaptureSize", false);                    foreach (Control c in new Control[] { cClip, sep, cCur, cSnd, cNot, cMag, nd, ld, sep2, cMatch }) tCap.Controls.Add(c);
            }

            return () =>
            {
                Func<string, bool> chk = n => { CheckBox c = tCap.Controls[n] as CheckBox; return c != null && c.Checked; };
                SnapMeasure.Settings.Set("CaptureMenu", chk("menu") ? "1" : "0");
                List<string> inMenu = new List<string>();
                foreach (string mk in App.MenuKeys) if (chk("menu_" + mk)) inMenu.Add(mk);
                SnapMeasure.Settings.Set("CaptureMenuItems", inMenu.Count == 0 ? "none" : string.Join(",", inMenu.ToArray()));
                ComboBox afterBox = tCap.Controls["after"] as ComboBox;
                if (afterBox != null) SnapMeasure.Settings.Set("AfterCapture", Math.Max(0, afterBox.SelectedIndex).ToString(CultureInfo.InvariantCulture));
                SnapMeasure.Settings.Set("CopyOnCapture", chk("clip") ? "1" : "0");
                SnapMeasure.Settings.Set("CaptureCursor", chk("cursor") ? "1" : "0");
                SnapMeasure.Settings.Set("CameraSound", chk("sound") ? "1" : "0");
                SnapMeasure.Settings.Set("Notify", chk("notify") ? "1" : "0");
                SnapMeasure.Settings.Set("Magnifier", chk("mag") ? "1" : "0");
                SnapMeasure.Settings.Set("MatchCaptureSize", chk("match") ? "1" : "0");
                NumericUpDown dl = tCap.Controls["delay"] as NumericUpDown;
                if (dl != null) SnapMeasure.Settings.Set("CaptureDelay", ((int)dl.Value).ToString(CultureInfo.InvariantCulture));
            };
        }

        static Func<bool> OutputTab(Form f, TabPage tOut, Func<float, int> S)
        {
            // ---------- Output ----------
            TabPage tp = tOut;
            Func<string, int, Label> lab = (t, y) =>
            {
                Label l = new Label(); l.Text = t; l.AutoSize = true; l.Location = new Point(S(12), S(y + 4)); tp.Controls.Add(l); return l;
            };
            lab("Save folder", 14); lab("File name", 48); lab("Example", 80); lab("Image format", 112);
            f.Load += (s, e) => MakeRoom(tp, S(8));     // a longer translated label pushes its box right
            Label lq = lab("JPEG quality", 146);

            TextBox folder = new TextBox(); folder.Text = Settings.SaveFolder; folder.SetBounds(S(120), S(14), S(340), S(26));
            Button browse = new Button(); browse.Text = "…"; browse.SetBounds(S(466), S(13), S(40), S(26));
            browse.Click += (s, e) =>
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = "Where should Save (Ctrl+S) put your pictures?";
                    try { d.SelectedPath = folder.Text; } catch { }
                    if (d.ShowDialog(f) == DialogResult.OK) folder.Text = d.SelectedPath;
                }
            };
            TextBox pattern = new TextBox(); pattern.Text = Output.Pattern; pattern.SetBounds(S(120), S(48), S(340), S(26));
            Button help = new Button(); help.Text = "?"; help.SetBounds(S(466), S(47), S(40), S(26));
            help.Click += (s, e) => MessageBox.Show(f, Lang.T(
                "Placeholders you can use in the file name:\n\n" +
                "${capturetime:yyyy-MM-dd HH_mm_ss}   date and time in any format\n" +
                "${date}   e.g. 2026-11-18\n" +
                "${time}   e.g. 14-05-33\n" +
                "${title}   the window or capture name\n" +
                "${n}   running number 001, 002 … (${n:D4} = 0001)\n\n" +
                "Characters that aren't allowed in file names become _ ."),
                Lang.T("File name pattern"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            // one line, cut with "…" at the tab's edge (a long title ran off the window)
            Label example = new Label(); example.AutoSize = false; example.AutoEllipsis = true; example.ForeColor = Color.FromArgb(0, 90, 170);
            example.SetBounds(S(120), S(84), S(400), S(20));
            ComboBox fmt = new ComboBox(); fmt.DropDownStyle = ComboBoxStyle.DropDownList;
            fmt.Items.AddRange(Output.FormatNames);
            fmt.SetBounds(S(120), S(112), S(340), S(26));
            fmt.SelectedIndex = Array.IndexOf(Output.Formats, Output.Format);
            TrackBar q = new TrackBar(); q.Minimum = 10; q.Maximum = 100; q.TickStyle = TickStyle.None; q.AutoSize = false;
            q.SetBounds(S(116), S(144), S(300), S(28)); q.Value = Output.JpegQuality;
            Label ql = new Label(); ql.AutoSize = true; ql.Location = new Point(S(424), S(150)); ql.Text = q.Value + " %";
            q.ValueChanged += (s, e) => ql.Text = q.Value + " %";
            CheckBox proj = new CheckBox(); proj.Text = "Ctrl+S also saves an editable .snapm project next to the picture";
            proj.AutoSize = true; proj.Location = new Point(S(14), S(186)); proj.Checked = Output.SaveProject;
            CheckBox copy = new CheckBox(); copy.Text = "Copy the file path to the clipboard after saving";
            copy.AutoSize = true; copy.Location = new Point(S(14), S(212)); copy.Checked = Output.CopyPath;
            CheckBox explorer = new CheckBox(); explorer.Text = "Show .snapm projects with their picture in File Explorer (thumbnails and preview pane)";
            explorer.AutoSize = true; explorer.MaximumSize = new Size(S(510), 0); explorer.Location = new Point(S(14), S(238));
            explorer.Checked = ShellPreview.Supported && ShellPreview.IsOn; explorer.Enabled = ShellPreview.Supported;
            if (!ShellPreview.Supported) explorer.Text += " – not in the Store version yet";
            bool paneWas = ShellPreview.Supported && ShellPreview.PaneIsOn;
            CheckBox pane = new CheckBox(); pane.Text = WholeWords(Lang.T("Also in the preview pane (Alt+P), and for projects from other PCs – Windows asks for administrator approval once"), f.Font, S(465));
            WrapBox(pane, new Rectangle(S(34), S(262), S(490), S(40)));
            pane.Checked = paneWas; pane.Enabled = ShellPreview.Supported;
            LinkLabel renew = new LinkLabel(); renew.AutoSize = true; renew.MaximumSize = new Size(S(490), 0); renew.Location = new Point(S(52), S(304));
            renew.Text = Lang.T("The preview pane uses an older copy of SnapMeasure – update it (administrator approval)");
            renew.Visible = ShellPreview.PaneIsOld;
            renew.LinkClicked += (s, e) =>
            {
                string note = ShellPreview.SetPane(f, true);
                if (note != null) MessageBox.Show(f, note, "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else renew.Visible = false;
            };

            Action update = () =>
            {
                string ext = fmt.SelectedIndex >= 0 ? Output.Formats[fmt.SelectedIndex] : "png";
                string n = Output.MakeName(pattern.Text, DateTime.Now, "Autodesk AutoCAD LT 2026 - [plan.dwg]", 1);
                example.Text = n + "." + ext + (proj.Checked ? "   +   " + n + ".snapm" : "");
                q.Enabled = lq.Enabled = ql.Enabled = ext == "jpg" || ext == "pdf";     // the whole row greys out for PNG
            };
            pattern.TextChanged += (s, e) => update();
            fmt.SelectedIndexChanged += (s, e) => update();
            proj.CheckedChanged += (s, e) => update();
            update();

            CheckBox askName = new CheckBox(); askName.Text = "Ask for a name when saving a drawing the first time (Ctrl+S)";
            askName.AutoSize = true; askName.Location = new Point(S(14), S(350)); askName.Checked = SnapMeasure.Settings.GetBool("AskName", false);
            CheckBox remember = new CheckBox(); remember.Text = "Remember recent files and keep the last 5 closed drawings";
            remember.AutoSize = true; remember.Location = new Point(S(14), S(376)); remember.Checked = Recent.On;
            Button forget = new Button(); forget.Text = "Clear recent files and closed drawings"; forget.SetBounds(S(34), S(404), S(300), S(28));
            forget.Click += (s, e) =>
            {
                if (MessageBox.Show(f, Lang.T("Forget the recent files and delete the kept copies of closed drawings?"), "SnapMeasure", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    Recent.Clear();
            };

            foreach (Control c in new Control[] { folder, browse, pattern, help, example, fmt, q, ql, proj, copy, explorer, pane, renew, askName, remember, forget }) tOut.Controls.Add(c);

            return () =>
            {
                string dir = folder.Text.Trim();
                bool okDir = false;
                try { okDir = dir.Length > 0 && Path.IsPathRooted(dir); if (okDir) Directory.CreateDirectory(Output.LongPath(dir)); }
                catch (Exception) { okDir = false; }
                if (!okDir) { ((TabControl)tOut.Parent).SelectedTab = tOut; MessageBox.Show(f, Lang.T("Choose a folder that exists or can be created.") + "\nC:\\Users\\you\\Pictures\\SnapMeasure", Lang.T("Settings")); return false; }
                SnapMeasure.Settings.Set("SaveFolder", dir);
                SnapMeasure.Settings.Set("FilePattern", string.IsNullOrWhiteSpace(pattern.Text) ? Output.DefaultPattern : pattern.Text.Trim());
                SnapMeasure.Settings.Set("ImageFormat", Output.Formats[Math.Max(0, fmt.SelectedIndex)]);
                SnapMeasure.Settings.Set("JpegQuality", q.Value.ToString(CultureInfo.InvariantCulture));
                SnapMeasure.Settings.Set("SaveProjectToo", proj.Checked ? "1" : "0");
                SnapMeasure.Settings.Set("CopyPathOnSave", copy.Checked ? "1" : "0");
                SnapMeasure.Settings.Set("AskName", askName.Checked ? "1" : "0");
                bool forgetNow = Recent.On && !remember.Checked && (Recent.Files().Count > 0 || Recent.Closed().Count > 0);
                SnapMeasure.Settings.Set("Remember", remember.Checked ? "1" : "0");
                if (forgetNow && MessageBox.Show(f, Lang.T("Forget the recent files and delete the kept copies of closed drawings?"), "SnapMeasure", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    Recent.Clear();
                if (ShellPreview.Supported && explorer.Checked != ShellPreview.IsOn)
                {
                    SnapMeasure.Settings.Set("ExplorerPreview", explorer.Checked ? "1" : "0");
                    string note = ShellPreview.Set(explorer.Checked);
                    if (note != null) MessageBox.Show(f, note, "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                if (ShellPreview.Supported && pane.Checked != paneWas)
                {
                    string note = ShellPreview.SetPane(f, pane.Checked);
                    if (note != null) MessageBox.Show(f, note, "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return true;
            };
        }

        static Action StylesTab(Form f, IWin32Window owner, TabPage tSty, Func<float, int> S, ToolTip tip)
        {
            // ---------- Styles (1.4): remember the user's own colours, line ends, text and numbering ----------
            {
                Label lh = new Label(); lh.Text = "Your styles"; lh.AutoSize = true; lh.Location = new Point(S(12), S(12)); lh.Font = new Font(f.Font, FontStyle.Bold);
                CheckBox cRem = new CheckBox(); cRem.Name = "remember"; cRem.Checked = StylePrefs.On;
                cRem.Text = "Remember my styles: new editors start with the colours, line widths, arrowheads, text and font, and marker numbering I used last";
                WrapBox(cRem, new Rectangle(S(12), S(38), S(510), S(40)));
                Label lx = new Label(); lx.AutoSize = true; lx.MaximumSize = new Size(S(490), 0); lx.Location = new Point(S(32), S(84));
                lx.ForeColor = Color.FromArgb(90, 90, 90);
                lx.Text = "They are saved when you close an editor. Off: every editor starts with SnapMeasure's own styles.";
                EditorForm ed = owner as EditorForm;
                if (ed == null) foreach (Form of in Application.OpenForms) { EditorForm e2 = of as EditorForm; if (e2 != null) ed = e2; }
                Label st = new Label(); st.AutoSize = true; st.MaximumSize = new Size(S(490), 0); st.Location = new Point(S(12), S(170));
                st.ForeColor = Color.FromArgb(0, 110, 60);
                Button bSaveNow = new Button(); bSaveNow.Text = "Save current styles"; bSaveNow.SetBounds(S(12), S(126), S(190), S(30));
                bSaveNow.Enabled = ed != null;
                if (ed == null) tip.SetToolTip(bSaveNow, Lang.T("Open an editor first: its styles are the ones saved"));
                bSaveNow.Click += (s, e) =>
                {
                    if (ed == null || ed.IsDisposed) return;
                    bool ok = StylePrefs.Save(ed.CanvasControl);
                    if (ok) cRem.Checked = true;
                    st.Text = Lang.T(ok ? "Saved. New editors start with these styles." : "Could not save the styles.");
                };
                Button bReset = new Button(); bReset.Text = "Reset to SnapMeasure's styles"; bReset.SetBounds(S(212), S(126), S(230), S(30));
                bReset.Click += (s, e) =>
                {
                    StylePrefs.Reset();
                    st.Text = Lang.T("Done. New editors start with SnapMeasure's own styles.");
                };
                foreach (Control c in new Control[] { lh, cRem, lx, bSaveNow, bReset, st }) tSty.Controls.Add(c);
            }

            return () =>
            {
                CheckBox remBox = tSty.Controls["remember"] as CheckBox;
                if (remBox != null) SnapMeasure.Settings.Set("RememberStyles", remBox.Checked ? "1" : "0");
            };
        }

        /// <summary>"Share with a friend": a click copies a line with the Store link, and the link itself says so for a moment.</summary>
        internal static LinkLabel ShareLink(ToolTip tip, Func<string, bool> copy, int showMs)
        {
            string idle = Lang.T("Share with a friend"), text = string.Format(Lang.T("SnapMeasure – free screenshot and measuring tool for Windows: {0}"), AppInfo.StoreUrl);
            LinkLabel l = new LinkLabel { Name = "share", Text = idle, AutoSize = true, UseMnemonic = false };
            tip.SetToolTip(l, Lang.T("Copies this text:") + "\n" + text);
            System.Windows.Forms.Timer back = new System.Windows.Forms.Timer { Interval = showMs };
            back.Tick += (s, e) => { back.Stop(); l.Text = idle; };
            l.Disposed += (s, e) => back.Dispose();
            l.LinkClicked += (s, e) =>
            {
                l.Text = Lang.T(copy(text) ? "✓ Copied – paste it in a chat or email" : "Could not copy – try again");
                back.Stop(); back.Start();
            };
            return l;
        }

        static void AboutTab(Form f, TabPage tAbout, float k, Func<float, int> S, ToolTip tip)
        {
            // ---------- About ----------
            {
                ClickPicture logo = new ClickPicture { Needed = 7, Caught = "You caught me!" }; logo.SetBounds(S(8), S(8), S(69), S(69)); logo.Image = AppIcon.Render(logo.PictureSize);      // 56 wide, with room for the shake
                f.FormClosed += (s, e) => { Image im = logo.Image; logo.Image = null; if (im != null) im.Dispose(); };
                // seven clicks: a small card
                logo.Name = "logo";
                logo.Reached = () =>
                {
                    Control list = tAbout.Controls["keys"];       // where it is now, at whatever scale the window has
                    new CoffeeCard(tAbout.RectangleToScreen(list.Bounds)).Show(f);       // not modal: OK, Cancel and the close box still work
                };
                Label name = new Label(); name.Text = AppInfo.Name + "  " + AppInfo.Version; name.Font = Native.UiFont("Segoe UI", 15f, k, FontStyle.Bold);
                name.AutoSize = true; name.Location = new Point(S(82), S(12));
                Label sub = new Label(); sub.UseMnemonic = false; sub.AutoSize = true; sub.ForeColor = Color.FromArgb(90, 90, 90); sub.Location = new Point(S(84), S(46));
                sub.Text = "Portable screenshot, measuring & quantity takeoff tool\n" + string.Format(Lang.T("Made by {0}  ·  free and open source (MIT licence)"), AppInfo.Author);
                LinkLabel repo = new LinkLabel(); repo.Text = "GitHub"; repo.AutoSize = true; repo.Location = new Point(S(84), S(84));
                tip.SetToolTip(repo, AppInfo.RepoUrl.Replace("https://", ""));
                repo.LinkClicked += (s, e) => AppInfo.OpenUrl(AppInfo.RepoUrl);
                LinkLabel store = new LinkLabel(); store.Text = "Microsoft Store"; store.AutoSize = true;
                store.Location = new Point(S(84) + TextRenderer.MeasureText(repo.Text, f.Font).Width + S(24), S(84));
                store.LinkClicked += (s, e) => AppInfo.OpenUrl(AppInfo.StoreUrl);
                tip.SetToolTip(store, Lang.T("SnapMeasure in the Microsoft Store: signed, and it updates itself"));
                LinkLabel share = ShareLink(tip, App.TrySetClipboardText, 3000);
                share.Location = new Point(store.Left + TextRenderer.MeasureText(store.Text, f.Font).Width + S(24), S(84));
                Image shareIcon = Icons.Cmd("share", S(16));
                share.Image = shareIcon;
                share.ImageAlign = ContentAlignment.MiddleLeft;
                share.Padding = new Padding(S(18), 0, 0, 0);
                share.Disposed += (s, e) => shareIcon.Dispose();
                LinkLabel upd = new LinkLabel(); upd.Text = "Check for updates"; upd.AutoSize = true; upd.Location = new Point(S(84), S(106));
                LinkLabel iss = new LinkLabel(); iss.Text = "Report a problem or ask for a feature"; iss.AutoSize = true; iss.Location = new Point(S(220), S(106));
                iss.LinkClicked += (s, e) => AppInfo.OpenUrl(AppInfo.IssuesUrl);
                LinkLabel coffee = new LinkLabel(); coffee.Text = "☕ Buy me a coffee — keep SnapMeasure free"; coffee.AutoSize = true; coffee.Location = new Point(S(84), S(128));
                coffee.LinkClicked += (s, e) => AppInfo.OpenUrl(AppInfo.SupportUrl);
                tip.SetToolTip(coffee, Lang.T("Optional. Nothing in SnapMeasure is locked."));
                // 1.4.2: the user's own total (kept only on this PC), plain and small: "Captures: 28"
                Label thanks = new Label(); thanks.AutoSize = true; thanks.UseMnemonic = false;
                thanks.Font = Native.UiFont("Segoe UI", 8f, k);
                thanks.ForeColor = Color.FromArgb(120, 120, 120);
                thanks.Location = new Point(S(84) + TextRenderer.MeasureText(Lang.T(coffee.Text), f.Font).Width + S(24), S(129));
                int nCap = Usage.Captures;
                thanks.Text = Lang.T("Captures:") + " " + nCap.ToString("N0", CultureInfo.CurrentCulture);
                thanks.Visible = nCap > 0;
                tip.SetToolTip(thanks, Lang.T("Captures on this PC. Never sent anywhere."));
                thanks.Name = "thanks";
                Label us = new Label(); us.AutoSize = true; us.ForeColor = Color.FromArgb(90, 90, 90); us.Location = new Point(S(84), S(150));
                upd.LinkClicked += (s, e) => { us.Text = Lang.T("Checking GitHub…"); UpdateCheck.Start(f, m => us.Text = m); };
                if (AppInfo.IsStoreApp)
                {
                    // the Microsoft Store keeps this copy up to date
                    upd.Visible = false;
                    us.Text = Lang.T("Installed from the Microsoft Store – updates arrive through the Store.");
                    iss.Location = upd.Location;
                }
                TextBox keys = new TextBox(); keys.Name = "keys"; keys.Multiline = true; keys.ReadOnly = true; keys.ScrollBars = ScrollBars.Vertical;
                keys.BackColor = Color.FromArgb(247, 248, 250); keys.Font = Native.UiFont(Lang.Code == "zh" ? "NSimSun" : "Consolas", 8.5f, k);
                keys.Text = AboutText.Shortcuts(App.FailedHotkeys).Replace("\r\n", "\n").Replace("\n", "\r\n");
                keys.SetBounds(S(12), S(176), S(512), S(220));
                // Windows 11 gives Print Screen to Snipping Tool: one line with a link to the Windows page, and Hide
                LinkLabel prt = new LinkLabel(), hide = new LinkLabel();
                prt.Name = "prtsc"; prt.AutoSize = true; prt.Visible = hide.Visible = PrtScHint.Check();
                prt.Text = Lang.T("Print Screen is taken by another app. Snipping Tool? Click here.");
                prt.Location = new Point(S(12), S(174));
                prt.LinkClicked += (s, e) => PrtScHint.OpenSetting();
                tip.SetToolTip(prt, string.Format(Lang.T("Opens Windows Settings. Turn off “Use the Print screen key to open screen capture”. SnapMeasure also captures with {0}."), Hotkeys.Text(Hotkeys.Get(0, 1))));
                hide.Name = "prthide"; hide.Text = Lang.T("Hide"); hide.AutoSize = true;
                hide.Location = new Point(prt.Left + TextRenderer.MeasureText(prt.Text, f.Font).Width + S(24), S(174));
                hide.LinkClicked += (s, e) => { SnapMeasure.Settings.Set("PrtScHint", "hidden"); prt.Visible = hide.Visible = false; keys.SetBounds(S(12), S(176), S(512), S(220)); };
                if (prt.Visible) keys.SetBounds(S(12), S(200), S(512), S(196));
                foreach (Control c in new Control[] { logo, name, sub, share, repo, store, upd, iss, coffee, thanks, us, prt, hide, keys }) tAbout.Controls.Add(c);
            }
        }

        /// <summary>Size and background for a new blank canvas.</summary>
        public static bool NewCanvas(IWin32Window owner, out int w, out int h, out string paper)
        {
            w = h = 0; paper = "White";
            float k = K(owner);
            Rectangle scr = Screen.FromPoint(Cursor.Position).Bounds;
            string[] names = { "Screen size (" + scr.Width + " × " + scr.Height + ")", "1920 × 1080 (Full HD)", "1280 × 720", "A4 portrait (1240 × 1754)", "A4 landscape (1754 × 1240)", "800 × 600", "Custom" };
            int[,] sizes = { { scr.Width, scr.Height }, { 1920, 1080 }, { 1280, 720 }, { 1240, 1754 }, { 1754, 1240 }, { 800, 600 }, { 0, 0 } };
            using (Form f = Base("New blank canvas", k, 360, 190))
            {
                Func<string, int, Label> lab = (t, y) =>
                {
                    Label l = new Label(); l.Text = t; l.AutoSize = true; l.Location = new Point((int)(12 * k), (int)((y + 4) * k)); f.Controls.Add(l); return l;
                };
                lab("Size", 12); lab("Width × height", 46); lab("Background", 80);
                ComboBox preset = new ComboBox(); preset.DropDownStyle = ComboBoxStyle.DropDownList; preset.Items.AddRange(names);
                preset.SetBounds((int)(110 * k), (int)(12 * k), (int)(236 * k), (int)(26 * k));
                NumericUpDown nw = new NumericUpDown(), nh = new NumericUpDown();
                foreach (NumericUpDown n in new NumericUpDown[] { nw, nh }) { n.Minimum = 16; n.Maximum = 10000; }
                nw.SetBounds((int)(110 * k), (int)(46 * k), (int)(80 * k), (int)(26 * k));
                nh.SetBounds((int)(206 * k), (int)(46 * k), (int)(80 * k), (int)(26 * k));
                ComboBox back = new ComboBox(); back.DropDownStyle = ComboBoxStyle.DropDownList;
                back.Items.AddRange(Papers.Names);
                back.DropDownHeight = (int)(300 * k);
                back.SetBounds((int)(110 * k), (int)(80 * k), (int)(236 * k), (int)(26 * k));
                bool busy = false;
                preset.SelectedIndexChanged += (s, e) =>
                {
                    int i = preset.SelectedIndex;
                    if (i < 0 || i == names.Length - 1) return;
                    busy = true; nw.Value = Math.Max(16, Math.Min(10000, sizes[i, 0])); nh.Value = Math.Max(16, Math.Min(10000, sizes[i, 1])); busy = false;
                };
                EventHandler custom = (s, e) => { if (!busy) preset.SelectedIndex = names.Length - 1; };
                nw.ValueChanged += custom; nh.ValueChanged += custom;
                preset.SelectedIndex = Math.Max(0, Math.Min(names.Length - 2, Settings.GetInt("BlankPreset", 1)));
                back.SelectedIndex = Math.Max(0, Array.IndexOf(Papers.Names, Papers.Remembered()));
                f.Controls.Add(preset); f.Controls.Add(nw); f.Controls.Add(nh); f.Controls.Add(back);
                Buttons(f, k);
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                w = (int)nw.Value; h = (int)nh.Value;
                paper = back.SelectedIndex >= 0 ? Papers.Names[back.SelectedIndex] : "White";
                if (preset.SelectedIndex < names.Length - 1) Settings.Set("BlankPreset", preset.SelectedIndex.ToString(CultureInfo.InvariantCulture));
                Settings.Set("BlankPaper", paper);
                return true;
            }
        }

        public static bool Calibrate(IWin32Window owner, double px, ScaleInfo sc, string what = null)
        {
            float k = K(owner);
            using (Form f = Base("Calibrate from a known length", k, 440, 150))
            {
                Label l = new Label();
                l.Text = string.Format(Lang.T("{0} is {1} pixels long.\nWhat is its real length?"), Lang.T(what ?? "The line you drew"), px.ToString("N1"));
                l.AutoSize = true;
                l.MaximumSize = new Size((int)(416 * k), 0);
                l.Location = new Point((int)(12 * k), (int)(12 * k));
                TextBox t = new TextBox();
                t.SetBounds((int)(12 * k), (int)(58 * k), (int)(160 * k), (int)(26 * k));
                ComboBox u = new ComboBox();
                u.DropDownStyle = ComboBoxStyle.DropDownList;
                u.Items.AddRange(ScaleInfo.Units);
                u.SetBounds((int)(180 * k), (int)(58 * k), (int)(90 * k), (int)(26 * k));
                int idx = Array.IndexOf(ScaleInfo.Units, sc.Unit);
                u.SelectedIndex = sc.Unit == "px" || idx < 0 ? 0 : idx;
                if (sc.Calibrated) t.Text = (px * sc.Upp).ToString("G6", CultureInfo.CurrentCulture);
                f.Controls.Add(l); f.Controls.Add(t); f.Controls.Add(u);
                Buttons(f, k);
                KeepClearOf(f, owner);
                f.Shown += (s, e) => { f.Activate(); t.Focus(); t.SelectAll(); };
                while (f.ShowDialog(owner) == DialogResult.OK)
                {
                    double v;
                    if (Geo.TryNumber(t.Text, out v) && v > 0)
                    {
                        sc.SetUnit((string)u.SelectedItem);
                        sc.Upp = v / px;
                        return true;
                    }
                    Dialogs.Report(f, "Calibrate from a known length", new[] { "Enter a positive number, for example 1200" }, null);
                }
                return false;
            }
        }

        /// <summary>
        /// Drawing-scale presets: "1:50 on an A1 sheet", "1:100 at 300 dpi", the exact size of a PDF page,
        /// or a scale saved earlier. imgWidth = picture width in px. Returns true if sc was changed.
        /// </summary>
        public static bool ScalePreset(IWin32Window owner, ScaleInfo sc, int imgWidth, double? pdfMmPerPx)
        {
            float k = K(owner);
            Func<float, int> S = v => (int)Math.Round(v * k);
            using (Form f = Base("Drawing scales", k, 470, 330))
            {
                Func<string, int, int, Label> lab = (t, x, y) =>
                {
                    Label l = new Label(); l.Text = t; l.AutoSize = true; l.Location = new Point(S(x), S(y + 4)); f.Controls.Add(l); return l;
                };
                lab("Drawing scale   1 :", 12, 12);
                f.Load += (s, e) => MakeRoom(f, S(8));
                ComboBox ratio = new ComboBox();
                foreach (int r in ScalePresets.Ratios) ratio.Items.Add(r.ToString(CultureInfo.InvariantCulture));
                ratio.SetBounds(S(140), S(12), S(90), S(26));
                ratio.Text = Settings.Get("PresetRatio", "50");
                lab("Units", 250, 12);
                ComboBox unit = new ComboBox(); unit.DropDownStyle = ComboBoxStyle.DropDownList;
                unit.Items.AddRange(new string[] { "mm", "cm", "m", "in", "ft" });
                unit.SetBounds(S(300), S(12), S(70), S(26));
                unit.SelectedItem = Settings.Get("PresetUnit", "m");
                if (unit.SelectedIndex < 0) unit.SelectedIndex = 2;

                RadioButton rPdf = new RadioButton(), rDpi = new RadioButton(), rSheet = new RadioButton();
                rPdf.Text = "PDF page (exact – SnapMeasure knows the paper size)";
                rDpi.Text = "Picture resolution";
                rSheet.Text = "The picture shows the whole sheet width of";
                rPdf.AutoSize = rDpi.AutoSize = rSheet.AutoSize = true;
                rPdf.Location = new Point(S(12), S(54));
                rDpi.Location = new Point(S(12), S(84));
                rSheet.Location = new Point(S(12), S(114));
                rPdf.Enabled = pdfMmPerPx.HasValue;
                NumericUpDown dpi = new NumericUpDown(); dpi.Minimum = 10; dpi.Maximum = 2400;
                dpi.Value = Math.Max(10, Math.Min(2400, Settings.GetInt("PresetDpi", 300)));
                dpi.SetBounds(S(160), S(82), S(70), S(26));
                lab("dpi", 236, 84);
                ComboBox sheet = new ComboBox(); sheet.DropDownStyle = ComboBoxStyle.DropDownList;
                sheet.Items.AddRange(ScalePresets.Sheets);
                sheet.SelectedIndex = Math.Max(0, Math.Min(4, Settings.GetInt("PresetSheet", 1)));
                sheet.SetBounds(S(300), S(112), S(56), S(26));
                ComboBox orient = new ComboBox(); orient.DropDownStyle = ComboBoxStyle.DropDownList;
                orient.Items.AddRange(new string[] { "landscape", "portrait" });
                orient.SelectedIndex = Settings.GetInt("PresetPortrait", 0) == 1 ? 1 : 0;
                orient.SetBounds(S(362), S(112), S(96), S(26));
                if (pdfMmPerPx.HasValue) rPdf.Checked = true;
                else if (Settings.GetInt("PresetMode", 1) == 2) rSheet.Checked = true;
                else rDpi.Checked = true;

                Label result = new Label();
                result.AutoSize = true;
                result.Font = Native.UiFont("Segoe UI", 9f, k, FontStyle.Bold);
                result.ForeColor = Color.FromArgb(0, 90, 170);
                result.Location = new Point(S(12), S(150));

                // saved scales
                Label sep = new Label(); sep.BorderStyle = BorderStyle.Fixed3D; sep.SetBounds(S(12), S(182), S(446), 2);
                lab("Saved scales", 12, 194);
                ComboBox saved = new ComboBox(); saved.DropDownStyle = ComboBoxStyle.DropDownList;
                saved.SetBounds(S(110), S(194), S(200), S(26));
                Button bUse = new Button(), bSave = new Button(), bDel = new Button();
                bUse.Text = "Use"; bSave.Text = "Save current scale as…"; bDel.Text = "Delete";
                bUse.SetBounds(S(316), S(193), S(64), S(28));
                bDel.SetBounds(S(386), S(193), S(72), S(28));
                bSave.SetBounds(S(110), S(228), S(200), S(28));
                List<ScalePresets.Saved> list = ScalePresets.Load();
                Action fill = () =>
                {
                    saved.Items.Clear();
                    foreach (ScalePresets.Saved p in list) saved.Items.Add(p.Name + "   (1 px = " + p.Upp.ToString("G5", CultureInfo.CurrentCulture) + " " + p.Unit + ")");
                    if (saved.Items.Count > 0) saved.SelectedIndex = 0;
                    bUse.Enabled = bDel.Enabled = saved.Items.Count > 0;
                };
                fill();

                double upp = 0;
                Func<bool> compute = () =>
                {
                    double r;
                    if (!Geo.TryNumber(ratio.Text.Replace("1:", ""), out r) || r <= 0 || r > 1e6)
                    { result.Text = Lang.T("Type the scale, e.g. 50 for 1:50"); return false; }
                    double mmPerPx;
                    if (rPdf.Checked && pdfMmPerPx.HasValue) mmPerPx = pdfMmPerPx.Value;
                    else if (rDpi.Checked) mmPerPx = 25.4 / (double)dpi.Value;
                    else mmPerPx = ScalePresets.SheetWidthMm(sheet.SelectedIndex, orient.SelectedIndex == 0) / Math.Max(1, imgWidth);
                    string u = (string)unit.SelectedItem;
                    upp = ScalePresets.Upp(mmPerPx, r, u);
                    result.Text = string.Format(Lang.T("1:{0}  →  1 pixel = {1} {2}   (picture width = {3} {2})"), r.ToString("G", CultureInfo.InvariantCulture),
                                  upp.ToString("G5", CultureInfo.CurrentCulture), u, (imgWidth * upp).ToString("N2", CultureInfo.CurrentCulture));
                    return true;
                };
                EventHandler re = (s, e) => compute();
                ratio.TextChanged += re; unit.SelectedIndexChanged += re; dpi.ValueChanged += re; sheet.SelectedIndexChanged += re; orient.SelectedIndexChanged += re;
                rPdf.CheckedChanged += re; rDpi.CheckedChanged += re; rSheet.CheckedChanged += re;
                compute();

                bool changed = false;
                bUse.Click += (s, e) =>
                {
                    if (saved.SelectedIndex < 0) return;
                    ScalePresets.Saved p = list[saved.SelectedIndex];
                    sc.SetUnit(p.Unit); sc.Upp = p.Upp;
                    changed = true;
                    f.DialogResult = DialogResult.Cancel;   // done – the scale is set already
                    f.Close();
                };
                bDel.Click += (s, e) =>
                {
                    if (saved.SelectedIndex < 0) return;
                    list.RemoveAt(saved.SelectedIndex);
                    ScalePresets.Store(list);
                    fill();
                };
                bSave.Click += (s, e) =>
                {
                    if (!sc.Calibrated) { MessageBox.Show(f, Lang.T("Set a scale first (calibrate, or pick a drawing scale above and press OK)."), Lang.T("Saved scales")); return; }
                    string n = Ask(f, "Name for this scale (e.g. Project X – 1:20)", "", false);
                    if (string.IsNullOrEmpty(n) || n.Trim().Length == 0) return;
                    ScalePresets.Saved p = new ScalePresets.Saved();
                    p.Name = n.Trim(); p.Unit = sc.Unit; p.Upp = sc.Upp;
                    list.RemoveAll(x => x.Name == p.Name);
                    list.Add(p);
                    ScalePresets.Store(list);
                    fill();
                };

                foreach (Control c in new Control[] { ratio, unit, rPdf, rDpi, rSheet, dpi, sheet, orient, result, sep, saved, bUse, bDel, bSave }) f.Controls.Add(c);
                Buttons(f, k);
                f.Shown += (s, e) => { ratio.Focus(); ratio.SelectAll(); };
                while (f.ShowDialog(owner) == DialogResult.OK)
                {
                    if (!compute()) continue;
                    sc.SetUnit((string)unit.SelectedItem);
                    sc.Upp = upp;
                    Settings.Set("PresetRatio", ratio.Text.Trim());
                    Settings.Set("PresetUnit", sc.Unit);
                    Settings.Set("PresetDpi", ((int)dpi.Value).ToString(CultureInfo.InvariantCulture));
                    Settings.Set("PresetSheet", sheet.SelectedIndex.ToString(CultureInfo.InvariantCulture));
                    Settings.Set("PresetPortrait", orient.SelectedIndex.ToString(CultureInfo.InvariantCulture));
                    Settings.Set("PresetMode", rSheet.Checked ? "2" : "1");
                    return true;
                }
                return changed;
            }
        }

        /// <summary>Which page of a PDF to open, and how sharp. Returns false if cancelled.</summary>
        public static bool PdfPage(IWin32Window owner, string file, int pages, out int page, out int dpi)
        {
            page = 1; dpi = 150;
            float k = K(owner);
            Func<float, int> S = v => (int)Math.Round(v * k);
            using (Form f = Base("Open PDF page", k, 380, 150))
            {
                if (owner == null) f.StartPosition = FormStartPosition.CenterScreen;
                Label l1 = new Label(); l1.AutoSize = true; l1.UseMnemonic = false;
                l1.Text = System.IO.Path.GetFileName(file) + "  –  " + string.Format(Lang.T("Pages: {0}"), pages);
                l1.MaximumSize = new Size(S(356), 0);
                l1.Location = new Point(S(12), S(12));
                Label l2 = new Label(); l2.AutoSize = true; l2.Text = "Page"; l2.Location = new Point(S(12), S(48));
                NumericUpDown np = new NumericUpDown(); np.Minimum = 1; np.Maximum = Math.Max(1, pages); np.Value = 1;
                np.SetBounds(S(70), S(46), S(70), S(26));
                Label l3 = new Label(); l3.AutoSize = true; l3.Text = "Sharpness"; l3.Location = new Point(S(160), S(48));
                ComboBox q = new ComboBox(); q.DropDownStyle = ComboBoxStyle.DropDownList;
                int[] dpis = { 100, 150, 200, 300 };
                q.Items.AddRange(new string[] { "100 dpi (fast)", "150 dpi", "200 dpi", "300 dpi (sharp)" });
                q.SelectedIndex = Math.Max(0, Array.IndexOf(dpis, Settings.GetInt("PdfDpi", 150)));
                q.SetBounds(S(236), S(46), S(130), S(26));
                f.Controls.Add(l1); f.Controls.Add(l2); f.Controls.Add(np); f.Controls.Add(l3); f.Controls.Add(q);
                Buttons(f, k);
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                page = (int)np.Value;
                dpi = dpis[Math.Max(0, q.SelectedIndex)];
                Settings.Set("PdfDpi", dpi.ToString(CultureInfo.InvariantCulture));
                return true;
            }
        }
    }

    internal static class Icons
    {
        // one colour per group of tools, so the colour of an icon says which kind of tool it is:
        // measure = drafting blue, count = violet, draw = red, highlight = amber, text = green, the rest ink
        /// <summary>1.4.2 symbol marker: light purple tint, dark purple character (icon and new markers alike).</summary>
        public static readonly Color SymbolFill = Color.FromArgb(0xCE, 0xCB, 0xF6), SymbolInk = Color.FromArgb(0x3C, 0x34, 0x89);
        public static readonly Color MeasureCol = Color.FromArgb(0, 105, 190), CountCol = Color.FromArgb(118, 62, 192),
            DrawCol = Color.FromArgb(208, 46, 46), HighlightCol = Color.FromArgb(208, 132, 0), TextCol = Color.FromArgb(18, 128, 96),
            ToolInk = Color.FromArgb(52, 56, 64);

        /// <summary>Ink for drawing icons: light on a dark tool column.</summary>
        public static Color IconInk { get { return Theme.Dark ? Theme.Ink : ToolInk; } }

        // dark mode: the same groups in the brighter tones Apple uses on dark backgrounds (the light ones are too dim there)
        static readonly Color MeasureDark = Color.FromArgb(64, 156, 255), CountDark = Color.FromArgb(191, 130, 255),
            DrawDark = Color.FromArgb(255, 105, 97), HighlightDark = Color.FromArgb(255, 179, 64), TextDark = Color.FromArgb(48, 209, 160);

        /// <summary>The colour of the tool's group (see the headings in the editor's tool column).</summary>
        public static Color Group(Tool t)
        {
            bool d = Theme.Dark;
            switch (t)
            {
                case Tool.Calibrate: case Tool.Dimension: case Tool.Perimeter: case Tool.Area: case Tool.Cutout:
                case Tool.Angle: case Tool.Radius: case Tool.Coord: case Tool.Dist:
                    return d ? MeasureDark : MeasureCol;
                case Tool.Counter: case Tool.Letter: case Tool.Symbol:
                    return d ? CountDark : CountCol;
                case Tool.Fill:
                    return d ? DrawDark : DrawCol;
                case Tool.Arrow: case Tool.Leader: case Tool.Line: case Tool.PolyDraw: case Tool.Polyline: case Tool.Arc: case Tool.Freehand:
                case Tool.Rect: case Tool.Ellipse: case Tool.Polygon: case Tool.Cloud:
                    return d ? DrawDark : DrawCol;
                case Tool.Highlight: case Tool.Marker: case Tool.Pixelate:
                    return d ? HighlightDark : HighlightCol;
                case Tool.Text: case Tool.Bubble: case Tool.Stamp: case Tool.Note: case Tool.Markup:
                    return d ? TextDark : TextCol;
                default:
                    return ToolInk;
            }
        }

        static readonly SolidBrush darkPaper = new SolidBrush(Color.FromArgb(66, 66, 70));
        /// <summary>The "paper" inside icons (a page, a window, a bubble): white, or a raised grey in dark mode so the light
        /// outline and lines on it still show.</summary>
        static Brush Paper { get { return Theme.Dark ? (Brush)darkPaper : Brushes.White; } }

        /// <summary>c lightened towards white (0 = c, 1 = white): fills that stay the group's colour.
        /// In dark mode a deep tint of c instead (a pale fill would glow on the dark bar and hide the light lines on it).</summary>
        static Color Light(Color c, float f)
        {
            if (Theme.Dark)
            {
                float a = Math.Max(0.18f, (1 - f) * 1.4f);
                Color bg = Theme.Elevated;
                return Color.FromArgb((int)(bg.R + (c.R - bg.R) * a), (int)(bg.G + (c.G - bg.G) * a), (int)(bg.B + (c.B - bg.B) * a));
            }
            return Color.FromArgb((int)(c.R + (255 - c.R) * f), (int)(c.G + (255 - c.G) * f), (int)(c.B + (255 - c.B) * f));
        }

        /// <summary>Tool icons drawn as vectors at the exact pixel size requested (no stretching): the group's colour
        /// for the shape the tool makes, ink for the rest.</summary>
        public static Bitmap Make(Tool t, int size)
        {
            Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(size / 32f, size / 32f);
                Color ink = IconInk, acc = Group(t);
                if (acc == ToolInk) acc = ink;
                Color red = acc, blue = acc, amber = acc;
                using (Pen p = new Pen(ink, 2.2f))
                using (Pen pr = new Pen(red, 2.4f))
                using (Pen pb = new Pen(blue, 2f))
                using (SolidBrush bi = new SolidBrush(ink))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                    p.StartCap = p.EndCap = LineCap.Round;
                    pr.StartCap = pr.EndCap = LineCap.Round;
                    switch (t)
                    {
                        case Tool.Select:
                            {
                                PointF[] a = { new PointF(9, 4), new PointF(9, 26), new PointF(14, 21), new PointF(18, 29), new PointF(22, 27.5f), new PointF(18, 19.5f), new PointF(25, 19.5f) };
                                g.FillPolygon(Paper, a);
                                using (Pen pp = new Pen(ink, 1.8f)) { pp.LineJoin = LineJoin.Round; g.DrawPolygon(pp, a); }
                                break;
                            }
                        case Tool.Rect: g.DrawRectangle(pr, 5, 8, 22, 16); break;
                        case Tool.Ellipse:
                            g.DrawEllipse(pr, 4, 4, 24, 24);
                            break;
                        case Tool.Line: g.DrawLine(pr, 6, 26, 26, 6); break;
                        case Tool.Dist:         // a dashed line between two points
                            using (Pen dp = new Pen(ink, 2.2f)) { dp.DashPattern = new[] { 1.8f, 1.4f }; g.DrawLine(dp, 7, 25, 25, 7); }
                            g.DrawEllipse(pr, 3, 23, 6, 6); g.DrawEllipse(pr, 23, 3, 6, 6);
                            break;
                        case Tool.MoveBase:     // arrows four ways
                            using (Pen mp = new Pen(ink, 2.2f)) using (AdjustableArrowCap cap = new AdjustableArrowCap(2.6f, 2.6f, true))
                            {
                                mp.CustomStartCap = mp.CustomEndCap = cap;
                                g.DrawLine(mp, 16, 3, 16, 29); g.DrawLine(mp, 3, 16, 29, 16);
                            }
                            break;
                        case Tool.CopyBase:     // a sheet, and its copy an arrow away
                            g.DrawRectangle(pr, 4, 15, 12, 13);
                            using (Pen mp = new Pen(ink, 2.2f)) using (AdjustableArrowCap cap = new AdjustableArrowCap(2.6f, 2.6f, true)) { mp.CustomEndCap = cap; g.DrawLine(mp, 10, 21, 27, 5); }
                            break;
                        case Tool.Leader:
                            using (AdjustableArrowCap cap = new AdjustableArrowCap(3f, 3f, true))
                            {
                                pr.CustomStartCap = cap;
                                g.DrawLines(pr, new[] { new PointF(4, 28), new PointF(11, 10), new PointF(15, 10) });
                                pr.StartCap = LineCap.Flat;
                                g.DrawRectangle(pr, 15, 4, 13, 12);
                            }
                            break;
                        case Tool.Arrow:
                            using (AdjustableArrowCap cap = new AdjustableArrowCap(3.5f, 3.5f, true))
                            {
                                pr.CustomEndCap = cap;
                                g.DrawLine(pr, 6, 26, 25, 7);
                            }
                            break;
                        case Tool.Freehand: g.DrawBezier(pr, 4, 22, 11, 2, 18, 32, 28, 8); break;
                        case Tool.Marker:
                            {
                                // a chisel highlighter over a yellow see-through stroke, with a small T: it marks text
                                using (Font tf = new Font("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Pixel))
                                using (SolidBrush tb = new SolidBrush(Color.FromArgb(60, 60, 60)))
                                    g.DrawString("T", tf, tb, new RectangleF(0, 0, 15, 18), sf);
                                using (Pen hp = new Pen(Color.FromArgb(190, 255, 215, 0), 7f)) { hp.StartCap = hp.EndCap = LineCap.Square; g.DrawLine(hp, 4, 26, 16, 26); }
                                PointF[] body = { new PointF(15, 17), new PointF(24, 8), new PointF(29, 13), new PointF(20, 22) };
                                using (SolidBrush bb = new SolidBrush(Color.FromArgb(70, 70, 70))) g.FillPolygon(bb, body);
                                PointF[] nib = { new PointF(15, 17), new PointF(20, 22), new PointF(14, 25), new PointF(12, 23) };
                                using (SolidBrush nb = new SolidBrush(Color.FromArgb(250, 190, 0))) g.FillPolygon(nb, nib);
                                break;
                            }
                        case Tool.Text:
                            using (SolidBrush ab = new SolidBrush(acc))
                            using (Font mkFont = new Font("Segoe UI", 22, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("T", mkFont, ab, new RectangleF(0, 0, 32, 32), sf);
                            break;
                        case Tool.Polygon:
                            {
                                PointF[] a = { new PointF(4, 13), new PointF(13, 4), new PointF(28, 9), new PointF(24, 20), new PointF(28, 27), new PointF(9, 28) };
                                using (SolidBrush f = new SolidBrush(Light(acc, 0.8f))) g.FillPolygon(f, a);
                                using (Pen pp = new Pen(acc, 2f)) { pp.LineJoin = LineJoin.Round; g.DrawPolygon(pp, a); }
                                foreach (PointF q in a) g.FillRectangle(bi, q.X - 1.5f, q.Y - 1.5f, 3, 3);
                                break;
                            }
                        case Tool.PolyDraw:
                            {
                                // open zig-zag line with points and an arrowhead
                                PointF[] a = { new PointF(4, 26), new PointF(11, 10), new PointF(19, 22), new PointF(27, 6) };
                                using (Pen pp = new Pen(red, 2.2f)) { pp.LineJoin = LineJoin.Round; pp.StartCap = LineCap.Round; g.DrawLines(pp, a); }
                                using (SolidBrush rb = new SolidBrush(red)) g.FillPolygon(rb, new PointF[] { new PointF(29, 3), new PointF(28.5f, 11), new PointF(23, 7) });
                                foreach (PointF q in new PointF[] { a[0], a[1], a[2] }) g.FillRectangle(bi, q.X - 1.5f, q.Y - 1.5f, 3, 3);
                                break;
                            }
                        case Tool.Dimension:
                            {
                                using (Pen pp = new Pen(red, 1.8f))
                                {
                                    g.DrawLine(pp, 4, 9, 4, 25);
                                    g.DrawLine(pp, 28, 9, 28, 25);
                                    g.DrawLine(pp, 5, 20, 27, 20);
                                }
                                using (SolidBrush rb = new SolidBrush(red))
                                {
                                    g.FillPolygon(rb, new PointF[] { new PointF(4.5f, 20), new PointF(10, 17.5f), new PointF(10, 22.5f) });
                                    g.FillPolygon(rb, new PointF[] { new PointF(27.5f, 20), new PointF(22, 17.5f), new PointF(22, 22.5f) });
                                }
                                using (Font mkFont = new Font("Segoe UI", 11, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("12", mkFont, bi, new RectangleF(0, 3, 32, 14), sf);
                                break;
                            }
                        case Tool.Area:
                            {
                                PointF[] a = { new PointF(4, 8), new PointF(22, 4), new PointF(28, 18), new PointF(17, 28), new PointF(5, 24) };
                                using (SolidBrush f = new SolidBrush(Light(acc, 0.75f))) g.FillPolygon(f, a);
                                g.DrawPolygon(pb, a);
                                using (SolidBrush bb = new SolidBrush(blue))
                                    using (Font mkFont = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("m²", mkFont, bb, new RectangleF(0, 2, 32, 30), sf);
                                break;
                            }
                        case Tool.Calibrate:
                            {
                                GraphicsState st = g.Save();
                                g.TranslateTransform(16, 16);
                                g.RotateTransform(-35);
                                RectangleF r = new RectangleF(-14, -5, 28, 10);
                                using (SolidBrush f = new SolidBrush(Light(acc, 0.72f))) g.FillRectangle(f, r);
                                using (Pen pp = new Pen(acc, 1.4f))
                                {
                                    g.DrawRectangle(pp, r.X, r.Y, r.Width, r.Height);
                                    for (int i = 0; i < 6; i++) { float x = -11 + i * 4.5f; g.DrawLine(pp, x, -5, x, i % 2 == 0 ? 0 : -2); }
                                }
                                g.Restore(st);
                                break;
                            }
                        case Tool.Counter:
                            using (SolidBrush rb = new SolidBrush(red)) g.FillEllipse(rb, 5, 5, 22, 22);
                            using (Font mkFont = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("1", mkFont, Brushes.White, new RectangleF(5, 5, 22, 23), sf);
                            break;
                        case Tool.Letter:
                            // the letter marker: the same violet, as a ring, so it is told apart from the number marker
                            g.FillEllipse(Paper, 5, 5, 22, 22);
                            using (Pen rp = new Pen(acc, 2.2f)) g.DrawEllipse(rp, 6, 6, 20, 20);
                            using (SolidBrush ab = new SolidBrush(acc))
                            using (Font mkFont = new Font("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("A", mkFont, ab, new RectangleF(5, 5, 22, 23), sf);
                            break;
                        case Tool.Symbol:
                            // 1.4.2 symbol marker: the same purple family as a light tint, with Ω (any character, no counting)
                            using (SolidBrush tb = new SolidBrush(Theme.Dark ? Color.FromArgb(72, 66, 140) : SymbolFill)) g.FillEllipse(tb, 5, 5, 22, 22);
                            using (Pen rp = new Pen(Theme.Dark ? Color.FromArgb(175, 169, 236) : Color.FromArgb(0x7F, 0x77, 0xDD), 1.8f)) g.DrawEllipse(rp, 5.9f, 5.9f, 20.2f, 20.2f);
                            // the glyph is centred by its ink, not by the font's line box (Ω sat high in the ring)
                            using (SolidBrush ab = new SolidBrush(Theme.Dark ? Color.FromArgb(238, 237, 254) : SymbolInk))
                            using (FontFamily ff = new FontFamily("Segoe UI"))
                            using (GraphicsPath gp = new GraphicsPath())
                            {
                                gp.AddString("Ω", ff, (int)FontStyle.Bold, 14f, PointF.Empty, StringFormat.GenericTypographic);
                                RectangleF gb = gp.GetBounds();
                                using (Matrix mx = new Matrix()) { mx.Translate(16f - (gb.X + gb.Width / 2f), 16f - (gb.Y + gb.Height / 2f)); gp.Transform(mx); }
                                g.FillPath(ab, gp);
                            }
                            break;
                        case Tool.Fill:
                            {
                                // a tipped paint bucket drawn like the other drawing tools: outline and drop in the group's colour
                                PointF[] bk = { new PointF(13, 5), new PointF(24, 16), new PointF(13, 27), new PointF(2, 16) };
                                using (SolidBrush f = new SolidBrush(Color.FromArgb(120, acc)))
                                    g.FillPolygon(f, new PointF[] { new PointF(3, 16), new PointF(23, 16), new PointF(13, 26) });
                                using (Pen pp = new Pen(acc, 2.6f))
                                {
                                    pp.LineJoin = LineJoin.Round; pp.StartCap = pp.EndCap = LineCap.Round;
                                    g.DrawPolygon(pp, bk);
                                    g.DrawLine(pp, 13, 5, 9, 1.5f);     // the handle
                                }
                                using (GraphicsPath drop = new GraphicsPath())
                                using (SolidBrush f = new SolidBrush(acc))
                                {
                                    drop.AddBezier(27, 18, 31, 24, 32, 26, 31, 27.5f);
                                    drop.AddBezier(31, 27.5f, 29.5f, 31, 24.5f, 31, 23, 27.5f);
                                    drop.AddBezier(23, 27.5f, 22, 26, 23, 24, 27, 18);
                                    g.FillPath(f, drop);
                                }
                                break;
                            }
                        case Tool.Angle:
                            using (Pen pp = new Pen(blue, 2.2f))
                            {
                                pp.StartCap = pp.EndCap = LineCap.Round; pp.LineJoin = LineJoin.Round;
                                g.DrawLines(pp, new PointF[] { new PointF(27, 6), new PointF(5, 26), new PointF(28, 26) });
                            }
                            using (Pen pp = new Pen(ink, 1.6f)) g.DrawArc(pp, -6, 15, 22, 22, -42, 42);
                            break;
                        case Tool.Pixelate:
                            for (int y = 0; y < 4; y++)
                                for (int x = 0; x < 4; x++)
                                {
                                    int v = 90 + ((x * 37 + y * 53) % 4) * 40;
                                    using (SolidBrush f = new SolidBrush(Color.FromArgb(v, v, v))) g.FillRectangle(f, 4 + x * 6, 4 + y * 6, 6, 6);
                                }
                            break;
                        case Tool.Crop:
                            using (Pen pp = new Pen(ink, 2.6f))
                            {
                                g.DrawLines(pp, new PointF[] { new PointF(9, 3), new PointF(9, 23), new PointF(29, 23) });
                                g.DrawLines(pp, new PointF[] { new PointF(3, 9), new PointF(23, 9), new PointF(23, 29) });
                            }
                            break;
                        case Tool.Highlight:
                            {
                                // Focus: a bright spot in a darkened square
                                using (SolidBrush dark = new SolidBrush(Color.FromArgb(110, 115, 125))) g.FillRectangle(dark, 3, 5, 26, 22);
                                using (SolidBrush lit = new SolidBrush(Color.FromArgb(255, 245, 190))) g.FillEllipse(lit, 9, 9, 15, 14);
                                using (Pen pp = new Pen(amber, 1.8f)) g.DrawEllipse(pp, 9, 9, 15, 14);
                                break;
                            }
                        case Tool.Arc:
                            using (Pen pp = new Pen(red, 2.4f)) { pp.StartCap = pp.EndCap = LineCap.Round; g.DrawArc(pp, 4, 8, 24, 30, 200, 140); }
                            foreach (PointF q in new PointF[] { new PointF(5.4f, 18.5f), new PointF(16, 8), new PointF(26.6f, 18.5f) }) g.FillEllipse(bi, q.X - 2, q.Y - 2, 4, 4);
                            break;
                        case Tool.Radius:
                            {
                                using (Pen pp = new Pen(acc, 2.2f)) { pp.StartCap = pp.EndCap = LineCap.Round; g.DrawArc(pp, 3, 3, 26, 26, 180, 180); }
                                using (Pen pp = new Pen(ink, 1.4f))
                                {
                                    g.DrawLine(pp, 13, 16, 19, 16); g.DrawLine(pp, 16, 13, 16, 19);   // centre mark
                                    pp.DashStyle = DashStyle.Dash;
                                    g.DrawLine(pp, 16, 16, 25, 7);                                   // radius line
                                }
                                using (Font rf = new Font("Segoe UI", 11, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("R", rf, bi, new RectangleF(1, 18, 14, 14), sf);
                                break;
                            }
                        case Tool.Bubble:
                            using (GraphicsPath gp = Renderer.BubblePath(new RectangleF(3, 4, 26, 17), new PointF(9, 29)))
                            {
                                g.FillPath(Paper, gp);
                                using (Pen pp = new Pen(acc, 2f)) { pp.LineJoin = LineJoin.Round; g.DrawPath(pp, gp); }
                            }
                            using (Pen pp = new Pen(ink, 1.6f)) { g.DrawLine(pp, 8, 10, 24, 10); g.DrawLine(pp, 8, 15, 19, 15); }
                            break;
                        case Tool.Coord:
                            {
                                // origin cross with X / Y arrows and a point
                                using (Pen ap = new Pen(blue, 2f))
                                {
                                    ap.StartCap = LineCap.Round;
                                    g.DrawLine(ap, 6, 26, 26, 26);
                                    g.DrawLine(ap, 6, 26, 6, 6);
                                }
                                using (SolidBrush bb = new SolidBrush(blue))
                                {
                                    g.FillPolygon(bb, new PointF[] { new PointF(29, 26), new PointF(24, 23), new PointF(24, 29) });
                                    g.FillPolygon(bb, new PointF[] { new PointF(6, 3), new PointF(3, 8), new PointF(9, 8) });
                                }
                                using (Pen xp = new Pen(ink, 2f)) { g.DrawLine(xp, 15, 10, 21, 16); g.DrawLine(xp, 15, 16, 21, 10); }
                                break;
                            }
                        case Tool.Polyline:
                            {
                                Color purple = acc;
                                PointF[] a = { new PointF(4, 24), new PointF(12, 10), new PointF(20, 20), new PointF(28, 6) };
                                using (Pen pp = new Pen(purple, 2.4f)) { pp.LineJoin = LineJoin.Round; pp.StartCap = pp.EndCap = LineCap.Round; g.DrawLines(pp, a); }
                                using (SolidBrush pb2 = new SolidBrush(purple)) foreach (PointF q in a) g.FillEllipse(pb2, q.X - 2.6f, q.Y - 2.6f, 5.2f, 5.2f);
                                break;
                            }
                        case Tool.Perimeter:
                            {
                                Color green = acc;
                                PointF[] a = { new PointF(5, 9), new PointF(24, 5), new PointF(28, 22), new PointF(9, 27) };
                                using (Pen pp = new Pen(green, 2.4f)) { pp.LineJoin = LineJoin.Round; g.DrawPolygon(pp, a); }
                                using (SolidBrush gb = new SolidBrush(green))
                                    using (Font mkFont = new Font("Segoe UI", 11, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("P", mkFont, gb, new RectangleF(0, 1, 33, 32), sf);
                                break;
                            }
                        case Tool.Cutout:
                            {
                                using (SolidBrush f = new SolidBrush(Light(acc, 0.75f))) g.FillRectangle(f, 3, 4, 26, 24);
                                g.DrawRectangle(pb, 3, 4, 26, 24);
                                g.FillRectangle(Paper, 11, 11, 11, 10);
                                using (Pen dp = new Pen(ink, 1.6f)) { dp.DashStyle = DashStyle.Dash; g.DrawRectangle(dp, 11, 11, 11, 10); }
                                break;
                            }
                        case Tool.Cloud:
                            using (GraphicsPath gp = Renderer.CloudPath(new RectangleF(6, 8, 20, 16), 0.2f))
                            using (Pen pp = new Pen(red, 2f)) { pp.LineJoin = LineJoin.Round; g.DrawPath(pp, gp); }
                            break;
                        case Tool.Stamp:
                            {
                                Color sg = acc;
                                using (GraphicsPath gp = Renderer.RoundRect(new RectangleF(2, 8, 28, 16), 3))
                                using (Pen pp = new Pen(sg, 2f)) g.DrawPath(pp, gp);
                                using (SolidBrush sb = new SolidBrush(sg))
                                    using (Font mkFont = new Font("Segoe UI", 10, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("OK", mkFont, sb, new RectangleF(2, 8, 28, 16.5f), sf);
                                break;
                            }
                        case Tool.Note:
                            {
                                PointF[] body = { new PointF(5, 4), new PointF(27, 4), new PointF(27, 20), new PointF(20, 28), new PointF(5, 28) };
                                using (SolidBrush yb = new SolidBrush(Light(acc, 0.8f))) g.FillPolygon(yb, body);
                                using (Pen pp = new Pen(acc, 1.6f)) { pp.LineJoin = LineJoin.Round; g.DrawPolygon(pp, body); g.DrawLines(pp, new PointF[] { new PointF(27, 20), new PointF(20, 20), new PointF(20, 28) }); }
                                using (Pen pp = new Pen(ink, 1.4f)) { g.DrawLine(pp, 9, 11, 23, 11); g.DrawLine(pp, 9, 16, 21, 16); }
                                break;
                            }
                        case Tool.Markup:
                            using (Font mkFont = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("ab", mkFont, bi, new RectangleF(0, -2, 32, 28), sf);
                            using (Pen up = new Pen(red, 2.4f)) g.DrawLine(up, 5, 25, 27, 25);
                            break;
                        case Tool.Ocr:
                            using (Pen cp = new Pen(ink, 2f))
                            {
                                g.DrawLines(cp, new PointF[] { new PointF(3, 10), new PointF(3, 3), new PointF(10, 3) });
                                g.DrawLines(cp, new PointF[] { new PointF(22, 3), new PointF(29, 3), new PointF(29, 10) });
                                g.DrawLines(cp, new PointF[] { new PointF(29, 22), new PointF(29, 29), new PointF(22, 29) });
                                g.DrawLines(cp, new PointF[] { new PointF(10, 29), new PointF(3, 29), new PointF(3, 22) });
                            }
                            using (Font mkFont = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("T", mkFont, bi, new RectangleF(0, 0, 32, 32), sf);
                            break;
                    }
                }
            }
            return b;
        }

        /// <summary>A padlock in a 16 × 16 box; open = its shackle stands loose.</summary>
        public static void Padlock(Graphics g, Color ink, bool open)
        {
            float up = open ? 1.2f : 0f;
            using (Pen pp = new Pen(ink, 1.6f))
            using (SolidBrush lb = new SolidBrush(ink))
            {
                g.DrawArc(pp, 4.5f, 1.5f - up, 7f, 8f, 180f, 180f);
                if (!open) g.DrawLine(pp, 4.5f, 5.5f, 4.5f, 8f);
                g.DrawLine(pp, 11.5f, 5.5f - up, 11.5f, 8f);
                g.FillRectangle(lb, 2.5f, 7.5f, 11f, 7.5f);
                g.FillEllipse(Brushes.White, 7f, 9.5f, 2f, 2.5f);
            }
        }

        static void Eye(Graphics g, Pen p, Brush pupil)
        {
            g.DrawBezier(p, 1f, 8f, 4f, 2.8f, 12f, 2.8f, 15f, 8f);
            g.DrawBezier(p, 1f, 8f, 4f, 13.2f, 12f, 13.2f, 15f, 8f);
            g.FillEllipse(pupil, 5.7f, 5.7f, 4.6f, 4.6f);
        }

        /// <summary>Small command icons for the editor's top bar and the right-click menu, drawn as vectors at the exact size.</summary>
        public static Bitmap Cmd(string name, int size)
        {
            Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size / 16f, size / 16f);
                Color ink = Theme.Dark ? Theme.Ink : Color.FromArgb(55, 55, 60), blue = Color.FromArgb(0, 110, 210), red = Color.FromArgb(215, 45, 45),
                      green = Color.FromArgb(30, 150, 70), amber = Color.FromArgb(235, 165, 0);
                using (Pen p = new Pen(ink, 1.3f))
                using (Pen pb = new Pen(blue, 1.4f))
                using (SolidBrush bi = new SolidBrush(ink))
                using (SolidBrush bb = new SolidBrush(blue))
                {
                    p.StartCap = p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    pb.StartCap = pb.EndCap = LineCap.Round; pb.LineJoin = LineJoin.Round;
                    switch (name)
                    {
                        case "new":     // dashed capture frame + plus
                            using (Pen d = new Pen(ink, 1.2f)) { d.DashStyle = DashStyle.Dash; g.DrawRectangle(d, 1.5f, 3.5f, 10, 9); }
                            using (Pen gp = new Pen(green, 1.8f)) { g.DrawLine(gp, 12.5f, 1, 12.5f, 7); g.DrawLine(gp, 9.5f, 4, 15.5f, 4); }
                            break;
                        case "open":
                            using (SolidBrush f = new SolidBrush(Color.FromArgb(250, 205, 90))) g.FillPolygon(f, new PointF[] { new PointF(1, 4), new PointF(6, 4), new PointF(7.5f, 5.5f), new PointF(15, 5.5f), new PointF(15, 14), new PointF(1, 14) });
                            using (Pen pp = new Pen(Color.FromArgb(180, 130, 20), 1f)) g.DrawPolygon(pp, new PointF[] { new PointF(1, 4), new PointF(6, 4), new PointF(7.5f, 5.5f), new PointF(15, 5.5f), new PointF(15, 14), new PointF(1, 14) });
                            break;
                        case "save":
                        case "saveas":
                            g.FillRectangle(bb, 1.5f, 1.5f, 13, 13);
                            g.FillRectangle(Brushes.White, 4, 1.5f, 7, 4.5f);
                            g.FillRectangle(Brushes.White, 3.5f, 9, 9, 5.5f);
                            if (name == "saveas") using (Pen pp = new Pen(red, 1.6f)) { pp.StartCap = pp.EndCap = LineCap.Round; g.DrawLine(pp, 9, 14.5f, 15, 8.5f); }
                            break;
                        case "copy":
                            g.FillRectangle(Paper, 1.5f, 1.5f, 9, 10); g.DrawRectangle(p, 1.5f, 1.5f, 9, 10);
                            g.FillRectangle(Paper, 5.5f, 4.5f, 9, 10); g.DrawRectangle(p, 5.5f, 4.5f, 9, 10);
                            break;
                        case "copysave":    // two sheets and a small disk
                            g.FillRectangle(Paper, 0.5f, 0.5f, 8, 9); g.DrawRectangle(p, 0.5f, 0.5f, 8, 9);
                            g.FillRectangle(Paper, 3.5f, 3, 8, 9); g.DrawRectangle(p, 3.5f, 3, 8, 9);
                            g.FillRectangle(bb, 8, 8, 7.5f, 7.5f);
                            g.FillRectangle(Brushes.White, 9.5f, 8, 4, 2.5f);
                            g.FillRectangle(Brushes.White, 9.3f, 12.2f, 4.4f, 3.3f);
                            break;
                        case "pin":
                            {
                                GraphicsState st = g.Save();
                                g.TranslateTransform(8, 8); g.RotateTransform(40);
                                using (SolidBrush rb = new SolidBrush(red)) { g.FillRectangle(rb, -3, -7, 6, 6); g.FillRectangle(rb, -5, -1.5f, 10, 2); }
                                g.DrawLine(p, 0, 0.5f, 0, 8);
                                g.Restore(st);
                                break;
                            }
                        case "undo":
                        case "redo":
                            {
                                if (name == "redo") { g.TranslateTransform(16, 0); g.ScaleTransform(-1, 1); }
                                using (Pen pp = new Pen(blue, 1.8f)) { pp.StartCap = pp.EndCap = LineCap.Round; g.DrawArc(pp, 3, 4, 11, 9, 200, 250); }
                                g.FillPolygon(bb, new PointF[] { new PointF(0.5f, 6), new PointF(6, 3.5f), new PointF(5, 9.5f) });
                                break;
                            }
                        case "rotate":
                            using (Pen pp = new Pen(green, 1.8f)) { pp.StartCap = LineCap.Round; g.DrawArc(pp, 2, 2, 12, 12, -60, 290); }
                            using (SolidBrush gb = new SolidBrush(green)) g.FillPolygon(gb, new PointF[] { new PointF(10.5f, 0), new PointF(15.5f, 3.5f), new PointF(10, 6.5f) });
                            break;
                        case "effects":     // magic wand + sparkles
                            using (Pen pp = new Pen(ink, 2f)) { pp.StartCap = pp.EndCap = LineCap.Round; g.DrawLine(pp, 2, 14, 10, 6); }
                            using (SolidBrush ab = new SolidBrush(amber))
                            {
                                g.FillPolygon(ab, Star(12, 4, 4, 1.4f));
                                g.FillPolygon(ab, Star(5, 3, 2.2f, 0.8f));
                                g.FillPolygon(ab, Star(14, 11, 2.2f, 0.8f));
                            }
                            break;
                        case "rotcw":       // picture with a turning arrow (left: mirrored)
                        case "rotccw":
                            if (name == "rotccw") { g.TranslateTransform(16, 0); g.ScaleTransform(-1, 1); }
                            g.FillRectangle(Paper, 1.5f, 6.5f, 8, 8); g.DrawRectangle(p, 1.5f, 6.5f, 8, 8);
                            using (Pen pp = new Pen(green, 1.6f)) { pp.StartCap = LineCap.Round; g.DrawArc(pp, 5, 1.5f, 9, 9, 200, 160); }
                            using (SolidBrush gb = new SolidBrush(green)) g.FillPolygon(gb, new PointF[] { new PointF(11.5f, 5), new PointF(16, 5), new PointF(13.75f, 9) });
                            break;
                        case "fliph":       // two halves facing a dashed mirror line
                        case "flipv":
                            if (name == "flipv") { g.TranslateTransform(8, 8); g.RotateTransform(90); g.TranslateTransform(-8, -8); }
                            using (Pen d = new Pen(blue, 1.2f)) { d.DashStyle = DashStyle.Dash; g.DrawLine(d, 8, 0.5f, 8, 15.5f); }
                            g.FillPolygon(bi, new PointF[] { new PointF(6.5f, 3), new PointF(6.5f, 13), new PointF(1, 13) });
                            using (SolidBrush lb = new SolidBrush(Color.FromArgb(185, 185, 190))) g.FillPolygon(lb, new PointF[] { new PointF(9.5f, 3), new PointF(9.5f, 13), new PointF(15, 13) });
                            break;
                        case "border":      // picture inside a thick frame
                            using (Pen fp = new Pen(blue, 2.2f)) g.DrawRectangle(fp, 1.5f, 1.5f, 13, 13);
                            using (SolidBrush sk = new SolidBrush(Color.FromArgb(150, 205, 245))) g.FillRectangle(sk, 4, 4, 8, 8);
                            using (SolidBrush gr = new SolidBrush(green)) g.FillPolygon(gr, new PointF[] { new PointF(4, 12), new PointF(7, 8), new PointF(9, 10), new PointF(10.5f, 8.5f), new PointF(12, 12) });
                            break;
                        case "shadow":      // card with a soft shadow
                            using (SolidBrush sb = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillRectangle(sb, 4.5f, 4.5f, 10.5f, 10.5f);
                            using (SolidBrush sb = new SolidBrush(Color.FromArgb(45, 0, 0, 0))) g.FillRectangle(sb, 5.5f, 5.5f, 10.5f, 10.5f);
                            g.FillRectangle(Paper, 1.5f, 1.5f, 10.5f, 10.5f); g.DrawRectangle(p, 1.5f, 1.5f, 10.5f, 10.5f);
                            break;
                        case "torn":        // page with a ragged bottom edge
                            {
                                PointF[] pg = { new PointF(2, 1.5f), new PointF(14, 1.5f), new PointF(14, 11), new PointF(12, 13.5f), new PointF(10, 11.5f), new PointF(8, 14), new PointF(6, 11.5f), new PointF(4, 13.5f), new PointF(2, 11) };
                                g.FillPolygon(Paper, pg); g.DrawPolygon(p, pg);
                                using (Pen lp = new Pen(Color.FromArgb(150, 150, 155), 1f)) { g.DrawLine(lp, 4.5f, 4.5f, 11.5f, 4.5f); g.DrawLine(lp, 4.5f, 7.5f, 11.5f, 7.5f); }
                                break;
                            }
                        case "gray":        // half colour, half gray circle
                            using (SolidBrush cb = new SolidBrush(Color.FromArgb(235, 120, 40))) g.FillPie(cb, 1.5f, 1.5f, 13, 13, 90, 180);
                            using (SolidBrush gb = new SolidBrush(Color.FromArgb(150, 150, 150))) g.FillPie(gb, 1.5f, 1.5f, 13, 13, -90, 180);
                            g.DrawEllipse(p, 1.5f, 1.5f, 13, 13);
                            break;
                        case "invert":      // circle half black, half white
                            g.FillEllipse(Paper, 1.5f, 1.5f, 13, 13);
                            g.FillPie(bi, 1.5f, 1.5f, 13, 13, -90, 180);
                            g.DrawEllipse(p, 1.5f, 1.5f, 13, 13);
                            break;
                        case "search":      // 1.4.2: the tool search button of a narrow window
                            using (Pen pp = new Pen(ink, 1.6f)) { g.DrawEllipse(pp, 2, 2, 9, 9); pp.StartCap = pp.EndCap = LineCap.Round; pp.Width = 2.2f; g.DrawLine(pp, 10, 10, 14.5f, 14.5f); }
                            break;
                        case "find":        // 1.4.2: lines of text with a magnifier on them
                            using (Pen tl = new Pen(Color.FromArgb(150, ink), 1.4f))
                            {
                                g.DrawLine(tl, 1, 2.5f, 13, 2.5f); g.DrawLine(tl, 1, 5.5f, 7, 5.5f); g.DrawLine(tl, 1, 8.5f, 4.5f, 8.5f);
                            }
                            using (Pen pp = new Pen(ink, 1.5f))
                            {
                                g.FillEllipse(Paper, 5.5f, 4.5f, 7.5f, 7.5f);
                                g.DrawEllipse(pp, 5.5f, 4.5f, 7.5f, 7.5f);
                                pp.StartCap = pp.EndCap = LineCap.Round; pp.Width = 2.2f;
                                g.DrawLine(pp, 12, 11, 15, 14.5f);
                            }
                            break;
                        case "zoomin":
                        case "zoomout":
                            using (Pen pp = new Pen(ink, 1.5f)) { g.DrawEllipse(pp, 1.5f, 1.5f, 9.5f, 9.5f); pp.StartCap = pp.EndCap = LineCap.Round; pp.Width = 2.2f; g.DrawLine(pp, 10, 10, 14.5f, 14.5f); }
                            g.DrawLine(pb, 4, 6.25f, 8.5f, 6.25f);
                            if (name == "zoomin") g.DrawLine(pb, 6.25f, 4, 6.25f, 8.5f);
                            break;
                        case "fit":
                            using (Pen pp = new Pen(ink, 1.5f))
                            {
                                pp.StartCap = pp.EndCap = LineCap.Round;
                                g.DrawLines(pp, new PointF[] { new PointF(1.5f, 5.5f), new PointF(1.5f, 1.5f), new PointF(5.5f, 1.5f) });
                                g.DrawLines(pp, new PointF[] { new PointF(10.5f, 1.5f), new PointF(14.5f, 1.5f), new PointF(14.5f, 5.5f) });
                                g.DrawLines(pp, new PointF[] { new PointF(14.5f, 10.5f), new PointF(14.5f, 14.5f), new PointF(10.5f, 14.5f) });
                                g.DrawLines(pp, new PointF[] { new PointF(5.5f, 14.5f), new PointF(1.5f, 14.5f), new PointF(1.5f, 10.5f) });
                            }
                            g.FillRectangle(bb, 5, 5, 6, 6);
                            break;
                        case "match":
                            // a paint roller: it passes the look on to the next shape
                            g.FillRectangle(bb, 1.5f, 1.5f, 10f, 4.5f);
                            g.DrawRectangle(p, 1.5f, 1.5f, 10f, 4.5f);
                            using (Pen rp = new Pen(ink, 1.4f))
                            {
                                rp.LineJoin = LineJoin.Round; rp.StartCap = rp.EndCap = LineCap.Round;
                                g.DrawLines(rp, new PointF[] { new PointF(11.5f, 3.75f), new PointF(14f, 3.75f), new PointF(14f, 8.5f), new PointF(8f, 8.5f) });
                            }
                            using (SolidBrush hb = new SolidBrush(ink)) g.FillRectangle(hb, 6.5f, 8.5f, 3f, 6.5f);
                            break;
                        case "zoomarea":
                            // dashed box with a magnifier on its corner
                            using (Pen pp = new Pen(ink, 1.2f))
                            {
                                pp.DashStyle = DashStyle.Dash;
                                g.DrawRectangle(pp, 1.5f, 1.5f, 9f, 7f);
                                pp.DashStyle = DashStyle.Solid; pp.Width = 1.5f;
                                g.DrawEllipse(pp, 7.5f, 7.5f, 5f, 5f);
                                pp.StartCap = pp.EndCap = LineCap.Round; pp.Width = 2f;
                                g.DrawLine(pp, 12f, 12f, 14.5f, 14.5f);
                            }
                            break;
                        case "snap":        // magnet
                            using (Pen mp = new Pen(red, 3.6f)) g.DrawLines(mp, new PointF[] { new PointF(4, 3), new PointF(4, 9) });
                            using (Pen mp = new Pen(red, 3.6f)) { g.DrawArc(mp, 4, 5, 8, 8, 0, 180); g.DrawLine(mp, 12, 9, 12, 3); }
                            g.FillRectangle(bi, 2.2f, 1, 3.6f, 3); g.FillRectangle(bi, 10.2f, 1, 3.6f, 3);
                            break;
                        case "ortho":       // upright and level lines with the right-angle mark
                            using (Pen op = new Pen(ink, 1.8f)) { op.LineJoin = LineJoin.Round; g.DrawLines(op, new PointF[] { new PointF(3, 1.5f), new PointF(3, 13), new PointF(14.5f, 13) }); }
                            g.DrawLines(pb, new PointF[] { new PointF(3, 8), new PointF(8, 8), new PointF(8, 13) });
                            break;
                        case "dyn":         // pointer with its value box
                            using (SolidBrush ab = new SolidBrush(ink)) g.FillPolygon(ab, new PointF[] { new PointF(2, 1), new PointF(2, 10), new PointF(4.5f, 7.8f), new PointF(8.5f, 7.5f) });
                            g.DrawRectangle(pb, 6.5f, 9.5f, 8.5f, 5.5f);
                            g.DrawLine(pb, 8.5f, 12.2f, 13f, 12.2f);
                            break;
                        case "loupe":       // magnifying glass with a cross-hair
                            using (Pen lp = new Pen(ink, 1.6f))
                            {
                                g.DrawEllipse(lp, 1.5f, 1.5f, 9f, 9f);
                                lp.Width = 2.4f; lp.StartCap = lp.EndCap = LineCap.Round;
                                g.DrawLine(lp, 9.5f, 9.5f, 14f, 14f);
                            }
                            g.DrawLine(pb, 6f, 3.5f, 6f, 8.5f); g.DrawLine(pb, 3.5f, 6f, 8.5f, 6f);
                            break;
                        case "lock":
                        case "unlock":
                            Padlock(g, ink, name == "unlock");
                            break;
                        // the canvas's right-click menu
                        case "cut":         // scissors
                            g.DrawLine(p, 4, 1.5f, 10.2f, 10.5f); g.DrawLine(p, 12, 1.5f, 5.8f, 10.5f);
                            g.DrawEllipse(pb, 2, 10, 4.5f, 4.5f); g.DrawEllipse(pb, 9.5f, 10, 4.5f, 4.5f);
                            break;
                        case "share":       // one point joined to two
                            g.DrawLine(pb, 4, 8, 12, 3.5f); g.DrawLine(pb, 4, 8, 12, 12.5f);
                            foreach (PointF q in new[] { new PointF(4, 8), new PointF(12, 3.5f), new PointF(12, 12.5f) }) { g.FillEllipse(Paper, q.X - 2.2f, q.Y - 2.2f, 4.4f, 4.4f); g.DrawEllipse(pb, q.X - 2.2f, q.Y - 2.2f, 4.4f, 4.4f); }
                            break;
                        case "duplicate":   // two sheets, the front one with a plus
                            g.DrawRectangle(p, 1.5f, 1.5f, 9, 9);
                            g.FillRectangle(Paper, 5, 5, 9.5f, 9.5f); g.DrawRectangle(p, 5, 5, 9.5f, 9.5f);
                            using (Pen gp = new Pen(green, 1.7f)) { g.DrawLine(gp, 9.75f, 7, 9.75f, 12.5f); g.DrawLine(gp, 7, 9.75f, 12.5f, 9.75f); }
                            break;
                        case "delete":      // waste bin
                            using (Pen rp = new Pen(red, 1.4f))
                            {
                                g.DrawLine(rp, 2, 4, 14, 4); g.DrawLine(rp, 6, 2, 10, 2);
                                g.DrawLines(rp, new[] { new PointF(3.5f, 4), new PointF(4.5f, 14.5f), new PointF(11.5f, 14.5f), new PointF(12.5f, 4) });
                                g.DrawLine(rp, 6.7f, 6.5f, 6.9f, 12); g.DrawLine(rp, 9.3f, 6.5f, 9.1f, 12);
                            }
                            break;
                        case "picture":     // hills and sun
                            g.FillRectangle(Paper, 1.5f, 2.5f, 13, 11); g.DrawRectangle(p, 1.5f, 2.5f, 13, 11);
                            using (SolidBrush sun = new SolidBrush(amber)) g.FillEllipse(sun, 10, 4.2f, 3, 3);
                            using (SolidBrush hill = new SolidBrush(green)) g.FillPolygon(hill, new[] { new PointF(2.2f, 12.8f), new PointF(6, 6.5f), new PointF(9, 10.8f), new PointF(10.5f, 9), new PointF(13.8f, 12.8f) });
                            break;
                        case "show":
                            Eye(g, p, bb);
                            break;
                        case "hide":
                            Eye(g, p, bb);
                            using (Pen rp = new Pen(red, 1.8f)) g.DrawLine(rp, 2.5f, 14, 13.5f, 2);
                            break;
                        case "isolate":     // one solid shape, the others faint
                            using (Pen d = new Pen(Color.FromArgb(150, ink), 1f)) { d.DashStyle = DashStyle.Dot; g.DrawRectangle(d, 1, 1, 5.5f, 5.5f); g.DrawRectangle(d, 9.5f, 9.5f, 5.5f, 5.5f); }
                            g.FillEllipse(bb, 4.5f, 4.5f, 7, 7);
                            break;
                        case "similar":     // the same shape three times
                            g.DrawRectangle(pb, 1.5f, 1.5f, 5, 5); g.DrawRectangle(pb, 9.5f, 1.5f, 5, 5); g.DrawRectangle(pb, 1.5f, 9.5f, 5, 5);
                            g.DrawEllipse(p, 9.5f, 9.5f, 5, 5);
                            break;
                        case "selectall":
                            using (Pen d = new Pen(ink, 1.2f)) { d.DashStyle = DashStyle.Dash; g.DrawRectangle(d, 1.5f, 1.5f, 13, 13); }
                            g.FillRectangle(bb, 4.5f, 4.5f, 7, 7);
                            break;
                        case "resize":      // a small box growing to a big one
                            g.DrawRectangle(p, 1.5f, 8.5f, 6, 6);
                            using (Pen d = new Pen(ink, 1f)) { d.DashStyle = DashStyle.Dot; g.DrawRectangle(d, 1.5f, 1.5f, 13, 13); }
                            g.DrawLine(pb, 8.5f, 7.5f, 12.5f, 3.5f); g.DrawLine(pb, 9, 3.5f, 12.5f, 3.5f); g.DrawLine(pb, 12.5f, 3.5f, 12.5f, 7);
                            break;
                        case "offset":      // an outline and its parallel copy
                            g.DrawRectangle(p, 4.5f, 4.5f, 7, 7); g.DrawRectangle(pb, 1.2f, 1.2f, 13.6f, 13.6f);
                            break;
                        case "parallel":    // a line turned to follow another
                            g.DrawLine(p, 1.5f, 13, 8.5f, 2); g.DrawLine(pb, 7.5f, 14, 14.5f, 3);
                            break;
                        case "subtract":    // a solid shape with a round opening
                            using (GraphicsPath sp = new GraphicsPath()) { sp.AddRectangle(new RectangleF(1.5f, 1.5f, 13, 13)); sp.AddEllipse(4.5f, 4.5f, 7, 7); g.FillPath(bb, sp); }
                            break;
                        case "nodeadd":
                        case "nodedel":     // a corner point, plus or minus
                            g.DrawLine(p, 1, 13, 6, 8); g.DrawLine(p, 6, 8, 15, 13);
                            g.FillRectangle(bb, 4, 6, 4.5f, 4.5f);
                            using (Pen np = new Pen(name == "nodeadd" ? green : red, 1.8f)) { g.DrawLine(np, 10, 4, 15, 4); if (name == "nodeadd") g.DrawLine(np, 12.5f, 1.5f, 12.5f, 6.5f); }
                            break;
                        case "spread":      // three markers, even gaps
                            g.FillEllipse(bb, 0.5f, 6, 4, 4); g.FillEllipse(bb, 6, 6, 4, 4); g.FillEllipse(bb, 11.5f, 6, 4, 4);
                            g.DrawLine(p, 2.5f, 13, 13.5f, 13);
                            break;
                        case "opacity":     // half solid, half clear
                            g.DrawEllipse(p, 1.5f, 1.5f, 13, 13); g.FillPie(bi, 1.5f, 1.5f, 13, 13, 90, 180);
                            break;
                        case "front":
                        case "back":        // the blue sheet in front of, or behind, two others
                            if (name == "back") g.FillRectangle(bb, 4, 4, 8, 8);
                            g.FillRectangle(Paper, 1, 1, 6, 6); g.DrawRectangle(p, 1, 1, 6, 6);
                            g.FillRectangle(Paper, 9, 9, 6, 6); g.DrawRectangle(p, 9, 9, 6, 6);
                            if (name == "front") g.FillRectangle(bb, 4, 4, 8, 8);
                            break;
                        case "forward":
                        case "backward":    // one step
                            if (name == "backward") g.FillRectangle(bb, 1.5f, 1.5f, 8.5f, 8.5f);
                            g.FillRectangle(Paper, 6, 6, 8.5f, 8.5f); g.DrawRectangle(p, 6, 6, 8.5f, 8.5f);
                            if (name == "forward") g.FillRectangle(bb, 1.5f, 1.5f, 8.5f, 8.5f);
                            break;
                        case "actual":
                            g.DrawRectangle(p, 1.5f, 2.5f, 13, 11);
                            using (Font f = new Font("Segoe UI", 7f, FontStyle.Bold, GraphicsUnit.Pixel))
                            using (StringFormat sf = new StringFormat())
                            {
                                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                                g.DrawString("1:1", f, bi, new RectangleF(0, 2, 16, 12), sf);
                            }
                            break;
                        case "rulers":     // L-shaped ruler pair
                            using (SolidBrush yb = new SolidBrush(Color.FromArgb(255, 225, 120)))
                            {
                                g.FillRectangle(yb, 1, 1, 14, 4); g.FillRectangle(yb, 1, 1, 4, 14);
                            }
                            g.DrawRectangle(p, 1, 1, 14, 4); g.DrawRectangle(p, 1, 1, 4, 14);
                            for (int i = 0; i < 3; i++) { g.DrawLine(p, 7 + i * 3, 1, 7 + i * 3, 3); g.DrawLine(p, 1, 7 + i * 3, 3, 7 + i * 3); }
                            using (Pen gp = new Pen(Color.FromArgb(0, 170, 255), 1f)) { gp.DashStyle = DashStyle.Dash; g.DrawLine(gp, 10, 6, 10, 15); }
                            break;
                        case "ruler":
                            {
                                GraphicsState st = g.Save();
                                g.TranslateTransform(8, 8); g.RotateTransform(-35);
                                using (SolidBrush yb = new SolidBrush(Color.FromArgb(255, 225, 120))) g.FillRectangle(yb, -8, -3, 16, 6);
                                using (Pen pp = new Pen(ink, 1f))
                                {
                                    g.DrawRectangle(pp, -8, -3, 16, 6);
                                    for (int i = 0; i < 5; i++) g.DrawLine(pp, -6 + i * 3, -3, -6 + i * 3, i % 2 == 0 ? 0.5f : -1);
                                }
                                g.Restore(st);
                                break;
                            }
                        case "protractor":
                            using (SolidBrush pf = new SolidBrush(Color.FromArgb(120, 0, 120, 215))) g.FillPie(pf, 1, 3, 14, 14, 180, 180);
                            g.DrawArc(pb, 1, 3, 14, 14, 180, 180);
                            g.DrawLine(pb, 1, 10, 15, 10);
                            using (Pen rp = new Pen(red, 1.5f)) { rp.StartCap = rp.EndCap = LineCap.Round; g.DrawLine(rp, 8, 10, 13, 3.5f); }
                            break;
                        case "region":      // dashed selection with a crosshair
                            using (Pen d = new Pen(ink, 1.2f)) { d.DashStyle = DashStyle.Dash; g.DrawRectangle(d, 1.5f, 2.5f, 13, 11); }
                            using (Pen rp = new Pen(red, 1.5f)) { g.DrawLine(rp, 8, 5, 8, 11); g.DrawLine(rp, 5, 8, 11, 8); }
                            break;
                        case "window":
                            g.FillRectangle(Paper, 1.5f, 2.5f, 13, 11);
                            g.FillRectangle(bb, 1.5f, 2.5f, 13, 3);
                            g.DrawRectangle(p, 1.5f, 2.5f, 13, 11);
                            break;
                        case "screen":
                        case "allscreens":
                            {
                                float w = name == "screen" ? 13 : 8;
                                g.FillRectangle(Paper, 1.5f, 2.5f, w, 9);
                                g.DrawRectangle(p, 1.5f, 2.5f, w, 9);
                                if (name == "allscreens") { g.FillRectangle(Paper, 8.5f, 4.5f, 6.5f, 7); g.DrawRectangle(p, 8.5f, 4.5f, 6.5f, 7); }
                                g.DrawLine(p, 5, 14, 11, 14);
                                g.DrawLine(p, 8, 11.5f, 8, 14);
                                break;
                            }
                        case "lastregion":
                            using (Pen d = new Pen(ink, 1.2f)) { d.DashStyle = DashStyle.Dash; g.DrawRectangle(d, 1.5f, 2.5f, 13, 11); }
                            using (Pen gp = new Pen(green, 1.6f)) { gp.StartCap = LineCap.Round; g.DrawArc(gp, 4.5f, 5, 7, 6, 200, 280); }
                            using (SolidBrush gb = new SolidBrush(green)) g.FillPolygon(gb, new PointF[] { new PointF(3, 6), new PointF(7, 5.5f), new PointF(5, 9) });
                            break;
                        case "timer":
                            g.FillEllipse(Paper, 2, 3, 12, 12); g.DrawEllipse(p, 2, 3, 12, 12);
                            g.DrawLine(p, 8, 9, 8, 5.5f); g.DrawLine(p, 8, 9, 10.5f, 10.5f);
                            g.DrawLine(p, 6.5f, 1, 9.5f, 1);
                            break;
                        case "clipboard":
                            using (SolidBrush cb = new SolidBrush(Color.FromArgb(205, 160, 100))) g.FillRectangle(cb, 2.5f, 2.5f, 11, 13);
                            g.FillRectangle(Brushes.White, 4.5f, 5, 7, 8.5f);
                            g.FillRectangle(bi, 5.5f, 1, 5, 3);
                            g.DrawLine(pb, 6, 8, 10, 8); g.DrawLine(pb, 6, 10.5f, 9, 10.5f);
                            break;
                        case "close":
                        case "exit":
                            if (name == "exit")
                            {
                                using (Pen rp = new Pen(red, 1.8f)) { rp.StartCap = rp.EndCap = LineCap.Round; g.DrawArc(rp, 2.5f, 3, 11, 11, -60, 300); g.DrawLine(rp, 8, 1.5f, 8, 7.5f); }
                            }
                            else
                                using (Pen rp = new Pen(red, 2f)) { rp.StartCap = rp.EndCap = LineCap.Round; g.DrawLine(rp, 4, 4, 12, 12); g.DrawLine(rp, 12, 4, 4, 12); }
                            break;
                        case "folder":
                        case "folderopen":
                            using (SolidBrush f = new SolidBrush(Color.FromArgb(250, 205, 90))) g.FillPolygon(f, new PointF[] { new PointF(1, 3), new PointF(6, 3), new PointF(7.5f, 4.5f), new PointF(15, 4.5f), new PointF(15, 13.5f), new PointF(1, 13.5f) });
                            if (name == "folderopen")
                                using (Pen gp = new Pen(green, 1.8f)) { gp.StartCap = gp.EndCap = LineCap.Round; g.DrawLine(gp, 6, 11, 11, 7); g.DrawLine(gp, 8, 7, 11, 7); g.DrawLine(gp, 11, 7, 11, 10); }
                            break;
                        case "edit":        // picture with a pencil (open in the SnapMeasure editor)
                            g.FillRectangle(Paper, 1.5f, 2.5f, 11, 10); g.DrawRectangle(p, 1.5f, 2.5f, 11, 10);
                            using (SolidBrush sk = new SolidBrush(Color.FromArgb(150, 205, 245))) g.FillRectangle(sk, 3, 4, 8, 4);
                            using (Pen yp = new Pen(amber, 2.6f)) g.DrawLine(yp, 7.5f, 13.5f, 14, 7);
                            g.FillPolygon(bi, new PointF[] { new PointF(5.5f, 15.5f), new PointF(6.2f, 12.6f), new PointF(8.4f, 14.8f) });
                            break;
                        case "paint":       // palette with colour dots
                            {
                                using (SolidBrush pb2 = new SolidBrush(Theme.Dark ? Color.FromArgb(205, 175, 130) : Color.FromArgb(225, 190, 140)))
                                    g.FillEllipse(pb2, 1, 2, 14, 12);
                                using (SolidBrush hole = new SolidBrush(Theme.Dark ? Theme.Elevated : Color.White)) g.FillEllipse(hole, 9, 9, 3.5f, 3.5f);
                                using (SolidBrush c1 = new SolidBrush(red)) g.FillEllipse(c1, 3, 6, 3, 3);
                                using (SolidBrush c2 = new SolidBrush(blue)) g.FillEllipse(c2, 5.5f, 3, 3, 3);
                                using (SolidBrush c3 = new SolidBrush(green)) g.FillEllipse(c3, 9.5f, 4, 3, 3);
                                using (SolidBrush c4 = new SolidBrush(amber)) g.FillEllipse(c4, 4, 10, 3, 3);
                                break;
                            }
                        case "print":       // printer with a sheet
                            g.FillRectangle(Paper, 4, 1.5f, 8, 5); g.DrawRectangle(p, 4, 1.5f, 8, 5);
                            g.FillRectangle(bi, 1.5f, 6, 13, 6);
                            g.FillRectangle(Paper, 4, 10, 8, 5); g.DrawRectangle(p, 4, 10, 8, 5);
                            using (SolidBrush gb = new SolidBrush(green)) g.FillRectangle(gb, 11.5f, 7.5f, 1.5f, 1.5f);
                            break;
                        case "extend":      // picture with arrows pointing outwards
                            g.FillRectangle(Paper, 5, 5, 6, 6); g.DrawRectangle(p, 5, 5, 6, 6);
                            using (Pen ap = new Pen(blue, 1.4f))
                            {
                                ap.StartCap = ap.EndCap = LineCap.Round;
                                g.DrawLine(ap, 8, 3.5f, 8, 0.8f); g.DrawLine(ap, 6.5f, 2.2f, 8, 0.8f); g.DrawLine(ap, 9.5f, 2.2f, 8, 0.8f);
                                g.DrawLine(ap, 8, 12.5f, 8, 15.2f); g.DrawLine(ap, 6.5f, 13.8f, 8, 15.2f); g.DrawLine(ap, 9.5f, 13.8f, 8, 15.2f);
                                g.DrawLine(ap, 3.5f, 8, 0.8f, 8); g.DrawLine(ap, 2.2f, 6.5f, 0.8f, 8); g.DrawLine(ap, 2.2f, 9.5f, 0.8f, 8);
                                g.DrawLine(ap, 12.5f, 8, 15.2f, 8); g.DrawLine(ap, 13.8f, 6.5f, 15.2f, 8); g.DrawLine(ap, 13.8f, 9.5f, 15.2f, 8);
                            }
                            break;
                        case "coffee":      // a cup of coffee with steam (Support SnapMeasure / Ko-fi)
                            {
                                Color cup = Theme.Dark ? Color.FromArgb(214, 150, 96) : Color.FromArgb(170, 102, 52);
                                using (SolidBrush cb = new SolidBrush(cup))
                                using (Pen hp = new Pen(cup, 1.6f))
                                {
                                    g.FillPolygon(cb, new PointF[] { new PointF(1.5f, 7), new PointF(12, 7), new PointF(11, 13.5f), new PointF(2.5f, 13.5f) });
                                    g.DrawArc(hp, 10f, 8f, 4.5f, 4f, -90, 180);
                                    g.FillRectangle(cb, 1f, 14.2f, 11.5f, 1.3f);
                                }
                                using (Pen sp = new Pen(Theme.Dark ? Color.FromArgb(170, 170, 176) : Color.FromArgb(130, 130, 136), 1.1f))
                                {
                                    sp.StartCap = sp.EndCap = LineCap.Round;
                                    g.DrawBezier(sp, 4.5f, 5.5f, 3.5f, 4f, 5.5f, 3f, 4.5f, 1f);
                                    g.DrawBezier(sp, 8.5f, 5.5f, 7.5f, 4f, 9.5f, 3f, 8.5f, 1f);
                                }
                                break;
                            }
                        case "help":
                            g.FillEllipse(bb, 1.5f, 1.5f, 13, 13);
                            using (Font f = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Pixel))
                            using (StringFormat sf = new StringFormat())
                            {
                                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                                g.DrawString("?", f, Brushes.White, new RectangleF(1.5f, 1.5f, 13, 13.5f), sf);
                            }
                            break;
                        case "blank":       // empty page with a pencil
                            g.FillRectangle(Paper, 2.5f, 1.5f, 10, 13); g.DrawRectangle(p, 2.5f, 1.5f, 10, 13);
                            using (Pen yp = new Pen(amber, 3f)) g.DrawLine(yp, 8, 12, 14, 5);
                            using (Pen tp = new Pen(ink, 1f)) g.DrawLine(tp, 6.5f, 14, 8, 12);
                            break;
                        case "settings":    // gear
                            {
                                using (SolidBrush gb = new SolidBrush(Color.FromArgb(95, 100, 110)))
                                {
                                    for (int i = 0; i < 8; i++)
                                    {
                                        GraphicsState st = g.Save();
                                        g.TranslateTransform(8, 8); g.RotateTransform(i * 45);
                                        g.FillRectangle(gb, -1.6f, -7.5f, 3.2f, 3.5f);
                                        g.Restore(st);
                                    }
                                    g.FillEllipse(gb, 2.5f, 2.5f, 11, 11);
                                }
                                g.FillEllipse(Brushes.White, 5.5f, 5.5f, 5, 5);
                                break;
                            }
                        case "panel":       // window with a right side panel
                            g.FillRectangle(Paper, 1.5f, 2.5f, 13, 11); g.DrawRectangle(p, 1.5f, 2.5f, 13, 11);
                            using (SolidBrush pb2 = new SolidBrush(Color.FromArgb(180, 0, 110, 210))) g.FillRectangle(pb2, 10, 3, 4, 10);
                            break;
                        case "alignt":      // lines at the top, middle or bottom of the box, as in Excel
                        case "alignm":
                        case "alignb":
                            {
                                float y0 = name == "alignt" ? 2f : name == "alignm" ? 5f : 8f;
                                float[] w = { 12, 8, 12 };
                                for (int i = 0; i < 3; i++) g.FillRectangle(bi, 8 - w[i] / 2f, y0 + i * 3.2f, w[i], 1.6f);
                                break;
                            }
                        case "alignl":
                        case "alignc":
                        case "alignr":
                            {
                                float[] w = { 12, 8, 12, 6 };
                                for (int i = 0; i < 4; i++)
                                {
                                    float x = name == "alignl" ? 2 : name == "alignr" ? 14 - w[i] : 8 - w[i] / 2f;
                                    g.FillRectangle(bi, x, 2.5f + i * 3.2f, w[i], 1.6f);
                                }
                                break;
                            }
                        case "ocr":         // text lines inside scan corners
                            using (Pen cp = new Pen(blue, 1.4f))
                            {
                                g.DrawLines(cp, new PointF[] { new PointF(1, 5), new PointF(1, 1), new PointF(5, 1) });
                                g.DrawLines(cp, new PointF[] { new PointF(11, 1), new PointF(15, 1), new PointF(15, 5) });
                                g.DrawLines(cp, new PointF[] { new PointF(15, 11), new PointF(15, 15), new PointF(11, 15) });
                                g.DrawLines(cp, new PointF[] { new PointF(5, 15), new PointF(1, 15), new PointF(1, 11) });
                            }
                            g.FillRectangle(bi, 4, 4.5f, 8, 1.6f); g.FillRectangle(bi, 4, 7.5f, 8, 1.6f); g.FillRectangle(bi, 4, 10.5f, 5, 1.6f);
                            break;
                        case "scroll":      // long page with a down arrow
                            g.FillRectangle(Paper, 2.5f, 0.5f, 8, 15); g.DrawRectangle(p, 2.5f, 0.5f, 8, 15);
                            using (Pen ap = new Pen(blue, 1.6f)) { ap.StartCap = ap.EndCap = LineCap.Round; g.DrawLine(ap, 13.5f, 3, 13.5f, 12); g.DrawLine(ap, 11.5f, 10, 13.5f, 12.5f); g.DrawLine(ap, 15.5f, 10, 13.5f, 12.5f); }
                            break;
                        case "textcap":     // capture frame with "T"
                            using (Pen d = new Pen(ink, 1.2f)) { d.DashStyle = DashStyle.Dash; g.DrawRectangle(d, 1.5f, 1.5f, 13, 13); }
                            using (Font f = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Pixel))
                            using (StringFormat sf = new StringFormat())
                            {
                                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                                g.DrawString("T", f, bb, new RectangleF(1.5f, 1.5f, 13, 13.5f), sf);
                            }
                            break;
                        case "scale":       // 1:50 ruler
                            using (SolidBrush f = new SolidBrush(Color.FromArgb(255, 225, 120))) g.FillRectangle(f, 1, 8, 14, 6);
                            g.DrawRectangle(p, 1, 8, 14, 6);
                            for (int i = 0; i < 5; i++) g.DrawLine(p, 3 + i * 2.6f, 8, 3 + i * 2.6f, i % 2 == 0 ? 11 : 10);
                            using (Font f = new Font("Segoe UI", 6.5f, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("1:50", f, bb, -0.5f, -0.5f);
                            break;
                    }
                }
            }
            return b;
        }

        /// <summary>The line ends offered in the lists, with AutoCAD's names (1.4: half arrows added; Architectural tick, Dot small and Dot small blank dropped). HeadMenu[i] = the HeadStyle number.
        /// The older ends that AutoCAD has no name for (Arrow filled, Arrow hollow, Tick, Diamond) still draw in old files,
        /// but are not offered any more.</summary>
        public static readonly int[] HeadMenu = { 10, 11, 12, 20, 2, 21, 14, 13, 6, 7, 17, 9, 18, 19, 0 };
        public static readonly string[] HeadNames =
        {
            "Closed filled", "Closed blank", "Closed", "Half closed", "Open", "Half open", "Open 30", "Oblique",
            "Dot", "Dot blank", "Box", "Box filled", "Datum triangle", "Datum triangle filled", "None"
        };
        /// <summary>Position of a HeadStyle number in the lists, or -1 for an older end that is no longer offered.</summary>
        public static int HeadIndex(int style) { return Array.IndexOf(HeadMenu, style); }

        /// <summary>A short line with the given end style, for menus. atEnd = the head is on the right.</summary>
        public static Bitmap HeadPreview(int style, bool atEnd, int size) { return HeadPreviewWide(style, atEnd, size, size); }

        public static Bitmap HeadPreviewWide(int style, bool atEnd, int w, int h)
        {
            Bitmap b = new Bitmap(Math.Max(4, w), Math.Max(4, h), PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float lw = Math.Max(1.2f, h / 12f);
                float pad = h * 0.32f, y = h / 2f;
                PointF a = new PointF(pad, y), e = new PointF(w - pad, y);
                PointF tip = atEnd ? e : a, other = atEnd ? a : e;
                float L = Geo.Dist(a, e);
                PointF u = new PointF((tip.X - other.X) / L, 0);
                float hl = h * 0.42f, hw = hl * 0.55f;
                float back = Renderer.HeadBack(style, lw, hl, hw);
                Color col = Theme.Dark ? Theme.Ink : Color.FromArgb(40, 40, 45);
                using (Pen p = new Pen(col, lw))
                {
                    p.StartCap = p.EndCap = LineCap.Flat;
                    g.DrawLine(p, other, new PointF(tip.X - u.X * back, tip.Y));
                }
                Renderer.DrawHead(g, tip, u, style, col, lw, hl, hw);
            }
            return b;
        }

        static PointF[] Star(float cx, float cy, float r, float ri)
        {
            PointF[] p = new PointF[8];
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4 - Math.PI / 2;
                float rr = i % 2 == 0 ? r : ri;
                p[i] = new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr);
            }
            return p;
        }
    }

    internal static class AppIcon
    {
        static readonly Dictionary<int, Icon> icons = new Dictionary<int, Icon>();      // kept: open windows use them

        /// <summary>The icon for the app's windows; on a festival day with its ornament.</summary>
        public static Icon Get() { return Make(32, Festivals.NowIcon); }

        /// <summary>The icon beside the clock. A festive one is drawn at its real size: shrunk by Windows, the ornament would blur.</summary>
        public static Icon Tray()
        {
            Ornament o = Festivals.NowIcon;
            return Make(o == Ornament.None ? 32 : SystemInformation.SmallIconSize.Width, o);
        }

        static Icon Make(int size, Ornament o)
        {
            Icon icon;
            int key = size * 100 + (int)o;
            if (!icons.TryGetValue(key, out icon))
                using (Bitmap b = Festive(size, o)) icons[key] = icon = Icon.FromHandle(b.GetHicon());
            return icon;
        }

        /// <summary>The logo with an ornament. (Render stays the plain logo: the exe's icon and the Store pictures are made with it.)</summary>
        public static Bitmap Festive(int size, Ornament o)
        {
            Bitmap b = Render(size);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(size / 64f, size / 64f);
                Festivals.Draw(g, o, size <= 32);
            }
            return b;
        }

        public static Bitmap Render(int size)
        {
            Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(size / 64f, size / 64f);
                // Logo: a capture frame (viewfinder corners) measured corner to corner with a dimension arrow
                bool small = size <= 24;

                // background squircle: soft top-to-bottom gradient and a faint inner edge
                using (GraphicsPath path = Squircle(2f, 60f, 28f))
                using (LinearGradientBrush br = new LinearGradientBrush(new PointF(0, 2), new PointF(0, 62),
                                                    Color.FromArgb(0x3A, 0x3A, 0x38), Color.FromArgb(0x22, 0x22, 0x20)))
                    g.FillPath(br, path);
                if (!small)
                    using (GraphicsPath inner = Squircle(3f, 58f, 26f))
                    using (Pen edge = new Pen(Color.FromArgb(22, 255, 255, 255), 1.2f))
                        g.DrawPath(edge, inner);

                // viewfinder corner brackets framing the capture area (12,12)–(52,52)
                const float a0 = 12f, a1 = 52f, arm = 10f;
                using (Pen w = new Pen(Color.White, small ? 4.5f : 3.2f))
                {
                    w.StartCap = w.EndCap = LineCap.Round;
                    w.LineJoin = LineJoin.Round;
                    g.DrawLines(w, new PointF[] { new PointF(a0, a0 + arm), new PointF(a0, a0), new PointF(a0 + arm, a0) });
                    g.DrawLines(w, new PointF[] { new PointF(a1 - arm, a0), new PointF(a1, a0), new PointF(a1, a0 + arm) });
                    g.DrawLines(w, new PointF[] { new PointF(a1, a1 - arm), new PointF(a1, a1), new PointF(a1 - arm, a1) });
                    g.DrawLines(w, new PointF[] { new PointF(a0 + arm, a1), new PointF(a0, a1), new PointF(a0, a1 - arm) });
                }

                // amber double-headed dimension arrow, bottom-left (18,46) to top-right (46,18)
                Color y = Color.FromArgb(0xFA, 0xC7, 0x75);
                PointF p0 = new PointF(18, 46), p1 = new PointF(46, 18);
                float len = (float)Math.Sqrt(28 * 28 * 2);
                PointF u = new PointF((p1.X - p0.X) / len, (p1.Y - p0.Y) / len);   // along the arrow
                PointF n = new PointF(-u.Y, u.X);                                    // across it (towards bottom-right)
                float headL = small ? 10f : 8.5f, headW = small ? 6f : 4.6f;
                PointF b0 = new PointF(p0.X + u.X * headL, p0.Y + u.Y * headL);      // where each head meets the shaft
                PointF b1 = new PointF(p1.X - u.X * headL, p1.Y - u.Y * headL);
                using (Pen shaft = new Pen(y, small ? 5f : 3.2f))
                {
                    shaft.StartCap = shaft.EndCap = LineCap.Flat;
                    g.DrawLine(shaft, new PointF(b0.X - u.X, b0.Y - u.Y), new PointF(b1.X + u.X, b1.Y + u.Y));
                }
                using (SolidBrush yb = new SolidBrush(y))
                {
                    g.FillPolygon(yb, new PointF[] { p0, new PointF(b0.X + n.X * headW, b0.Y + n.Y * headW), new PointF(b0.X - n.X * headW, b0.Y - n.Y * headW) });
                    g.FillPolygon(yb, new PointF[] { p1, new PointF(b1.X + n.X * headW, b1.Y + n.Y * headW), new PointF(b1.X - n.X * headW, b1.Y - n.Y * headW) });
                }
                if (size >= 40)
                {
                    // ruler ticks along the shaft so it reads as measuring, not resizing
                    // (from 40 px up: at 32 px they fall between pixels and look like jagged edges)
                    using (Pen tick = new Pen(y, 1.6f))
                    {
                        tick.StartCap = tick.EndCap = LineCap.Round;
                        float[] at = { 0.1f, 0.3f, 0.5f, 0.7f, 0.9f };
                        for (int i = 0; i < at.Length; i++)
                        {
                            PointF c = new PointF(b0.X + (b1.X - b0.X) * at[i], b0.Y + (b1.Y - b0.Y) * at[i]);
                            float tl = i == 2 ? 5.5f : 3.8f;          // longer tick in the middle
                            g.DrawLine(tick, c, new PointF(c.X + n.X * tl, c.Y + n.Y * tl));
                        }
                    }
                }
            }
            return b;
        }

        /// <summary>Rounded square from (o,o) with side 'side' and corner diameter 'd' (64 × 64 logo grid).</summary>
        internal static GraphicsPath Squircle(float o, float side, float d)
        {
            GraphicsPath p = new GraphicsPath();
            float e = o + side;
            p.AddArc(o, o, d, d, 180, 90); p.AddArc(e - d, o, d, d, 270, 90);
            p.AddArc(e - d, e - d, d, d, 0, 90); p.AddArc(o, e - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Write a multi-resolution .ico (PNG-compressed entries) for embedding in the exe.</summary>
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            List<byte[]> pngs = new List<byte[]>();
            foreach (int s in sizes)
                using (Bitmap b = Render(s))
                using (MemoryStream ms = new MemoryStream())
                {
                    b.Save(ms, ImageFormat.Png);
                    pngs.Add(ms.ToArray());
                }
            using (BinaryWriter w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length);
                    w.Write(offset);
                    offset += pngs[i].Length;
                }
                foreach (byte[] p in pngs) w.Write(p);
            }
        }
    }
}
