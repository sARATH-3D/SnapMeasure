#if SELFTEST
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml;

namespace SnapMeasure
{

    /// <summary>Headless check: builds a known drawing, measures it, renders, round-trips the project file.</summary>
    internal static class SelfTest
    {
        static Shape Mk(Canvas cv, Tool t, params float[] xy)
        {
            Shape s = cv.Styles[t].Clone();
            s.Pts.Clear();
            for (int i = 0; i + 1 < xy.Length; i += 2) s.Pts.Add(new PointF(xy[i], xy[i + 1]));
            cv.Shapes.Add(s);
            return s;
        }

        public static StringBuilder log = new StringBuilder();

        /// <summary>Checks for the 1.2 features: coordinates, line styles, cloud callouts, highlight shapes / pixelate,
        /// text boxes and frames, open / closed perimeter, freehand arrows, saving captures without the editor.</summary>
        /// <summary>1.4.2: fill is bounded by annotations only, with few corners; texts and measurements apart in Find.</summary>
        static void V143Saving(Action<string, string, string> check, string dir)
        {
            // 1: control characters never stop a save
            string word = "one\vtwo" + (char)1 + " 😀";
            check("Control characters cleaned", ProjectFile.CleanText(word), "one\ntwo 😀");
            string pj = Path.Combine(dir, "selftest-143.snapm");
            Shape tx = new Shape(); tx.Kind = ShapeKind.Text; tx.Text = word; tx.FontSize = 16; tx.Pts.Add(new PointF(5, 5));
            ScaleInfo sl = new ScaleInfo(); sl.NumberLabel = "a\vb";
            using (Bitmap img = Canvas.BlankImage(60, 40, Color.White)) ProjectFile.Save(pj, img, new List<Shape> { tx }, sl);
            List<Shape> got = new List<Shape>(); ProjectExtras gx;
            using (ProjectFile.Load(pj, got, new ScaleInfo(), out gx)) { }
            check("Project with a Word line break saves", got.Count + "|" + got[0].Text + "|" + gx.Skipped, "1|one\ntwo 😀|0");

            // 2: a shape that can't be read is counted, and Ctrl+S may not write over the file
            File.WriteAllText(pj, File.ReadAllText(pj).Replace("kind=\"Text\"", "kind=\"FromTheFuture\""));
            using (EditorForm f = (EditorForm)EditorForm.FromProject(pj))
                check("Unreadable shape is noticed", f.Lost + "|" + (f.ProjectPath == null), "1|True");

            // 1.6: Ctrl+S after a change of format: somebody else's picture stays, this editor's own is written over
            {
                string qd = Path.Combine(dir, "quick");
                if (Directory.Exists(qd)) Directory.Delete(qd, true);
                Directory.CreateDirectory(qd);
                string[] keys = { "SaveFolder", "FilePattern", "ImageFormat", "SaveProjectToo", "AskName" };
                string[] was = Array.ConvertAll(keys, k => Settings.Get(k, k == "SaveProjectToo" ? "1" : ""));
                Settings.Set("SaveFolder", qd); Settings.Set("FilePattern", "plan"); Settings.Set("ImageFormat", "png"); Settings.Set("SaveProjectToo", "0"); Settings.Set("AskName", "0");
                File.WriteAllText(Path.Combine(qd, "plan.jpg"), "old");
                using (EditorForm f = new EditorForm(Canvas.BlankImage(60, 40, Color.White), "t"))
                    foreach (string format in new string[] { "png", "png", "bmp", "png", "jpg", "jpg" }) { Settings.Set("ImageFormat", format); f.QuickSave(); }
                string[] files = Array.ConvertAll(Directory.GetFiles(qd), Path.GetFileName);
                Array.Sort(files, StringComparer.Ordinal);
                check("Ctrl+S in another format keeps a picture it did not save", string.Join(",", files) + "|" + (new FileInfo(Path.Combine(qd, "plan.jpg")).Length == 3), "plan (2).jpg,plan.bmp,plan.jpg,plan.png|True");
                // the folder typed another way: still one file, not a new copy each time
                Settings.Set("ImageFormat", "png");
                string typed = "";
                foreach (string folder in new string[] { qd + "\\", qd.Replace('\\', '/') })
                {
                    foreach (string old in Directory.GetFiles(qd)) File.Delete(old);
                    Settings.Set("SaveFolder", folder);
                    using (EditorForm f = new EditorForm(Canvas.BlankImage(60, 40, Color.White), "t")) { f.QuickSave(); f.QuickSave(); }
                    typed += string.Join(",", Array.ConvertAll(Directory.GetFiles(qd), Path.GetFileName)) + "|";
                }
                check("Ctrl+S twice writes one file, however the folder is typed", typed, "plan.png|plan.png|");
                string counter = Settings.Get("FileCounter", "0");
                Settings.Set("FileCounter", "0"); Settings.Set("FilePattern", "shot ${n}");
                foreach (string old in Directory.GetFiles(qd)) File.Delete(old);
                for (int i = 0; i < 2; i++)
                    using (EditorForm f = new EditorForm(Canvas.BlankImage(60, 40, Color.White), "t")) { f.QuickSave(); f.QuickSave(); f.QuickSave(); }
                string[] shots = Array.ConvertAll(Directory.GetFiles(qd), Path.GetFileName);
                Array.Sort(shots, StringComparer.Ordinal);
                check("Saving a drawing again uses no new number", string.Join(",", shots), "shot 001.png,shot 002.png");
                Settings.Set("FileCounter", counter);
                for (int i = 0; i < keys.Length; i++) Settings.Set(keys[i], was[i]);
            }

            // 1.6: a Paint copy the user saved into is not cleaned up; a very tall picture fits the largest page Adobe Reader shows
            {
                DateTime made = new DateTime(2026, 12, 1, 9, 30, 0);
                string copy = "Paint-20261201-093000-000Z.png", older = "Paint-20261201-093000-000.png";      // older: 1.5, local time
                check("Paint copies: only old, untouched ones are cleaned up", App.PaintCopyDone(copy, made.AddSeconds(1), made.AddDays(3)) + "|" +
                    App.PaintCopyDone(copy, made.AddMinutes(5), made.AddDays(3)) + "|" + App.PaintCopyDone(copy, made.AddSeconds(1), made.AddDays(1)) + "|" +
                    App.PaintCopyDone("Paint-mine.png", made, made.AddDays(3)) + "|" +
                    App.PaintCopyDone(older, made.ToUniversalTime().AddSeconds(1), made.AddDays(4)), "True|False|False|False|True");
                string pages = "", tallPdf = Path.Combine(dir, "tall.pdf");
                foreach (int high in new int[] { 400, 30000 })
                {
                    using (Bitmap t = new Bitmap(200, high)) Output.SavePdf(t, tallPdf, 80);
                    pages += System.Text.RegularExpressions.Regex.Match(File.ReadAllText(tallPdf), @"MediaBox \[[^\]]*\]").Value + "|";
                }
                check("PDF: a page is never over 14400 units", pages, "MediaBox [0 0 150 300]|MediaBox [0 0 96 14400]|");
            }

            // 1.6: SnapMeasure running as administrator: its lock refuses us, which means "already running", not an error
            {
                var only = new System.Security.AccessControl.MutexSecurity();
                only.AddAccessRule(new System.Security.AccessControl.MutexAccessRule(new System.Security.Principal.SecurityIdentifier("S-1-5-18"),
                    System.Security.AccessControl.MutexRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
                string name = "SnapMeasure.SelfTest." + Guid.NewGuid().ToString("N");
                bool made, first, free;
                using (Mutex admin = new Mutex(true, name, out made, only))
                using (Mutex m = Program.OnlyOne(name, out first))
                using (Program.OnlyOne(name + "b", out free))
                    check("An administrator's SnapMeasure counts as already running", (m == null) + "|" + first + "|" + free, "True|False|True");
            }

            // 4: crop or rotate alone is unsaved work; a fresh capture is not
            using (EditorForm f = new EditorForm(Canvas.BlankImage(60, 40, Color.White), "t"))
            {
                bool fresh = f.UnsavedWork;
                f.CanvasControl.ImageOp("rotcw");
                check("Rotate alone asks before closing", fresh + "|" + f.UnsavedWork, "False|True");
            }

            // hiding and undoing it is a view change: nothing to save; undoing a real change after it still is.
            // Closed: a two-point or there-and-back line stays open (closed, it would be lost from the file)
            using (EditorForm f = new EditorForm(Canvas.BlankImage(300, 200, Color.White), "t"))
            {
                Canvas hc = f.CanvasControl;
                Mk(hc, Tool.PolyDraw, 20, 20, 90, 20); Mk(hc, Tool.PolyDraw, 20, 50, 90, 50, 20, 50); Mk(hc, Tool.PolyDraw, 20, 80, 90, 80, 90, 120);
                hc.HideAll(); hc.Undo(); hc.Redo(); hc.Undo();
                string saved16 = f.UnsavedWork + ",";
                hc.SelectAll(); hc.Nudge(5, 0); hc.HideAll(); hc.Undo();
                saved16 += f.UnsavedWork;
                check("Undoing a hide leaves nothing to save", saved16, "False,True");
                hc.SelectAll(); hc.CloseShapes();
                string open16 = ""; foreach (Shape x in hc.Shapes) open16 += x.IsOpenPath + ",";
                hc.Undo(); hc.SelectAll();
                CheckBox tick = (CheckBox)typeof(EditorForm).GetField("cClosed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(f);
                tick.Checked = !tick.Checked; if (!tick.Checked) tick.Checked = true;
                foreach (Shape x in hc.Shapes) open16 += x.IsOpenPath + ",";
                check("Only a line round an area can be closed", open16, "True,True,False,True,True,False,");
                hc.Sel.Clear(); hc.Sel.Add(hc.Shapes[0]); hc.Styles[Tool.PolyDraw].Mode = 1; tick.Checked = false;
                hc.Styles[Tool.PolyDraw].Mode = 1; int steps16 = hc.UndoCount;
                tick.Checked = true;
                check("Closed on a flat line changes nothing", tick.Checked + "," + hc.Shapes[0].IsOpenPath + "," + hc.Styles[Tool.PolyDraw].Mode + "," + (hc.UndoCount - steps16), "False,True,1,0");
            }

            // an area with very many openings comes back from its file
            {
                Shape sieve = new Shape { Kind = ShapeKind.Area, Pts = new List<PointF> { new PointF(0, 0), new PointF(900, 0), new PointF(900, 900), new PointF(0, 900) }, Holes = new List<List<PointF>>() };
                for (int i = 0; i < 1500; i++) { float hx = 5 + i % 50 * 17, hy = 5 + i / 50 * 17; sieve.Holes.Add(new List<PointF> { new PointF(hx, hy), new PointF(hx + 9, hy), new PointF(hx + 9, hy + 9) }); }
                List<Shape> read = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new[] { sieve }));
                check("1500 openings are read back", read.Count + "," + (read.Count > 0 && read[0].Holes != null ? read[0].Holes.Count : 0), "1,1500");
            }

            // marker start from a damaged file is limited; 0 stays 0
            string pm = Path.Combine(dir, "selftest-marker.snapm");
            string got2 = "";
            foreach (int start in new int[] { 2147483647, 0 })
            {
                ScaleInfo ms = new ScaleInfo(); ms.MarkerStart = start;
                using (Bitmap img = Canvas.BlankImage(10, 10, Color.White)) ProjectFile.Save(pm, img, new List<Shape>(), ms);
                ScaleInfo back = new ScaleInfo();
                using (ProjectFile.Load(pm, new List<Shape>(), back)) { }
                got2 += back.MarkerStart + "|";
            }
            check("Marker start from a file is limited", got2, "999999|0|");

            // 5: old undo pictures are dropped by size, the newest 3 steps stay
            using (Canvas cv = new Canvas())
            {
                cv.Image = Canvas.BlankImage(100, 100, Color.White);
                cv.UndoByteLimit = 100 * 100 * 4 * 4;
                for (int i = 0; i < 10; i++) cv.ImageOp("invert");
                check("Undo limited by memory", (cv.UndoCount >= 3 && cv.UndoCount <= 5) + "|" + cv.CanUndo, "True|True");
            }

            // 6: when copying over the old file fails, the new version is kept
            string held = Path.Combine(dir, "selftest-held.txt"), said = "";
            File.WriteAllText(held, "old");
            foreach (string left in Directory.GetFiles(dir, "selftest-held.txt*.saving")) File.Delete(left);
            using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try { Output.WriteSafely(held, p => File.WriteAllText(p, "new")); }
                catch (IOException ex) { said = ex.Message; }
                try { Output.WriteSafely(held, p => { throw new IOException("disk full"); }); }     // the retry fails too
                catch (IOException) { }
            }
            string[] kept = Directory.GetFiles(dir, "selftest-held.txt*.saving");
            check("Temporary save name is the short one", (kept.Length == 1 ? Path.GetFileName(kept[0]) : "-"), "selftest-held.txt.saving");
            check("Failed swap keeps the new version", said.Contains(".saving") + "|" + File.ReadAllText(held) + "|" + kept.Length + "|" + (kept.Length == 1 ? File.ReadAllText(kept[0]) : "-"), "True|old|1|new");
            foreach (string left in kept) File.Delete(left);

            // Save as to another project moves Ctrl+S there
            string pa = Path.Combine(dir, "selftest-a.snapm"), pb = Path.Combine(dir, "selftest-b.snapm");
            using (Bitmap img = Canvas.BlankImage(60, 40, Color.White)) ProjectFile.Save(pa, img, new List<Shape>(), new ScaleInfo());
            string before = File.ReadAllText(pa);
            using (EditorForm f = (EditorForm)EditorForm.FromProject(pa))
            {
                int type = f.SaveAsType;
                f.SaveAsTo(pb);
                f.CanvasControl.ImageOp("rotcw");
                f.QuickSave();
                List<Shape> none = new List<Shape>();
                using (Bitmap bi = ProjectFile.Load(pb, none, new ScaleInfo()))
                    check("Ctrl+S after Save as writes the new project", (File.ReadAllText(pa) == before) + "|" + bi.Width + "x" + bi.Height + "|" + (type == Output.Formats.Length + 1), "True|40x60|True");
            }
            // the same project in two windows: the second one notices the first one's save
            using (EditorForm f = (EditorForm)EditorForm.FromProject(pa))
            using (EditorForm g = (EditorForm)EditorForm.FromProject(pa))
            {
                string seen = f.ChangedOnDisk(pa) + "|";
                Thread.Sleep(30);
                f.QuickSave();
                check("A project saved by another window is noticed", seen + f.ChangedOnDisk(pa) + "|" + g.ChangedOnDisk(pa), "False|False|True");
            }
            using (EditorForm f = new EditorForm(Canvas.BlankImage(60, 40, Color.White), "t"))
            {
                f.SaveAsTo(Path.Combine(dir, "selftest-pic.png"));
                check("Save as picture keeps no project target", (f.ProjectPath == null) + "|" + (f.SaveAsType <= Output.Formats.Length), "True|True");
            }

            // 21: a screen-scaling message the dialog already fits leaves its size alone
            using (DpiDialog d = new DpiDialog(1f))
            {
                d.ClientSize = new Size(400, 112);
                IntPtr h = d.Handle;
                Size was = d.Size;
                Action<int> change = dpi =>
                {
                    Native.RECT r = new Native.RECT { Left = 0, Top = 0, Right = was.Width * 2, Bottom = was.Height * 2 };
                    IntPtr p = System.Runtime.InteropServices.Marshal.AllocHGlobal(System.Runtime.InteropServices.Marshal.SizeOf(r));
                    try { System.Runtime.InteropServices.Marshal.StructureToPtr(r, p, false); Native.SendMessage(h, Native.WM_DPICHANGED, (IntPtr)(dpi | dpi << 16), p); }
                    finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(p); }
                };
                change(96);
                bool same = d.Size == was;
                change(192);
                check("Dialog size follows its contents", same + "|" + (d.Size.Width == was.Width * 2), "True|True");
                Label text = new Label { AutoSize = true, MaximumSize = new Size(300, 0) };
                TabControl box = new TabControl(); box.TabPages.Add("x"); box.TabPages[0].Controls.Add(text); d.Controls.Add(box);
                string wide = "";
                foreach (int dpi in new int[] { 96, 192, 96, 144 }) { change(dpi); wide += text.MaximumSize.Width + " "; }
                check("A text keeps its width limit when the window goes to another screen and back", wide, "150 300 150 225 ");
            }
        }

        /// <summary>The second round of review fixes.</summary>
        static void V143Review(Action<string, string, string> check, string dir)
        {
            // letter start beyond Z survives Remember styles
            StylePrefs.TestPath = Path.Combine(dir, "selftest-styles-letters.txt");
            try
            {
                using (Canvas a = new Canvas())
                using (Canvas b = new Canvas())
                {
                    a.Scale.LetterStart = 40; StylePrefs.Save(a); StylePrefs.Apply(b);
                    check("Letter start beyond Z is remembered", b.Scale.LetterStart.ToString(), "40");
                }
            }
            finally { StylePrefs.Reset(); StylePrefs.TestPath = null; }

            // a damaged project: Save as decides where Ctrl+S goes; a picture export is not a project save
            string pd = Path.Combine(dir, "selftest-dmg.snapm"), pn = Path.Combine(dir, "selftest-dmg-new.snapm");
            Shape t = new Shape(); t.Kind = ShapeKind.Text; t.Text = "x"; t.FontSize = 16; t.Pts.Add(new PointF(5, 5));
            using (Bitmap img = Canvas.BlankImage(60, 40, Color.White)) ProjectFile.Save(pd, img, new List<Shape> { t }, new ScaleInfo());
            File.WriteAllText(pd, File.ReadAllText(pd).Replace("kind=\"Text\"", "kind=\"FromTheFuture\""));
            using (EditorForm f = (EditorForm)EditorForm.FromProject(pd))
            {
                f.SaveAsTo(pn);
                check("Save as ends the damaged-project state", f.Lost + "|" + (f.ProjectPath == Path.GetFullPath(pn)), "0|True");
                f.CanvasControl.ImageOp("rotcw");
                f.SaveAsTo(Path.Combine(dir, "selftest-dmg.png"));
                bool afterPicture = f.UnsavedWork;
                f.SaveAsTo(pn);
                check("A picture export leaves the project unsaved", afterPicture + "|" + f.UnsavedWork, "True|False");
            }

            // Excel: words are never a formula, numbers stay numbers
            Shape note = new Shape(); note.Kind = ShapeKind.Note; note.Text = "=1+1"; note.Pts.Add(new PointF(1, 1)); note.Pts.Add(new PointF(50, 30));
            string xl = Measure.ExcelText(new List<Shape> { note }, new ScaleInfo());
            check("A label starting with = is not a formula", xl.Contains("\t =1+1\t") + "|" + xl.Contains("\t=1+1"), "True|False");

            // a focus effect that cannot be drawn stops an export, not the editor
            using (Canvas cv = new Canvas())
            {
                Shape px = cv.Styles[Tool.Highlight].Clone(); px.Mode = (int)HighlightMode.Pixelate; px.Pts.Clear(); px.Pts.Add(new PointF(2, 2)); px.Pts.Add(new PointF(30, 30));
                // a locked picture still tells its size but cannot be drawn from
                Bitmap held = new Bitmap(40, 40);
                System.Drawing.Imaging.BitmapData bits = held.LockBits(new Rectangle(0, 0, 40, 40), System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                string res = "";
                using (Bitmap o = new Bitmap(40, 40))
                using (Graphics g = Graphics.FromImage(o))
                    foreach (bool export in new[] { false, true })
                    {
                        try { Renderer.DrawAll(g, new List<Shape> { px }, held, cv.Scale, null, export); res += "drawn|"; }
                        catch (InvalidOperationException) { res += "stopped|"; }
                        catch (Exception ex) { res += ex.GetType().Name + "|"; }
                    }
                held.UnlockBits(bits); Renderer.ReleaseCache(held); held.Dispose();
                check("A failed pixelate stops the export", res, "drawn|stopped|");
            }

            // pasted pictures too far apart for one working copy: refused only when an effect reaches one
            using (Canvas cv = new Canvas())
            using (Bitmap shot = Canvas.BlankImage(40, 40, Color.White))
            using (Bitmap pasted = Canvas.BlankImage(10, 10, Color.Red))
            using (Bitmap o = new Bitmap(40, 40))
            using (Graphics g = Graphics.FromImage(o))
            {
                List<Shape> far = new List<Shape>();
                foreach (float at in new float[] { 0, 11000 })
                {
                    Shape p = new Shape(); p.Kind = ShapeKind.Image; p.Img = pasted; p.Pts.Add(new PointF(at, at)); p.Pts.Add(new PointF(at + 10, at + 10));
                    far.Add(p);
                }
                Shape px = cv.Styles[Tool.Highlight].Clone(); px.Mode = (int)HighlightMode.Pixelate; far.Add(px);
                string res = "";
                foreach (float at in new float[] { 2, 100 })
                {
                    px.Pts.Clear(); px.Pts.Add(new PointF(at, at)); px.Pts.Add(new PointF(at + 6, at + 6));
                    try { Renderer.DrawAll(g, far, shot, cv.Scale, null, true); res += "drawn|"; }
                    catch (InvalidOperationException) { res += "stopped|"; }
                }
                check("Far-apart pictures stop only an effect that reaches them", res, "stopped|drawn|");

                // the project still saves; its Explorer preview is grey, not the clean picture
                px.Pts.Clear(); px.Pts.Add(new PointF(2, 2)); px.Pts.Add(new PointF(8, 8));
                string pg = Path.Combine(dir, "selftest-grey.snapm");
                ProjectFile.Save(pg, shot, far, new ScaleInfo());
                using (FileStream fs = File.OpenRead(pg))
                using (Bitmap pv = ProjectFile.ReadPreview(fs))
                    check("A refused preview is grey, not the clean picture", pv.Width + "|" + (pv.GetPixel(32, 32).R < 220), "64|True");
            }

            // maximize centres the picture; hidden rulers hide the guides
            using (EditorForm f = new EditorForm(Canvas.BlankImage(300, 200, Color.White), "t"))
            {
                Canvas cv = f.CanvasControl;
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(0, 0);
                f.Size = new Size(900, 600);
                f.Show();
                Application.DoEvents();
                cv.ShowRulers = true;
                cv.Fit();
                f.WindowState = FormWindowState.Maximized;
                Application.DoEvents();
                PointF mid = cv.ToScr(new PointF(150, 100));
                float rs = cv.RulerSize;
                check("Maximize centres the picture", (Math.Abs(mid.X - (rs + (cv.Width - rs) / 2f)) < 2) + "|" + (Math.Abs(mid.Y - (rs + (cv.Height - rs) / 2f)) < 2), "True|True");

                cv.DropGuide(2, -1, 150, false);
                string seen = "";
                foreach (bool rulers in new[] { true, false })
                {
                    cv.ShowRulers = rulers;
                    cv.Fit();
                    Application.DoEvents();
                    PointF at = cv.ToScr(new PointF(150, 100));
                    using (Bitmap shot = new Bitmap(cv.Width, cv.Height))
                    {
                        cv.DrawToBitmap(shot, new Rectangle(0, 0, cv.Width, cv.Height));
                        bool found = false;
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            Color c = shot.GetPixel((int)at.X + dx, (int)at.Y);
                            if (c.R > 180 && c.G < 120 && c.B > 120) found = true;
                        }
                        seen += found + "|";
                    }
                }
                check("Hiding the rulers hides the guides", seen + cv.VGuides.Count, "True|False|1");
            }

            // guide positions from a file are limited
            string pgl = Path.Combine(dir, "selftest-guides.snapm");
            ProjectExtras wide = new ProjectExtras();
            wide.HGuides.AddRange(new float[] { float.PositiveInfinity, 1e30f, float.NaN, 10f });
            using (Bitmap img = Canvas.BlankImage(20, 20, Color.White)) ProjectFile.Save(pgl, img, new List<Shape>(), new ScaleInfo(), wide);
            ProjectExtras back;
            using (ProjectFile.Load(pgl, new List<Shape>(), new ScaleInfo(), out back)) { }
            check("Huge guide positions are dropped", back.HGuides.Count + "|" + back.HGuides[0], "1|10");

            // Start with Windows stays with a copy that still exists
            string other = Path.Combine(dir, "SnapMeasure-other.exe"), gone = Path.Combine(dir, "SnapMeasure-gone.exe"), me = Path.Combine(dir, "SnapMeasure.exe");
            File.WriteAllText(other, "x");
            string moved = "";
            foreach (string at in new[] { other, gone, me }) moved += Startup.ShouldRepoint("\"" + at + "\" --startup", me) + "|";
            check("Startup entry moves only from a missing copy", moved, "False|True|True|");
            check("Paint is started by its full path", Path.IsPathRooted(App.PaintPath) + "|" + Path.GetFileName(App.PaintPath), "True|mspaint.exe");

            // guides: undo, redo, unsaved work
            using (EditorForm f = new EditorForm(Canvas.BlankImage(60, 40, Color.White), "t"))
            {
                Canvas cv = f.CanvasControl;
                cv.DropGuide(1, -1, 10, false);
                bool unsaved = f.UnsavedWork;
                cv.DropGuide(1, 0, 20, false);
                cv.DropGuide(1, 0, 20, false);      // not moved: no step
                cv.ClearGuides();
                string steps = cv.HGuides.Count.ToString();
                cv.Undo(); steps += "," + cv.HGuides[0];
                cv.Undo(); steps += "," + cv.HGuides[0];
                cv.Undo(); steps += "," + cv.HGuides.Count;
                cv.Redo(); steps += "," + cv.HGuides[0];
                check("Guides can be undone", unsaved + "|" + steps, "True|0,20,10,0,10");
            }
        }

        /// <summary>From the 1.6 hand test: the PDF page window opens in the middle of the screen, and the side panel gives the keyboard back.</summary>
        /// <summary>1.6 audit: a focus covers the same part of the picture after rotate, mirror and border; Redo and quick style changes.</summary>
        static void V16Focus(Action<string, string, string> check)
        {
            Func<Shape, PointF, bool> covers = (s, p) => { using (GraphicsPath gp = Renderer.HighlightPath(s)) return gp.IsVisible(p); };
            string wrong = "";
            foreach (HighlightForm form in new[] { HighlightForm.Rectangle, HighlightForm.Ellipse, HighlightForm.Triangle, HighlightForm.Diamond, HighlightForm.Perimeter })
                foreach (string op in new[] { "rotcw", "rotccw", "fliph", "flipv", "border" })
                    using (Canvas cv = new Canvas())
                    {
                        cv.Image = Canvas.BlankImage(300, 200, Color.White);
                        Shape s = new Shape { Kind = ShapeKind.Highlight, Mode = (int)HighlightMode.Blur, Form = (int)form, Strength = 2, Angle = form == HighlightForm.Perimeter ? 0 : 25 };
                        s.Pts.AddRange(form == HighlightForm.Perimeter ? new[] { new PointF(40, 40), new PointF(180, 60), new PointF(90, 140) } : new[] { new PointF(40, 40), new PointF(180, 140) });
                        s.Holes = new List<List<PointF>> { new List<PointF> { new PointF(85, 80), new PointF(110, 80), new PointF(110, 105) } };
                        cv.Shapes.Add(s);
                        cv.ImageOp(op);
                        int off = 0;
                        for (float y = 2.3f; y < 200; y += 5)
                            for (float x = 2.3f; x < 300; x += 5)
                            {
                                PointF to = op == "rotcw" ? new PointF(200 - y, x) : op == "rotccw" ? new PointF(y, 300 - x) : op == "fliph" ? new PointF(300 - x, y) : op == "flipv" ? new PointF(x, 200 - y) : new PointF(x + 4, y + 4);
                                if (covers(s, new PointF(x, y)) != covers(cv.Shapes[0], to)) off++;
                            }
                        if (off > 6) wrong += form + " " + op + " " + off + "; ";       // a few points lie on the edge itself
                    }
            check("A blur with an opening covers the same part after rotate, mirror and border", wrong, "");
            // turning only the focus (Align, green knob), from an angle it already has: its openings turn along
            Shape was = new Shape { Kind = ShapeKind.Highlight, Mode = (int)HighlightMode.Blur, Angle = 20 };
            was.Pts.AddRange(new[] { new PointF(40, 40), new PointF(180, 140) });
            was.Holes = new List<List<PointF>> { new List<PointF> { new PointF(85, 80), new PointF(110, 80), new PointF(110, 105) } };
            PointF mid = ShapeOps.Center(was), pivot = new PointF(40, 40);
            Shape knob = was.Clone(), aligned = was.Clone();
            ShapeOps.DragHandle(knob, was, new Handle(PointF.Empty, HKind.Rotate, 0), new PointF(mid.X + 100, mid.Y), false);
            Canvas.Turn(aligned, pivot, 30);
            Func<Shape, PointF, float, bool> along = (s, at, deg) => { for (int i = 0; i < 3; i++) if (Geo.Dist(s.Holes[0][i], Geo.Rot(was.Holes[0][i], at, deg)) > 0.01f) return false; return true; };
            check("Openings turn with a focus (knob, Align)", along(knob, mid, 70) + "," + along(aligned, pivot, 30) + "," + knob.Angle.ToString("0") + "," + aligned.Angle.ToString("0"), "True,True,90,50");
            using (EditorForm f = new EditorForm(Canvas.BlankImage(200, 150, Color.White), "steps"))
            {
                Canvas cv = f.CanvasControl;
                Mk(cv, Tool.Line, 10, 10, 80, 10); cv.PushUndo(cv.Snapshot()); Mk(cv, Tool.Line, 10, 40, 80, 40);
                cv.Undo(); cv.Selected = cv.Shapes[0];
                int steps = cv.UndoCount;
                for (int op = 0; op < 4; op++) cv.Order(op);
                string got = cv.CanRedo + "," + (cv.UndoCount - steps);
                cv.Redo(); cv.Selected = cv.Shapes[0];
                Shape first = cv.Shapes[0];
                cv.Order(0);
                got += "|" + cv.Shapes.IndexOf(first) + "," + (cv.UndoCount - steps);
                check("Draw order: no step and Redo kept when nothing moves", got, "True,0|1,2");
                System.Reflection.MethodInfo style = typeof(EditorForm).GetMethod("ApplyStyle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                cv.Selected = cv.Shapes[0]; cv.Shapes[0].Width = 2;
                steps = cv.UndoCount;
                foreach (float w in new[] { 4f, 5f }) style.Invoke(f, new object[] { (Action<Shape>)(x => x.Width = w) });
                got = (cv.UndoCount - steps).ToString();
                cv.Undo(); cv.Selected = cv.Shapes[0];
                got += "|" + cv.Shapes[0].Width;
                style.Invoke(f, new object[] { (Action<Shape>)(x => x.Width = 9) });
                cv.Undo();
                check("Style: quick changes are one step, but not across an undo", got + "|" + cv.Shapes[0].Width, "1|2|2");
                Action<float> width = w => { cv.Selected = cv.Shapes[0]; style.Invoke(f, new object[] { (Action<Shape>)(x => x.Width = w) }); };
                width(5); cv.Nudge(3, 0); cv.Undo(); width(9); cv.Redo();
                check("Style: a change after an undone move clears Redo", cv.Shapes[0].Width.ToString(), "9");
            }
        }

        /// <summary>1.6 audit: flat boxes, drags that move nothing, Delete in the middle of a drag, messages in the app's language.</summary>
        /// <summary>1.6: Adjust on a selected pasted picture, the magnifier while picking corners, hints in the status bar.</summary>
        static void V16Adjust(Action<string, string, string> check, string dir)
        {
            const System.Reflection.BindingFlags All = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            using (EditorForm f = new EditorForm(Canvas.BlankImage(400, 300, Color.White), "adjust"))
            {
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-3000, -3000); f.Show(); Application.DoEvents();
                Canvas cv = f.CanvasControl;
                Bitmap four = new Bitmap(80, 40, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(four))
                {
                    g.FillRectangle(Brushes.Red, 0, 0, 40, 20); g.FillRectangle(Brushes.Lime, 40, 0, 40, 20);
                    g.FillRectangle(Brushes.Blue, 0, 20, 40, 20); g.FillRectangle(Brushes.Yellow, 40, 20, 40, 20);
                }
                four.SetResolution(300, 300);
                cv.InsertImage(four, new PointF(200, 150));
                Action size = () => { Shape s = cv.Shapes[0]; s.Pts[0] = new PointF(120, 110); s.Pts[1] = new PointF(280, 190); s.Angle = 25; s.ClearCache(); cv.Selected = s; };
                size();
                Bitmap page = cv.Image;
                // shown twice as big and turned: every part must land where the command says
                string wrong = "";
                foreach (string op in new[] { "rotcw", "rotccw", "fliph", "flipv" })
                {
                    using (Bitmap before = cv.Flatten(null))
                    {
                        bool did = cv.ImageOp(op);
                        using (Bitmap after = cv.Flatten(null))
                            foreach (Point d in new[] { new Point(-30, -25), new Point(25, 0), new Point(-25, 0), new Point(30, 25), new Point(60, 25), new Point(-60, -25) })
                            {
                                Point to = op == "rotcw" ? new Point(-d.Y, d.X) : op == "rotccw" ? new Point(d.Y, -d.X) : op == "fliph" ? new Point(-d.X, d.Y) : new Point(d.X, -d.Y);
                                if (before.GetPixel(200 + d.X, 150 + d.Y) != after.GetPixel(200 + to.X, 150 + to.Y)) wrong += op + d + " ";
                            }
                        if (!did || cv.Image != page || cv.Sel.Count != 1) wrong += op + " page or selection; ";
                    }
                    cv.Undo(); cv.Selected = cv.Shapes[0];
                    if (cv.Shapes[0].Img != four) wrong += op + " undo; ";
                }
                check("Adjust turns and mirrors a selected picture, scaled and turned, not the page", wrong, "");

                Func<Color> at = () => { using (Bitmap b = cv.Flatten(null)) return b.GetPixel(170, 125); };
                Shape blur = new Shape { Kind = ShapeKind.Highlight, Mode = (int)HighlightMode.Blur, Form = (int)HighlightForm.Rectangle, Strength = 2 };
                blur.Pts.Add(new PointF(160, 115)); blur.Pts.Add(new PointF(180, 135));
                cv.Shapes.Add(blur); cv.Selected = cv.Shapes[0];
                Color plain = at();
                cv.ImageOp("invert"); Color inv = at();
                cv.Undo(); cv.Selected = cv.Shapes[0];
                check("A blur over a pasted picture follows its new colours", (plain.R > 240 && plain.G < 15) + "|" + (inv.R < 15 && inv.G > 240), "True|True");
                cv.Shapes.RemoveAt(1);

                cv.ImageOp("gray"); string got = cv.IsGray + "," + (cv.Shapes[0].Img != four) + "|";
                Bitmap grayPic = cv.Shapes[0].Img;
                cv.ImageOp("gray"); got += cv.IsGray + "," + (cv.Shapes[0].Img == four) + "|";
                cv.Undo(); cv.Selected = cv.Shapes[0]; got += cv.IsGray + "," + (cv.Shapes[0].Img == grayPic) + "|";
                cv.Sel.Clear(); got += cv.IsGray + "," + (cv.Image == page);
                check("Grayscale of a selected picture is a switch of its own", got, "True,True|False,True|True,True|False,True");
                cv.Selected = cv.Shapes[0]; got = "";
                foreach (string op in new[] { "rotcw", "fliph", "invert", "torn" })
                {
                    cv.ImageOp(op); got += cv.IsGray + ","; cv.ImageOp("gray"); Bitmap shown = cv.Shapes[0].Img; bool colour = false;
                    for (int x = 0; x < shown.Width; x += 3) for (int y = 0; y < shown.Height; y += 3) { Color c = shown.GetPixel(x, y); colour |= Math.Abs(c.R - c.G) > 40; }
                    got += colour + "|"; cv.Undo(); cv.Undo(); cv.Selected = cv.Shapes[0];
                }
                cv.Sel.Clear();
                check("A gray picture that is turned or changed can still go back to colour", got, "True,True|True,True|True,True|True,True|");

                cv.Undo(); cv.Selected = cv.Shapes[0]; got = "";
                foreach (string op in new[] { "border", "shadow" })
                    for (int i = 0; i < 2; i++) { cv.ImageOp(op); got += cv.Shapes[0].Width + "," + cv.Shapes[0].Shadow + "|"; }
                int steps = cv.UndoCount;
                cv.Shapes[0].Locked = true;
                got += cv.ImageOp("invert") + "," + (cv.UndoCount - steps) + "," + (cv.Shapes[0].Img == four) + "," + (cv.Image == page);
                cv.Shapes[0].Locked = false;
                check("Border and shadow of a selected picture switch; a locked one and the page stay", got, "4,False|0,False|0,True|0,False|False,0,True,True");

                cv.ImageOp("torn"); cv.ImageOp("shadow"); cv.ImageOp("border");
                using (Bitmap b = cv.Flatten(null)) b.Save(Path.Combine(dir, "selftest-adjust-picture.png"));

                // the menu says what it changes
                ToolStrip bar = (ToolStrip)typeof(EditorForm).GetField("bar", All).GetValue(f);
                ToolStripDropDownButton menu = null;
                foreach (ToolStripItem i in bar.Items) if (i is ToolStripDropDownButton && i.Text == "Adjust") menu = (ToolStripDropDownButton)i;
                Func<string> titles = () =>
                {
                    menu.ShowDropDown(); Application.DoEvents();
                    string r = "";
                    foreach (ToolStripItem i in menu.DropDownItems) if (i is ToolStripMenuItem && i.Available && (!i.Enabled || ((ToolStripMenuItem)i).Checked)) r += i.Text + ",";
                    using (Bitmap b = new Bitmap(menu.DropDown.Width, menu.DropDown.Height)) { menu.DropDown.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(Path.Combine(dir, "selftest-adjust-menu" + cv.Sel.Count + ".png")); }
                    menu.HideDropDown();
                    return r;
                };
                got = titles(); cv.Sel.Clear();
                File.Copy(Path.Combine(dir, "selftest-adjust-menu1.png"), Path.Combine(dir, "selftest-adjust-ticked.png"), true);
                check("The Adjust menu names the selected picture, only while one is selected", got + "|" + titles(), "Selected picture,Border,Drop shadow,Whole picture,|");

                // same item without the tick, in the picture itself: Checked alone does not mean that it can be seen
                cv.Selected = cv.Shapes[0]; cv.ImageOp("shadow"); titles();
                int differ = 0;
                Rectangle row = Rectangle.Empty;
                foreach (ToolStripItem i in menu.DropDownItems) if (i.Text == "Drop shadow") row = i.Bounds;
                using (Bitmap a = new Bitmap(Path.Combine(dir, "selftest-adjust-ticked.png")))
                using (Bitmap b = new Bitmap(Path.Combine(dir, "selftest-adjust-menu1.png")))
                    for (int x = row.Left; x < row.Left + row.Height; x++) for (int y = row.Top; y < row.Bottom; y++) if (a.GetPixel(x, y) != b.GetPixel(x, y)) differ++;
                check("A ticked item of the Adjust menu looks ticked", (differ > 50).ToString(), "True");

                // the limit of Undo counts pasted pictures: a small limit keeps few steps, and always the last ones
                cv.Shapes.Clear(); cv.InsertImage(new Bitmap(200, 100), new PointF(200, 150));
                long limit = cv.UndoByteLimit;
                cv.UndoByteLimit = 4L * 200 * 100 * 5;
                for (int i = 0; i < 12; i++) cv.ImageOp("invert");
                got = cv.UndoCount + ",";
                Bitmap latest = cv.Shapes[0].Img;
                cv.Undo(); got += cv.Shapes[0].Img != latest; cv.Redo(); got += "," + (cv.Shapes[0].Img == latest);
                cv.UndoByteLimit = limit;
                check("Undo of pasted pictures has a memory limit", got, "6,True,True");      // 5 in the limit, and the one in use

                using (Bitmap thin = Canvas.BlankImage(200, 12, Color.Red))
                using (Bitmap torn = Effects.TornEdge(thin))
                {
                    int holes = 0;
                    for (int x = 10; x < 190; x++) if (torn.GetPixel(x, 6).A < 250) holes++;
                    check("Torn edge leaves no holes in a thin picture", holes.ToString(), "0");
                }

                // picture, then a box over it, then Fill in the box: over the picture, under the line
                cv.Shapes.Clear(); cv.Sel.Clear();
                Shape first = Mk(cv, Tool.Rect, 10, 10, 50, 50);
                cv.InsertImage(new Bitmap(120, 80), new PointF(200, 150));
                Shape frame = Mk(cv, Tool.Rect, 100, 80, 300, 220); frame.FillOpacity = 0;
                bool filled = cv.FillAt(new PointF(110, 90));
                got = filled + ":";
                foreach (Shape x in cv.Shapes) got += Canvas.IsFillShape(x) ? "fill " : x.Kind + " ";
                cv.FillAt(new PointF(30, 30));
                got += "| away from it: " + cv.Shapes.FindIndex(Canvas.IsFillShape);
                check("Fill goes over a pasted picture and under the line", got, "True:Rect Image fill Rect | away from it: 0");

                // a picture pasted on top of the outline: the fill stays under the lines and the text, and takes a new colour
                cv.Shapes.Clear(); cv.Sel.Clear();
                Mk(cv, Tool.Rect, 100, 80, 300, 220).FillOpacity = 0;
                Shape words = new Shape { Kind = ShapeKind.Text, Text = "A", FontSize = 14 }; words.Pts.Add(new PointF(120, 100)); words.Pts.Add(new PointF(150, 125)); cv.Shapes.Add(words);
                cv.InsertImage(new Bitmap(60, 40), new PointF(300, 220));
                cv.FillAt(new PointF(180, 200));
                got = cv.Shapes.FindIndex(Canvas.IsFillShape) + ",";
                cv.Styles[Tool.Fill].Fill = Color.Lime; cv.FillAt(new PointF(180, 200));
                got += cv.Shapes.FindAll(Canvas.IsFillShape).Count + "," + (cv.Shapes[0].Fill.ToArgb() == Color.Lime.ToArgb());
                check("Fill stays under the outline when a picture lies on top of it", got, "0,1,True");

                // a picture, a big cloud over it, then 400 small ones: one click on Fill stays quick
                cv.Shapes.Clear(); cv.Sel.Clear();
                cv.InsertImage(new Bitmap(60, 40), new PointF(1500, 1000));
                Mk(cv, Tool.Cloud, 20, 20, 2900, 1900);
                for (int i = 0; i < 400; i++) Mk(cv, Tool.Cloud, 60 + i % 40 * 66, 60 + i / 40 * 66, 110 + i % 40 * 66, 110 + i / 40 * 66);
                System.Diagnostics.Stopwatch filling = System.Diagnostics.Stopwatch.StartNew();
                cv.FillAt(new PointF(2860, 1000));
                got = cv.Shapes.FindIndex(Canvas.IsFillShape) + "," + (filling.ElapsedMilliseconds < 4000 ? "quick" : filling.ElapsedMilliseconds + " ms");      // about 0.3 s; it was over 10
                check("Fill is quick on a sheet full of clouds, and lies over the picture", got, "1,quick");

                // a dimension with its own text: the picture shows it alone, the list keeps the real value
                cv.Shapes.Clear(); cv.Sel.Clear(); cv.Scale = new ScaleInfo { Unit = "mm", Upp = 4, Decimals = 0 };
                Shape dim = Mk(cv, Tool.Dimension, 100, 100, 300, 100);
                string asked = "";
                Canvas.LabelQuestion real = cv.AskDimension;
                cv.AskDimension = (string t, string init, string tick, ref bool ticked) => { asked += tick + "," + ticked + ";"; ticked = true; return "1260 mm"; };
                steps = cv.UndoCount;
                cv.EditLabel(dim); cv.EditLabel(dim);
                cv.AskDimension = real;
                List<Shape> back = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(cv.Shapes));
                got = asked + "|" + dim.Text + "," + dim.LabelShow + "|" + back[0].LabelShow + "|" + (cv.UndoCount - steps) + "|" + Measure.Rows(cv.Shapes, cv.Scale, false)[0].Value;
                check("A dimension can show only its own text; the list keeps the real value", got, "Show only this text (measured: 800 mm),False;Show only this text (measured: 800 mm),True;|1260 mm,2|2|1|800");
                Func<Shape, string> look = x => { using (Bitmap b = Renderer.Flatten(cv.Image, new List<Shape> { x }, cv.Scale, Color.White, null)) { int ink = 0; for (int px = 0; px < b.Width; px++) for (int py = 0; py < b.Height; py++) if (b.GetPixel(px, py).GetBrightness() < 0.9f) ink++; return ink.ToString(); } };
                EditorForm.SetShow(dim, (string[])typeof(EditorForm).GetField("AreaShow", All | System.Reflection.BindingFlags.Static).GetValue(null), 0);
                check("The Show list of other shapes leaves a dimension alone", dim.LabelShow.ToString(), "2");
                Shape empty = dim.Clone(), none = dim.Clone(), both = dim.Clone();
                empty.Text = " "; none.Text = ""; none.LabelShow = 0; both.LabelShow = 0;
                check("An empty text shows the real value, ticked or not", (look(empty) == look(none)) + "," + (look(dim) != look(both)), "True,True");

                using (System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 300 })
                {
                    string box = "";
                    t.Tick += (s, e) =>
                    {
                        foreach (Form of in Application.OpenForms)
                        {
                            Control[] c = of.Controls.Find("only", true);
                            if (c.Length == 0) continue;
                            t.Stop();
                            using (Bitmap b = new Bitmap(of.Width, of.Height)) { of.DrawToBitmap(b, new Rectangle(Point.Empty, of.Size)); b.Save(Path.Combine(dir, "selftest-dimension-label.png")); }
                            bool clear = c[0].Right <= of.ClientSize.Width;
                            foreach (Control o in c[0].Parent.Controls) if (o != c[0] && o.Bounds.IntersectsWith(c[0].Bounds)) clear = false;
                            box = clear + "," + ((CheckBox)c[0]).Checked;
                            ((CheckBox)c[0]).Checked = false;
                            of.DialogResult = DialogResult.OK;
                            return;
                        }
                    };
                    t.Start();
                    cv.EditLabel(dim);
                    check("The label window has the tick box, clear of the rest", box + "|" + dim.LabelShow + "|" + dim.Text, "True,True|0|1260 mm");
                }

                using (Form shown = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) })
                using (ClickPicture logo = new ClickPicture { Needed = 7, Caught = "You caught me!", Bounds = new Rectangle(0, 0, 60, 60) })
                {
                    shown.Controls.Add(logo); shown.Show();
                    Action<string> pass = n => typeof(ClickPicture).GetMethod(n, All).Invoke(logo, new object[] { EventArgs.Empty });
                    Action click = () => typeof(ClickPicture).GetMethod("OnMouseDown", All).Invoke(logo, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 5, 5, 0) });
                    pass("OnMouseEnter"); click(); got = logo.Hint; pass("OnMouseLeave"); got += "|" + logo.Hint;
                    pass("OnMouseEnter"); pass("OnMouseLeave"); got += "|" + logo.Hint;
                    pass("OnMouseEnter"); pass("OnMouseLeave"); got += "|" + logo.Hint;
                    check("About logo: counts from 7; \"You caught me!\" once, after a pass without a click", got, "6 more clicks||You caught me!|");
                }

                StatusStrip status = (StatusStrip)typeof(EditorForm).GetField("status", All).GetValue(f);
                int named = 0;
                foreach (ToolStripItem i in status.Items) if (i is ToolStripButton && !string.IsNullOrEmpty(i.ToolTipText)) named++;
                check("The switches in the status bar show their hints", status.ShowItemToolTips + "," + named, "True,6");

                // Adjust opened and closed, then a right-click: its letters still work
                Mk(cv, Tool.Line, 10, 10, 80, 10); Mk(cv, Tool.Line, 10, 40, 80, 40);
                cv.CurrentTool = Tool.Select; cv.Selected = cv.Shapes[1];
                titles();
                typeof(Canvas).GetMethod("ShowContextMenu", All).Invoke(cv, new object[] { new Point(20, 20), new PointF(40, 10) });
                Application.DoEvents();
                typeof(ContextMenuStrip).GetMethod("ProcessMnemonic", All).Invoke(cv.LastMenu, new object[] { 'm' });
                Application.DoEvents();
                check("Letters of the right-click menu work after the Adjust menu", cv.Sel.Count.ToString(), "2");
                cv.LastMenu.Close();

                cv.CurrentTool = Tool.Select;
                Point m = Point.Round(cv.ToScr(new PointF(100, 100)));
                Action move = () => typeof(Canvas).GetMethod("OnMouseMove", All).Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.None, 0, m.X, m.Y, 0) });
                cv.LoupeOn = true; move(); got = cv.LoupeRect().HasValue + ",";
                cv.BeginPerspective(); move(); got += cv.LoupeRect().HasValue + ",";
                using (Bitmap b = new Bitmap(cv.Width, cv.Height)) { cv.DrawToBitmap(b, new Rectangle(Point.Empty, cv.Size)); b.Save(Path.Combine(dir, "selftest-adjust-corners.png")); }
                cv.LoupeOn = false; got += cv.LoupeRect().HasValue;
                check("The magnifier shows while picking the corners of Correct perspective", got, "False,True,False");
                f.Hide();
            }
        }

        static void V16Drags(Action<string, string, string> check)
        {
            const System.Reflection.BindingFlags All = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            using (EditorForm f = new EditorForm(Canvas.BlankImage(400, 300, Color.White), "drags"))
            {
                Canvas cv = f.CanvasControl;
                Func<string, object[], object> call = (name, a) => typeof(Canvas).GetMethod(name, All).Invoke(cv, a);
                Action<string, float, float> mouse = (what, x, y) => { Point q = Point.Round(cv.ToScr(new PointF(x, y))); call(what, new object[] { new MouseEventArgs(MouseButtons.Left, 1, q.X, q.Y, 0) }); };
                IntPtr made = f.Handle, too = cv.Handle;
                cv.Fit();
                cv.CurrentTool = Tool.Select;
                Shape s = Mk(cv, Tool.Rect, 100, 100, 200, 180);
                s.FillOpacity = 100; cv.Selected = s;
                cv.Nudge(5, 0); cv.Undo();
                s = cv.Shapes[0]; s.Locked = true;
                mouse("OnMouseDown", 150, 140); mouse("OnMouseMove", 190, 170); mouse("OnMouseUp", 190, 170);
                string got = cv.UndoCount + "," + cv.CanRedo + "," + cv.Shapes[0].Pts[0].X;
                s.Locked = false;
                mouse("OnMouseDown", 150, 140); mouse("OnMouseMove", 190, 170); mouse("OnMouseUp", 190, 170);
                got += "|" + cv.UndoCount + "," + (cv.Shapes[0].Pts[0].X > 100);
                cv.Undo();
                mouse("OnMouseDown", 150, 140); mouse("OnMouseMove", 190, 170);
                call("OnKeyDown", new object[] { new KeyEventArgs(Keys.Delete) });
                mouse("OnMouseUp", 190, 170);
                got += "|" + cv.Shapes.Count + "," + cv.UndoCount;
                cv.Undo(); got += "," + (cv.Shapes[0].Pts[0].X > 100);
                cv.Undo(); got += "," + cv.Shapes[0].Pts[0].X + "," + cv.UndoCount;
                check("Drag: a locked shape gives no step, a free one gives one, Delete in a drag comes after it", got, "0,True,100|1,True|0,2,True,100,0");

                mouse("OnMouseDown", 150, 140); mouse("OnMouseMove", 190, 170);
                cv.Capture = false; call("OnMouseCaptureChanged", new object[] { EventArgs.Empty });
                float left = cv.Shapes[0].Pts[0].X;
                mouse("OnMouseMove", 250, 200);
                got = (left > 100) + "|" + (cv.Shapes[0].Pts[0].X == left) + "|" + cv.UndoCount;
                cv.Undo();
                check("Drag: ends as one step when another window takes the mouse", got + "|" + cv.Shapes[0].Pts[0].X, "True|True|1|100");

                got = "";
                foreach (Tool pen in new[] { Tool.Freehand, Tool.Marker })
                {
                    cv.CurrentTool = pen;
                    mouse("OnMouseDown", 20, 20); mouse("OnMouseMove", 40, 40); mouse("OnMouseMove", 60, 50);
                    cv.Capture = false; call("OnMouseCaptureChanged", new object[] { EventArgs.Empty });
                    int points = cv.Shapes[cv.Shapes.Count - 1].Pts.Count;
                    mouse("OnMouseMove", 150, 90);
                    got += cv.Shapes.Count + "," + cv.UndoCount + "," + (cv.Shapes[cv.Shapes.Count - 1].Pts.Count == points) + "|";
                    cv.Undo();
                }
                cv.CurrentTool = Tool.Select;
                call("OnMouseDown", new object[] { new MouseEventArgs(MouseButtons.Middle, 1, 200, 200, 0) });
                call("OnMouseMove", new object[] { new MouseEventArgs(MouseButtons.Middle, 0, 210, 200, 0) });
                PointF pan = cv.Pan;
                cv.Capture = false; call("OnMouseCaptureChanged", new object[] { EventArgs.Empty });
                call("OnMouseMove", new object[] { new MouseEventArgs(MouseButtons.None, 0, 300, 200, 0) });
                check("Pen, marker and panning: end when another window takes the mouse, the stroke stays", got + (cv.Pan == pan), "2,1,True|2,1,True|True");
                cv.Fit();

                Shape arrow = Mk(cv, Tool.Arrow, 20, 20, 90, 20);
                arrow.HeadStart = arrow.HeadEnd = 1; cv.Selected = arrow;
                int steps = cv.UndoCount;
                cv.SwapHeads(); cv.SetHeads(true, 1);
                got = (cv.UndoCount - steps).ToString();
                cv.SetHeads(true, 2);
                check("Line ends: a step only when they change", got + "|" + (cv.UndoCount - steps) + "|" + arrow.HeadStart, "0|1|2");

                // commands that would change nothing: no step, so Redo stays; the same commands with something to change: one step each
                cv.Shapes.Clear(); cv.CropRect = null; cv.CurrentTool = Tool.Select;
                System.Reflection.BindingFlags own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                got = "";
                Bitmap photo = new Bitmap(20, 12);      // the canvas frees it: Undo steps hold it
                {
                    Shape pic = new Shape { Kind = ShapeKind.Image, Img = photo }; pic.Pts.Add(new PointF(20, 20)); pic.Pts.Add(new PointF(40, 32));
                    Shape box = new Shape { Kind = ShapeKind.Rect, Width = 3 }; box.Pts.Add(new PointF(60, 60)); box.Pts.Add(new PointF(120, 100));
                    Shape origin = new Shape { Kind = ShapeKind.Origin }; origin.Pts.Add(new PointF(30, 100));
                    Shape spot = new Shape { Kind = ShapeKind.Coord }; spot.Pts.Add(new PointF(30, 100));
                    Shape brush = box.Clone();
                    cv.Shapes.AddRange(new[] { pic, box, origin, spot });
                    Action<float> crop = w => typeof(Canvas).GetMethod("DoCrop", own).Invoke(cv, new object[] { new RectangleF(5, 5, w, 150) });
                    crop(200);
                    Action[] all =
                    {
                        () => { cv.Selected = box; cv.ScaleSelection(got.Length < 6 ? 1f : 1.1f); },
                        () => cv.ResetPicture(pic),
                        () => cv.MakeOrigin(spot),
                        () => crop(got.Length < 6 ? 200 : 180),
                        () =>
                        {
                            typeof(Canvas).GetField("matchSource", own).SetValue(cv, brush);
                            Point on = Point.Round(cv.ToScr(new PointF(box.Pts[0].X, 80)));
                            typeof(Canvas).GetMethod("MatchMouse", own).Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, on.X, on.Y, 0) });
                            typeof(Canvas).GetField("matchSource", own).SetValue(cv, null);
                        }
                    };
                    foreach (Action a in all) { steps = cv.UndoCount; a(); got += cv.UndoCount - steps; }
                    got += "|";
                    pic.Angle = 30; spot.Pts[0] = new PointF(35, 100); brush.Width = 7;
                    foreach (Action a in all) { steps = cv.UndoCount; a(); got += cv.UndoCount - steps; }
                    check("Scale, reset picture, make origin, crop, match brush: a step only when something changes", got, "00000|11111");
                    cv.Shapes.Clear(); cv.CropRect = null;
                }

                // review fixes: a locked marker as the grip of a drag, a corner point beside a scale corner, Closed / form / callout on
                // locked shapes, the brush and Correct perspective, the paper size of a PDF page, a new Windows look with a window open
                cv.Fit(); cv.CurrentTool = Tool.Select;
                Shape stay = Mk(cv, Tool.Counter, 100, 100), go = Mk(cv, Tool.Rect, 200, 100, 260, 140);
                stay.Locked = true; cv.Sel.Clear(); cv.Sel.Add(go); cv.Sel.Add(stay);
                mouse("OnMouseDown", 100, 100);
                for (int i = 1; i <= 5; i++) mouse("OnMouseMove", 100 + 4 * i, 100);
                mouse("OnMouseUp", 120, 100);
                check("Dragging by a locked marker moves the others with the pointer", stay.Pts[0].X + "|" + (Math.Abs(go.Pts[0].X - 220) < 3), "100|True");

                cv.Shapes.Clear(); cv.Sel.Clear();
                Shape poly = Mk(cv, Tool.Polygon, 100, 116, 180, 100, 300, 160, 110, 220);
                cv.Selected = poly;
                float zoomWas = cv.Zoom; cv.Zoom = 0.25f;
                Handle? near = (Handle?)call("HandleAt", new object[] { Point.Round(cv.ToScr(poly.Pts[0])) });
                Handle? corner = (Handle?)call("HandleAt", new object[] { Point.Round(cv.ToScr(new PointF(300, 220))) });
                cv.Zoom = zoomWas;
                check("Zoomed out: a corner point wins over the scale corner beside it", (near.HasValue ? near.Value.Kind.ToString() : "-") + "|" + (corner.HasValue ? corner.Value.Kind.ToString() : "-"), "Point|Scale");

                cv.Shapes.Clear(); cv.Sel.Clear();
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-3000, -3000); f.ShowInTaskbar = false; f.Show();      // the style bar fills only the boxes it shows
                Func<string, object> part = name => typeof(EditorForm).GetField(name, own).GetValue(f);
                Shape shut = Mk(cv, Tool.Perimeter, 100, 100, 200, 100, 200, 200); shut.Mode = 0;
                Shape old = Mk(cv, Tool.Perimeter, 20, 20, 60, 20, 60, 60); old.Mode = 1; old.FromArea = 1; old.Locked = true;
                Shape focus = Mk(cv, Tool.Highlight, 220, 20, 280, 60), cloud = Mk(cv, Tool.Cloud, 300, 100, 360, 150);
                focus.Form = (int)HighlightForm.Rectangle; cloud.Mode = (int)CloudCallout.None; focus.Locked = cloud.Locked = true;
                got = "";
                foreach (bool fixedShape in new[] { true, false })
                {
                    shut.Locked = fixedShape; cv.Selected = shut; typeof(EditorForm).GetMethod("LoadStyle", own).Invoke(f, null);
                    steps = cv.UndoCount;
                    ((CheckBox)part("cClosed")).Checked = false;
                    got += shut.Mode + "," + (cv.UndoCount - steps) + "," + ((CheckBox)part("cClosed")).Checked + "|";
                }
                steps = cv.UndoCount;
                cv.Selected = old; got += cv.CloseOldAreas() + "," + old.Kind + "|";
                cv.Selected = focus; typeof(EditorForm).GetMethod("LoadStyle", own).Invoke(f, null); ((ComboBox)part("cForm")).SelectedIndex = (int)HighlightForm.Perimeter; got += focus.Pts.Count + ",";
                cv.Selected = cloud; typeof(EditorForm).GetMethod("LoadStyle", own).Invoke(f, null); ((ComboBox)part("cCallout")).SelectedIndex = 1; got += cloud.Pts.Count + "," + (cv.UndoCount - steps);
                f.Hide();
                check("Closed, focus form and callout leave a locked shape alone", got, "0,0,True|1,1,False|False,Perimeter|2,2,0");

                cv.Selected = shut; cv.StartMatch(); cv.BeginPerspective();
                got = cv.MatchActive + "," + cv.PickingCorners + "|";
                cv.StartMatch(); got += cv.MatchActive + "," + cv.PickingCorners + "|";
                cv.EndMatch(); cv.StartZoomBox(); cv.BeginPerspective();
                mouse("OnMouseDown", 50, 50); mouse("OnMouseUp", 50, 50);
                got += ((List<PointF>)typeof(Canvas).GetField("perspPts", own).GetValue(cv)).Count;
                cv.CurrentTool = Tool.Select;
                check("Correct perspective gets the clicks, not the style brush or zoom to area", got, "False,True|True,False|1");

                f.PaperMmPerPx = 0.5; got = f.PaperNow + "|";
                cv.PerspectiveApply(new[] { new PointF(50, 50), new PointF(250, 50), new PointF(250, 150), new PointF(50, 150) }, 400, 200, "mm");
                got += f.PaperNow.HasValue + "|"; cv.Undo(); got += f.PaperNow.HasValue + "|"; cv.Redo(); got += f.PaperNow.HasValue;
                cv.Undo(); f.PaperMmPerPx = null;
                check("Drawing scales: the PDF paper size counts only for the page itself", got, "0.5|False|True|False");

                // cloud review fixes: cut leaves locked shapes out, hiding keeps Redo, the padlock and a double-click, the unit in the side panel
                cv.Fit(); cv.Shapes.Clear(); cv.Sel.Clear(); cv.CurrentTool = Tool.Select;
                Shape kept = Mk(cv, Tool.Rect, 100, 150, 200, 220), loose = Mk(cv, Tool.Rect, 220, 150, 280, 220);
                kept.Locked = true; cv.Sel.Add(kept); cv.Sel.Add(loose);
                List<Shape> goes = (List<Shape>)call("Removable", new object[0]);
                cv.Selected = kept; steps = cv.UndoCount; cv.CutSelection();      // only a locked one: nothing is cut or copied
                check("Cut takes only shapes that are not locked", goes.Count + "," + (goes[0] == loose) + "|" + cv.Shapes.Count + "," + (cv.UndoCount - steps), "1,True|2,0");

                cv.Selected = loose; cv.Nudge(5, 0); cv.Undo();
                cv.ToggleHideAll(); cv.ToggleHideAll(); got = cv.CanRedo + ",";
                cv.ToggleHideAll(); cv.Undo(); cv.ToggleHideAll(); cv.ToggleHideAll();
                cv.Redo(); got += cv.Shapes[1].Pts[0].X + "," + cv.CanRedo + "|";
                cv.Undo(); cv.Selected = cv.Shapes[1]; cv.Nudge(0, 5); got += cv.CanRedo;
                check("Hiding and showing shapes keeps Redo, an edit clears it", got, "True,225,False|False");

                cv.Selected = cv.Shapes[1]; steps = cv.UndoCount;
                RectangleF padlock = (RectangleF)call("LockIcon", new object[0]);
                Point pad = Point.Round(new PointF(padlock.X + padlock.Width / 2, padlock.Y + padlock.Height / 2));
                foreach (int clicks in new[] { 1, 2 })
                {
                    call("OnMouseDown", new object[] { new MouseEventArgs(MouseButtons.Left, clicks, pad.X, pad.Y, 0) });
                    call("OnMouseUp", new object[] { new MouseEventArgs(MouseButtons.Left, clicks, pad.X, pad.Y, 0) });
                }
                check("A double-click on the padlock locks once", cv.Shapes[1].Locked + "|" + (cv.UndoCount - steps), "True|1");

                string[] scaleKeys = { "Unit", "Upp", "Decimals" };
                string[] scaleWas = Array.ConvertAll(scaleKeys, x => Settings.Get(x, ""));
                cv.Scale = new ScaleInfo { Unit = "mm", Upp = 0.5, OriginX = 1250, OriginY = 300 };
                typeof(EditorForm).GetMethod("LoadScale", own).Invoke(f, null);
                ((ComboBox)part("cUnit")).SelectedItem = "m";
                check("Side panel: a new unit keeps the origin in its real place", cv.Scale.OriginX.ToString(CultureInfo.InvariantCulture) + cv.Scale.Unit + "|" + cv.Scale.OriginY.ToString(CultureInfo.InvariantCulture), "1.25m|0.3");
                for (int i = 0; i < scaleKeys.Length; i++) Settings.Set(scaleKeys[i], scaleWas[i]);

                System.Reflection.FieldInfo darkNow = typeof(Theme).GetField("dark", All);
                string lookWas = Settings.Get("Theme", "Auto");
                Settings.Set("Theme", "Auto"); Theme.Reset();
                bool windows = Theme.Dark;
                using (Form shown = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) })
                {
                    darkNow.SetValue(null, windows ? 0 : 1);       // as if Windows changed since then
                    Theme.Apply(shown); shown.Show();
                    Theme.Follow(); got = (Theme.Dark == windows) + "|";
                    shown.Hide();
                    Theme.Follow(); got += Theme.Dark == windows;
                }
                Settings.Set("Theme", lookWas); Theme.Reset();
                check("A new Windows look waits until no window is open", got, "False|True");
                cv.Shapes.Clear(); cv.Sel.Clear();

                // the right panel's edge: the drag ends, and the width is kept, when another window takes the mouse
                List<Control> look = new List<Control> { f };
                Control edge = null;
                for (int i = 0; i < look.Count && edge == null; i++)
                    foreach (Control c in look[i].Controls) { if (c is Panel && c.Dock == DockStyle.Left && c.Cursor == Cursors.SizeWE) edge = c; look.Add(c); }
                IntPtr edgeMade = edge.Handle;
                string widthWas = Settings.Get("PanelWidth", "");
                edge.Capture = true;
                typeof(Control).GetMethod("OnMouseDown", own).Invoke(edge, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 2, 50, 0) });
                Settings.Set("PanelWidth", "1");
                edge.Capture = false;
                got = (Settings.Get("PanelWidth", "") != "1").ToString();
                Settings.Set("PanelWidth", "1");
                edge.Capture = true; edge.Capture = false;
                check("Panel edge: the drag ends once when another window takes the mouse", got + "|" + Settings.Get("PanelWidth", ""), "True|1");
                Settings.Set("PanelWidth", widthWas);
            }

            string wrong = "";
            System.Reflection.MethodInfo closed = typeof(Canvas).GetMethod("ClosedOutline", All);
            foreach (ShapeKind kind in new[] { ShapeKind.Rect, ShapeKind.Highlight })
                foreach (PointF end in new[] { new PointF(200, 100), new PointF(100, 180), new PointF(100, 100) })
                {
                    Shape flat = new Shape { Kind = kind, Angle = 30 };
                    flat.Pts.AddRange(new[] { new PointF(100, 100), end });
                    try { closed.Invoke(null, new object[] { flat }); typeof(Canvas).GetMethod("CanAlign", All).Invoke(null, new object[] { flat }); }
                    catch (System.Reflection.TargetInvocationException ex) { wrong += kind + " " + end + " " + ex.InnerException.Message + "; "; }
                }
            check("A box without width or height has an outline", wrong, "");

            string lang = Settings.Get("Language", "en"), english = "";
            foreach (string code in new[] { "ko", "ja", "es", "zh" })
            {
                Settings.Set("Language", code);
                foreach (string m in new[] { "Line colour: ", "Fill colour: ", "Red", "Grey", "No fill", "Saved:", "(path copied)", "Copied to clipboard", "No text found there", "Open PDF page", "Page:", "Sharpness:", "Offset", "Correct perspective" })
                    if (Lang.T(m) == m) english += code + " " + m + "; ";
            }
            Settings.Set("Language", lang);
            check("Messages of the editor are translated", english, "");
        }

        /// <summary>1.6 festivals: the days, the icon, the hover text and the translations.</summary>
        static void V16Festivals(Action<string, string, string> check, string dir)
        {
            Func<string, string> on = d => string.Join(",", Festivals.On(DateTime.Parse(d, System.Globalization.CultureInfo.InvariantCulture)).ConvertAll(f => f.Name).ToArray());
            string[,] days = {
                { "2027-01-01", "New Year" }, { "2028-01-20", "Timkat" }, { "2027-01-19", "Timkat" }, { "2028-01-19", "" }, { "2027-02-06", "Lunar New Year" }, { "2027-02-07", "Lunar New Year" }, { "2027-02-09", "Carnival" },
                { "2027-03-20", "" }, { "2027-03-21", "Nowruz" }, { "2028-03-20", "Nowruz" }, { "2027-03-22", "Holi" }, { "2027-03-28", "Easter" }, { "2028-04-16", "Easter" }, { "2030-04-21", "Easter" },
                { "2027-04-15", "Songkran" }, { "2027-04-16", "" }, { "2027-06-09", "Dragon Boat Festival" }, { "2028-05-28", "Dragon Boat Festival" }, { "2027-06-25", "Midsummer,Matariki" }, { "2027-06-26", "Midsummer" },
                { "2027-09-12", "Onam,Ethiopian New Year" }, { "2028-09-11", "Ethiopian New Year" }, { "2027-09-15", "Mid-Autumn Festival / Chuseok" }, { "2028-10-03", "Mid-Autumn Festival / Chuseok" },
                { "2027-11-25", "Thanksgiving" }, { "2027-12-24", "Hanukkah" }, { "2027-12-25", "Christmas,Hanukkah" }, { "2026-12-23", "" }, { "2027-10-29", "Diwali" }, { "2036-10-19", "" }, { "9000-01-01", "New Year" },
                { "2027-02-14", "Valentine's Day" }, { "2027-04-14", "Vaisakhi,Songkran" }, { "2027-04-20", "" }, { "2027-04-21", "Passover" }, { "2027-04-22", "Earth Day,Passover" }, { "2028-04-10", "Passover" }, { "2029-03-30", "Passover" }, { "2029-03-29", "" }, { "2028-04-22", "Earth Day" },
                { "2027-09-30", "" }, { "2027-10-01", "Rosh Hashanah" }, { "2027-10-03", "Rosh Hashanah" }, { "2028-09-20", "Rosh Hashanah" }, { "2027-09-18", "Oktoberfest" }, { "2029-09-15", "" }, { "2029-09-22", "Oktoberfest,Mid-Autumn Festival / Chuseok" } };
            string bad = "";
            for (int i = 0; i < days.GetLength(0); i++) if (on(days[i, 0]) != days[i, 1]) bad += days[i, 0] + "=" + on(days[i, 0]) + " ";
            int eids = 0;
            for (DateTime d = new DateTime(2033, 1, 1); d.Year == 2033; d = d.AddDays(1)) foreach (Festival f in Festivals.On(d)) if (f.Name == "Eid al-Fitr" && f.Starts(d)) eids++;
            check("Festivals fall on their days (Eid twice in 2033)", bad + eids, "2");
            check("There are 36 festivals; the next one after 23 December is Christmas", Festivals.All.Length + "|" + Festivals.Next(new DateTime(2026, 12, 23)).ToString("yyyy-MM-dd"), "36|2026-12-25");

            check("Every festival has a picture of its own", new HashSet<Ornament>(Array.ConvertAll(Festivals.All, f => f.Icon)).Count.ToString(), "36");

            string still = "";
            using (Bitmap b = new Bitmap(192, 108, PixelFormat.Format32bppPArgb))
            using (Graphics g = Graphics.FromImage(b))
                foreach (Festival fest in Festivals.All)
                    using (Festivals.Scene scene = new Festivals.Scene(fest, new Rectangle(0, 0, 192, 108)))
                    {
                        HashSet<string> frames = new HashSet<string>();
                        foreach (double at in new[] { 0, 2.5, 5, 7.5, Festivals.Scene.Length })
                        {
                            scene.DrawAt(g, b.Size, at);
                            using (MemoryStream ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); frames.Add(Convert.ToBase64String(ms.ToArray())); }
                        }
                        if (frames.Count < 5) still += fest.Name + " ";
                    }
            check("Every festival has a moving scene", still, "");
            using (Festivals.Scene tall = new Festivals.Scene(Festivals.All[0], new Rectangle(100, 0, 500, 850)), wide = new Festivals.Scene(Festivals.All[0], new Rectangle(0, 0, 960, 520)))
                check("Festival scene: a band in the middle of an upright screen, all of a wide one", tall.Bounds + "|" + wide.Bounds, new Rectangle(100, 200, 500, 450) + "|" + new Rectangle(0, 0, 960, 520));

            Func<DateTime> was = Festivals.Today;
            string lang = Settings.Get("Language", "en"), sw = Settings.Get("FestiveIcon", null), mode = Settings.Get("Theme", "Auto");
            Func<Bitmap, string> key = b => { using (b) using (MemoryStream ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return Convert.ToBase64String(ms.ToArray()); } };
            try
            {
                Settings.Set("FestiveIcon", "1");
                Festivals.Today = () => new DateTime(2027, 3, 1);
                string plain = key(AppIcon.Render(32));
                Icon normal = AppIcon.Get();
                Festivals.Today = () => new DateTime(2027, 2, 6);
                Icon festive = AppIcon.Get();
                bool same = key(AppIcon.Render(32)) == plain, tray = AppIcon.Tray() != AppIcon.Get() || SystemInformation.SmallIconSize.Width == 32;
                Settings.Set("FestiveIcon", "0");
                check("Festive icon: only on the day, only when switched on, the plain logo never changes",
                    (festive != normal) + "|" + tray + "|" + (AppIcon.Get() == normal) + "|" + same + "|" + TrayContext.TrayTip(), "True|True|True|True|" + Lang.T("SnapMeasure – Print Screen to capture"));

                Settings.Set("FestiveIcon", "1");
                string faults = "";
                foreach (string code in Lang.Codes)
                {
                    Settings.Set("Language", code);
                    for (DateTime d = new DateTime(2027, 1, 1); d.Year < 2031; d = d.AddDays(1))
                    {
                        Festivals.Today = () => d;
                        int n = TrayContext.TrayTip().Length;
                        if (n < 15 || n > 63) faults += code + d.ToString("yyyy-MM-dd") + "=" + n + " ";
                    }
                    if (code != "en") foreach (Festival f in Festivals.All) foreach (string t in new[] { f.Text, f.Region, f.Greeting }) if (Lang.T(t) == t && t != "Kerala, India") faults += code + ":" + t + " ";
                }
                check("Festivals: the hover text fits and every text is translated", faults, "");
                Settings.Set("Language", "en");
                Festivals.Today = () => new DateTime(2027, 10, 29);
                string tips = TrayContext.TrayTip();
                Festivals.Today = () => new DateTime(2027, 9, 15);
                check("Festivals: hover text with the capture key, without it when too long", tips + "|" + TrayContext.TrayTip(),
                    "SnapMeasure – Diwali · Print Screen to capture|SnapMeasure – Mid-Autumn Festival / Chuseok");
                string korea = "";
                foreach (string code in new string[] { "ko", "en" })
                {
                    Settings.Set("Language", code);
                    foreach (string d in new string[] { "2027-02-06", "2027-02-07", "2028-01-26", "2028-01-27", "2027-09-15" }) korea += Festivals.On(DateTime.Parse(d, CultureInfo.InvariantCulture)).Exists(f => f.Starts(DateTime.Parse(d, CultureInfo.InvariantCulture))) ? "1" : "0";
                    Festivals.Today = () => new DateTime(2027, 2, 6);
                    korea += Festivals.Now().Count + " ";
                }
                check("Lunar New Year: a day later in Korea in 2027 and 2028, also right after a change of language", korea, "010110 101011 ");
                string dates = "";
                foreach (string code in Lang.Codes) { Settings.Set("Language", code); dates += Festivals.DateText(new DateTime(2026, 12, 25)) + "|"; }
                check("Festival dates have no weekday", dates, "25 December 2026|2026년 12월 25일|2026年12月25日|25 de diciembre de 2026|2026年12月25日|");
                List<KeyValuePair<DateTime, Festival>> late = Festivals.Round(new DateTime(2040, 1, 1));
                check("Festivals without a date any more still can be read", late.Count + "|" + late.FindAll(x => x.Key == DateTime.MaxValue).Count, "36|7");

                // a picture of every icon for a look: 160, 32, 24 and 16 px, on a dark and a light taskbar
                Array kinds = Enum.GetValues(typeof(Ornament));
                using (Bitmap sheet = new Bitmap(kinds.Length * 170, 400))
                {
                    using (Graphics g = Graphics.FromImage(sheet))
                    {
                        g.Clear(Color.White);
                        g.FillRectangle(Brushes.Black, 0, 170, sheet.Width, 50);
                        for (int i = 0; i < kinds.Length; i++)
                        {
                            int x = i * 170 + 5;
                            Ornament o = (Ornament)kinds.GetValue(i);
                            using (Bitmap b = AppIcon.Festive(160, o)) g.DrawImageUnscaled(b, x, 5);
                            foreach (int y in new int[] { 178, 228 })
                            {
                                using (Bitmap b = AppIcon.Festive(32, o)) g.DrawImageUnscaled(b, x, y);
                                using (Bitmap b = AppIcon.Festive(24, o)) g.DrawImageUnscaled(b, x + 48, y + 4);
                                using (Bitmap b = AppIcon.Festive(16, o)) g.DrawImageUnscaled(b, x + 90, y + 8);
                            }
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                            using (Bitmap b = AppIcon.Festive(16, o)) g.DrawImage(b, x, 275, 112, 112);
                        }
                    }
                    sheet.Save(Path.Combine(dir, "selftest-festive.png"));
                }

                // the Settings tab in each language: nothing runs over the edge; one tab strip row; > goes through all 36 and round, < goes back
                Settings.Set("Theme", "Light"); Theme.Reset();
                string over = "", browse = "", clicks = "";
                foreach (string look in new string[] { "en", "ko", "ja", "es", "zh", "en-dark", "ko-dark", "ja-dark", "es-dark", "zh-dark" })
                {
                    string code = look;
                    Settings.Set("Language", code.Substring(0, 2));
                    Theme.ForceDark = code.EndsWith("dark");
                    Festivals.Today = () => code == "en" ? new DateTime(2026, 12, 23) : Theme.ForceDark ? new DateTime(2027, 12, 25) : new DateTime(2027, 9, 12);
                    using (System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 500 })
                    {
                        t.Tick += (s, e) =>
                        {
                            foreach (Form of in Application.OpenForms)
                                foreach (Control c in of.Controls)
                                {
                                    TabControl tabs = c as TabControl;
                                    if (tabs == null || tabs.TabCount != 6) continue;
                                    t.Stop();
                                    Control page = tabs.TabPages[4], text = page.Controls["know"], head = page.Controls["head"], region = page.Controls["region"], greeting = page.Controls["greeting"];
                                    string first = head.Text;
                                    List<string> heads = new List<string>();
                                    for (int i = 0; i < Festivals.All.Length; i++)
                                    {
                                        ((Button)page.Controls["next"]).PerformClick();
                                        if (!heads.Contains(head.Text)) heads.Add(head.Text);
                                        if (text.Bottom > page.ClientSize.Height || text.Right > page.ClientSize.Width || head.Height > head.Font.Height * 3 / 2 || region.Top < head.Bottom || text.Top < region.Bottom || region.Right > page.ClientSize.Width || text.Left < page.Controls["pic"].Right || greeting.Top < text.Bottom || greeting.Bottom > page.ClientSize.Height || greeting.Right > page.ClientSize.Width) over += code + " " + head.Text + " ";
                                        if (greeting.Visible != (Festivals.Today() == new DateTime(2027, 12, 25) || Festivals.Today() == new DateTime(2027, 9, 12)) && i == Festivals.All.Length - 1) over += code + " greeting on the wrong day ";
                                        if (greeting.Visible && i > 1 && i < 30) over += code + " greeting on another day ";
                                    }
                                    bool round = head.Text == first;
                                    ((Button)page.Controls["prev"]).PerformClick();
                                    if (heads.Count != 36 || !round || head.Text != heads[34]) browse += code + heads.Count + round + head.Text + " ";
                                    ((Button)page.Controls["next"]).PerformClick();
                                    if (code == "en")
                                    {
                                        browse += first + "|";
                                        for (int i = 0; i < 3; i++)
                                        {
                                            Native.SendMessage(page.Controls["pic"].Handle, 0x0201, (IntPtr)1, (IntPtr)0x00050005);
                                            Native.SendMessage(page.Controls["pic"].Handle, 0x0202, IntPtr.Zero, (IntPtr)0x00050005);
                                            ClickPicture picture = (ClickPicture)page.Controls["pic"];
                                            clicks += of.OwnedForms.Length + "" + picture.Clicks + (picture.Shaking ? "s" : "") + picture.Hint + ",";
                                        }
                                        Application.DoEvents();
                                        foreach (Form scene in of.OwnedForms) clicks += (scene is Festivals.Scene) + "," + scene.Visible + "," + (Form.ActiveForm == scene) + "," + (scene.Bounds == Screen.FromControl(of).WorkingArea);
                                    }

                                    if (text.Bottom > page.ClientSize.Height || text.Right > page.ClientSize.Width || tabs.RowCount > 1 || tabs.GetTabRect(0).Left < 0 || tabs.GetTabRect(5).Right > tabs.Width) over += code + " " + text.Bounds + tabs.GetTabRect(5) + " ";
                                    Control count = tabs.TabPages[5].Controls["thanks"];
                                    foreach (Control c2 in tabs.TabPages[5].Controls) if (c2.Text.StartsWith("☕") && c2.Left + c2.PreferredSize.Width > count.Left) over += code + " About: the capture count lies over the coffee link ";
                                    Control share = tabs.TabPages[5].Controls["share"];
                                    foreach (string says in new[] { "Could not copy – try again", "✓ Copied – paste it in a chat or email", "Share with a friend" })
                                    {
                                        share.Text = Lang.T(says);
                                        if (share.Left + share.PreferredSize.Width > tabs.TabPages[5].Controls["keys"].Right) over += code + " About: too wide: " + share.Text + " ";
                                    }
                                    Application.DoEvents();
                                    using (Bitmap b = new Bitmap(of.Width, of.Height))
                                    {
                                        of.DrawToBitmap(b, new Rectangle(Point.Empty, of.Size));       // only this window: a screen copy shows whatever lies in front
                                        b.Save(Path.Combine(dir, "selftest-festivals-" + code + ".png"));
                                    }
                                    of.DialogResult = DialogResult.Cancel;
                                    return;
                                }
                        };
                        t.Start();
                        Dialogs.ShowSettings(null, 4);
                    }
                }
                check("Festivals tab fits in every language, each festival on one line", over, "");
                check("Festivals: > and < step through all 36", browse, "Next: Christmas (25 December 2026)|");
                bool left = false;
                foreach (Form of in Application.OpenForms) left |= of is Festivals.Scene;
                check("Three clicks on the festival's picture play its scene; it takes no focus and goes with the window", clicks + "|" + left, "01s2 more clicks,02s1 more click,10,True,True,False,True|False");
                string about = "";
                using (System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 300 })
                {
                    t.Tick += (s, e) =>
                    {
                        foreach (Form of in Application.OpenForms)
                            foreach (Control c in of.Controls)
                            {
                                TabControl tabs = c as TabControl;
                                if (tabs == null) continue;
                                t.Stop();
                                about = tabs.SelectedIndex + "|" + tabs.SelectedTab.Controls.ContainsKey("logo") + "|" + tabs.TabCount;
                                of.DialogResult = DialogResult.Cancel;
                                return;
                            }
                    };
                    t.Start();
                    App.ShowAbout(null);
                }
                check("About opens on the About tab, the last one", about, "5|True|6");
            }
            finally
            {
                Festivals.Today = was; Theme.ForceDark = false; Settings.Set("Theme", mode); Theme.Reset();
                Settings.Set("Language", lang); Settings.Set("FestiveIcon", sw ?? "1");
            }
        }

        /// <summary>1.6: the share link says what really happened; the quick colours are not shown and hidden again on every click.</summary>
        static void V16ShareAndBar(Action<string, string, string> check)
        {
            string lang = Settings.Get("Language", "en"), got = "", copied = "";
            bool works = true;
            Settings.Set("Language", "en");
            using (ToolTip tip = new ToolTip())
            using (LinkLabel l = Dialogs.ShareLink(tip, t => { copied = t; return works; }, 100))
            {
                Action click = () => { typeof(LinkLabel).GetMethod("OnLinkClicked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(l, new object[] { new LinkLabelLinkClickedEventArgs(l.Links[0]) }); got += l.Text + "|"; };
                click();
                for (int until = Environment.TickCount + 3000; l.Text != "Share with a friend" && Environment.TickCount < until; Thread.Sleep(10)) Application.DoEvents();
                got += l.Text + "|";
                works = false; click();
                check("Share with a friend: copied, back after a moment, and says so when it could not copy", got + copied,
                      "✓ Copied – paste it in a chat or email|Share with a friend|Could not copy – try again|SnapMeasure – free screenshot and measuring tool for Windows: " + AppInfo.StoreUrl);
            }
            Settings.Set("Language", lang);

            using (EditorForm f = new EditorForm(Canvas.BlankImage(200, 150, Color.White), "bar"))
            {
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(0, -20000); f.ShowInTaskbar = false;
                f.Show(); Application.DoEvents();
                List<Control> colours = (List<Control>)typeof(EditorForm).GetField("palSwatches", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(f);
                got = "";
                foreach (int width in new[] { 5000, 700 })
                {
                    f.MaximumSize = new Size(6000, 3000); f.Width = width; Application.DoEvents();
                    f.CanvasControl.CurrentTool = Tool.Line; Application.DoEvents();
                    int flips = 0;
                    EventHandler flip = (s, e) => flips++;
                    foreach (Control c in colours) c.VisibleChanged += flip;
                    Mk(f.CanvasControl, Tool.Line, 10, 10, 90, 90); f.CanvasControl.CurrentTool = Tool.Select; f.CanvasControl.Pick(f.CanvasControl.Shapes[0]);
                    foreach (Control c in colours) c.VisibleChanged -= flip;
                    got += colours.TrueForAll(c => c.Visible) + "," + colours.Exists(c => c.Visible) + "," + flips + "|";
                }
                check("Quick colours: shown with room, hidden without, left alone when a shape is picked", got, "True,True,0|False,False,0|");
            }
        }

        /// <summary>1.6 AutoCAD habits: window and crossing, base point, quick distance, centre snap, M2P and the length of a leader's level line.</summary>
        static void V16Cad(Action<string, string, string> check)
        {
            using (Bitmap pic = Canvas.BlankImage(600, 400, Color.White))
            using (EditorForm ed = new EditorForm(pic, "cad"))
            {
                ed.Size = new Size(1300, 900); ed.Show();      // room for the whole picture on every screen: a smaller view moves it
                Canvas cv = ed.CanvasControl;
                Application.DoEvents(); cv.Dpi = 1; cv.Zoom = 1; cv.Pan = new PointF(60, 60);
                cv.SetLock(false); cv.SnapOn = true; cv.OrthoOn = false; cv.DynInput = true;
                cv.Scale = new ScaleInfo { Unit = "mm", Upp = 2, Decimals = 0 };
                Action<string, float, float, int, MouseButtons> raw = (n, x, y, clicks, button) => { Point pan = Point.Round(cv.Pan); cv.Pan = pan; Send(cv, n, new MouseEventArgs(button, clicks, (int)Math.Round(x + pan.X), (int)Math.Round(y + pan.Y), 0)); };      // whole pixels, so a click is exact
                Action<string, float, float> mouse = (n, x, y) => raw(n, x, y, 1, MouseButtons.Left);
                Action<float, float> click = (x, y) => { mouse("OnMouseMove", x, y); mouse("OnMouseDown", x, y); mouse("OnMouseMove", x + 1, y); mouse("OnMouseUp", x + 1, y); };
                Action<float, float> second = (x, y) => { raw("OnMouseDown", x, y, 2, MouseButtons.Left); raw("OnMouseUp", x, y, 1, MouseButtons.Left); };      // the second half of a double-click
                Action<Keys> key = k => Send(cv, "OnKeyDown", new KeyEventArgs(k));
                Action<string> type = t => { foreach (char c in t) Send(cv, "OnKeyPress", new KeyPressEventArgs(c)); };
                Action<bool> dirty = v => typeof(EditorForm).GetField("dirty", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(ed, v);
                Action fresh = () => { cv.CurrentTool = Tool.Select; cv.Shapes.Clear(); cv.Sel.Clear(); };
                Func<string> all = () => string.Join(" ", cv.Shapes.ConvertAll(s => Xy(s.Pts[0]) + "-" + Xy(s.Pts[1])).ToArray());
                string got = "";

                // window and crossing: 0 slanted line, 1 rectangle, 2 locked line, 3 hidden line
                Mk(cv, Tool.Line, 100, 100, 300, 300); Mk(cv, Tool.Rect, 320, 100, 380, 160);
                Mk(cv, Tool.Line, 330, 110, 370, 150).Locked = true; Mk(cv, Tool.Line, 330, 150, 370, 110).Hidden = true;
                foreach (float[] b in new[] { new float[] { 90, 90, 390, 310 }, new float[] { 90, 90, 310, 290 }, new float[] { 310, 120, 390, 170 }, new float[] { 390, 170, 310, 90 }, new float[] { 290, 170, 210, 105 }, new float[] { 290, 260, 200, 240 }, new float[] { 350, 180, 330, 155 } })
                {
                    cv.Sel.Clear(); mouse("OnMouseMove", b[0], b[1]); mouse("OnMouseDown", b[0], b[1]); mouse("OnMouseMove", b[2], b[3]); got += cv.BoxSelect; mouse("OnMouseUp", b[2], b[3]);
                    got += ":" + string.Join("", cv.Sel.ConvertAll(s => cv.Shapes.IndexOf(s).ToString()).ToArray()) + "|";
                }
                check("Box to the right: wholly inside; to the left: touched, not the empty corner of a slanted line; no locked or hidden shapes", got, "1:01|1:|1:|2:1|2:|2:0|2:1|");
                got = "";
                Shape dimOf = Mk(cv, Tool.Dimension, 100, 300, 200, 300, 150, 350), leader = Mk(cv, Tool.Leader, 300, 40, 300, 40, 200, 90);
                leader.Text = "Text";
                Shape cloudy = Mk(cv, Tool.Rect, 420, 250, 560, 350); cloudy.Dash = (int)LineStyle.Cloud; cloudy.Width = 4;
                float outTo = 420; foreach (PointF p in Renderer.CloudOutline(cloudy)) outTo = Math.Min(outTo, p.X);
                got += (outTo < 418) + "," + Canvas.BoxTakes(cloudy, new PointF(outTo + 1, 360), new PointF(400, 240)) + "," + Canvas.BoxTakes(cloudy, new PointF(419, 200), new PointF(600, 390)) + ",";
                Shape tag = Mk(cv, Tool.Cloud, 100, 100, 200, 160, 320, 130), say = Mk(cv, Tool.Bubble, 100, 100, 200, 160, 150, 260); tag.Mode = (int)CloudCallout.TextBox; tag.Text = "A";
                foreach (Shape q in new[] { tag, say }) got += Canvas.BoxTakes(q, new PointF(80, 80), new PointF(220, 180)) + "," + Canvas.BoxTakes(q, new PointF(400, 300), new PointF(q == tag ? 280 : 120, q == tag ? 100 : 220)) + ",";
                Shape framed = Mk(cv, Tool.Text, 100, 100, 200, 140); framed.Text = "A"; framed.Width = 2;
                got += Canvas.BoxTakes(framed, new PointF(97, 80), new PointF(300, 200)) + "," + Canvas.BoxTakes(framed, new PointF(90, 80), new PointF(300, 200)) + ",";
                framed.Dash = (int)LineStyle.Cloud; framed.Width = 3;
                got += Canvas.BoxTakes(framed, new PointF(88, 60), new PointF(300, 200)) + "," + Canvas.BoxTakes(framed, new PointF(70, 60), new PointF(300, 200)) + ",";
                got += Canvas.BoxTakes(dimOf, new PointF(210, 360), new PointF(140, 340)) + "," + Canvas.BoxTakes(dimOf, new PointF(90, 290), new PointF(210, 320)) + ",";
                got += Canvas.BoxTakes(leader, new PointF(215, 95), new PointF(195, 80)) + "," + Canvas.BoxTakes(leader, new PointF(280, 20), new PointF(500, 100));
                check("Box: a cloud by its scallops and callout, a speech bubble with its tail, a text with its frame, a dimension by its drawn line, a leader by its arrow", got, "True,True,False,False,True,False,True,False,True,False,True,True,False,True,False");

                // another window takes the mouse: the box and its hint go
                int told = 0; EventHandler count = (s, e) => told++;
                fresh(); mouse("OnMouseMove", 500, 350); mouse("OnMouseDown", 500, 350); mouse("OnMouseMove", 450, 300); cv.StateChanged += count; got = cv.BoxSelect + ",";
                cv.Capture = false; Send(cv, "OnMouseCaptureChanged", EventArgs.Empty); cv.StateChanged -= count;
                check("Box selection interrupted: the status bar is told", got + cv.BoxSelect + "," + (told > 0), "2,0,True");

                // move: snapped base, exact target, one undo step, back to Select, a double-click on the target is one click
                fresh(); cv.Scale.Upp = 2; Shape line = Mk(cv, Tool.Line, 100, 100, 200, 100); Mk(cv, Tool.Line, 300, 200, 400, 250); Shape held = Mk(cv, Tool.Line, 10, 10, 20, 20); held.Locked = true;
                cv.Sel.Add(line); cv.Sel.Add(held);
                int undo = cv.UndoCount;
                cv.BeginBase(false); got = cv.CurrentTool + ",";
                click(102, 101); second(102, 101); got += cv.Shapes.Count + "," + cv.CurrentTool + ",";
                click(302, 201); second(302, 201);
                got += all() + "|" + (cv.UndoCount - undo) + "," + cv.CurrentTool + "," + cv.IsEditingText + "," + cv.Sel.Count;
                cv.Undo(); got += "|" + all();
                check("Move from base point", got, "MoveBase,3,MoveBase,300,200-400,200 300,200-400,250 10,10-20,20|1,Select,False,2|100,100-200,100 300,200-400,250 10,10-20,20");

                // typed distance, ortho; locked only
                fresh(); cv.Selected = line = Mk(cv, Tool.Line, 100, 100, 200, 100);
                cv.BeginBase(false); click(100, 100); mouse("OnMouseMove", 150, 100); type("100<90"); key(Keys.Enter); got = all();
                cv.BeginBase(false); click(100, 50); cv.OrthoOn = true; click(180, 57); cv.OrthoOn = false; got += "|" + all();
                line.Locked = true; cv.BeginBase(false); got += "|" + cv.CurrentTool;
                check("Move by a typed distance, level under ORTHO, not when locked", got, "100,50-200,50|180,50-280,50|Select");

                // copy: again and again, Ctrl+Z one by one, Esc keeps the selection; a locked shape gives free copies
                cv.BeginBase(true); click(180, 50); click(180, 150); second(180, 150); click(180, 250); click(180, 350);
                got = cv.Shapes.Count + "," + cv.CurrentTool + ","; cv.Undo(); got += cv.Shapes.Count + ","; click(300, 300); got += all();
                key(Keys.Escape); got += "|" + cv.CurrentTool + "," + (cv.Selected == cv.Shapes[0]) + "," + cv.Shapes[0].Locked + cv.Shapes[1].Locked;
                cv.Undo(); got += "," + cv.Shapes.Count;
                cv.BeginBase(true); click(180, 50); raw("OnMouseDown", 200, 80, 1, MouseButtons.Right); raw("OnMouseUp", 200, 80, 1, MouseButtons.Right); got += "," + cv.CurrentTool + cv.Shapes.Count;
                cv.SpaceTapped(); got += "," + cv.CurrentTool;
                check("Copy from base point", got, "4,CopyBase,3,180,50-280,50 180,150-280,150 180,250-280,250 300,300-400,300|Select,True,TrueFalse,3,Select3,Line".Replace("Line", cv.CurrentTool == Tool.CopyBase ? "not a base tool" : cv.CurrentTool.ToString()));
                fresh(); cv.SetLock(true); cv.Selected = Mk(cv, Tool.Line, 100, 100, 200, 100);
                cv.BeginBase(true); click(100, 100); click(550, 100); key(Keys.Escape); got = all();
                foreach (bool copy in new[] { false, true })
                {
                    fresh(); leader = Mk(cv, Tool.Leader, 300, 200, 300, 200, 200, 150); leader.Text = "Text"; cv.Selected = leader;
                    cv.BeginBase(copy); click(200, 150); click(580, 20); key(Keys.Escape);
                    Shape put = cv.Shapes[cv.Shapes.Count - 1]; RectangleF lies = ShapeOps.Bounds(put);
                    got += "|" + cv.Shapes.Count + "," + (put.Pts[0].X - put.Pts[2].X) + "," + (put.Pts[0].Y - put.Pts[2].Y) + "," + (lies.Right <= 600.5f && lies.Top >= -0.5f && put.Pts[2].X > 250);
                }
                fresh(); cv.Selected = Mk(cv, Tool.Line, 100, 100, 200, 100); cv.SetLock(false);
                using (Bitmap b = new Bitmap(cv.Width, cv.Height)) { cv.LoupeOn = false; cv.BeginBase(true); click(200, 100); mouse("OnMouseMove", 300, 300); cv.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); PointF at = cv.ToScr(new PointF(250, 300)); got += "|" + (b.GetPixel((int)at.X, (int)at.Y).ToArgb() != Color.White.ToArgb()); key(Keys.Escape); }
                check("Copy: stays inside the picture; the copy follows the pointer", got, "100,100-200,100 500,100-600,100|1,100,50,True|2,100,50,True|True");
                fresh(); cv.SetLock(true); cv.Selected = Mk(cv, Tool.Line, 500, 100, 600, 100); undo = cv.UndoCount;
                cv.BeginBase(true); click(500, 100); click(540, 100); got = cv.Shapes.Count + "," + (cv.UndoCount - undo) + "," + cv.CurrentTool + "|";
                click(300, 100); click(300, 100); got += all(); key(Keys.Escape); cv.SetLock(false);
                check("Copy: none exactly on top of the original or of another copy", got, "1,0,CopyBase|500,100-600,100 300,100-400,100");

                // quick distance: nothing stays, F12 off or not
                fresh(); undo = cv.UndoCount; dirty(false); cv.SnapOn = false;
                key(Keys.D | Keys.Shift); got = cv.CurrentTool + ",";
                click(100, 100); click(140, 70); second(140, 70); got += cv.MeasuredText + "|" + cv.MeasuredLength;
                click(10, 10); got += "|" + (cv.MeasuredText == null); click(20, 10); key(Keys.Escape);
                got += "|" + cv.CurrentTool + "," + (cv.MeasuredText == null) + "," + cv.Shapes.Count + "," + (cv.UndoCount - undo) + "," + ed.UnsavedWork;
                check("Quick distance: measures and leaves nothing behind", got, "Dist,100 mm  |  ΔX 80  ΔY 60  ∠ " + (36.87).ToString("N1") + "°|100 mm|True|Select,True,0,0,False");
                dirty(false);

                // centre snap
                cv.SnapOn = true; fresh();
                Mk(cv, Tool.Arc, 100, 200, 150, 150, 200, 200); Mk(cv, Tool.Polygon, 300, 100, 390, 100, 300, 190); Mk(cv, Tool.PolyDraw, 400, 300, 490, 300, 400, 390); Mk(cv, Tool.Ellipse, 20, 300, 80, 340);
                got = ""; cv.CurrentTool = Tool.Line;
                foreach (PointF at in new[] { new PointF(152, 201), new PointF(331, 129), new PointF(431, 329), new PointF(52, 321) }) { click(at.X, at.Y); got += Xy(cv.creating.Pts[0]) + "|"; key(Keys.Escape); }
                check("Snap to the centre of an arc, a closed outline and an oval; an open line has none", got, "150,200|330,130|431,329|50,320|");

                // M2P: the first and the second point, for a line, a rectangle and an angle; the drawing goes on
                fresh(); cv.SnapOn = false; cv.CurrentTool = Tool.Line;
                cv.BeginM2P(); click(100, 100); click(200, 200); got = Xy(cv.creating.Pts[0]) + "," + cv.Shapes.Count + "," + cv.MidOfTwo + "|";
                mouse("OnMouseMove", 300, 100); cv.BeginM2P(); click(300, 100); second(300, 100); click(400, 200); second(400, 200); got += all() + "|";
                fresh(); cv.CurrentTool = Tool.Rect; cv.BeginM2P(); click(100, 100); click(200, 200); mouse("OnMouseMove", 300, 300); cv.BeginM2P(); click(300, 300); click(400, 340); got += all() + "|";
                fresh(); cv.CurrentTool = Tool.Angle; click(100, 100); cv.BeginM2P(); click(200, 100); click(240, 100); click(220, 200); got += cv.Shapes.Count + ":" + Xy(cv.Shapes[0].Pts[1]) + "|";
                fresh(); cv.Selected = Mk(cv, Tool.Line, 100, 100, 200, 100); cv.BeginBase(true); click(100, 100); cv.BeginM2P(); click(100, 200); click(100, 300); got += all();
                // Dimension: the middle of a line is a point, not a click on that line; ORTHO leaves a picked middle where it is
                fresh(); Mk(cv, Tool.Line, 100, 100, 300, 100); cv.CurrentTool = Tool.Dimension; cv.BeginM2P(); click(100, 100); click(300, 100); got += "|" + cv.Shapes.Count + ":" + (cv.creating == null ? "none" : Xy(cv.creating.Pts[0]));
                fresh(); cv.CurrentTool = Tool.Line; cv.OrthoOn = true; click(100, 100); cv.BeginM2P(); click(200, 200); click(400, 220); cv.OrthoOn = false; got += "|" + all();
                check("Mid between 2 points feeds the tool in use once", got, "150,150,0,0|150,150-350,150|150,150-350,320|1:220,100|100,100-200,100 100,250-200,250|1:200,100|100,100-300,210");
                fresh(); cv.CurrentTool = Tool.Line; click(100, 100); mouse("OnMouseMove", 300, 200);
                key(Keys.M); type("m"); key(Keys.D2); type("2"); key(Keys.P); type("p"); got = cv.Typed + "," + cv.CurrentTool; key(Keys.Enter); got += "," + cv.MidOfTwo;
                key(Keys.Escape); got += "," + cv.MidOfTwo + "," + (cv.creating != null);
                key(Keys.M); cv.MWaited(); got += "|" + cv.CurrentTool; cv.CurrentTool = Tool.Calibrate; cv.BeginM2P(); got += "," + cv.MidOfTwo;
                fresh(); cv.CurrentTool = Tool.Line; click(100, 100); mouse("OnMouseMove", 300, 200);
                key(Keys.M); type("m"); key(Keys.D2); type("2"); key(Keys.Back); type("12"); got += "|" + cv.Typed; key(Keys.Escape); key(Keys.Escape);
                cv.SetLock(true); cv.BeginM2P(); click(100, 100); mouse("OnMouseMove", -40, 300); got += "|" + Xy(cv.M2PSecond); click(-40, 300); got += "|" + Xy(cv.creating.Pts[0]); key(Keys.Escape); cv.SetLock(false);
                fresh(); cv.CurrentTool = Tool.Line; click(100, 100); mouse("OnMouseMove", 300, 200); key(Keys.M); type("m"); click(300, 200);
                string quick = cv.CurrentTool + "," + cv.Shapes.Count + "," + (cv.creating == null ? "none" : cv.creating.Kind + " " + Xy(cv.creating.Pts[0])); key(Keys.Escape);
                check("M and a quick click: the click is the first corner of the area", quick, "Area,0,Area 300,200");
                quick = "";
                foreach (Keys own in new[] { Keys.M, Keys.P })
                {
                    fresh(); cv.CurrentTool = own == Keys.M ? Tool.Area : Tool.Polygon; click(100, 100); click(300, 100); click(300, 200); mouse("OnMouseMove", 100, 250);
                    key(own); if (cv.Typed == "m") cv.MWaited(); quick += (cv.creating == null ? 0 : cv.creating.Pts.Count) + ","; click(100, 250); key(Keys.Enter); quick += cv.Shapes.Count + ":" + (cv.Shapes.Count > 0 ? cv.Shapes[0].Pts.Count : 0) + "|";
                }
                int areaMode = cv.Styles[Tool.Area].Mode;
                foreach (Keys[] two in new[] { new[] { Keys.Q, Keys.M }, new[] { Keys.M, Keys.Q } })       // one tool, two modes
                {
                    fresh(); key(two[0]); click(100, 100); click(300, 100); click(300, 200); mouse("OnMouseMove", 100, 250);
                    key(two[1]); if (cv.Typed == "m") cv.MWaited(); quick += cv.creating.Pts.Count + "," + cv.creating.Mode + "=" + cv.Styles[Tool.Area].Mode + "|"; key(Keys.Escape);
                }
                cv.Styles[Tool.Area].Mode = areaMode;
                foreach (Keys own in new[] { Keys.B, Keys.H })       // the style bar never says Pixelate while a highlight is drawn
                {
                    fresh(); cv.CurrentTool = Tool.Highlight; Shape focus = cv.Styles[Tool.Highlight]; focus.Form = (int)HighlightForm.Perimeter; focus.Mode = (int)HighlightMode.Spotlight;
                    click(100, 100); click(300, 100); click(300, 200); mouse("OnMouseMove", 100, 250);
                    key(own); quick += cv.creating.Pts.Count + "," + cv.creating.Mode + "=" + focus.Mode + "," + cv.creating.Form + "=" + focus.Form + "|"; key(Keys.Escape);
                }
                cv.CurrentTool = Tool.Select; cv.CurrentTool = Tool.Highlight;
                check("The key of the tool in use leaves the outline being drawn alone", quick, string.Format("4,1:4|4,1:4|4,2=2|4,0=0|4,{0}={0},{1}={1}|4,{0}={0},{1}={1}|", (int)HighlightMode.Spotlight, (int)HighlightForm.Perimeter));
                fresh(); cv.CurrentTool = Tool.Line; click(100, 100); mouse("OnMouseMove", 300, 200); key(Keys.M); type("m"); key(Keys.D2); type("2"); key(Keys.P); type("p");
                click(200, 200); quick = cv.MidOfTwo + "," + cv.Typed + "|"; click(400, 200); quick += all(); key(Keys.Escape);
                check("m2p and a click without Enter: the click is the first of the two points", quick, "2,|100,100-300,200");
                check("m2p can be typed; Esc keeps the drawing; M alone is still Area", got, "m2p,Line,1,0,True|Area,0|12|0,300|50,200");

                // the level piece of a leader
                fresh(); leader = Mk(cv, Tool.Leader, 300, 200, 300, 200, 100, 100); leader.Text = "Text"; cv.Selected = leader;
                PointF knob = Renderer.LeaderPath(leader)[1], end = Renderer.LeaderPath(leader)[2];
                mouse("OnMouseMove", knob.X, knob.Y); mouse("OnMouseDown", knob.X, knob.Y); mouse("OnMouseMove", end.X - 80, 260); mouse("OnMouseUp", end.X - 80, 260);
                Shape back = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(cv.Shapes))[0];
                got = Math.Round(end.X - Renderer.LeaderPath(leader)[1].X) + "," + Math.Round(end.X - Renderer.LeaderPath(back)[1].X) + "," + (Renderer.LeaderPath(leader)[1].Y == knob.Y) + "," + Xy(leader.Pts[2]);
                cv.Undo(); got += "," + (cv.Shapes[0].Landing == 0);
                back.Landing = 30; cv.Shapes.Clear(); cv.Shapes.Add(back); cv.Selected = back; cv.ScaleSelection(2f); got += "," + back.Landing;
                check("Leader: a knob sets the length of its level line; saved, undone and scaled", got, "80,80,True,100,100,True,60");
                foreach (string q in new[] { "base point", "dist", "quick measure" }) got = (q == "base point" ? "" : got + "|") + ToolSearch.Match(ed.SearchEntries(), q, 9).ConvertAll(x => x.Name)[0];
                check("Search finds the base point commands and Quick distance", got, "Move from base point|Quick distance|Quick distance");
                dirty(false);
            }
        }

        static void V16HandTest(Action<string, string, string> check)
        {
            string seen = "not shown";
            using (EditorForm f = new EditorForm(Canvas.BlankImage(200, 150, Color.White), "panel"))
            using (System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 200 })
            {
                t.Tick += (s, e) =>
                {
                    foreach (Form d in Application.OpenForms)
                        if (d.Text == Lang.T("Open PDF page") || d.Text == Lang.T("Drawing scales"))
                        {
                            Rectangle a = Screen.FromControl(d).WorkingArea;
                            seen = (Math.Abs(d.Left + d.Width / 2 - a.Left - a.Width / 2) < 20 && Math.Abs(d.Top + d.Height / 2 - a.Top - a.Height / 2) < 20) ? "middle" : d.Bounds + " on " + a;
                            d.DialogResult = DialogResult.Cancel;
                            return;
                        }
                };
                t.Start();
                int page, dpi;
                Dialogs.PdfPage(null, "plan.pdf", 3, out page, out dpi);
                check("Open PDF page without a window: middle of the screen", seen, "middle");

                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(0, -20000); f.ShowInTaskbar = false;
                f.Show();
                Application.DoEvents();
                Button b = null;
                Action<Control> find = null;
                find = c => { foreach (Control x in c.Controls) { if (x is Button && x.Text == Lang.T("Drawing scales…")) b = (Button)x; find(x); } };
                find(f);
                b.Select();
                seen = "not shown";
                b.PerformClick();
                Application.DoEvents();
                Control at = f;
                while (at is ContainerControl && ((ContainerControl)at).ActiveControl != null) at = ((ContainerControl)at).ActiveControl;
                check("Drawing scales: tool keys work once it closes", (seen != "not shown") + " " + (at == f.CanvasControl), "True True");
                f.Close();
            }
        }

        /// <summary>When the Print Screen hint shows: the Windows switch (on, off, never set) with the build, the keys, seen and Hide.</summary>
        static void V143PrtSc(Action<string, string, string> check)
        {
            string r = "";
            foreach (bool b in new bool[] { PrtScHint.Needed(true, null), PrtScHint.Needed(false, null), PrtScHint.Needed(true, "seen"), PrtScHint.Needed(true, "hidden") })
                r += b ? "y" : "n";
            check("Print Screen hint: only when the key was refused (shown, not refused, seen, hidden)", r, "ynyn");
        }

        /// <summary>The Print Screen line in About, forced on: light, dark and Korean. It must fit: the link and Hide side by side
        /// inside the tab, and above the shortcut list.</summary>
        static void V143PrtScAbout(Action<string, string, string> check, string dir)
        {
            string was = Settings.Get("Language", "en"), seen = "";
            PrtScHint.Force = true;
            try
            {
                foreach (string look in new string[] { "light", "dark", "ko" })
                {
                    Theme.ForceDark = look == "dark";
                    Settings.Set("Language", look == "ko" ? "ko" : "en");
                    string name = look;
                    using (System.Windows.Forms.Timer go = new System.Windows.Forms.Timer { Interval = 400 })
                    {
                        go.Tick += (s, e) =>
                        {
                            go.Stop();
                            foreach (Form of in Application.OpenForms)
                            {
                                Control[] a = of.Controls.Find("prtsc", true), h = of.Controls.Find("prthide", true), k = of.Controls.Find("keys", true);
                                if (a.Length == 0 || h.Length == 0 || k.Length == 0) continue;
                                bool fits = a[0].Visible && h[0].Visible && a[0].Right < h[0].Left && h[0].Right <= k[0].Right && a[0].Bottom <= k[0].Top;
                                seen += fits ? "y" : "n";
                                using (Bitmap b = new Bitmap(of.Width, of.Height))
                                {
                                    of.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                                    b.Save(Path.Combine(dir, "selftest-about-" + name + ".png"));
                                }
                                of.Close();
                            }
                        };
                        go.Start();
                        Dialogs.ShowSettings(null, 5);
                    }
                }
            }
            finally { PrtScHint.Force = false; Theme.ForceDark = false; Settings.Set("Language", was); }
            check("About: the Print Screen line fits (light, dark, Korean)", seen, "yyy");
        }

        /// <summary>A pile of open lines is refused at once, not worked on for minutes.</summary>
        static void V143FillCap(Action<string, string, string> check)
        {
            List<KeyValuePair<List<PointF>, float>> lines = new List<KeyValuePair<List<PointF>, float>>();
            for (int i = 0; i < 6000; i++)
            {
                float x = (i % 100) * 20, y = (i / 100) * 20;
                lines.Add(new KeyValuePair<List<PointF>, float>(new List<PointF> { new PointF(x, y), new PointF(x + 8, y + 3), new PointF(x + 12, y + 9) }, 2f));
            }
            string why;
            Stopwatch w = Stopwatch.StartNew();
            List<List<PointF>> r = Regions.FillOutline(lines, new PointF(-50, -50), 4, out why);
            check("Fill: a pile of open lines is refused quickly", (r == null) + "|" + why + "|" + (w.ElapsedMilliseconds < 2000), "True|That area is too complicated to fill|True");
        }

        /// <summary>Ctrl+Plus+arrow adds room on one side, Ctrl+Minus+arrow takes it away (never past the picture); Enter zooms to the selection.</summary>
        static void V143Side(Action<string, string, string> check)
        {
            using (Bitmap pic = Canvas.BlankImage(400, 300, Color.White))
            using (EditorForm ed = new EditorForm(pic, "side"))
            {
                Canvas cv = ed.CanvasControl;
                ed.SideCanvas(Keys.Left, true); ed.SideCanvas(Keys.Down, true);
                string grown = cv.Image.Width + "x" + cv.Image.Height + "|" + string.Join(",", Array.ConvertAll(cv.AddedRoom, v => v.ToString()));
                ed.SideCanvas(Keys.Left, false); ed.SideCanvas(Keys.Right, false);     // the right has no added room: stays
                string back = cv.Image.Width + "x" + cv.Image.Height + "|" + string.Join(",", Array.ConvertAll(cv.AddedRoom, v => v.ToString()));
                check("Canvas: one side with Ctrl+Plus/Minus + arrow", grown + "|" + back, "410x310|10,0,0,10|400x310|0,0,0,10");
                Shape r = cv.Styles[Tool.Rect].Clone(); r.Pts.Clear(); r.Pts.Add(new PointF(100, 100)); r.Pts.Add(new PointF(140, 130));
                cv.Shapes.Add(r); cv.SelectShape(r);
                float before = cv.Zoom;
                cv.ZoomToSelection();
                check("Zoom to the selected item", (cv.Zoom > before * 2).ToString(), "True");
            }
        }

        /// <summary>Every tool's shape: made, drawn onto a picture, hit-tested, saved and loaded; with timings in selftest-tools.txt.</summary>
        static void V143Tools(Action<string, string, string> check, string dir)
        {
            StringBuilder rep = new StringBuilder("tool | style | draw ms (1600x1200) | 300 copies ms | hit us | save+load ms | round trip" + Environment.NewLine);
            string bad = "";
            using (Bitmap pic = Canvas.BlankImage(1600, 1200, Color.White))
            using (EditorForm ed = new EditorForm(pic, "tools"))
            {
                Canvas cv = ed.CanvasControl;
                int runs = 12;
                Stopwatch sw = new Stopwatch();
                Func<Bitmap> flat = () => cv.Flatten(Color.White);
                using (flat()) { }
                sw.Restart(); for (int i = 0; i < runs; i++) using (flat()) { }
                double baseMs = sw.Elapsed.TotalMilliseconds / runs;
                rep.AppendLine("(empty picture draws in " + baseMs.ToString("0.0") + " ms)");
                foreach (Tool t in Enum.GetValues(typeof(Tool)))
                {
                    if (t == Tool.Select || !cv.Styles.ContainsKey(t)) { rep.AppendLine(t + " | no shape style"); continue; }
                    try
                    {
                        cv.Shapes.Clear();
                        Shape s = Mk(cv, t, 300, 300, 700, 380, 560, 700, 260, 560);
                        if (s.Kind == ShapeKind.Text || s.Kind == ShapeKind.Note || s.Kind == ShapeKind.Bubble || s.Kind == ShapeKind.Stamp || s.Kind == ShapeKind.Cloud) s.Text = "Test text";
                        using (Bitmap a = flat()) { }
                        sw.Restart(); for (int i = 0; i < runs; i++) using (flat()) { }
                        double ms = sw.Elapsed.TotalMilliseconds / runs;
                        for (int i = 1; i < 300; i++) { Shape c2 = s.Clone(); c2.Offset((i % 20) * 10, (i / 20) * 10); cv.Shapes.Add(c2); }
                        sw.Restart(); for (int i = 0; i < 3; i++) using (flat()) { }
                        double manyMs = sw.Elapsed.TotalMilliseconds / 3;
                        while (cv.Shapes.Count > 1) cv.Shapes.RemoveAt(cv.Shapes.Count - 1);
                        PointF mid = new PointF(s.Pts[0].X, s.Pts[0].Y);
                        sw.Restart(); bool hit = false; for (int i = 0; i < 2000; i++) hit = ShapeOps.Hit(s, mid, 6f);
                        double hitUs = sw.Elapsed.TotalMilliseconds * 1000 / 2000;
                        string pj = Path.Combine(dir, "selftest-tool.snapm");
                        sw.Restart();
                        ProjectFile.Save(pj, pic, new List<Shape> { s }, new ScaleInfo());
                        List<Shape> got = new List<Shape>(); ProjectExtras gx;
                        using (ProjectFile.Load(pj, got, new ScaleInfo(), out gx)) { }
                        double saveMs = sw.Elapsed.TotalMilliseconds;
                        string rt = got.Count == 1 && got[0].Kind == s.Kind ? "ok" : "LOST";
                        rep.AppendLine(t + " | " + s.Kind + " | " + ms.ToString("0.0") + " | " + manyMs.ToString("0") + " | " + hitUs.ToString("0.0") + " | " + saveMs.ToString("0") + " | " + rt + (hit ? " (hit)" : ""));
                        if (rt != "ok") bad += t + " ";
                    }
                    catch (Exception ex) { rep.AppendLine(t + " | EXCEPTION " + ex.GetType().Name + ": " + ex.Message); bad += t + "! "; }
                }
                cv.Shapes.Clear();
            }
            File.WriteAllText(Path.Combine(dir, "selftest-tools.txt"), rep.ToString());
            check("Every tool's shape draws, hit-tests, saves and loads (see selftest-tools.txt)", bad.Trim(), "");
        }

        /// <summary>Calls a canvas mouse or key handler the way Windows does.</summary>
        static void Send(Canvas cv, string method, object args)
        {
            typeof(Canvas).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(cv, new object[] { args });
        }

        static string Xy(PointF p) { return Math.Round(p.X, 1).ToString(CultureInfo.InvariantCulture) + "," + Math.Round(p.Y, 1).ToString(CultureInfo.InvariantCulture); }

        static bool Near(PointF p, float x, float y) { return Math.Abs(p.X - x) < 1.5f && Math.Abs(p.Y - y) < 1.5f; }

        /// <summary>1.5.0 Store reports: Windows closing the app (restart, update) must not ask anything – that was recorded
        /// as a hang – and a pasted picture sticking out of a locked picture must not jump when dragged.</summary>
        static void V150Store(Action<string, string, string> check)
        {
            using (Bitmap pic = Canvas.BlankImage(600, 400, Color.White))
            using (Bitmap paste = Canvas.BlankImage(300, 200, Color.Gold))
            using (EditorForm ed = new EditorForm(pic, "1.5.0 store"))
            {
                ed.Show();
                Canvas cv = ed.CanvasControl;
                Application.DoEvents(); cv.Zoom = 1; cv.Pan = new PointF(60, 60);
                Func<float, float, MouseEventArgs> at = (px, py) => { PointF pan = cv.Pan; return new MouseEventArgs(MouseButtons.Left, 1, (int)Math.Round(px * cv.Zoom + pan.X), (int)Math.Round(py * cv.Zoom + pan.Y), 0); };

                // lock on, a picture pasted half over the right edge (the lock cuts it there), dragged 10 px
                cv.SetLock(true);
                cv.InsertImage((Bitmap)paste.Clone(), new PointF(550, 200));
                Shape p = cv.Shapes[cv.Shapes.Count - 1];
                float x0 = p.Pts[0].X;
                Send(cv, "OnMouseMove", at(500, 200)); Send(cv, "OnMouseDown", at(500, 200));
                Send(cv, "OnMouseMove", at(505, 200)); Send(cv, "OnMouseMove", at(510, 200)); Send(cv, "OnMouseUp", at(510, 200));
                check("Locked: a pasted picture over the edge moves with the pointer", x0 + "|" + p.Pts[0].X, "400|410");
                // its middle still stays on the picture
                Send(cv, "OnMouseMove", at(510, 200)); Send(cv, "OnMouseDown", at(510, 200));
                Send(cv, "OnMouseMove", at(900, 200)); Send(cv, "OnMouseUp", at(900, 200));
                check("Locked: a pasted picture's middle stays on the picture", ShapeOps.Center(p).X.ToString(CultureInfo.InvariantCulture), "600");
                cv.SetLock(false);

                // closing with an unsaved drawing: you are asked; Windows closing is not asked and the drawing is kept
                typeof(EditorForm).GetField("dirty", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(ed, true);
                string was = Settings.Get("Remember", "1");
                Settings.Set("Remember", "0");          // even with Recent files off
                bool asked = false;
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = 150;
                t.Tick += (s, e) => { foreach (Form f in Application.OpenForms) if (f.Modal) { asked = true; f.Close(); return; } };
                t.Start();
                System.Reflection.MethodInfo closing = typeof(EditorForm).GetMethod("OnFormClosing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                FormClosingEventArgs you = new FormClosingEventArgs(CloseReason.UserClosing, false);
                closing.Invoke(ed, new object[] { you });
                bool askedYou = asked;
                asked = false;
                int kept = Directory.Exists(Recent.ClosedFolder) ? Directory.GetFiles(Recent.ClosedFolder, "*.snapm").Length : 0;
                FormClosingEventArgs win = new FormClosingEventArgs(CloseReason.WindowsShutDown, false);
                closing.Invoke(ed, new object[] { win });
                t.Stop(); t.Dispose();
                int keptAfter = Directory.Exists(Recent.ClosedFolder) ? Directory.GetFiles(Recent.ClosedFolder, "*.snapm").Length : 0;
                Settings.Set("Remember", was);
                // nothing may ask again when the test window is closed later (without the fix it was still "unsaved")
                typeof(EditorForm).GetField("dirty", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(ed, false);
                check("Closing: you are asked, Windows is not and the drawing is kept",
                      askedYou + "|" + you.Cancel + "|" + asked + "|" + win.Cancel + "|" + (keptAfter - kept), "True|True|False|False|1");
            }

            // Windows closing 6 unsaved drawings at once: all 6 are kept (only 5 are kept on a normal close)
            int before = Recent.Closed().Count, many = Recent.MaxClosed + 1;
            for (int i = 0; i < many; i++)
                using (Bitmap pic = Canvas.BlankImage(200, 100, Color.White))
                using (EditorForm ed = new EditorForm(pic, "restart " + i))
                {
                    Mk(ed.CanvasControl, Tool.Rect, 10, 10, 50, 50);
                    typeof(EditorForm).GetField("dirty", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(ed, true);
                    ed.KeepClosed(true);
                    typeof(EditorForm).GetField("dirty", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(ed, false);
                }
            check("Windows closing 6 unsaved drawings keeps all 6", (Recent.Closed().Count - before).ToString(), many.ToString());
            Recent.Trim();

            // Recent files off and the drawing already saved: a restart keeps nothing (only unsaved work is kept then)
            string remember = Settings.Get("Remember", "1");
            Settings.Set("Remember", "0");
            before = Recent.Closed().Count;
            using (Bitmap pic = Canvas.BlankImage(200, 100, Color.White))
            using (EditorForm ed = new EditorForm(pic, "saved, not remembered"))
            {
                Mk(ed.CanvasControl, Tool.Rect, 10, 10, 50, 50);       // not marked unsaved
                ed.KeepClosed(true);
            }
            Settings.Set("Remember", remember);
            check("Recent off: a restart keeps no copy of a saved drawing", (Recent.Closed().Count - before).ToString(), "0");
        }

        /// <summary>1.4.4 drawing: line snaps, typed length and angle, marker alignment, calibration check, the capture menu.</summary>
        static void V144Drawing(Action<string, string, string> check)
        {
            List<PointF[]> segs = new List<PointF[]> { new[] { new PointF(0, 100), new PointF(200, 100) }, new[] { new PointF(60, 0), new PointF(60, 200) } };
            Canvas.SnapKind k; PointF? near;
            PointF? x = Canvas.FindLineSnap(segs, new PointF(63, 103), null, 9, out k, out near);
            check("Snap: intersection", k + " " + Xy(x.Value), "Intersect 60,100");
            x = Canvas.FindLineSnap(segs, new PointF(103, 102), null, 9, out k, out near);
            check("Snap: midpoint", k + " " + Xy(x.Value), "Mid 100,100");
            x = Canvas.FindLineSnap(segs, new PointF(152, 103), new PointF(150, 40), 9, out k, out near);
            check("Snap: perpendicular", k + " " + Xy(x.Value), "Perp 150,100");
            x = Canvas.FindLineSnap(segs, new PointF(170, 104), null, 9, out k, out near);
            check("Snap: nearest", x.HasValue + " " + Xy(near.Value), "False 170,100");
            check("Snap: angle to the touched line",
                  Canvas.TouchAngle(segs, new PointF(150, 100), new PointF(150, 40)) + "|" + Math.Round(Canvas.TouchAngle(segs, new PointF(0, 100), new PointF(50, 50)).Value) + "|" + Canvas.TouchAngle(segs, new PointF(300, 300), new PointF(310, 310)).HasValue,
                  "90|45|False");
            PointF from = new PointF(100, 100), mouse = new PointF(130, 140);
            check("Typed length and angle",
                  Xy(Canvas.TypedPoint("100", from, mouse, 2)) + " " + Xy(Canvas.TypedPoint("100<90", from, mouse, 2)) + " " + Xy(Canvas.TypedPoint("<0", from, mouse, 2)) + " " + Xy(Canvas.TypedPoint("<", from, mouse, 2)),
                  "130,140 100,50 150,100 130,140");
            PointF[] tb = Canvas.TypedBox("100x50", from, new PointF(90, 90), 2, false), tc = Canvas.TypedBox("40", from, mouse, 2, true);
            check("Typed rectangle and circle size", Xy(tb[0]) + " " + Xy(tb[1]) + " " + Xy(tc[0]) + " " + Xy(tc[1]) + " " + Canvas.BoxReadable("1x2x3") + Canvas.BoxReadable("1200x") + Canvas.BoxReadable("12.5") + Canvas.BoxReadable("1,200"),
                  "100,100 50,75 90,90 110,110 FalseFalseTrueFalse");
            check("A typed size or length too big to draw is refused",
                  Canvas.BoxReadable("5000x3000", 0.01) + "|" + Canvas.BoxReadable("99999999", 0.01) + "|" + Canvas.TypedReadable("99999999", 0.01) + "|" + Canvas.TypedReadable("9999<45", 0.01),
                  "True|False|False|True");
            check("Calibration error", Canvas.CalibrationError(1008, 1000).ToString("0.0", CultureInfo.InvariantCulture), "0.8");

            using (Bitmap pic = Canvas.BlankImage(600, 400, Color.White))
            using (EditorForm ed = new EditorForm(pic, "1.4.4"))
            {
                ed.Show();
                Canvas cv = ed.CanvasControl;
                Application.DoEvents(); cv.Zoom = 1; cv.Pan = new PointF(60, 60);
                Func<float, float, MouseEventArgs> at = (px, py) => { PointF pan = cv.Pan; return new MouseEventArgs(MouseButtons.Left, 1, (int)Math.Round(px * cv.Zoom + pan.X), (int)Math.Round(py * cv.Zoom + pan.Y), 0); };
                // 1.6: with the chain on, a finished dimension starts the next one at its end
                cv.ChainDims = true;
                cv.CurrentTool = Tool.Dimension;
                Send(cv, "OnMouseDown", at(100, 350)); Send(cv, "OnMouseUp", at(100, 350));
                Send(cv, "OnMouseMove", at(200, 350)); Send(cv, "OnMouseDown", at(200, 350)); Send(cv, "OnMouseUp", at(200, 350));
                Send(cv, "OnMouseMove", at(300, 350)); Send(cv, "OnMouseDown", at(300, 350)); Send(cv, "OnMouseUp", at(300, 350));
                check("1.6 chain dimensions by clicks", cv.Shapes.Count + "|" + (cv.Shapes.Count >= 2 && Near(cv.Shapes[1].Pts[0], 200, 350) && Near(cv.Shapes[1].Pts[1], 300, 350)), "2|True");
                cv.ChainDims = false; cv.CurrentTool = Tool.Select; cv.Shapes.Clear(); cv.Sel.Clear();
                cv.CurrentTool = Tool.Line;
                // click, move, click (no drag), then type the length of a second line
                Send(cv, "OnMouseDown", at(100, 100)); Send(cv, "OnMouseUp", at(100, 100));
                Send(cv, "OnMouseMove", at(200, 100)); Send(cv, "OnMouseDown", at(200, 100)); Send(cv, "OnMouseUp", at(200, 100));
                Shape one = cv.Shapes.Count == 1 ? cv.Shapes[0] : null;
                check("Line: click, move, click", one == null ? cv.Shapes.Count + " shapes" : (Near(one.Pts[0], 100, 100) && Near(one.Pts[1], 200, 100)).ToString(), "True");
                cv.CurrentTool = Tool.Line;
                Send(cv, "OnMouseDown", at(300, 300)); Send(cv, "OnMouseUp", at(300, 300)); Send(cv, "OnMouseMove", at(350, 300));
                foreach (char c in "80<90") Send(cv, "OnKeyPress", new KeyPressEventArgs(c));
                Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Enter));
                check("Line: typed length and angle", cv.Shapes.Count == 2 ? Xy(new PointF((float)Math.Round(cv.Shapes[1].Pts[1].X - cv.Shapes[1].Pts[0].X), (float)Math.Round(cv.Shapes[1].Pts[1].Y - cv.Shapes[1].Pts[0].Y))) : cv.Shapes.Count + " shapes", "0,-80");
                // 1.5.0: rectangle by click, move up-left, typed size; oval around its first click, one number = circle
                cv.CurrentTool = Tool.Rect;
                Send(cv, "OnMouseDown", at(400, 300)); Send(cv, "OnMouseUp", at(400, 300)); Send(cv, "OnMouseMove", at(350, 250));
                foreach (char c in "120x80")
                {
                    if (c == 'x') Send(cv, "OnKeyDown", new KeyEventArgs(Keys.X));      // the X key types, it does not pick the Cut-out tool
                    Send(cv, "OnKeyPress", new KeyPressEventArgs(c));
                }
                Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Enter));
                RectangleF rr = cv.Shapes.Count == 3 ? Geo.Rect(cv.Shapes[2].Pts[0], cv.Shapes[2].Pts[1]) : RectangleF.Empty;
                check("Rectangle: click, typed width,height", cv.Shapes.Count + " " + Near(rr.Location, 280, 220) + " " + Xy(new PointF(rr.Width, rr.Height)), "3 True 120,80");
                cv.CurrentTool = Tool.Ellipse;
                Send(cv, "OnMouseDown", at(500, 100)); Send(cv, "OnMouseUp", at(500, 100)); Send(cv, "OnMouseMove", at(560, 100));
                foreach (char c in "60") Send(cv, "OnKeyPress", new KeyPressEventArgs(c));
                Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Enter));
                RectangleF er = cv.Shapes.Count == 4 ? Geo.Rect(cv.Shapes[3].Pts[0], cv.Shapes[3].Pts[1]) : RectangleF.Empty;
                check("Circle: typed diameter around the first click", cv.Shapes.Count + " " + Near(er.Location, 470, 70) + " " + Xy(new PointF(er.Width, er.Height)), "4 True 60,60");
                cv.CurrentTool = Tool.Rect;      // no typing: the second click ends it
                Send(cv, "OnMouseDown", at(100, 300)); Send(cv, "OnMouseUp", at(100, 300));
                Send(cv, "OnMouseMove", at(150, 340)); Send(cv, "OnMouseDown", at(150, 340)); Send(cv, "OnMouseUp", at(150, 340));
                check("Rectangle: click, move, click", cv.Shapes.Count == 5 ? Near(cv.Shapes[4].Pts[1], 150, 340).ToString() : cv.Shapes.Count + " shapes", "True");

                // Polygon and Polyline snap to the end of a line already drawn
                string poly3 = "";
                foreach (Tool pt in new[] { Tool.Polygon, Tool.PolyDraw })
                {
                    cv.Shapes.Clear(); Mk(cv, Tool.Line, 100, 100, 200, 100);
                    cv.CurrentTool = pt;
                    Send(cv, "OnMouseMove", at(203, 104));
                    Send(cv, "OnMouseDown", at(203, 104)); Send(cv, "OnMouseUp", at(203, 104));
                    Send(cv, "OnMouseMove", at(260, 160)); Send(cv, "OnMouseDown", at(260, 160)); Send(cv, "OnMouseUp", at(260, 160));
                    Shape ps = cv.CreatingShape;
                    poly3 += (ps != null && ps.Pts.Count > 0 ? Xy(ps.Pts[0]) : "none") + ";";
                    cv.CurrentTool = Tool.Select;      // leaves the unfinished shape
                }
                check("Polygon and Polyline snap to the end of a line", poly3, "200,100;200,100;");

                // markers snap to a guide, then line up and space out
                cv.Shapes.Clear(); cv.VGuides.Add(150); if (!cv.ShowRulers) cv.ShowRulers = true;
                Application.DoEvents(); cv.Zoom = 1; cv.Pan = new PointF(60, 60);
                cv.CurrentTool = Tool.Counter;
                Send(cv, "OnMouseDown", at(153, 100)); Send(cv, "OnMouseUp", at(153, 100));
                Send(cv, "OnMouseDown", at(210, 120)); Send(cv, "OnMouseUp", at(210, 120));
                Send(cv, "OnMouseDown", at(400, 150)); Send(cv, "OnMouseUp", at(400, 150));
                check("Marker placed on a guide", cv.Shapes[0].Pts[0].X.ToString(CultureInfo.InvariantCulture), "150");
                cv.Sel.Clear(); cv.Sel.AddRange(cv.Shapes);
                cv.ArrangeMarkers(0, cv.Shapes[0]); cv.ArrangeMarkers(2, null);
                float y0 = cv.Shapes[0].Pts[0].Y, gap = cv.Shapes[1].Pts[0].X - cv.Shapes[0].Pts[0].X;
                check("Markers level and evenly spaced", (cv.Shapes[1].Pts[0].Y == y0 && cv.Shapes[2].Pts[0].Y == y0 && Math.Abs(cv.Shapes[2].Pts[0].X - cv.Shapes[1].Pts[0].X - gap) < 0.01f).ToString(), "True");
                int lined = cv.UndoCount;
                cv.ArrangeMarkers(0, cv.Shapes[0]); cv.ArrangeMarkers(2, null);
                check("Markers in line already: no undo step", (cv.UndoCount - lined).ToString(), "0");
                ed.Hide();
            }
        }

        static List<PointF> Box(float x1, float y1, float x2, float y2)
        {
            return new List<PointF> { new PointF(x1, y1), new PointF(x2, y1), new PointF(x2, y2), new PointF(x1, y2) };
        }

        /// <summary>1.4.4 audit fixes: typed numbers, cut-outs, what is kept on close, unfinished saves, typed names.</summary>
        static void V144Fixes(Action<string, string, string> check, string dir)
        {
            CultureInfo was = Thread.CurrentThread.CurrentCulture;
            try
            {
                double a, b, c;
                Thread.CurrentThread.CurrentCulture = new CultureInfo("es-ES", false);
                bool ambiguous = Geo.TryNumber("1.200", out a);
                check("Spanish: a typed size reads 2,5 as 2.5", Canvas.BoxReadable("2,5x1") + "|" + Canvas.BoxReadable("1.200"), "True|False");
                check("Spanish numbers: 1.200 refused, decimals read", ambiguous + "|" + (Geo.TryNumber("0,5", out a) && a == 0.5) + "|" + (Geo.TryNumber("0.500", out b) && b == 0.5) + "|" + (Geo.TryNumber("12.5", out c) && c == 12.5), "False|True|True|True");
                Thread.CurrentThread.CurrentCulture = new CultureInfo("en-US", false);
                check("Typed length readable", Canvas.TypedReadable("1,200") + "|" + Canvas.TypedReadable("1200<45") + "|" + Canvas.TypedReadable("<90") + "|" + Canvas.TypedReadable("<") + "|" + Canvas.TypedReadable("-"), "False|True|True|False|False");
            }
            finally { Thread.CurrentThread.CurrentCulture = was; }

            using (Bitmap pic = Canvas.BlankImage(600, 400, Color.White))
            using (EditorForm ed = new EditorForm(pic, "typed"))
            {
                ed.Show();
                Canvas cv = ed.CanvasControl;
                Application.DoEvents(); cv.Zoom = 1; cv.Pan = new PointF(60, 60);
                Func<float, float, MouseEventArgs> at = (px, py) => new MouseEventArgs(MouseButtons.Left, 1, (int)(px + 60), (int)(py + 60), 0);
                cv.CurrentTool = Tool.Line;
                Send(cv, "OnMouseDown", at(100, 100)); Send(cv, "OnMouseUp", at(100, 100));
                foreach (char ch in "1,,") Send(cv, "OnKeyPress", new KeyPressEventArgs(ch));
                Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Enter));
                Send(cv, "OnMouseDown", at(200, 100)); Send(cv, "OnMouseUp", at(200, 100));
                int refused = cv.Shapes.Count;
                Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Escape));
                Send(cv, "OnMouseDown", at(200, 100)); Send(cv, "OnMouseUp", at(200, 100));
                check("Unreadable typed length places nothing", refused + "|" + cv.Shapes.Count, "0|1");
                cv.Shapes.Clear();
            }

            List<PointF> wall = Box(0, 0, 100, 100);
            List<List<PointF>> one = new List<List<PointF>> { Box(10, 10, 40, 40) };
            Func<List<PointF>, string> why = cut => { string p = Measure.CutoutProblem(wall, one, cut); return p == null ? "ok" : p.Contains("inside") ? "outside" : "overlap"; };
            check("Cut-outs: inside, sticking out, overlapping, on the edge, side by side, same again",
                  why(Box(50, 50, 80, 80)) + "|" + why(Box(80, 80, 120, 95)) + "|" + why(Box(30, 30, 60, 60)) + "|" + why(Box(60, 60, 90, 100)) + "|" + why(Box(40, 10, 70, 40)) + "|" + why(Box(10, 10, 40, 40)),
                  "ok|outside|overlap|ok|ok|overlap");
            List<PointF> big = Box(0, 0, 3000, 3000);
            check("Cut-outs on a big drawing: a door a little over the floor line is allowed",
                  (Measure.CutoutProblem(big, new List<List<PointF>>(), Box(100, 2500, 400, 3003)) == null) + "|" + (Measure.CutoutProblem(big, new List<List<PointF>>(), Box(100, 2500, 400, 3040)) == null), "True|False");
            Shape area = new Shape(); area.Kind = ShapeKind.Area; area.Pts.AddRange(wall);
            area.Holes = new List<List<PointF>> { Box(10, 10, 40, 40), Box(30, 30, 60, 60) };
            check("Overlapping cut-outs are flagged in the list", Measure.Rows(new List<Shape> { area }, new ScaleInfo(), false)[0].Type, "Area (net, check cut-outs)");
            Shape cross = new Shape { Kind = ShapeKind.Area, Pts = { new PointF(0, 0), new PointF(100, 100), new PointF(100, 0), new PointF(0, 90) } };
            Shape slit = new Shape { Kind = ShapeKind.Area, Pts = { new PointF(0, 0), new PointF(50, 0), new PointF(50, 50), new PointF(50, 0), new PointF(100, 0), new PointF(100, 100), new PointF(0, 100) } };
            Func<Shape, string> listed = s => Measure.Rows(new List<Shape> { s }, new ScaleInfo(), false)[0].Type;
            check("An outline that crosses itself is flagged, one that only touches itself is not", listed(cross) + "|" + listed(slit), "Area (check outline)|Area");
            cross.Holes = new List<List<PointF>> { Box(70, 40, 80, 50) };
            string netCross = listed(cross);
            cross.Holes.Add(Box(75, 45, 85, 55));
            check("A crossed outline keeps the net label and the cut-out warning", netCross + "|" + listed(cross), "Area (net, check outline)|Area (net, check cut-outs and outline)");

            // a 20 px radius far from the corner: every reading within 0.1 %
            double worst = 0;
            for (int i = 0; i < 500; i++)
            {
                PointF[] arc = new PointF[3];
                for (int n = 0; n < 3; n++) { double g = i * 0.0126 + n * Math.PI / 4; arc[n] = new PointF((float)(7000.3 + 20 * Math.Cos(g)), (float)(6000.7 + 20 * Math.Sin(g))); }
                PointF mid; float rad;
                worst = Geo.Circle3(arc[0], arc[1], arc[2], out mid, out rad) ? Math.Max(worst, Math.Max(Math.Abs(rad - 20), Geo.Dist(mid, new PointF(7000.3f, 6000.7f)))) : 99;
            }
            check("A small circle far from the corner is exact", worst < 0.02 ? "ok" : worst.ToString("0.000"), "ok");

            Recent.Clear();
            string pj = Path.Combine(dir, "selftest-kept.snapm");
            foreach (string old in Directory.GetFiles(dir, "selftest-kept*")) File.Delete(old);
            Shape ln = new Shape(); ln.Kind = ShapeKind.Line; ln.Pts.Add(new PointF(1, 1)); ln.Pts.Add(new PointF(30, 30));
            using (Bitmap pic = Canvas.BlankImage(80, 60, Color.White))
            {
                ProjectFile.Save(pj, pic, new List<Shape> { ln }, new ScaleInfo());
                using (EditorForm f = EditorForm.FromProject(pj))
                {
                    f.KeepClosed();
                    int unchanged = Recent.Closed().Count;
                    Mk(f.CanvasControl, Tool.Line, 5, 5, 40, 40);
                    f.CanvasControl.NotifyDocChanged();      // Mk adds the shape without telling the editor
                    f.KeepClosed();
                    check("Closing keeps a copy only when the saved project is behind", unchanged + "|" + Recent.Closed().Count, "0|1");
                }
                ProjectFile.SaveQuiet(pj + ".saving", pic, new List<Shape>(), new ScaleInfo(), new ProjectExtras());
                File.SetLastWriteTimeUtc(pj, DateTime.UtcNow.AddMinutes(-5));
                bool found = Recent.UnfinishedSave(pj) != null;
                Recent.SetAside(pj);
                check("Saved file picked: asked once, the newer copy stays on disk", found + "|" + (Recent.UnfinishedSave(pj) == null) + "|" + Directory.GetFiles(dir, "selftest-kept.snapm.saving*.kept").Length, "True|True|1");
                string cutOff = Path.Combine(Recent.ClosedFolder, "x.snapm.saving");
                File.WriteAllText(cutOff, "x");
                Recent.Clear();
                check("Clear removes cut-off copies too", File.Exists(cutOff).ToString(), "False");
                using (EditorForm f = new EditorForm(pic, "names"))
                    check("Typed extension is not doubled", f.ChosenName("plan.png", "auto") + "|" + f.ChosenName("plan.SNAPM", "auto") + "|" + f.ChosenName("v1.2", "auto"), "plan|plan|v1.2");
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetKeyboardState(byte[] keys);

        /// <summary>Pictures to look at: the result window, and the editor at its narrowest.</summary>
        static void V144Pictures(string dir)
        {
            foreach (string code in new[] { "en", "ja", "es", "zh" })
                foreach (bool dark in new[] { false, true })
                {
                    Settings.Set("Language", code);
                    Theme.ForceDark = dark; Theme.Init();
                    string name = Path.Combine(dir, "selftest_report_" + code + (dark ? "_dark" : "") + ".png");
                    System.Windows.Forms.Timer shot = new System.Windows.Forms.Timer();
                    shot.Interval = 400;
                    shot.Tick += (s, e) =>
                    {
                        shot.Stop();
                        Form open = Application.OpenForms[Application.OpenForms.Count - 1];
                        using (Bitmap b = new Bitmap(open.Width, open.Height)) { open.DrawToBitmap(b, new Rectangle(Point.Empty, open.Size)); b.Save(name, ImageFormat.Png); }
                        open.DialogResult = DialogResult.Cancel;
                    };
                    shot.Start();
                    Dialogs.Report(null, "Calibration check", new[] { "Measured:", "Real:", "Difference:" }, new[] { "12,345.68 mm", "12,000.00 mm", "+2.88 %" });
                    shot.Dispose();
                    if (!dark)
                        using (Bitmap pic = Canvas.BlankImage(400, 300, Color.White))
                        using (EditorForm ed = new EditorForm(pic, "narrow"))
                        {
                            ed.Show(); ed.Size = ed.MinimumSize; Application.DoEvents();
                            using (Bitmap b = new Bitmap(ed.Width, ed.Height)) { ed.DrawToBitmap(b, new Rectangle(Point.Empty, ed.Size)); b.Save(Path.Combine(dir, "selftest_narrow_" + code + ".png"), ImageFormat.Png); }
                        }
                }
            Settings.Set("Language", "en");
            Theme.ForceDark = false; Theme.Init();
        }

        /// <summary>1.4.4: SNAP and ORTHO, the new snapping tools, curves as targets, adding and removing nodes.</summary>
        static void V144Switches(Action<string, string, string> check)
        {
            check("Angle step: ORTHO, and Shift flips it", Canvas.AngleStep(false, false) + "|" + Canvas.AngleStep(false, true) + "|" + Canvas.AngleStep(true, false) + "|" + Canvas.AngleStep(true, true), "0|90|90|0");

            Canvas.SnapKind kind; PointF? near;
            List<List<PointF>> curve = new List<List<PointF>> { new List<PointF> { new PointF(0, 0), new PointF(10, 1), new PointF(20, 0) } };
            PointF? hit = Canvas.FindLineSnap(new List<PointF[]>(), new PointF(5, 2), null, 9, out kind, out near, curve);
            string alone = hit.HasValue + "/" + near.HasValue;
            hit = Canvas.FindLineSnap(new List<PointF[]> { new[] { new PointF(5, -20), new PointF(5, 30) } }, new PointF(6, 2), null, 9, out kind, out near, curve);
            check("Curves give nearest and intersection, no midpoint at their joints", alone + "|" + kind, "False/True|Intersect");

            Func<ShapeKind, float[], float, Shape> oval = (sk, v, turn) =>
            {
                Shape o = new Shape { Kind = sk, Angle = turn };
                for (int n = 0; n < v.Length; n += 2) o.Pts.Add(new PointF(v[n], v[n + 1]));
                return o;
            };
            Func<List<PointF>, string> xys = l => string.Join(" ", l.ConvertAll(q => Math.Round(q.X) + "," + Math.Round(q.Y)).ToArray());
            Shape circle = oval(ShapeKind.Ellipse, new float[] { 50, -50, 150, 50 }, 0);
            check("Quadrants of a circle", xys(Canvas.Quadrants(circle)), "150,0 100,50 50,0 100,-50");
            check("Tangent to a circle from outside, none from inside", xys(Canvas.Tangents(circle, new PointF(0, 0))) + "|" + Canvas.Tangents(circle, new PointF(110, 0)).Count, "75,43 75,-43|0");
            check("Tangent to an oval", xys(Canvas.Tangents(oval(ShapeKind.Ellipse, new float[] { -100, -50, 100, 50 }, 0), new PointF(200, 0))), "50,-43 50,43");
            Shape half = oval(ShapeKind.Arc, new float[] { 150, 0, 100, 50, 50, 0 }, 0);       // the lower half on screen
            check("An arc offers only the quadrants and tangents it draws", xys(Canvas.Quadrants(half)) + "|" + xys(Canvas.Tangents(half, new PointF(0, 0))), "150,0 100,50 50,0|75,43");
            Shape tilted = oval(ShapeKind.Ellipse, new float[] { 100, 100, 300, 200 }, 30);
            PointF tip = Canvas.Quadrants(tilted)[0];
            check("A turned oval turns its quadrants clockwise, as drawn", Math.Round(tip.X) + "," + Math.Round(tip.Y), "287,200");
            // a tangent line has the whole drawn oval on one side of it
            PointF a0 = new PointF(420, 40);
            string sides = "";
            foreach (PointF t in Canvas.Tangents(tilted, a0))
            {
                int plus = 0, minus = 0;
                for (int n = 0; n < 360; n++)
                {
                    double u = n * Math.PI / 180;
                    PointF q = Geo.Rot(new PointF(200 + 100 * (float)Math.Cos(u), 150 + 50 * (float)Math.Sin(u)), new PointF(200, 150), 30);
                    float side = ((t.X - a0.X) * (q.Y - a0.Y) - (t.Y - a0.Y) * (q.X - a0.X)) / Geo.Dist(a0, t);
                    if (side > 0.05f) plus++; else if (side < -0.05f) minus++;
                }
                sides += Math.Min(plus, minus) + " ";
            }
            check("Tangents of a turned oval touch it without crossing", sides, "0 0 ");

            Shape grow = oval(ShapeKind.Ellipse, new float[] { 100, 100, 300, 200 }, 0), grown = grow.Clone();
            ShapeOps.DragHandle(grown, grow, new Handle(PointF.Empty, HKind.Box, 4), new PointF(320, 220), false);
            string corner = xys(grown.Pts);
            ShapeOps.DragHandle(grown, grow, new Handle(PointF.Empty, HKind.Box, 3), new PointF(240, 999), false);
            check("An oval resizes about its centre: corner, then side", corner + "|" + xys(grown.Pts), "80,80 320,220|160,100 240,200");
            Shape nameless = new Shape { Kind = ShapeKind.Coord, Mode = 3, FontSize = 14 };
            nameless.Pts.Add(new PointF(10, 10)); nameless.Pts.Add(new PointF(100, 50));
            check("Coordinate None: no label, only the point is clicked, and it is saved",
                  Renderer.CoordLabel(nameless, "C1", new ScaleInfo(), null) + "|" + ShapeOps.Hit(nameless, new PointF(100, 50), 3) + "|" + ShapeOps.Hit(nameless, new PointF(11, 10), 3) + "|" +
                  ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { nameless }))[0].Mode, "|False|True|3");

            using (Canvas rc = new Canvas())
            {
                Shape r0 = oval(ShapeKind.Radius, new float[] { 200, 100, 100, 200, 0, 100 }, 0), r1 = r0.Clone();       // half circle round (100,100), r 100
                ShapeOps.DragHandle(r1, r0, new Handle(PointF.Empty, HKind.Point, 1), new PointF(100, 250), false);
                rc.DragArcEnd(r1, r0, 1, new PointF(100, 250));
                check("A radius shape grows about its centre", xys(r1.Pts), "250,100 100,250 -50,100");
            }

            using (Bitmap pic = Canvas.BlankImage(600, 400, Color.White))
            using (EditorForm ed = new EditorForm(pic, "switches"))
            {
                ed.Show();
                Canvas cv = ed.CanvasControl;
                Application.DoEvents(); cv.Zoom = 1; cv.Pan = new PointF(60, 60); cv.SnapOn = true; cv.OrthoOn = false;
                Func<float, float, MouseEventArgs> at = (px, py) => { cv.Zoom = 1; cv.Pan = new PointF(60, 60); return new MouseEventArgs(MouseButtons.Left, 1, (int)(px + 60), (int)(py + 60), 0); };    // view pinned: the window may resize
                Action<float, float> click = (px, py) => { Send(cv, "OnMouseDown", at(px, py)); Send(cv, "OnMouseUp", at(px, py)); };
                Mk(cv, Tool.Line, 100, 100, 300, 100);
                cv.CurrentTool = Tool.Counter;
                click(203, 104);
                click(204, 104);
                List<Shape> marks = cv.Shapes.FindAll(x => x.Kind == ShapeKind.Counter);
                check("Marker snaps to a midpoint, and onto the line rather than another marker", marks.Count + "|" + Xy(marks[0].Pts[0]) + "|" + Xy(marks[1].Pts[0]), "2|200,100|200,100");
                cv.Shapes.RemoveAll(x => x.Kind == ShapeKind.Counter);
                cv.SnapOn = false;
                click(203, 104);
                check("SNAP off: the point stays where it was clicked", Xy(cv.Shapes[cv.Shapes.Count - 1].Pts[0]), "203,104");
                cv.Shapes.Clear();
                cv.SnapOn = true; cv.OrthoOn = true;
                cv.CurrentTool = Tool.Line;
                click(100, 200); click(260, 223);
                check("ORTHO: a line comes out level", cv.Shapes.Count + "|" + (Math.Abs(cv.Shapes[0].Pts[1].Y - 200) < 0.01f), "1|True");
                cv.OrthoOn = false;

                cv.Shapes.Clear();
                Shape area = Mk(cv, Tool.Area, 0, 0, 200, 0, 200, 200, 0, 200);
                area.Holes = new List<List<PointF>> { Box(50, 50, 100, 100) };
                int h, i;
                bool onEdge = Canvas.NodeAt(area, new PointF(75, 51), 6, true, out h, out i);
                if (onEdge) cv.AddNode(area, h, i, new PointF(75, 51));
                string added = onEdge + "|" + h + "|" + area.Holes[0].Count;
                bool onNode = Canvas.NodeAt(area, new PointF(76, 51), 6, false, out h, out i);
                if (onNode) cv.RemoveNode(area, h, i);
                string removed = onNode + "|" + area.Holes[0].Count;
                for (int n = 0; n < 4; n++) cv.RemoveNode(area, -1, 0);
                check("Nodes: added and removed on a cut-out; an area keeps three corners", added + "|" + removed + "|" + area.Pts.Count, "True|0|5|True|4|3");
                cv.Shapes.Clear();

                // an arc's second click onto a line's midpoint
                Mk(cv, Tool.Line, 100, 100, 300, 100);
                cv.CurrentTool = Tool.Arc;
                click(100, 200); click(204, 103); click(300, 200);
                Shape arc = cv.Shapes[cv.Shapes.Count - 1];
                check("Arc snaps to a midpoint", cv.Shapes.Count + "|" + Xy(arc.Pts[1]), "2|200,100");
                cv.Shapes.Clear();

                // a line from a point to where it touches a circle, then one onto its quadrant
                Mk(cv, Tool.Ellipse, 100, 100, 300, 300);
                cv.CurrentTool = Tool.Line;
                click(200, 20); click(286, 148);
                Shape touch = cv.Shapes[cv.Shapes.Count - 1];
                cv.CurrentTool = Tool.Line;
                click(400, 200); click(303, 204);
                Shape quad = cv.Shapes[cv.Shapes.Count - 1];
                check("Line snaps to a tangent and to a quadrant", cv.Shapes.Count + "|" + Math.Round(touch.Pts[1].X) + "," + Math.Round(touch.Pts[1].Y) + "|" + Xy(quad.Pts[1]), "3|283,144|300,200");
                cv.Shapes.Clear();

                // the end of a line already drawn is dragged to touch a circle
                Mk(cv, Tool.Ellipse, 100, 100, 300, 300);
                Shape drawn = Mk(cv, Tool.Line, 200, 20, 400, 20);
                cv.CurrentTool = Tool.Select;
                cv.Sel.Clear(); cv.Sel.Add(drawn);
                Send(cv, "OnMouseDown", at(400, 20)); Send(cv, "OnMouseMove", at(286, 148)); Send(cv, "OnMouseUp", at(286, 148));
                check("A dragged line end snaps to a tangent", Math.Round(drawn.Pts[1].X) + "," + Math.Round(drawn.Pts[1].Y), "283,144");
                cv.Shapes.Clear(); cv.Sel.Clear();

                // the shape tools snap too: rectangle, polyline, ellipse and polygon onto a line's ends and middle
                Mk(cv, Tool.Line, 100, 100, 300, 100);
                string snapped = "";
                foreach (Tool st in new[] { Tool.Rect, Tool.Ellipse })
                {
                    cv.CurrentTool = st;
                    Send(cv, "OnMouseDown", at(204, 104)); Send(cv, "OnMouseMove", at(297, 97)); Send(cv, "OnMouseUp", at(297, 97));
                    Shape made = cv.Shapes[cv.Shapes.Count - 1];
                    snapped += Xy(made.Pts[0]) + "-" + Xy(made.Pts[1]) + " ";
                    cv.Shapes.Remove(made); cv.Sel.Clear();
                }
                foreach (Tool st in new[] { Tool.PolyDraw, Tool.Polygon })
                {
                    cv.CurrentTool = st;
                    click(204, 104); click(250, 220); click(150, 220);
                    Send(cv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, 210, 280, 0));
                    snapped += Xy(cv.Shapes[cv.Shapes.Count - 1].Pts[0]) + " ";
                    cv.Shapes.RemoveAll(x => x.Kind == ShapeKind.Polygon); cv.Sel.Clear();
                }
                check("Rectangle, ellipse, polyline and polygon snap", snapped, "200,100-300,100 200,100-300,100 200,100 200,100 ");
                cv.Shapes.Clear();
                Mk(cv, Tool.Line, 100, 100, 300, 100);
                Shape box = Mk(cv, Tool.Rect, 340, 200, 420, 260);
                cv.CurrentTool = Tool.Select; cv.Sel.Clear(); cv.Sel.Add(box);
                Send(cv, "OnMouseDown", at(340, 200)); Send(cv, "OnMouseMove", at(296, 104)); Send(cv, "OnMouseUp", at(296, 104));
                check("A dragged rectangle corner snaps", Xy(box.Pts[0]) + "-" + Xy(box.Pts[1]), "300,100-420,260");
                cv.Shapes.Clear(); cv.Sel.Clear();

                // a freehand end onto an ellipse (nearest) and its start onto a midpoint
                Mk(cv, Tool.Ellipse, 300, 200, 400, 300);
                Mk(cv, Tool.Line, 100, 100, 200, 100);
                cv.CurrentTool = Tool.Freehand;
                Send(cv, "OnMouseDown", at(152, 104));
                for (int x = 160; x <= 295; x += 15) Send(cv, "OnMouseMove", at(x, 250));
                Send(cv, "OnMouseUp", at(296, 250));
                Shape stroke = cv.Shapes[cv.Shapes.Count - 1];
                PointF last = stroke.Pts[stroke.Pts.Count - 1];
                check("Freehand: starts on a midpoint, ends on a circle", cv.Shapes.Count + "|" + Xy(stroke.Pts[0]) + "|" + (Math.Abs(last.X - 300) < 0.6f && Math.Abs(last.Y - 250) < 1.5f), "3|150,100|True");
                cv.Shapes.Clear();

                // cut-out corners: an area edge's midpoint, a crossing, and another cut-out's edge
                Shape wall = Mk(cv, Tool.Area, 100, 100, 300, 100, 300, 300, 100, 300);
                wall.Holes = new List<List<PointF>> { Box(130, 130, 170, 230) };
                Mk(cv, Tool.Line, 250, 80, 250, 320);
                cv.CurrentTool = Tool.Cutout;
                MethodInfo snap = typeof(Canvas).GetMethod("Snap", BindingFlags.Instance | BindingFlags.NonPublic);
                Func<float, float, string> to = (px, py) => Xy((PointF)snap.Invoke(cv, new object[] { new PointF(px, py) }));
                check("Cut-out snaps: midpoint, crossing, cut-out corner and edge", to(203, 297) + " " + to(253, 297) + " " + to(168, 132) + " " + to(173, 155), "200,300 250,300 170,130 170,155");

                // Shift (ORTHO off): the level line wins over the snap target under the pointer
                cv.Shapes.Clear();
                Mk(cv, Tool.Line, 200, 204, 300, 204);
                cv.CurrentTool = Tool.Line;
                click(100, 200);
                byte[] keys = new byte[256];
                keys[(int)Keys.ShiftKey] = 0x80;
                SetKeyboardState(keys);          // this thread's keys only: nothing is typed on the desktop
                try { click(201, 205); }
                finally { SetKeyboardState(new byte[256]); }
                Shape held = cv.Shapes[cv.Shapes.Count - 1];
                check("Shift holds the angle over a snap target", cv.Shapes.Count + "|" + (Math.Abs(held.Pts[1].Y - 200) < 0.01f), "2|True");
                cv.Shapes.Clear();

                List<ToolSearch.Entry> found = ed.SearchEntries();
                check("Search finds the status-bar switches", found.Exists(x => x.Name == "SNAP") + "|" + found.Exists(x => x.Name == "ORTHO") + "|" + found.Exists(x => x.Name == "Rulers") + "|" + found.Exists(x => x.Name == "Keep inside"), "True|True|True|True");
                check("Switches sit beside the capture count", ed.SwitchPlaces(), "111111|True");
                bool dyn = ed.CanvasControl.DynInput;
                object[] f12 = { new Message(), Keys.F12 };
                System.Reflection.MethodInfo cmd = typeof(EditorForm).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                cmd.Invoke(ed, f12);
                bool flipped = ed.CanvasControl.DynInput != dyn;
                cmd.Invoke(ed, f12);
                check("F12 turns dynamic input off and on", flipped + "|" + (ed.CanvasControl.DynInput == dyn), "True|True");
                ed.Size = ed.MinimumSize; Application.DoEvents();
                check("Switches stay on a narrow window", ed.SwitchPlaces(), "111111|True");

                // the value box never goes under the magnifier, in the middle or near an edge
                cv.CurrentTool = Tool.Area;
                string under = "";
                click(100, 100);
                foreach (PointF where in new[] { new PointF(150, 120), new PointF(cv.Width - 70, cv.Height - 70), new PointF(150, 40) })
                {
                    Send(cv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, (int)where.X, (int)where.Y, 0));
                    RectangleF? lens = cv.LoupeRect();
                    under += lens.HasValue ? (cv.ReadoutRect(new SizeF(330, 60)).IntersectsWith(lens.Value) ? "under;" : "clear;") : "no lens;";
                }
                check("Value box is not hidden by the magnifier", under, "clear;clear;clear;");

                // 1.5.1: the magnifier button (also for Polygon and Rectangle) and half-pixel guides when zoomed in
                string lenses = "";
                Action<Tool, bool> lensAt = (t, on) =>
                {
                    cv.CurrentTool = t; cv.LoupeOn = on;
                    Send(cv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, 150, 120, 0));
                    lenses += cv.LoupeRect().HasValue + ";";
                };
                lensAt(Tool.Polygon, true); lensAt(Tool.Rect, true); lensAt(Tool.Line, true); lensAt(Tool.Arrow, true); lensAt(Tool.Ellipse, true); lensAt(Tool.Freehand, true); lensAt(Tool.PolyDraw, true); lensAt(Tool.Cloud, true); lensAt(Tool.Rect, false); lensAt(Tool.Dimension, false); lensAt(Tool.Select, true);
                cv.LoupeOn = true;
                check("Magnifier: the drawing tools have it, the button turns it off", lenses, "True;True;True;True;True;True;True;True;False;False;False;");
                float z0 = cv.Zoom;
                cv.Zoom = 1f; string g1 = cv.GuideRound(10.6f).ToString(CultureInfo.InvariantCulture);
                cv.Zoom = 3f; string g3 = cv.GuideRound(10.6f).ToString(CultureInfo.InvariantCulture) + "," + cv.GuideRound(10.2f).ToString(CultureInfo.InvariantCulture);
                cv.Zoom = z0;
                check("Draw and measuring tools start at line width 2", cv.Styles[Tool.Line].Width + "|" + cv.Styles[Tool.Rect].Width + "|" + cv.Styles[Tool.Cloud].Width + "|" + cv.Styles[Tool.Dimension].Width + "|" + cv.Styles[Tool.Polyline].Width + "|" + cv.Styles[Tool.Arc].Width, "2|2|2|2|2|2");
                check("Guides: whole pixels, half pixels from 200% zoom", g1 + "|" + g3, "11|10.5,10");
                string pg = Path.Combine(Path.GetTempPath(), "selftest-halfguide-" + Guid.NewGuid().ToString("N") + ".snapm");
                ProjectExtras halfEx = new ProjectExtras(); halfEx.HGuides.Add(10.5f);
                using (Bitmap img = Canvas.BlankImage(20, 20, Color.White)) ProjectFile.Save(pg, img, new List<Shape>(), new ScaleInfo(), halfEx);
                ProjectExtras halfBack;
                using (ProjectFile.Load(pg, new List<Shape>(), new ScaleInfo(), out halfBack)) { }
                check("A half-pixel guide is saved and read back", halfBack.HGuides.Count + "|" + halfBack.HGuides[0].ToString(CultureInfo.InvariantCulture), "1|10.5");
                File.Delete(pg);
                // dragging a guide out of the top ruler at 300%: it lands on a half pixel (80.33 → 80.5), at 100% on a whole one
                bool rulersWere = cv.ShowRulers;
                cv.ShowRulers = true; cv.HGuides.Clear(); cv.CurrentTool = Tool.Select;
                string dragged = "";
                foreach (float zz in new[] { 3f, 1f })
                {
                    cv.Zoom = zz; cv.Pan = new PointF(60, 60);
                    int sy = (int)Math.Round(60 + 80.33f * zz);
                    Send(cv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, 200, 5, 0));
                    Send(cv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, 200, sy, 0));
                    Send(cv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, 200, sy, 0));
                    dragged += (cv.HGuides.Count > 0 ? cv.HGuides[cv.HGuides.Count - 1].ToString(CultureInfo.InvariantCulture) : "none") + ";";
                }
                cv.HGuides.Clear(); cv.ShowRulers = rulersWere; cv.Zoom = z0;
                check("A guide dragged from the ruler lands on a half pixel when zoomed in", dragged, "80.5;80;");
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool EnumThreadWindows(uint thread, EnumWindowProc each, IntPtr data);
        delegate bool EnumWindowProc(IntPtr window, IntPtr data);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetClassName(IntPtr window, StringBuilder name, int max);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr window, int msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();

        /// <summary>1.4.4: closing on the start corner with the angle held, guides under ORTHO, a capture whose save fails.</summary>
        static void V144Review(Action<string, string, string> check, string dir)
        {
            using (Bitmap pic = Canvas.BlankImage(600, 400, Color.White))
            using (EditorForm ed = new EditorForm(pic, "review"))
            {
                ed.Show();
                Canvas cv = ed.CanvasControl;
                Application.DoEvents(); cv.Zoom = 1; cv.Pan = new PointF(60, 60);
                Func<float, float, MouseEventArgs> at = (px, py) => { cv.Zoom = 1; cv.Pan = new PointF(60, 60); return new MouseEventArgs(MouseButtons.Left, 1, (int)(px + 60), (int)(py + 60), 0); };    // view pinned: the window may resize
                Action<float, float> click = (px, py) => { Send(cv, "OnMouseDown", at(px, py)); Send(cv, "OnMouseUp", at(px, py)); };
                Func<string> closed = () =>
                {
                    cv.Shapes.Clear();
                    cv.CurrentTool = Tool.Select; cv.CurrentTool = Tool.Area;
                    click(100, 100); click(300, 100); click(300, 250); click(102, 101);
                    return cv.Shapes.Count == 1 ? cv.Shapes[0].Pts.Count.ToString() : "open";
                };
                byte[] keys = new byte[256];
                keys[(int)Keys.ShiftKey] = 0x80;
                cv.SnapOn = true; cv.OrthoOn = false;
                string shifted;
                SetKeyboardState(new byte[256]);
                cv.CurrentTool = Tool.Area;
                click(100, 100); click(300, 100); click(300, 250);
                SetKeyboardState(keys);
                try { click(102, 101); }
                finally { SetKeyboardState(new byte[256]); }
                shifted = cv.Shapes.Count == 1 ? cv.Shapes[0].Pts.Count.ToString() : "open";
                cv.SnapOn = false; cv.OrthoOn = true;
                check("A click on the start corner closes: Shift held; ORTHO with SNAP off", shifted + "|" + closed(), "3|3");

                cv.Shapes.Clear();
                cv.ShowRulers = true; cv.VGuides.Add(303);
                Application.DoEvents(); cv.Zoom = 1; cv.Pan = new PointF(60, 60);
                cv.SnapOn = true; cv.OrthoOn = true;
                cv.CurrentTool = Tool.Line;
                cv.Focus(); Application.DoEvents();      // a late layout must not move the view between the two clicks
                click(100, 200); click(301, 206);
                check("ORTHO holds on a guide: level, and on the guide", cv.Shapes.Count == 1 ? Xy(cv.Shapes[0].Pts[1]) : "-", "303,200");
                cv.VGuides.Clear(); cv.Shapes.Clear(); cv.OrthoOn = false;
            }

            // a save that cannot work (the folder is a file): the capture opens in the editor instead of being lost
            string notFolder = Path.Combine(dir, "not-a-folder.txt");
            File.WriteAllText(notFolder, "x");
            string oldFolder = Settings.Get("SaveFolder", ""), oldCopy = Settings.Get("CopyOnCapture", "");
            Settings.Set("SaveFolder", notFolder); Settings.Set("CopyOnCapture", "0");       // the clipboard is left alone
            List<Form> before = new List<Form>();
            foreach (Form f in Application.OpenForms) before.Add(f);
            System.Windows.Forms.Timer dismiss = new System.Windows.Forms.Timer { Interval = 200 };
            dismiss.Tick += (s, e) => EnumThreadWindows(GetCurrentThreadId(), (w, d) =>       // this thread's message box only
            {
                StringBuilder cls = new StringBuilder(32);
                GetClassName(w, cls, 32);
                if (cls.ToString() == "#32770") PostMessage(w, 0x10, IntPtr.Zero, IntPtr.Zero);      // WM_CLOSE
                return true;
            }, IntPtr.Zero);
            dismiss.Start();
            try { App.RunCaptureChoice("save", new Bitmap(40, 30), "kept", null, Point.Empty); }
            finally { dismiss.Dispose(); Settings.Set("SaveFolder", oldFolder); Settings.Set("CopyOnCapture", oldCopy); }
            List<Form> opened = new List<Form>();
            foreach (Form f in Application.OpenForms) if (f is EditorForm && !before.Contains(f)) opened.Add(f);
            check("A capture whose save fails opens in the editor", opened.Count.ToString(), "1");
            foreach (Form f in opened) f.Dispose();
        }


        /// <summary>Runs a with Alt held, for this program only (the real keyboard is not touched).</summary>
        static void WithAlt(Action a)
        {
            byte[] now = new byte[256];
            now[(int)Keys.Menu] = 0x80;
            SetKeyboardState(now);
            try { a(); } finally { SetKeyboardState(new byte[256]); }
        }

        /// <summary>1.6: a box drawn from the end of a line gets its length; Space goes to the last tool and back.</summary>
        static void V16InLine(Action<string, string, string> check)
        {
            using (Bitmap pic = Canvas.BlankImage(600, 400, Color.White))
            using (EditorForm ed = new EditorForm(pic, "in line"))
            {
                ed.Size = new Size(1300, 900); ed.Show();      // room for the whole picture on every screen: a smaller view moves it
                Canvas cv = ed.CanvasControl;
                Application.DoEvents(); cv.Zoom = 1; cv.Pan = new PointF(60, 60);
                cv.SnapOn = true; cv.OrthoOn = false;
                Func<float, float, MouseEventArgs> at = (px, py) => { Point pan = Point.Round(cv.Pan); cv.Pan = pan; return new MouseEventArgs(MouseButtons.Left, 1, (int)Math.Round(px * cv.Zoom + pan.X), (int)Math.Round(py * cv.Zoom + pan.Y), 0); };
                byte[] keysShift = new byte[256];
                Func<Tool, float, float, string> draw = (t, x, y) =>
                {
                    int n = cv.Shapes.Count;
                    cv.CurrentTool = t;
                    Send(cv, "OnMouseDown", at(100, 100)); Send(cv, "OnMouseUp", at(100, 100));
                    Send(cv, "OnMouseMove", at(x, y));
                    using (Bitmap shot = new Bitmap(cv.Width, cv.Height)) cv.DrawToBitmap(shot, new Rectangle(Point.Empty, cv.Size));      // the dashed line draws without an error
                    Send(cv, "OnMouseDown", at(x, y)); Send(cv, "OnMouseUp", at(x, y));
                    if (cv.Shapes.Count != n + 1) return "nothing drawn";
                    Shape s = cv.Shapes[n]; cv.Shapes.RemoveAt(n); cv.Sel.Clear();
                    return Xy(s.Pts[1]);
                };
                Mk(cv, Tool.Line, 100, 100, 300, 100);
                float r = (float)Math.Round(4 * Math.Min(1f, cv.Dpi));        // near enough at any screen scale
                string got = draw(Tool.Rect, 300 + r - 1, 200) + "|" + draw(Tool.Rect, 340, 200) + "|" + draw(Tool.Line, 300 + r - 1, 200);
                Mk(cv, Tool.Line, 50, 250, 500, 250);                      // a level line below: the corner holds both
                got += "|" + draw(Tool.Rect, 300 + r - 1, 252);
                cv.SnapOn = false; got += "|" + draw(Tool.Rect, 300 + r - 1, 200); cv.SnapOn = true;
                check("A box from the end of a line takes its length; free further off and with SNAP off", got, "300,200|340,200|300,200|300,250|303,200");
                cv.Shapes.Clear();
                Mk(cv, Tool.Line, 100, 100, 100, 300);
                check("The same for the height of an upright line", draw(Tool.Rect, 250, 300 + r - 1), "250,300");

                // the first point: only in line with a point the pointer rested on ("+"), across, upright and along its own line
                cv.Shapes.Clear();
                Mk(cv, Tool.Line, 100, 100, 200, 150);
                Func<float, float, string> start = (x, y) =>
                {
                    Send(cv, "OnMouseMove", at(x, y));
                    using (Bitmap shot = new Bitmap(cv.Width, cv.Height)) cv.DrawToBitmap(shot, new Rectangle(Point.Empty, cv.Size));
                    Send(cv, "OnMouseDown", at(x, y)); Send(cv, "OnMouseUp", at(x, y));
                    string s = Xy(cv.creating.Pts[0]) + "," + cv.Marked.Count;
                    Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Escape));
                    return s;
                };
                Action<float, float> rest = (x, y) => { Send(cv, "OnMouseMove", at(x, y)); cv.Rested(); };
                cv.CurrentTool = Tool.Line;
                got = start(300, 153);                                     // nothing marked: free
                rest(200, 150); got += "|" + start(300, 153);              // level with the end
                rest(200, 150); got += "|" + start(202, 300);              // upright under it
                rest(200, 150); got += "|" + start(301, 199);              // along the slanted line: 2 across, 1 down
                rest(200, 150); Send(cv, "OnMouseMove", at(400, 350)); rest(200, 150); got += "|" + start(300, 153);     // rested on twice: no mark
                rest(200, 150); Send(cv, "OnMouseMove", at(400, 350)); rest(100, 100); got += "|" + start(202, 102);     // two marks: where their paths meet
                check("A point rested on holds the first point: across, upright, along its line, where two meet", got,
                      "300,153,0|300,150,1|200,300,1|300.4,200.2,1|300,153,0|200,100,2");

                // the middle of a box holds nothing; a polyline holds in line too, keeps its marks from click to click, and ends level with its own start
                cv.Shapes.Clear(); Mk(cv, Tool.Rect, 200, 200, 300, 280);
                got = draw(Tool.Line, 400, 243);
                cv.Shapes.Clear(); Mk(cv, Tool.Line, 100, 100, 200, 150);
                cv.CurrentTool = Tool.PolyDraw;
                Action<float, float> click = (x, y) => { Send(cv, "OnMouseMove", at(x, y)); Send(cv, "OnMouseDown", at(x, y)); Send(cv, "OnMouseUp", at(x, y)); };
                click(30, 300); rest(200, 150); click(400, 153); got += "|" + Xy(cv.creating.Pts[1]);
                click(203, 350); got += "," + Xy(cv.creating.Pts[2]) + "," + cv.Marked.Count;
                click(440, 303); got += "|" + Xy(cv.creating.Pts[3]);
                cv.FinishPoly(); got += "|" + cv.Marked.Count;
                check("No line-up with the middle of a box; polylines line up, marks stay until the shape is finished", got, "400,243|400,150,200,350,1|440,300|0");

                cv.Shapes.Clear(); Mk(cv, Tool.Line, 100, 100, 200, 150);
                cv.CurrentTool = Tool.Rect; cv.LoupeOn = true;
                Send(cv, "OnMouseMove", at(202, 152)); got = cv.LoupeRect().HasValue + ",";
                WithAlt(() =>
                {
                    got += cv.LoupeRect().HasValue + ",";
                    Send(cv, "OnMouseDown", at(203, 152)); Send(cv, "OnMouseUp", at(203, 152)); got += Xy(cv.creating.Pts[0]);
                });
                got += "," + cv.LoupeRect().HasValue;
                Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Escape));
                check("Alt held while drawing: no magnifier and no snapping", got, "True,False,203,152,True");

                keysShift[(int)Keys.ShiftKey] = 0x80;
                cv.Shapes.Clear(); cv.CurrentTool = Tool.Line; got = "";
                foreach (PointF to in new[] { new PointF(300, 160), new PointF(130, 320) })      // 31° and 82°: level, then upright, as long as the pointer is far
                {
                    Send(cv, "OnMouseDown", at(100, 100)); Send(cv, "OnMouseUp", at(100, 100));
                    SetKeyboardState(keysShift);
                    try { Send(cv, "OnMouseMove", at(to.X, to.Y)); Send(cv, "OnMouseDown", at(to.X, to.Y)); Send(cv, "OnMouseUp", at(to.X, to.Y)); }
                    finally { SetKeyboardState(new byte[256]); }
                    got += cv.Shapes.Count == 1 ? Xy(cv.Shapes[0].Pts[1]) + "|" : "nothing drawn|";
                    cv.Shapes.Clear(); cv.Sel.Clear();
                }
                check("Shift: a line only level or upright", got, "300,100|100,320|");

                Action tap = () => { Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Space)); Send(cv, "OnKeyUp", new KeyEventArgs(Keys.Space)); };
                cv.CurrentTool = Tool.Arrow; tap(); got = cv.CurrentTool.ToString();
                tap(); got += "," + cv.CurrentTool; tap(); got += "," + cv.CurrentTool;
                Send(cv, "OnKeyDown", new KeyEventArgs(Keys.B)); tap(); tap();
                got += "|" + cv.CurrentTool + "," + (cv.Styles[Tool.Highlight].Mode == (int)HighlightMode.Pixelate);
                tap(); Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Space)); Send(cv, "OnMouseDown", at(200, 200)); Send(cv, "OnMouseUp", at(200, 200)); Send(cv, "OnKeyUp", new KeyEventArgs(Keys.Space));
                got += "|" + cv.CurrentTool;                              // Space with a drag only pans
                cv.Shapes.Clear(); cv.CurrentTool = Tool.Polygon;
                foreach (PointF p in new[] { new PointF(50, 50), new PointF(200, 60), new PointF(180, 220) }) { Send(cv, "OnMouseMove", at(p.X, p.Y)); Send(cv, "OnMouseDown", at(p.X, p.Y)); Send(cv, "OnMouseUp", at(p.X, p.Y)); }
                tap(); got += "|" + cv.CurrentTool + "," + cv.Shapes.Count;
                check("Space: back to Select, the last tool again; not after panning; an outline is kept", got, "Select,Arrow,Select|Highlight,True|Select|Select,1");
            }
        }

        /// <summary>1.6.1: the second unit on dimensions, how number markers are written, Windows ending the app.</summary>
        static void V161(Action<string, string, string> check, string dir)
        {
            Func<double, int, string> n = (v, d) => v.ToString("N" + d, CultureInfo.CurrentCulture);
            ScaleInfo sc = new ScaleInfo();
            check("Second unit: nothing to convert in pixels", sc.DimText(300, 2) + "|" + sc.CanConvert, sc.Len(300) + "|False");
            sc.SetUnit("mm"); sc.Decimals = 0;
            check("Second unit: main, converted, both", sc.DimText(300, 0) + "|" + sc.DimText(300, 1) + "|" + sc.DimText(300, 2), "300 mm|" + n(11.81, 2) + " in|300 mm (" + n(11.81, 2) + " in)");
            sc.Rounding = 1; sc.Upp = 1.001;      // 300.3 mm: shown as 301, but 11.8228 in comes from the exact value
            check("Second unit: from the exact value, rounded the same way", sc.DimText(300, 2), "301 mm (" + n(11.83, 2) + " in)");
            sc.SetUnit("in"); string swap = sc.Unit + sc.Unit2;
            sc.SetUnit("m"); swap += "|" + sc.Unit + sc.Unit2;
            sc.SetUnit("px"); swap += "|" + sc.Unit + sc.Unit2 + sc.CanConvert; sc.SetUnit("mm"); swap += "|" + sc.Unit + sc.Unit2;
            sc.SetSecond("nonsense", 99); swap += "|" + sc.Unit2 + sc.Decimals2; sc.SetSecond("mm", -1); swap += "|" + sc.Unit2 + sc.Decimals2;
            check("Second unit: never the same as the main one", swap, "inmm|mmm|pxmmFalse|mmin|in6|in0");

            string rom = "";
            foreach (int v in new[] { 0, 1, 4, 9, 14, 40, 90, 400, 1994, 3999, 4000 }) rom += ScaleInfo.Roman(v) + " ";
            check("Roman numbers", rom, "0 I IV IX XIV XL XC CD MCMXCIV MMMCMXCIX 4000 ");
            ScaleInfo mk = new ScaleInfo(); mk.NumberStyle = 1; mk.MarkerStart = 0;
            string two = mk.MarkerLabel(0, false) + "," + mk.MarkerLabel(1, false) + "," + mk.MarkerLabel(99, false) + "," + mk.MarkerLabel(100, false) + "," + mk.MarkerLabel(0, true);
            mk.NumberStyle = 2; mk.MarkerStart = 12; mk.MarkerReverse = true;
            check("Markers 01, 02 and Roman counting down; letters stay", two + "|" + mk.MarkerLabel(0, false) + "," + mk.MarkerLabel(11, false) + "," + mk.MarkerLabel(0, true), "00,01,99,100,A|XII,I,A");

            using (Bitmap pic = Canvas.BlankImage(900, 400, Color.White))
            using (EditorForm ed = new EditorForm(pic, "1.6.1"))
            {
                ed.Show(); Application.DoEvents();
                Canvas cv = ed.CanvasControl;
                Func<string, object> field = f => typeof(EditorForm).GetField(f, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ed);
                ComboBox show = (ComboBox)field("cDimUnits"), unit2 = (ComboBox)field("cUnit2"), style = (ComboBox)field("cNumStyle");
                NumericUpDown dec2 = (NumericUpDown)field("nDec2");
                cv.Scale.Upp = 1; cv.Scale.SetSecond("in", 2); cv.Scale.SetUnit("mm"); cv.Scale.Decimals = 0; cv.NotifyDocChanged();
                Shape a = Mk(cv, Tool.Dimension, 100, 100, 700, 100, 100, 60), b = Mk(cv, Tool.Dimension, 100, 300, 700, 300, 100, 260);
                string before = Measure.ExcelText(cv.Shapes, cv.Scale);
                Func<string> seen = () =>
                {
                    using (Bitmap x = Renderer.Flatten(cv.Image, cv.Shapes, cv.Scale, Color.White, null)) using (MemoryStream ms = new MemoryStream()) { x.Save(ms, ImageFormat.Png); return Convert.ToBase64String(ms.ToArray()); }
                };
                string plain = seen();
                cv.SelectShape(a); int steps = cv.UndoCount;
                show.SelectedIndex = 2;
                string both = seen();
                check("Second unit: one dimension, one undo step, the next one alike, Excel the same",
                      a.DimUnits + "," + b.DimUnits + "," + cv.Styles[Tool.Dimension].DimUnits + "|" + (cv.UndoCount - steps) + "|" + (Measure.ExcelText(cv.Shapes, cv.Scale) == before) + "|" + (plain != both), "2,0,2|1|True|True");
                unit2.SelectedItem = "cm"; dec2.Value = 1;
                string picked = cv.Scale.DimText(600, 2);
                unit2.SelectedItem = "mm";        // the main unit: refused
                check("Second unit: picked in the panel, the main unit is refused", picked + "|" + cv.Scale.Unit2 + "|" + unit2.SelectedItem, "600 mm (" + n(60, 1) + " cm)|cm|cm");
                cv.Undo(); cv.Undo();
                check("Second unit: undo gives it back, list follows", cv.Scale.Unit2 + cv.Scale.Decimals2 + "|" + unit2.SelectedItem + dec2.Value, "in2|in2");

                cv.Shapes.Clear(); cv.Sel.Clear();
                for (int i = 0; i < 38; i++) Mk(cv, Tool.Counter, 40 + i % 19 * 44, 60 + i / 19 * 80);
                Shape last = cv.Shapes[37];
                cv.Scale.MarkerStart = 1; cv.SelectShape(last); steps = cv.UndoCount;
                float round = ShapeOps.Bounds(last).Width; string digits = seen();
                style.SelectedIndex = 2; seen();
                float wide = ShapeOps.Bounds(last).Width, one = ShapeOps.Bounds(cv.Shapes[0]).Width;
                check("Roman markers: a long one is wider, a short one stays round, one undo step", (wide > round * 1.5f) + "|" + (one == round) + "|" + (cv.UndoCount - steps), "True|True|1");
                MeasureRow row = Measure.Rows(cv.Shapes, cv.Scale, false)[0];
                check("Roman markers: range in the list, the count stays a number", row.Extra + "|" + row.Value, "I–XXXVIII|38");

                string pj = Path.Combine(dir, "selftest_161.snapm");
                cv.Scale.SetSecond("cm", 3);
                Shape d = Mk(cv, Tool.Dimension, 100, 300, 700, 300, 100, 260); d.DimUnits = 1;
                ProjectFile.Save(pj, cv.Image, cv.Shapes, cv.Scale);
                List<Shape> back = new List<Shape>(); ScaleInfo bs = new ScaleInfo();
                using (ProjectFile.Load(pj, back, bs)) { }
                string kept = bs.Unit2 + bs.Decimals2 + "," + bs.NumberStyle + "," + back[38].DimUnits;
                // a drawing from 1.6.0 has none of these: it opens as it was, also into a scale that had them
                File.WriteAllText(pj, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(pj), " (unit2|decimals2|numberStyle|dimUnits)=\"[^\"]*\"", ""));
                back.Clear();
                using (ProjectFile.Load(pj, back, bs)) { }
                check("Second unit and number style: saved; an older drawing opens as it was", kept + "|" + bs.Unit2 + bs.Decimals2 + "," + bs.NumberStyle + "," + back[38].DimUnits, "cm3,2,1|in2,0,0");
                cv.Undo(); seen();
                check("Number style: undo makes the markers round again", cv.Scale.NumberStyle + "|" + style.SelectedIndex, "0|0");

                StylePrefs.TestPath = Path.Combine(dir, "selftest-styles-161.txt");
                try
                {
                    using (Canvas c1 = new Canvas()) using (Canvas c2 = new Canvas())
                    {
                        c1.Scale.NumberStyle = 2; c1.Styles[Tool.Dimension].DimUnits = 2; StylePrefs.Save(c1); StylePrefs.Apply(c2);
                        check("Number style and Show are remembered with the styles", c2.Scale.NumberStyle + "|" + c2.Styles[Tool.Dimension].DimUnits, "2|2");
                    }
                }
                finally { StylePrefs.Reset(); StylePrefs.TestPath = null; }
                typeof(EditorForm).GetField("dirty", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ed, false);
            }

            // the window goes while its right-click menu is still open: the menu closes without an error
            {
                Bitmap pic = Canvas.BlankImage(200, 100, Color.White);
                EditorForm ed = new EditorForm(pic, "menu");
                ed.Show(); Application.DoEvents();
                Canvas cv = ed.CanvasControl;
                typeof(Canvas).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(cv, new object[] { new Point(20, 20), new PointF(40, 10) });
                ContextMenuStrip menu = cv.LastMenu;
                bool open = menu.Visible;
                string got = "closed";
                typeof(EditorForm).GetField("dirty", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ed, false);
                try { ed.Dispose(); menu.Close(); } catch (Exception ex) { got = ex.Message; }
                if (!menu.IsDisposed) menu.Dispose();
                check("A menu left open when its window goes closes quietly", open + "|" + got, "True|closed");
            }

            using (HotkeyWindow hw = new HotkeyWindow())
            {
                int ended = 0; string got = "";
                hw.Ending += () => ended++;
                Native.SendMessage(hw.Handle, 0x11, IntPtr.Zero, IntPtr.Zero); got += ended;
                Native.SendMessage(hw.Handle, Native.WM_ENDSESSION, IntPtr.Zero, IntPtr.Zero); got += ended;      // called off
                Native.SendMessage(hw.Handle, Native.WM_ENDSESSION, (IntPtr)1, IntPtr.Zero); got += ended;
                check("Windows ends the app: the tray part goes too, not when the shutdown is called off", got, "001");
            }

            // a shutdown that is called off leaves the drawing open; one that goes on closes it, with one copy kept, not two
            foreach (string f in Recent.Closed()) File.Delete(f);
            {
                EditorForm ed = new EditorForm(Canvas.BlankImage(200, 100, Color.White), "called off");
                ed.Show(); Application.DoEvents();
                Mk(ed.CanvasControl, Tool.Rect, 10, 10, 50, 50);
                typeof(EditorForm).GetField("dirty", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ed, true);
                Native.SendMessage(ed.Handle, 0x11, IntPtr.Zero, IntPtr.Zero);
                Native.SendMessage(ed.Handle, Native.WM_ENDSESSION, IntPtr.Zero, IntPtr.Zero);
                for (int until = Environment.TickCount + 700; unchecked(Environment.TickCount - until) < 0; Thread.Sleep(10)) Application.DoEvents();
                string got = (!ed.IsDisposed && ed.Visible) + "," + Recent.Closed().Count + "," + WinRt.Ending;
                Native.SendMessage(ed.Handle, 0x11, IntPtr.Zero, IntPtr.Zero);
                Native.SendMessage(ed.Handle, Native.WM_ENDSESSION, (IntPtr)1, IntPtr.Zero);
                got += "|" + ed.IsDisposed + "," + Recent.Closed().Count + "," + WinRt.Ending;
                WinRt.Ending = ErrorLog.Showing = false;
                check("A shutdown that is called off leaves the drawing open", got, "True,1,False|True,1,True");
                Settings.Set("KeptTold", "");
                check("Drawings Windows closed are told once", Recent.KeptNews() + "|" + Recent.KeptNews(), "True|False");
                if (!ed.IsDisposed) ed.Dispose();
            }
            // Recent files off: the copy from a called-off shutdown goes when you close the drawing yourself
            {
                string remember = Settings.Get("Remember", "1");
                Settings.Set("Remember", "0");
                int was = Recent.Closed().Count;
                using (EditorForm ed = new EditorForm(Canvas.BlankImage(200, 100, Color.White), "not remembered"))
                {
                    FieldInfo dirty = typeof(EditorForm).GetField("dirty", BindingFlags.NonPublic | BindingFlags.Instance);
                    Mk(ed.CanvasControl, Tool.Rect, 10, 10, 50, 50); dirty.SetValue(ed, true);
                    ed.KeepClosed(true); int mid = Recent.Closed().Count;
                    ed.KeepClosed();
                    check("Recent off: a called-off shutdown leaves no copy behind", (mid - was) + "|" + (Recent.Closed().Count - was), "1|0");
                    dirty.SetValue(ed, false);
                }
                Settings.Set("Remember", remember);
            }
            // the clean-up keeps five closed drawings, and all that Windows closed for 30 days
            foreach (string f in Recent.Closed()) File.Delete(f);
            for (int i = 0; i < 8; i++)
            {
                File.WriteAllText(Path.Combine(Recent.ClosedFolder, Recent.ClosedName("mine", DateTime.Now.AddMinutes(i))), "x");
                string g = Path.Combine(Recent.ClosedFolder, Recent.ClosedName("theirs", DateTime.Now.AddMinutes(-i - 1), true));
                File.WriteAllText(g, "x");
                if (i == 7) File.SetLastWriteTimeUtc(g, DateTime.UtcNow.AddDays(-31));
            }
            Recent.Trim();
            check("Clean-up: five of yours, and what Windows closed for 30 days", Recent.Closed().FindAll(f => f.EndsWith(" mine.snapm")).Count + "|" + Recent.Closed().FindAll(f => f.EndsWith("!theirs.snapm")).Count, "5|7");
            foreach (string f in Recent.Closed()) File.Delete(f);
        }

        /// <summary>1.6: level, upright and auto dimensions; own text on every measurement; the leader.</summary>
        static void V16DimAndLeader(Action<string, string, string> check)
        {
            using (Bitmap pic = Canvas.BlankImage(600, 400, Color.White))
            using (EditorForm ed = new EditorForm(pic, "dimensions"))
            {
                ed.Size = new Size(1300, 900); ed.Show();      // room for the whole picture on every screen: a smaller view moves it
                Canvas cv = ed.CanvasControl;
                Application.DoEvents(); cv.Zoom = 1; cv.Pan = new PointF(60, 60);
                cv.SnapOn = false; cv.OrthoOn = false;
                Action<string, float, float> mouse = (n, x, y) => { Point pan = Point.Round(cv.Pan); cv.Pan = pan; Send(cv, n, new MouseEventArgs(MouseButtons.Left, 1, (int)Math.Round(x + pan.X), (int)Math.Round(y + pan.Y), 0)); };
                Action<float, float> click = (x, y) => { mouse("OnMouseMove", x, y); mouse("OnMouseDown", x, y); mouse("OnMouseUp", x, y); };
                Func<Shape, string> say = d => d.DimDir + ":" + Math.Round(Geo.DimLen(d));
                string got = "";

                // from 100,100 to 300,250: aligned after two clicks, else a third click says where the line goes
                foreach (int dir in new[] { 0, 1, 2 })
                {
                    cv.Shapes.Clear(); cv.CurrentTool = Tool.Dimension; cv.Styles[Tool.Dimension].DimDir = dir;
                    click(100, 100); click(300, 250); got += cv.Shapes.Count + ",";
                    if (dir > 0) click(200, 40);
                    got += say(cv.Shapes[0]) + "|";
                }
                foreach (PointF pull in new[] { new PointF(200, 20), new PointF(400, 175), new PointF(260, 95) })      // up, sideways, square to the slant
                {
                    cv.Shapes.Clear(); cv.CurrentTool = Tool.Dimension; cv.Styles[Tool.Dimension].DimDir = 3;
                    mouse("OnMouseMove", 100, 100); mouse("OnMouseDown", 100, 100); mouse("OnMouseMove", 300, 250); mouse("OnMouseUp", 300, 250);      // the two points by a drag
                    got += cv.Shapes.Count + ","; click(pull.X, pull.Y);
                    got += say(cv.Shapes[0]) + "|";
                }
                check("Dimension: aligned, horizontal, vertical, and auto by the way it is pulled", got, "1,0:250|0,1:200|0,2:150|0,1:200|0,2:150|0,0:250|");

                cv.Shapes.Clear(); cv.CurrentTool = Tool.Dimension; cv.Styles[Tool.Dimension].DimDir = 1; cv.ChainDims = true;
                click(100, 100); click(200, 150); click(150, 40); click(350, 120);
                cv.ChainDims = false; Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Escape));
                got = cv.Shapes.Count + "," + say(cv.Shapes[0]) + "," + say(cv.Shapes[1]) + "," + cv.Shapes[1].Pts[2].Y;
                click(100, 100); click(300, 250); Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Escape)); got += "|" + cv.Shapes.Count;
                check("Horizontal dimensions in a chain share one row; Esc drops one that is not placed", got, "2,1:100,1:150,40|2");

                cv.Shapes.Clear(); cv.ChainDims = true;
                click(100, 200); click(200, 210); click(150, 40); click(200, 320); click(350, 330);
                cv.ChainDims = false; Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Escape));
                check("A chain of horizontal dimensions goes on level after a step straight up", string.Join("|", cv.Shapes.ConvertAll(d => say(d) + "," + d.Pts[2].Y).ToArray()), "1:100,40|0:110,320|1:150,40");

                // SNAP on: the third click of a dimension leaves nothing to snap to or line up with; its line can be lined up with
                cv.Shapes.Clear(); cv.SnapOn = true; cv.CurrentTool = Tool.Dimension; cv.Styles[Tool.Dimension].DimDir = 1;
                click(100, 150); click(300, 250); click(217, 40);
                got = cv.Shapes.Count + "," + say(cv.Shapes[0]);
                cv.CurrentTool = Tool.Line;
                foreach (PointF to in new[] { new PointF(219, 77), new PointF(400, 42) })
                {
                    click(30, 350); mouse("OnMouseMove", to.X, to.Y); got += "|" + Xy(cv.creating.Pts[1]);
                    Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Escape));
                }
                click(30, 350); mouse("OnMouseMove", 219, 46); got += "|" + (Xy(cv.creating.Pts[1]) != "217,40"); Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Escape));
                cv.SnapOn = false; Send(cv, "OnKeyDown", new KeyEventArgs(Keys.Escape));
                check("SNAP on: no snap point where a dimension was placed; its line can be lined up with", got, "1,1:200|219,77|400,40|True");

                cv.Shapes.Clear(); cv.CurrentTool = Tool.Dimension; click(100, 100); click(200, 150); click(150, 40); click(100, 100); click(300, 250); click(150, 60);
                cv.Scale = new ScaleInfo { Unit = "mm", Upp = 2, Decimals = 0 };
                Shape h = cv.Shapes[0], back = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(cv.Shapes))[0], turned = h.Clone(), lineOf = Mk(cv, Tool.Line, 100, 300, 300, 380);
                got = Measure.Rows(cv.Shapes, cv.Scale, false)[0].Value + "," + say(back);
                ShapeOps.Transform(turned, p => new PointF(400 - p.Y, p.X), 90, false); got += "," + say(turned);
                got += "|" + say(cv.DimensionFor(new PointF(160, 324)));                       // a click on a line
                cv.Styles[Tool.Dimension].DimDir = 3; got += "," + say(cv.DimensionFor(new PointF(160, 324)));
                cv.Styles[Tool.Dimension].DimDir = 0;
                check("Horizontal: in the list, saved, turned with the picture, by a click on a line", got, "200,1:100,2:100|1:200,0:215");

                // own text on the others: the tick says what was measured, the list keeps it
                Canvas.LabelQuestion real = cv.AskDimension;
                string asked = "";
                cv.AskDimension = (string t, string init, string tick, ref bool ticked) => { asked += tick + ";"; ticked = true; return "mine"; };
                got = "";
                Shape angle = Mk(cv, Tool.Angle, 100, 0, 0, 0, 0, 100);
                foreach (Shape s in new[] { angle, Mk(cv, Tool.Radius, 0, 50, 50, 0, 100, 50), Mk(cv, Tool.Area, 0, 0, 100, 0, 100, 100), Mk(cv, Tool.Perimeter, 0, 0, 100, 0) })
                {
                    string value = Measure.Rows(new List<Shape> { s }, cv.Scale, false)[0].Display;
                    cv.EditLabel(s);
                    got += s.LabelShow + s.Text + (asked.EndsWith("(measured: " + value + ");", StringComparison.Ordinal) ? "+" : " asked " + asked) +
                           (Measure.Rows(new List<Shape> { s }, cv.Scale, false)[0].Display == value ? "" : " list changed") + "|";
                }
                string none = "";
                foreach (Shape s in new[] { Mk(cv, Tool.Area, 0, 0, 100, 0, 100, 100), Mk(cv, Tool.Radius, 0, 50, 50, 0, 100, 50) }) { s.Mode = s.Kind == ShapeKind.Area ? 3 : 5; cv.EditLabel(s); none += s.LabelShow + "," + s.Mode + "," + EditorForm.ShowIndex(s) + "|"; }
                check("Show only this text also shows on an old label with Show: None", none, "2,0,3|2,7,6|");
                Shape shut = Mk(cv, Tool.Dimension, 100, 100, 300, 250, 100, 100); shut.Locked = true; cv.SelectShape(shut);
                cv.PushUndo(cv.Snapshot()); cv.Undo(); cv.SelectShape(cv.Shapes[cv.Shapes.Count - 1]); int undoBefore = cv.UndoCount;
                ComboBox dirList = (ComboBox)typeof(EditorForm).GetField("cDimDir", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(ed);
                dirList.SelectedIndex = 1;
                check("Direction of a locked dimension: nothing changes, Redo stays", cv.Selected.DimDir + "," + (cv.UndoCount - undoBefore) + "," + cv.CanRedo + "," + cv.Styles[Tool.Dimension].DimDir + "," + dirList.SelectedIndex, "0,0,True,0,0");
                cv.AskDimension = real;
                Func<Shape, string> seen = s =>
                {
                    s.Offset(100, 100);
                    using (Bitmap b = Renderer.Flatten(cv.Image, new List<Shape> { s }, cv.Scale, Color.White, null)) using (MemoryStream ms = new MemoryStream()) { b.Save(ms, System.Drawing.Imaging.ImageFormat.Png); return Convert.ToBase64String(ms.ToArray()); }
                };
                Shape both = angle.Clone(), bare = angle.Clone(); both.LabelShow = 0; bare.Text = ""; bare.LabelShow = 0;
                string alone = seen(angle); got += (alone != seen(bare)) + "," + (alone != seen(both));
                check("Own text alone on angle, radius, area and length; the list keeps the value", got, "2mine+|2mine+|2mine+|2mine+|True,True");

                // the leader: tip, bend, text; one undo step; the tip stays when the text moves
                cv.Shapes.Clear(); cv.Sel.Clear(); int steps = cv.UndoCount;
                System.Reflection.FieldInfo box = typeof(Canvas).GetField("editBox", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                got = "";
                foreach (float x in new[] { 400f, 200f })      // the text right of the tip, then left of it
                {
                    cv.CurrentTool = Tool.Leader;
                    click(300, 200); click(x, 100);
                    using (Bitmap shot = new Bitmap(cv.Width, cv.Height)) cv.DrawToBitmap(shot, new Rectangle(Point.Empty, cv.Size));
                    ((TextBox)box.GetValue(cv)).Text = "Steel bracket\r\nsee detail 5"; cv.EndTextEdit(true);
                    Shape l = cv.Shapes[cv.Shapes.Count - 1];
                    List<PointF> path = Renderer.LeaderPath(l);
                    RectangleF r = ShapeOps.LocalRect(l);
                    got += Xy(path[0]) + "," + Xy(path[1]) + "," + (path[2].Y == path[1].Y) + "," + (x > 300 ? r.X > 400 : r.Right < 200) + "|";
                }
                int made = cv.UndoCount; cv.LockInside = false;
                Shape left = cv.Shapes[1], plain = Mk(cv, Tool.Text, 20, 20, 20, 20);
                plain.Text = "plain";
                cv.CurrentTool = Tool.Select; cv.SelectSimilar(left); string similar = cv.Sel.Count + "," + cv.Sel.Contains(plain) + "|";
                cv.Shapes.Remove(plain); cv.Selected = left;
                RectangleF small = ShapeOps.LocalRect(left);
                ((NumericUpDown)typeof(EditorForm).GetField("nFont", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(ed)).Value = 40;
                RectangleF big = ShapeOps.LocalRect(left);
                check("Select similar on a leader leaves plain texts; bigger letters grow away from the arrow", similar + (big.Width > small.Width * 1.5f) + "," + (Math.Abs(big.Right - small.Right) < 0.1f) + "," + Xy(left.Pts[2]), "2,False|True,True,300,200");
                // Keep inside: a wider text stays on the picture, and a tip that is cropped away does not push the text
                PointF[] home = left.Pts.ToArray(); Rectangle? crop = cv.CropRect;
                cv.LockInside = true;
                ((NumericUpDown)typeof(EditorForm).GetField("nFont", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(ed)).Value = 41;
                string inside = (big.X < 0) + "," + (ShapeOps.LocalRect(left).X >= 0) + "," + Xy(left.Pts[2]);
                left.FontSize = 20; cv.SetShapeText(left, "a much longer text in the list, all of it to be seen"); inside += "|" + (ShapeOps.LocalRect(left).X >= 0);
                left.Text = "x"; left.Pts[0] = left.Pts[1] = new PointF(450, 100);
                cv.CropRect = new Rectangle(350, 0, 250, 400); cv.Nudge(0, 1); inside += "|" + Xy(left.Pts[0]) + "," + Xy(left.Pts[2]);
                cv.LockInside = false; cv.CropRect = crop;
                check("Keep inside: a leader's wider text stays on the picture; a tip cropped away does not push it", inside, "True,True,300,200|True|450,101,300,200");
                left.Text = "Steel bracket\nsee detail 5"; left.Pts = new List<PointF>(home); left.FontSize = 40;

                plain.FontSize = 12; Canvas.MatchProps(plain, left);
                check("Match properties on a leader: the side at the arrow stays", left.FontSize + "," + (Math.Abs(ShapeOps.LocalRect(left).Right - small.Right) < 0.1f), "12,True");
                int styled = cv.UndoCount - made;
                Shape lead = cv.Shapes[0];
                PointF text = lead.Pts[0];
                got += (cv.UndoCount - steps - styled) + "|" + Canvas.ToolFor(lead) + "|";
                cv.CurrentTool = Tool.Select; cv.Selected = lead; cv.Nudge(20, 30);
                got += Xy(lead.Pts[2]) + "," + (lead.Pts[0].X - text.X) + "," + (lead.Pts[0].Y - text.Y);
                check("Leader: tip and bend where clicked, last piece level, text beside it; the tip stays when the text moves", got, "300,200,400,100,True,True|300,200,200,100,True,True|2|Leader|300,200,20,30");

                Shape same = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(cv.Shapes))[0], thin = lead.Clone();
                got = same.IsLeader + "," + same.Frame + "," + same.Pts.Count;
                thin.Frame = false; same = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new List<Shape> { thin }))[0]; got += "|" + same.Frame + "," + same.Width;
                got += "|" + ShapeOps.Hit(lead, new PointF(300, 200), 3) + "," + ShapeOps.Bounds(lead).Contains(301, 199) + "," + ShapeOps.Hit(lead, new PointF(300, 120), 3);
                float w0 = ShapeOps.LocalRect(lead).Width;
                ShapeOps.Transform(lead, p => new PointF(400 - p.Y, p.X), 90, false);
                got += "|" + Xy(lead.Pts[2]) + "," + lead.Angle + "," + (ShapeOps.LocalRect(lead).Width == w0);
                check("Leader: saved, with and without a frame; hit on its line; the text stays upright when the picture turns", got, "True,True,3|False,2|True,True,False|200,300,0,True");
            }
        }

        /// <summary>1.6: several shapes in one place: a line wins over a fill, Alt+click goes one deeper, and the menu lists them.</summary>
        static void V16Stacked(Action<string, string, string> check)
        {
            const System.Reflection.BindingFlags All = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            using (Bitmap pic = Canvas.BlankImage(400, 300, Color.White))
            using (EditorForm ed = new EditorForm(pic, "stacked"))
            {
                ed.Show(); Application.DoEvents();
                Canvas cv = ed.CanvasControl;
                Action<string, PointF> mouse = (n, p) => { PointF q = cv.ToScr(p); typeof(Canvas).GetMethod(n, All).Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, (int)Math.Round(q.X), (int)Math.Round(q.Y), 0) }); };
                Shape rect = Mk(cv, Tool.Rect, 50, 50, 350, 250), oval = Mk(cv, Tool.Ellipse, 50, 50, 350, 250), fill = Mk(cv, Tool.Polygon, 50, 50, 350, 50, 350, 250, 50, 250);
                rect.FillOpacity = oval.FillOpacity = 0; rect.Dash = oval.Dash = 0;
                fill.Width = 0; fill.Form = 1; fill.FillOpacity = 50;
                cv.CurrentTool = Tool.Select;
                PointF line = new PointF(306.1f, 220.7f), middle = new PointF(150, 120);      // on the oval; inside all three, off the centre mark
                Func<Shape, string> name = s => s == null ? "none" : EditorForm.KindName(s);
                Func<PointF, string> click = p => { mouse("OnMouseDown", p); mouse("OnMouseUp", p); return name(cv.Selected); };
                cv.Selected = null;
                string got = click(line) + "," + click(middle) + "," + click(line);
                cv.Selected = null; fill.FillOpacity = 100; got += "|" + click(line);
                fill.FillOpacity = 50; cv.Pick(fill); got += "|" + click(line);              // chosen on purpose: stays
                Shape photo = Mk(cv, Tool.Rect, 40, 40, 360, 260); photo.Kind = ShapeKind.Image; photo.Img = new Bitmap(4, 4);
                cv.Selected = null; got += "|" + click(line);
                check("A line wins over a see-through fill, not over a solid one or a picture", got, "Ellipse,Fill,Ellipse|Fill|Fill|Picture");
                cv.Shapes.Remove(photo);

                PointF corner = new PointF(306.1f, 220.7f);
                rect.FillOpacity = 20; cv.Selected = null;
                bool undo = cv.CanUndo;
                Func<string> alt = () => { WithAlt(() => { mouse("OnMouseDown", corner); mouse("OnMouseUp", corner); }); return cv.PickHint; };
                got = alt() + "|" + alt() + "|" + alt() + "|" + alt();
                mouse("OnMouseMove", middle);
                check("Alt+click goes one shape deeper and round again", got + "|" + (cv.PickHint == null) + "|" + (undo == cv.CanUndo), "Rectangle, 3 of 3|Fill, 1 of 3|Ellipse, 2 of 3|Rectangle, 3 of 3|True|True");

                cv.Selected = oval;
                Mk(cv, Tool.Rect, 50, 50, 350, 250).FillOpacity = 20;                       // a second rectangle: its own letter
                Point at = Point.Round(cv.ToScr(corner));
                typeof(Canvas).GetMethod("ShowContextMenu", All).Invoke(cv, new object[] { at, corner });
                Application.DoEvents();
                typeof(ContextMenuStrip).GetMethod("ProcessMnemonic", All).Invoke(cv.LastMenu, new object[] { 't' });
                Application.DoEvents();
                ToolStripMenuItem which = null;
                foreach (ToolStripItem i in cv.LastMenu.Items) if (i.Text == "Selec&t" && i == cv.LastMenu.Items[0]) which = (ToolStripMenuItem)i;
                got = "";
                foreach (ToolStripItem i in which.DropDownItems) got += i.Text + "|";
                which.DropDownItems[1].Select(); which.DropDown.Refresh(); Application.DoEvents();
                got += typeof(Canvas).GetField("lit", All).GetValue(cv) == fill;
                using (Bitmap shot = new Bitmap(cv.Width, cv.Height)) cv.DrawToBitmap(shot, new Rectangle(Point.Empty, cv.Size));      // lit up: draws without an error
                typeof(ToolStripDropDown).GetMethod("ProcessMnemonic", All).Invoke(which.DropDown, new object[] { 'f' });
                Application.DoEvents();
                got += "|" + name(cv.Selected) + "|" + (typeof(Canvas).GetField("lit", All).GetValue(cv) == null);
                check("Right-click, T lists the shapes here; a letter picks one, the one pointed at lights up", got, "&Rectangle|&Fill|&Ellipse|Re&ctangle|True|Fill|True");
                check("Letters for shape names in other languages", string.Join("|", Canvas.MenuLetters(new[] { "Fill", "Ellipse" }, new[] { "填充", "椭圆" }, false, false, true)), "填充 (&F)|椭圆 (&E)");
            }
        }

        /// <summary>1.4.4: every translation line is whole and keeps the key's placeholders; Japanese and Spanish load.</summary>
        static void V144Languages(Action<string, string, string> check)
        {
            Dictionary<string, string> keys = new Dictionary<string, string>();
            foreach (string code in new string[] { "ko", "ja", "es", "zh" })
            {
                List<string> own = new List<string>();
                string bad = "";
                int lines = 0;
                using (StreamReader r = new StreamReader(typeof(Lang).Assembly.GetManifestResourceStream("SnapMeasure." + code + ".txt"), Encoding.UTF8))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.Length == 0 || line[0] == '#') continue;
                        lines++;
                        string[] p = line.Split('\t');
                        if (p.Length != 2 || p[1].Trim().Length == 0) { bad += line + "; "; continue; }
                        own.Add(p[0]);
                        if (ToolSearch.KeyOf(p[0]) != ToolSearch.KeyOf(p[1])) bad += p[0] + " (shortcut); ";
                        foreach (string mark in new string[] { "{0}", "{1}", "{2}", "{3}", "\\n" })
                            if (p[0].Contains(mark) != p[1].Contains(mark)) bad += p[0] + " " + mark + "; ";
                    }
                }
                check("Translation file " + code + ": whole lines, same placeholders", bad + (lines > 750), "True");
                own.Sort(StringComparer.Ordinal);
                keys[code] = string.Join("|", own.ToArray());
            }
            check("All languages translate the same texts", (keys["ko"] == keys["ja"] && keys["ko"] == keys["es"] && keys["ko"] == keys["zh"]).ToString(), "True");
            Settings.Set("Language", "es");
            check("Spanish table", Lang.T("Rectangle (R)") + "|" + Lang.T("Save as…") + "|" + Lang.UiFamily, "Rectángulo (R)|Guardar como…|Segoe UI");
            Settings.Set("Language", "zh");
            check("Chinese table", Lang.T("Rectangle (R)") + "|" + Lang.T("Save as…") + "|" + Native.UiFont("Segoe UI", 9f, 1f).Name, "矩形 (R)|另存为…|Microsoft YaHei UI");
            Settings.Set("Language", "ja");
            check("Japanese table", Lang.T("Rectangle (R)") + "|" + Lang.T("Save as…") + "|" + Lang.UiFamily, "長方形 (R)|名前を付けて保存…|Yu Gothic UI");
            Settings.Set("Language", "en");
        }

        /// <summary>1.4.4 files: recent list, closed drawings, unfinished saves, a typed name.</summary>
        static void V144Files(Action<string, string, string> check, string dir)
        {
            Recent.Clear();
            for (int i = 0; i < 12; i++) Recent.Add(Path.Combine(dir, "r" + i + ".png"));
            Recent.Add(Path.Combine(dir, "r5.png"));
            List<string> files = Recent.Files();
            check("Recent files: ten, newest first, no doubles", files.Count + "|" + Path.GetFileName(files[0]) + "|" + Path.GetFileName(files[1]) + "|" + files.FindAll(x => x.EndsWith("r5.png")).Count, "10|r5.png|r11.png|1");

            Recent.Clear();
            for (int i = 0; i < 7; i++)
                using (Bitmap pic = Canvas.BlankImage(80, 60, Color.White))
                using (EditorForm ed = new EditorForm(pic, "closed " + i))
                {
                    Mk(ed.CanvasControl, Tool.Line, 5, 5, 40, 40);
                    ed.KeepClosed();
                    Thread.Sleep(5);
                }
            List<string> kept = Recent.Closed();
            check("Closed drawings: only the last five stay", kept.Count + "|" + kept[0].EndsWith("closed 6.snapm"), "5|True");
            using (EditorForm back = EditorForm.Reopen(kept[0], "closed 6"))
                check("Reopened drawing: shapes back, saved as new work", back.CanvasControl.Shapes.Count + "|" + (back.ProjectPath == null) + "|" + back.UnsavedWork, "1|True|True");
            Settings.Set("Remember", "0");
            using (Bitmap pic = Canvas.BlankImage(80, 60, Color.White))
            using (EditorForm ed = new EditorForm(pic, "not kept"))
            {
                Mk(ed.CanvasControl, Tool.Line, 5, 5, 40, 40);
                ed.KeepClosed();
                Recent.Add(Path.Combine(dir, "off.png"));
                check("Remember off: nothing new is kept", Recent.Closed().Count + "|" + Recent.Files().Count, "5|0");
                check("Typed name: cleaned and remembered", ed.ChosenName("  plan: A/1 ", "auto") + "|" + Settings.Get("LastSaveName", "") + "|" + ed.ChosenName("  ", "auto"), "plan_ A_1|plan: A/1|auto");
            }
            Settings.Set("Remember", "1");
            Recent.Clear();
            check("Clear removes the kept copies", Recent.Closed().Count.ToString(), "0");

            string pj = Path.Combine(dir, "selftest-unfinished.snapm");
            foreach (string old in Directory.GetFiles(dir, "selftest-unfinished*")) File.Delete(old);
            using (Bitmap pic = Canvas.BlankImage(80, 60, Color.White))
            {
                ProjectFile.Save(pj, pic, new List<Shape>(), new ScaleInfo());
                string none = Recent.UnfinishedSave(pj) ?? "none";
                Shape ln = new Shape(); ln.Kind = ShapeKind.Line; ln.Pts.Add(new PointF(1, 1)); ln.Pts.Add(new PointF(30, 30));
                ProjectFile.SaveQuiet(pj + ".saving", pic, new List<Shape> { ln }, new ScaleInfo(), new ProjectExtras());
                File.SetLastWriteTimeUtc(pj, DateTime.UtcNow.AddMinutes(-5));
                check("Unfinished save is found when newer", none + "|" + Path.GetFileName(Recent.UnfinishedSave(pj)), "none|selftest-unfinished.snapm.saving");
                using (EditorForm f = EditorForm.FromUnfinished(pj + ".saving", pj))
                    check("Unfinished copy opens under the project's name", f.CanvasControl.Shapes.Count + "|" + (f.ProjectPath == Path.GetFullPath(pj)) + "|" + f.UnsavedWork, "1|True|True");
                File.SetLastWriteTimeUtc(pj, DateTime.UtcNow.AddMinutes(5));
                check("Older unfinished copy is ignored", Recent.UnfinishedSave(pj) ?? "none", "none");
            }
        }

        /// <summary>The point label's three Show modes, a symbol marker under Texts (not copied, no line break), the typed opacity.</summary>
        static void V143Small(Action<string, string, string> check)
        {
            ScaleInfo sc = new ScaleInfo();
            Shape o = new Shape(); o.Kind = ShapeKind.Origin; o.Pts.Add(new PointF(0, 0));
            Shape c = new Shape(); c.Kind = ShapeKind.Coord; c.Pts.Add(new PointF(10, 20)); c.Text = "B3";
            string val = sc.Coord(c.Pts[0], o.Pts[0]), both, name, value;
            c.Mode = 0; both = Renderer.CoordLabel(c, "C1", sc, o);
            c.Mode = 1; name = Renderer.CoordLabel(c, "C1", sc, o);
            c.Mode = 2; value = Renderer.CoordLabel(c, "C1", sc, o);
            check("Point label: name + value, name only, value only", both + "|" + name + "|" + value, "B3\n" + val + "|B3|" + val);
            {
                c.Text = ""; c.Mode = 1;
                check("Point label: the automatic name until one is typed", Renderer.CoordLabel(c, "C1", sc, o), "C1");
                c.Text = "B3";
                using (Canvas dc = new Canvas())
                {
                    Shape only = new Shape(); only.Kind = ShapeKind.Origin; only.Pts.Add(new PointF(50, 60));
                    dc.Shapes.Add(only); dc.Sel.Add(only);
                    dc.DuplicateSelection();
                    check("A copy of the origin is a coordinate point", dc.Shapes.Count + "|" + dc.Shapes[0].Kind + "|" + dc.Shapes[1].Kind + "|" + dc.Shapes[1].Pts.Count, "2|Origin|Coord|2");
                }
                using (Canvas sc2 = new Canvas())
                {
                    Func<ShapeKind, int, string, Shape> make = (kind, mode, text) => { Shape s = new Shape(); s.Kind = kind; s.Mode = mode; s.Text = text; s.Pts.Add(new PointF(10, 10)); s.Pts.Add(new PointF(20, 20)); sc2.Shapes.Add(s); return s; };
                    Shape n1 = make(ShapeKind.Counter, 0, ""); make(ShapeKind.Counter, 0, ""); make(ShapeKind.Counter, 1, "");
                    Shape y1 = make(ShapeKind.Counter, 2, "Ø"); make(ShapeKind.Counter, 2, "★");
                    Shape pt = make(ShapeKind.Coord, 0, "a"); make(ShapeKind.Coord, 2, "b"); make(ShapeKind.Origin, 0, "");
                    string got = "";
                    foreach (Shape like in new[] { n1, y1, pt }) { sc2.SelectSimilar(like); got += sc2.Sel.Count + ";"; }
                    check("Select similar: same type, marker series apart", got, "2;1;2;");
                }
                {
                    string[] en = { "Cut", "Delete", "Lock shape", "Scale…", "Select similar", "Align parallel to…", "Close shape", "Add a cut-out", "Label…" };
                    string keyed = string.Join("|", Canvas.MenuLetters(en, en, true));
                    check("Menu letters: one each, none beside a Ctrl key, the upper of two keeps it", keyed, "Cut|&Delete|&Lock shape|&Scale…|Select si&milar|&Align parallel to…|&Close shape|Add a cut-out|Lab&el…");
                    check("Menu letters in other languages go in brackets", string.Join("|", Canvas.MenuLetters(new[] { "Copy", "Label…" }, new[] { "복사", "라벨…" }, false)), "복사|라벨 (&E)…");
                    check("Menu letters in Spanish: underlined in the word, never in brackets",
                          string.Join("|", Canvas.MenuLetters(new[] { "Cut", "Delete", "Scale…", "Isolate" }, new[] { "Cortar", "Eliminar", "Escalar…", "Aislar" }, true, true)), "Cortar|Eliminar|E&scalar…|A&islar");
                    string odd = "";
                    foreach (KeyValuePair<string, char> l in Canvas.Letters) if (l.Key.IndexOf(l.Value.ToString(), StringComparison.OrdinalIgnoreCase) < 0) odd += l.Key + " ";
                    check("Menu letters: each is in the command's own name", odd, "");
                    using (Panel pg = new Panel())
                    {
                        Label ml = new Label { AutoSize = true, Location = new Point(10, 10), Text = "Carpeta de guardado muy larga" };
                        TextBox mb = new TextBox(); mb.SetBounds(60, 8, 200, 24);
                        Label far = new Label { AutoSize = true, Location = new Point(300, 10), Text = "x" };
                        pg.Controls.AddRange(new Control[] { ml, mb, far });
                        Dialogs.MakeRoom(pg, 8);
                        check("A longer label pushes its box right, the box keeps its right edge", (mb.Left == ml.Right + 8) + "|" + mb.Right + "|" + far.Left, "True|260|300");
                    }
                }
                using (Bitmap pic = Canvas.BlankImage(300, 200, Color.White))
                using (EditorForm me = new EditorForm(pic, "menu keys"))
                {
                    me.Show(); Application.DoEvents();
                    Canvas mc = me.CanvasControl;
                    Mk(mc, Tool.Line, 10, 10, 80, 10); Mk(mc, Tool.Line, 10, 40, 80, 40);
                    mc.CurrentTool = Tool.Select; mc.Sel.Clear(); mc.Sel.Add(mc.Shapes[0]);
                    typeof(Canvas).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(mc, new object[] { new Point(20, 20), new PointF(40, 10) });
                    Application.DoEvents();
                    System.Reflection.MethodInfo press = typeof(ContextMenuStrip).GetMethod("ProcessMnemonic", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    press.Invoke(mc.LastMenu, new object[] { 'm' });
                    Application.DoEvents();
                    check("Right-click, then M selects similar", mc.Sel.Count.ToString(), "2");
                    // a letter without a command (Cut has none) changes nothing; G opens Arrange, whose own letters then work
                    mc.Sel.Clear(); mc.Sel.Add(mc.Shapes[0]);
                    Shape first = mc.Shapes[0];
                    System.Reflection.MethodInfo open = typeof(Canvas).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    open.Invoke(mc, new object[] { new Point(20, 20), new PointF(40, 10) });
                    Application.DoEvents();
                    press.Invoke(mc.LastMenu, new object[] { 'c' });
                    Application.DoEvents();
                    string kept = mc.Shapes.Count + "," + mc.Shapes.IndexOf(first);
                    if (!mc.LastMenu.Visible) { open.Invoke(mc, new object[] { new Point(20, 20), new PointF(40, 10) }); Application.DoEvents(); }
                    ToolStripMenuItem arrange = null;
                    foreach (ToolStripItem i in mc.LastMenu.Items) if (i.Text == "Arran&ge") arrange = (ToolStripMenuItem)i;
                    press.Invoke(mc.LastMenu, new object[] { 'g' });
                    Application.DoEvents();
                    bool opened = arrange.DropDown.Visible;
                    typeof(ToolStripDropDown).GetMethod("ProcessMnemonic", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(arrange.DropDown, new object[] { 'f' });
                    Application.DoEvents();
                    check("Right-click, G, then F brings to front", kept + "|" + opened + "|" + mc.Shapes.IndexOf(first), "2,0|True|1");
                }
                using (Canvas dk = new Canvas())
                {
                    dk.Dpi = 1; dk.Zoom = 1;
                    Shape ar = new Shape(); ar.Kind = ShapeKind.Area; ar.Width = 2; ar.FontSize = 14; ar.Text = "Glass"; ar.Stroke = Color.Blue;
                    foreach (PointF q in new[] { new PointF(0, 0), new PointF(400, 0), new PointF(400, 300), new PointF(0, 300) }) ar.Pts.Add(q);
                    ar.Holes = new List<List<PointF>> { new List<PointF> { new PointF(20, 20), new PointF(120, 20), new PointF(120, 90), new PointF(20, 90) } };
                    dk.Shapes.Add(ar);
                    int asked = 0;
                    dk.AskText = (title, initial) => { asked++; return null; };
                    Func<RectangleF> draw = () => { using (Bitmap w = Canvas.BlankImage(500, 400, Color.White)) using (Renderer.Flatten(w, new List<Shape> { ar }, new ScaleInfo(), null, null)) return ar.LabelRect; };
                    float full = draw().Height;
                    dk.DoubleClickSelect(new PointF(70, 20));       // a side of the cut-out
                    string got = ar.Holes[0].Count + "/" + ar.Pts.Count + "/" + asked;
                    dk.DoubleClickSelect(new PointF(200, 0));       // a side of the outline
                    got += "|" + ar.Holes[0].Count + "/" + ar.Pts.Count + "/" + asked;
                    draw();
                    dk.DoubleClickSelect(Geo.Center(ar.LabelRect)); // the value box
                    got += "|" + ar.Holes[0].Count + "/" + ar.Pts.Count + "/" + asked;
                    check("Double-click: a side adds a node, only the value box edits the label", got, "5/4/0|5/5/0|5/5/1");
                    Shape ln = new Shape(); ln.Kind = ShapeKind.Polyline; ln.Width = 2; ln.FontSize = 14; ln.Stroke = Color.Blue;
                    foreach (PointF q in new[] { new PointF(0, 0), new PointF(300, 0), new PointF(300, 200) }) ln.Pts.Add(q);
                    dk.Shapes.Clear(); dk.Shapes.Add(ln); dk.Sel.Clear(); asked = 0;
                    using (Bitmap w = Canvas.BlankImage(500, 400, Color.White)) using (Renderer.Flatten(w, new List<Shape> { ln }, new ScaleInfo(), null, null)) { }
                    dk.DoubleClickSelect(new PointF(150, 100));     // the missing closing side
                    string len = ln.Pts.Count + "/" + asked;
                    dk.DoubleClickSelect(new PointF(300, 100));
                    len += "|" + ln.Pts.Count + "/" + asked;
                    dk.DoubleClickSelect(Geo.Center(ln.LabelRect));
                    len += "|" + ln.Pts.Count + "/" + asked;
                    check("Double-click on a length: side adds, value box labels, open end ignored", len, "3/0|4/0|4/1");
                    ar.LabelShow = 2;
                    check("Area Show: Text only is one line", (draw().Height < full / 2.5f).ToString(), "True");
                    ln.LabelShow = 3;
                    using (Bitmap w = Canvas.BlankImage(500, 400, Color.White)) using (Renderer.Flatten(w, new List<Shape> { ln }, new ScaleInfo(), null, null)) { }
                    Shape ra = new Shape(); ra.Kind = ShapeKind.Radius; ra.Mode = 2;     // shows the diameter
                    ra.Pts.Add(new PointF(100, 0)); ra.Pts.Add(new PointF(0, 100)); ra.Pts.Add(new PointF(-100, 0));
                    EditorForm.SetShow(ra, new string[0], 0);                            // another kind's list: nothing changes
                    List<Shape> back = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { ln }));
                    check("Length Show: None draws no box and is saved", ln.LabelRect.IsEmpty + "|" + back[0].LabelShow, "True|3");
                    ra.LabelShow = 2;
                    check("Radius Text only still lists the diameter", Measure.Rows(new List<Shape> { ra }, new ScaleInfo(), false)[0].Type + "|" + EditorForm.ShowIndex(ra), "Diameter|6");
                    Shape orig = ra.Clone();
                    dk.DragArcEnd(ra, orig, 2, new PointF(102, 1));                      // the end dropped on the start
                    PointF mid; float rad;
                    Geo.Circle3(ra.Pts[0], ra.Pts[1], ra.Pts[2], out mid, out rad);
                    check("Arc end on its start: the same circle, closed", Math.Round(mid.X) + "," + Math.Round(mid.Y) + "|" + Math.Round(rad) + "|" + Math.Round(Geo.ArcLength(ra.Pts[0], ra.Pts[1], ra.Pts[2])) + "|" + (ra.Pts[0] == ra.Pts[2]),
                          "0,0|100|628|True");
                    string spares = Path.Combine(Recent.Root, "selftest-spare.snapm");
                    foreach (string n in new[] { "", ".saving", ".1a2b3c4d.saving", ".saving.123.kept", ".notes" }) File.WriteAllText(spares + n, "x");
                    Recent.RemoveSpares(spares);
                    check("Cut-off copies go; the project, a set-aside copy and other files stay", Directory.GetFiles(Recent.Root, "selftest-spare*").Length.ToString(), "3");
                    ra.Mode = 8; ra.LabelShow = 0;
                    Shape was = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { ra }))[0];
                    check("Text only saved by a test build is still text only", was.Mode + "|" + was.LabelShow, "7|2");
                    string before = Path.Combine(Recent.Root, "selftest-old-settings");
                    Directory.CreateDirectory(Path.Combine(before, "Closed drawings"));
                    File.WriteAllText(Path.Combine(before, "Closed drawings", "20200101-000000-000 old.snapm"), "x");
                    Recent.MoveOld(before);
                    string moved = Path.Combine(Recent.ClosedFolder, "20200101-000000-000 old.snapm");
                    check("Closed drawings kept beside the program move away", File.Exists(moved) + "|" + Directory.Exists(Path.Combine(before, "Closed drawings")), "True|False");
                    File.Delete(moved);
                }
                Shape fp = new Shape(); fp.Kind = ShapeKind.Coord; fp.Pts.Add(new PointF(20, 90)); fp.Pts.Add(new PointF(100, 40));
                fp.Stroke = Color.Blue; fp.Fill = Color.Lime; fp.Width = 1.5f; fp.FontSize = 14;
                Func<int, int> green = opacity =>
                {
                    fp.FillOpacity = opacity;
                    int n = 0;
                    using (Bitmap white = Canvas.BlankImage(200, 120, Color.White))
                    using (Bitmap flat = Renderer.Flatten(white, new List<Shape> { fp }, new ScaleInfo(), null, null))
                        for (int x = 0; x < flat.Width; x++)
                            for (int y = 0; y < flat.Height; y++) { Color px = flat.GetPixel(x, y); if (px.G > 200 && px.R < 80 && px.B < 80) n++; }
                    return n;
                };
                check("Point label box takes the fill colour and opacity", (green(0) == 0) + "|" + (green(100) > 200), "True|True");
            }
            {
                o.Mode = 1; c.Mode = 2;
                ScaleInfo zs = new ScaleInfo(); zs.OriginY = 100;
                string z = Renderer.CoordLabel(c, "C1", zs, o);
                MeasureRow row = Measure.Rows(new List<Shape> { o, c }, zs, false)[0];
                check("Elevation: a point shows Z only, from the origin's level", z + "|" + row.Type + "|" + row.Value + "|" + row.X.HasValue + row.Y.HasValue,
                      "Z " + zs.Fmt(80) + " px|Level|80|FalseFalse");
                using (Canvas zc = new Canvas())
                {
                    o.Mode = 0; zc.Shapes.Add(o);
                    zc.ToggleElevation();
                    string on = zc.Elevation.ToString();
                    string offered = "";
                    zc.AskText = (title, initial) => { offered = initial; return "1200"; };
                    zc.SetOriginValue();
                    on += "|" + offered + "|" + zc.Scale.OriginY + "|" + zc.Scale.OriginX;
                    zc.ToggleElevation();
                    check("Elevation: switched on the origin, one number sets its level", on + "|" + zc.Elevation, "True|0|1200|0|False");
                }
            }
            check("Symbol text: one to twelve characters on one line", EditorForm.SymbolOk("Ø") + "," + EditorForm.SymbolOk("") + "," + EditorForm.SymbolOk("a\nb") + "," + EditorForm.SymbolOk(new string('x', 13)), "True,False,False,False");
            check("Typed opacity", EditorForm.ParsePercent("75 %") + "," + EditorForm.ParsePercent(" 120 ") + "," + EditorForm.ParsePercent("abc"), "75,100,-1");
            using (Bitmap pic = Canvas.BlankImage(300, 200, Color.White))
            using (EditorForm ed = new EditorForm(pic, "small"))
            {
                Canvas cv = ed.CanvasControl;
                Shape sym = cv.Styles[Tool.Symbol].Clone(); sym.Pts.Clear(); sym.Pts.Add(new PointF(50, 50)); sym.Text = "Ø";
                cv.Shapes.Add(sym);
                ed.RefreshAll();
                check("A symbol marker is listed under Texts", ed.TextRows(), "Ø/M1");
            }
        }

        /// <summary>A note typed into the settings file is still there after SnapMeasure saves a setting.</summary>
        static void V143Ini(Action<string, string, string> check)
        {
            string p = Settings.FilePath;
            Settings.Set("IniTest", "1");
            Thread.Sleep(60);                               // the file's time must differ, or the new line is not re-read
            File.AppendAllText(p, "; my note" + Environment.NewLine);
            Settings.Set("IniTest", "2");
            check("Settings: a note typed into the ini stays", File.ReadAllText(p).Contains("; my note") + "|" + Settings.Get("IniTest", ""), "True|2");

            // never read (locked at start-up) and still locked at the first change: the rest of the file must survive
            System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            string survived = "";
            foreach (int ms in new[] { 80, 1000 })       // readable again during the read tries, and only after them
            {
                ((Dictionary<string, string>)typeof(Settings).GetField("d", hidden).GetValue(null)).Clear();
                typeof(Settings).GetField("readStamp", hidden).SetValue(null, DateTime.MinValue);
                FileStream held = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.None);
                Thread free = new Thread(() => { Thread.Sleep(ms); held.Dispose(); });
                free.Start();
                Settings.Set("IniTest3", ms.ToString());
                free.Join();
                string now = File.ReadAllText(p);
                survived += now.Contains("IniTest=2") + "," + now.Contains("IniTest3=" + ms) + "|";
            }
            typeof(Settings).GetField("readStamp", hidden).SetValue(null, DateTime.MinValue);      // read it afresh
            check("Settings: a locked file is not wiped", survived + Settings.Get("IniTest", ""), "True,True|True,False|2");

            // read before, then changed by another window and locked for a moment: that change must survive too
            Thread.Sleep(60);
            File.AppendAllText(p, "IniOther=yes" + Environment.NewLine);
            FileStream busy = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.None);
            Thread open = new Thread(() => { Thread.Sleep(80); busy.Dispose(); });
            open.Start();
            Settings.Set("IniTest", "4");
            open.Join();
            string both = File.ReadAllText(p);
            DateTime wrote = File.GetLastWriteTimeUtc(p);
            string inside = "", once = Guid.NewGuid().ToString("N");       // the file of an earlier run is still there
            Settings.Together(() => { Settings.Set("IniTest", "5"); Settings.Set("IniTwo", once); inside = Settings.Get("IniTest", "") + (File.GetLastWriteTimeUtc(p) == wrote) + File.ReadAllText(p).Contains(once); });
            string after = File.ReadAllText(p);
            Settings.Together(() => { Settings.Set("IniTest", "6"); Settings.Together(() => Settings.Set("IniTwo", once + "b")); Settings.Set("IniOther", "still"); });
            string nested = File.ReadAllText(p);
            check("Settings: a second window saved while the first still asks something keeps both", nested.Contains("IniTest=6") + "," + nested.Contains("IniTwo=" + once + "b") + "," + nested.Contains("IniOther=still"), "True,True,True");
            check("Settings saved together are written once, at the end", inside + "," + after.Contains("IniTest=5") + "," + after.Contains("IniTwo=" + once) + "," + after.Contains("IniOther=yes"), "5TrueFalse,True,True,True");
            check("Settings: another window's change survives a locked file", both.Contains("IniOther=yes") + "," + both.Contains("IniTest=4"), "True,True");
        }

        /// <summary>The coffee card: the seventh click on the About logo shows it, Esc closes it, and a new About window
        /// counts from zero.</summary>
        static void V143Egg(Action<string, string, string> check, string dir)
        {
            string seen = "";
            for (int window = 0; window < 2; window++)
            {
                using (System.Windows.Forms.Timer go = new System.Windows.Forms.Timer { Interval = 300 })
                using (System.Windows.Forms.Timer esc = new System.Windows.Forms.Timer { Interval = 100 })
                {
                    int cards = 0, taps = window == 0 ? 7 : 6, waited = 0;
                    Form aboutWin = null;
                    esc.Tick += (s, e) =>
                    {
                        foreach (Form of in Application.OpenForms)
                        {
                            CoffeeCard c = of as CoffeeCard;
                            if (c == null) continue;
                            bool covers = false;                   // it lies over the shortcut list (its own height)
                            foreach (Form of2 in Application.OpenForms)
                                foreach (Control list in of2.Controls.Find("keys", true)) { Rectangle lr = list.Parent.RectangleToScreen(list.Bounds); covers = c.Left == lr.Left && c.Top == lr.Top && c.Width == lr.Width; }
                            // the card is not modal: the Settings window must still answer while it shows
                            bool answers = aboutWin != null && aboutWin.Enabled;
                            Message m = Message.Create(c.Handle, 0x0100, (IntPtr)(int)Keys.Escape, IntPtr.Zero);
                            c.PreProcessMessage(ref m);            // the way a real key press arrives
                            if (c.IsDisposed && covers && answers) cards++;
                            else seen += "closed " + c.IsDisposed + ", over the list " + covers + ", window answers " + answers + ", card " + c.Bounds + " ";
                            esc.Stop();
                            if (aboutWin != null) aboutWin.Close();
                            return;
                        }
                        if (++waited >= (taps == 7 ? 30 : 4)) { esc.Stop(); if (aboutWin != null) aboutWin.Close(); }
                    };
                    go.Tick += (s, e) =>
                    {
                        go.Stop();
                        Form about = null;
                        foreach (Form of in Application.OpenForms) if (of.Controls.Find("logo", true).Length > 0) about = of;
                        if (about == null) return;
                        aboutWin = about;
                        Control logo = about.Controls.Find("logo", true)[0];
                        esc.Start();
                        for (int i = 0; i < taps; i++)
                        {
                            Native.SendMessage(logo.Handle, 0x0201, (IntPtr)1, (IntPtr)0x00050005);     // left button down
                            Native.SendMessage(logo.Handle, 0x0202, IntPtr.Zero, (IntPtr)0x00050005);   // and up
                        }
                    };
                    go.Start();
                    Dialogs.ShowSettings(null, 5);
                    seen += cards + "|";
                }
            }
            check("Seven clicks on the logo show the card once; six do not", seen, "1|0|");

            // pictures of the card for a look: light, dark, 200 % and Korean
            string was = Settings.Get("Language", "en"), centred = "";
            LinkLabel link = null;
            foreach (string look in new string[] { "light", "dark", "200", "ko" })
            {
                Theme.ForceDark = look == "dark";
                Settings.Set("Language", look == "ko" ? "ko" : "en");
                int z = look == "200" ? 2 : 1;
                using (CoffeeCard c = new CoffeeCard(new Rectangle(0, 0, 512 * z, 220 * z)))
                {
                    c.Show();
                    c.Drawn = 1f;
                    float left, right;
                    c.LineEnds(1f, out left, out right);
                    centred += Math.Abs(left + right - c.ClientSize.Width) < 0.5f && left < right ? "y" : "n";
                    int opened = 0;
                    c.Open = () => opened++;
                    List<LinkLabel> pair = new List<LinkLabel>();
                    foreach (Control k in c.Controls) { LinkLabel ll = k as LinkLabel; if (ll != null) pair.Add(ll); }
                    // one Yes link, in the middle; no "No"
                    centred += pair.Count == 1 && pair[0].Visible && Math.Abs(pair[0].Left * 2 + pair[0].Width - c.ClientSize.Width) <= 1 ? "y" : "n";
                    if (look == "light" && pair.Count > 0) link = pair[0];
                    using (Bitmap b = new Bitmap(c.Width, c.Height))
                    {
                        c.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                        b.Save(Path.Combine(dir, "selftest-coffee-" + look + ".png"));
                        if (look == "light")
                        {
                            // what is really drawn: the room between each name and its end of the line
                            float a, z2;
                            c.LineEnds(1f, out a, out z2);
                            int lastMe = 0, firstYou = b.Width;
                            Color paper = b.GetPixel(30, 30);
                            for (int y = 66; y < 106; y++)
                                for (int x = 20; x < b.Width - 20; x++)
                                {
                                    if (Math.Abs(b.GetPixel(x, y).GetBrightness() - paper.GetBrightness()) < 0.2f) continue;
                                    if (x < a - 2 && x > lastMe) lastMe = x;
                                    if (x > z2 + 2 && x < firstYou) firstYou = x;
                                }
                            float gapMe = a - lastMe, gapYou = firstYou - z2;
                            check("Both names sit equally close to the line", Math.Abs(gapMe - gapYou) <= 5 ? "yes" : gapMe + " and " + gapYou, "yes");
                        }
                    }
                    if (look == "light" && link != null)
                    {
                        typeof(LinkLabel).GetMethod("OnLinkClicked", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                            .Invoke(link, new object[] { new LinkLabelLinkClickedEventArgs(link.Links[0]) });
                        check("The card's Ko-fi link opens it and closes the card", opened + "|" + c.Visible, "1|False");
                    }
                    c.Close();
                }
            }
            check("Card line and link are centred", centred, "yyyyyyyy");
            Theme.ForceDark = false;
            Settings.Set("Language", was);
        }

        /// <summary>Settings → OK writes every choice back. The keys are spoiled while the window is open, so a choice
        /// that is not saved shows up. (Settings here are the self-test's own ini; the File Explorer ones are left alone.)</summary>
        static void V143Settings(Action<string, string, string> check, string dir)
        {
            string[,] want = {
                { "IconSize", "24" }, { "LockInside", "1" }, { "SaveFolder", dir }, { "FilePattern", "x-" + "$" + "{n}" }, { "ImageFormat", "jpg" },
                { "JpegQuality", "55" }, { "SaveProjectToo", "1" }, { "CopyPathOnSave", "1" }, { "CaptureMenu", "0" },
                { "CaptureMenuItems", App.MenuKeys[0] + "," + App.MenuKeys[1] }, { "AfterCapture", "2" }, { "CopyOnCapture", "0" },
                { "CaptureCursor", "1" }, { "CameraSound", "1" }, { "Notify", "0" }, { "Magnifier", "0" }, { "MatchCaptureSize", "1" },
                { "ShowCaptureCount", "0" }, { "Theme", "Light" }, { "RememberStyles", "1" }, { "CaptureDelay", "700" }, { "FestiveIcon", "0" } };
            int n = want.GetLength(0);
            for (int i = 0; i < n; i++) Settings.Set(want[i, 0], want[i, 1]);

            StringBuilder layout = new StringBuilder();
            Action<Control, string> walk = null;
            walk = (c, pad) =>
            {
                CheckBox cb = c as CheckBox;
                string text = c is TextBox && c.Text.Contains(dir) ? "(folder)" : System.Text.RegularExpressions.Regex.Replace(c.Text, @"\d", "#");
                layout.AppendLine(pad + c.GetType().Name + " [" + c.Name + "] " + text.Replace("\r", "").Replace("\n", " / ") + " " + c.Bounds +
                    (c.Enabled ? "" : " off") + (cb != null && cb.Checked ? " ticked" : "") + (c is ComboBox ? " #" + ((ComboBox)c).SelectedIndex : ""));
                foreach (Control k in c.Controls) walk(k, pad + "  ");
            };
            using (System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 800 })
            {
                t.Tick += (s, e) =>
                {
                    foreach (Form of in Application.OpenForms)
                        if (of.Text == "SnapMeasure settings")
                        {
                            t.Stop();
                            foreach (Control c in of.Controls)
                                if (c is TabControl) foreach (TabPage p in ((TabControl)c).TabPages) walk(p, "");
                            for (int i = 0; i < n; i++) Settings.Set(want[i, 0], "spoiled");
                            of.DialogResult = DialogResult.OK;
                            return;
                        }
                };
                t.Start();
                Dialogs.ShowSettings(null, 0);
            }
            string lost = "";
            for (int i = 0; i < n; i++) if (Settings.Get(want[i, 0], "") != want[i, 1]) lost += want[i, 0] + "=" + Settings.Get(want[i, 0], "") + " ";
            File.WriteAllText(Path.Combine(dir, "selftest-settings-layout.txt"), layout.ToString());
            check("Settings: OK saves every choice", lost, "");
        }

        static void V143Drawing(Action<string, string, string> check, string dir)
        {
            using (Canvas cv = new Canvas())
            {
                cv.Size = new Size(400, 300);
                cv.Image = Canvas.BlankImage(400, 300, Color.White);
                // 7 (the clipboard itself is left alone)
                bool done = cv.PasteText("a\r\nb\vc\n", null), none = cv.PasteText(" \r\n", null);
                check("Pasted text becomes a text box", done + "|" + none + "|" + cv.Shapes.Count + "|" + cv.Shapes[0].Kind + "|" + cv.Shapes[0].Text, "True|False|1|Text|a\nb\nc");
            }

            check("A picture's address pastes the picture", Canvas.IsPictureAddress("https://x.test/a.png", true) + "|" + Canvas.IsPictureAddress("https://x.test/a.png", false) + "|" + Canvas.IsPictureAddress("123", true), "True|False|False");
            Shape copy = new Shape(); copy.Kind = ShapeKind.Text; copy.Text = "x\vy"; copy.Pts.Add(new PointF(1, 1));
            check("Copying a text with a line break works", ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { copy }))[0].Text, "x\ny");

            // 12
            check("Preview pane copy is in a protected folder", ShellPreview.PaneCopy.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\", StringComparison.OrdinalIgnoreCase).ToString(), "True");

            check("Preview copy of this version needs no update", ShellPreview.OlderThanThis(Application.ExecutablePath).ToString(), "False");
            check("A busy file is told apart from other errors", ShellPreview.InUse(new IOException("x", unchecked((int)0x80070020))) + "|" + ShellPreview.InUse(new IOException("x", unchecked((int)0x80070070))), "True|False");

            // 8
            List<PointF> sq = new List<PointF> { new PointF(0, 0), new PointF(100, 0), new PointF(100, 100), new PointF(0, 100) };
            PointF a = Canvas.LevelWithNeighbour(sq, 2, true, new PointF(130, 96)), b = Canvas.LevelWithNeighbour(sq, 0, true, new PointF(4, -40)),
                c = Canvas.LevelWithNeighbour(sq, 0, false, new PointF(4, 90));
            check("Shift levels a corner with a neighbour", a.X + "," + a.Y + "|" + b.X + "," + b.Y + "|" + c.X + "," + c.Y, "130,100|0,-40|4,0");

            // 10
            using (Bitmap photo = new Bitmap(4, 2))
            {
                System.Drawing.Imaging.PropertyItem tag = (System.Drawing.Imaging.PropertyItem)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(System.Drawing.Imaging.PropertyItem));
                tag.Id = 0x112; tag.Type = 3; tag.Len = 2; tag.Value = new byte[] { 6, 0 };
                photo.SetPropertyItem(tag);
                Canvas.Upright(photo);
                check("Photo turned by its camera tag", photo.Width + "x" + photo.Height, "2x4");
            }

            // 17, 18
            StylePrefs.TestPath = Path.Combine(dir, "selftest-styles143.txt");
            try
            {
                using (Canvas from = new Canvas())
                {
                    from.Styles[Tool.Area].Stroke = Color.FromArgb(1, 2, 3);
                    from.Styles[Tool.Angle].Stroke = Color.FromArgb(4, 5, 6);
                    StylePrefs.Save(from);
                }
                using (Canvas to = new Canvas())
                {
                    StylePrefs.Apply(to);
                    check("Area and angle styles are remembered", to.Styles[Tool.Area].Stroke.B + "|" + to.Styles[Tool.Angle].Stroke.B, "3|6");
                }
            }
            finally { StylePrefs.Reset(); StylePrefs.TestPath = null; }
            Shape old = new Shape(); old.Kind = ShapeKind.Polygon; old.HeadStart = old.HeadEnd = (int)HeadStyle.HalfClosed;
            old.Pts.Add(new PointF(0, 0)); old.Pts.Add(new PointF(9, 0)); old.Pts.Add(new PointF(9, 9));
            ProjectFile.Sanitize(old);
            check("Closed polygon loses its hidden head", old.HeadStart + "|" + old.HeadEnd, "0|0");
        }

        static void V142Fill(Action<string, string, string> check)
        {
            Func<ShapeKind, float[], Shape> make = (kind, xy) =>
            {
                Shape s = new Shape(); s.Kind = kind; s.Width = 3;
                for (int i = 0; i + 1 < xy.Length; i += 2) s.Pts.Add(new PointF(xy[i], xy[i + 1]));
                return s;
            };
            using (Bitmap pic = Canvas.BlankImage(600, 400, Color.White))
            {
                using (Graphics g = Graphics.FromImage(pic)) using (Pen wall = new Pen(Color.Black, 3)) g.DrawLine(wall, 200, 0, 200, 400);
                using (Canvas cv = new Canvas())
                {
                    cv.Image = Effects.To32(pic);
                    bool nothing = cv.FillAt(new PointF(100, 100));
                    cv.Shapes.Add(make(ShapeKind.Rect, new float[] { 100, 100, 300, 300 }));
                    bool ok = cv.FillAt(new PointF(150, 150));
                    Shape f = cv.Shapes[0];
                    check("Fill: only annotations bound it", nothing + "|" + ok + "|" + f.Pts.Count + "|" + Math.Round(Math.Abs(Geo.SignedArea(f.Pts))), "False|True|4|40000");
                    int steps = cv.UndoCount;
                    cv.FillAt(new PointF(150, 150));
                    bool none = cv.UndoCount == steps;
                    cv.Styles[Tool.Fill].Fill = Color.FromArgb(1, 2, 3);
                    cv.FillAt(new PointF(150, 150));
                    check("Fill: the same colour again adds no undo step, another colour does", none + "|" + (cv.UndoCount - steps) + "|" + cv.Shapes[0].Fill.R, "True|1|1");
                    check("Fill: a small fill keeps its corner handles", ShapeOps.Handles(f, 20f).FindAll(h => h.Kind == HKind.Point).Count.ToString(), "4");
                }
                using (Canvas cv = new Canvas())
                {
                    // four separate lines, overshooting at the corners
                    cv.Image = Effects.To32(pic);
                    cv.Shapes.Add(make(ShapeKind.Line, new float[] { 80, 100, 320, 100 }));
                    cv.Shapes.Add(make(ShapeKind.Line, new float[] { 300, 80, 300, 320 }));
                    cv.Shapes.Add(make(ShapeKind.Line, new float[] { 320, 300, 80, 300 }));
                    cv.Shapes.Add(make(ShapeKind.Line, new float[] { 100, 320, 100, 80 }));
                    bool ok = cv.FillAt(new PointF(200, 200));
                    Shape f = cv.Shapes[0];
                    double a = ok ? Math.Abs(Geo.SignedArea(f.Pts)) : 0;
                    check("Fill: lines give clean corners", ok + "|" + f.Pts.Count + "|" + (Math.Abs(a - 40000) < 800), "True|4|True");
                }
                using (Canvas cv = new Canvas())
                {
                    // slanted lines, and a loose stub into the area: no staircase, no spike
                    cv.Image = Effects.To32(pic);
                    cv.Shapes.Add(make(ShapeKind.Polygon, new float[] { 100, 300, 250, 60, 460, 340 }));
                    cv.Shapes.Add(make(ShapeKind.Line, new float[] { 90, 200, 200, 220 }));
                    bool ok = cv.FillAt(new PointF(300, 260));
                    check("Fill: slanted edges stay straight", ok + "|" + (cv.Shapes[0].Pts.Count <= 8), "True|True");
                }
                using (Canvas cv = new Canvas())
                {
                    // no extra point beside a corner or half way along an edge
                    cv.Image = Effects.To32(pic);
                    cv.Shapes.Add(make(ShapeKind.Polygon, new float[] { 120, 420, 330, 80, 560, 440 }));
                    cv.Shapes.Add(make(ShapeKind.Line, new float[] { 100, 260, 300, 300 }));
                    bool ok = cv.FillAt(new PointF(380, 360));
                    check("Fill: a triangle has three corners", ok + "|" + cv.Shapes[0].Pts.Count, "True|3");
                }
                using (Canvas cv = new Canvas())
                {
                    cv.Image = Effects.To32(pic);
                    cv.Shapes.Add(make(ShapeKind.Ellipse, new float[] { 100, 100, 300, 300 }));
                    bool ok = cv.FillAt(new PointF(200, 200));
                    Shape f = cv.Shapes[0];
                    double a = ok ? Math.Abs(Geo.SignedArea(f.Pts)) : 0;
                    check("Fill: ellipse, no corner handles", ok + "|" + (Math.Abs(a / (Math.PI * 10000) - 1) < 0.02) + "|" + ShapeOps.Handles(f, 20f).FindAll(h => h.Kind == HKind.Point).Count, "True|True|0");
                }
            }
            using (Bitmap pic = Canvas.BlankImage(600, 400, Color.White))
            {
                using (Canvas cv = new Canvas())
                {
                    // a polygon with a cut-out: the ring keeps the opening, the opening fills on its own
                    cv.Image = Effects.To32(pic);
                    Shape outer = make(ShapeKind.Polygon, new float[] { 100, 100, 400, 100, 400, 350, 100, 350 });
                    outer.Holes = new List<List<PointF>> { new List<PointF> { new PointF(200, 180), new PointF(300, 180), new PointF(300, 260), new PointF(200, 260) } };
                    cv.Shapes.Add(outer);
                    bool ring = cv.FillAt(new PointF(150, 150));
                    Shape f = cv.Shapes[0];
                    string a = ring + "|" + (f.Holes == null ? 0 : f.Holes.Count) + "|" + Math.Round(Math.Abs(Geo.SignedArea(f.Pts)));
                    bool open = cv.FillAt(new PointF(250, 220));
                    Shape h = cv.Shapes.FindAll(x => Canvas.IsFillShape(x) && x != f)[0];
                    check("Fill keeps cut-outs open", a + "|" + open + "|" + Math.Round(Math.Abs(Geo.SignedArea(h.Pts))), "True|1|75000|True|8000");
                }
                using (Canvas cv = new Canvas())
                {
                    // lines poking into the area from outside, two of them close together: the outline ignores the loose ends
                    cv.Image = Effects.To32(pic);
                    cv.Shapes.Add(make(ShapeKind.Rect, new float[] { 100, 100, 300, 300 }));
                    cv.Shapes.Add(make(ShapeKind.Line, new float[] { 360, 150, 200, 180 }));
                    cv.Shapes.Add(make(ShapeKind.Line, new float[] { 360, 190, 215, 186 }));
                    cv.Shapes.Add(make(ShapeKind.Line, new float[] { 150, 360, 180, 270 }));
                    bool ok = cv.FillAt(new PointF(150, 200));
                    Shape f = cv.Shapes[0];
                    check("Fill: loose ends leave no jagged edge", ok + "|" + f.Pts.Count + "|" + Math.Round(Math.Abs(Geo.SignedArea(f.Pts))), "True|4|40000");
                }
                using (Canvas cv = new Canvas())
                {
                    // a sheet full of revision clouds still fills
                    cv.Image = Effects.To32(pic);
                    for (int i = 0; i < 150; i++) cv.Shapes.Add(make(ShapeKind.Cloud, new float[] { (i % 10) * 420, (i / 10) * 300, (i % 10) * 420 + 300, (i / 10) * 300 + 200 }));
                    System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                    bool ok = cv.FillAt(new PointF(150, 100));
                    check("Fill on a sheet of 150 clouds", ok + "|" + (sw.ElapsedMilliseconds < 3000), "True|True");
                }
                using (Canvas cv = new Canvas())
                {
                    // a revision cloud: the fill follows the scallops, and each can be picked without the other
                    cv.Image = Effects.To32(pic);
                    Shape cloud = make(ShapeKind.Cloud, new float[] { 100, 100, 400, 250 });
                    cv.Shapes.Add(cloud);
                    bool ok = cv.FillAt(new PointF(250, 170));
                    Shape f = cv.Shapes[0];
                    check("Fill follows a cloud's scallops", ok + "|" + (Math.Abs(Geo.SignedArea(f.Pts)) > 300 * 150 * 1.05) + "|" + (f.Pts.Count > 40), "True|True|True");
                    List<PointF> o = Renderer.CloudOutline(cloud);
                    check("Cloud and its fill picked apart", ShapeOps.Hit(cloud, new PointF(250, 170), 4f) + "|" + ShapeOps.Hit(f, new PointF(250, 170), 4f) + "|" + ShapeOps.Hit(cloud, o[5], 4f), "False|True|True");
                }
            }
            using (Bitmap pic = Canvas.BlankImage(400, 300, Color.White))
            using (EditorForm ed = new EditorForm(pic, "fill name"))
            {
                Canvas cv = ed.CanvasControl;
                cv.Shapes.Add(make(ShapeKind.Rect, new float[] { 50, 50, 200, 200 }));
                cv.FillAt(new PointF(100, 100));
                cv.CurrentTool = Tool.Select;
                cv.SelectShape(cv.Shapes[0]);
                ed.RefreshAll();
                check("A selected fill is called Fill", ed.StyleHeader, Lang.T("Fill") + " " + Lang.T("(selected)"));
                string was = ed.Lineless.ToString();
                cv.Shapes.Add(make(ShapeKind.Polygon, new float[] { 220, 50, 380, 50, 300, 200 }));
                cv.SelectShape(cv.Shapes[cv.Shapes.Count - 1]);
                ed.RefreshAll();
                check("A fill offers no line or Closed, a polygon does", was + "|" + ed.Lineless, "True|False");
                cv.SelectShape(null);
                ed.RefreshAll();
                check("Colour picker usable with nothing selected", ed.PickerReady.ToString(), "True");
            }
            using (Bitmap pic = Canvas.BlankImage(400, 300, Color.White))
            using (EditorForm ed = new EditorForm(pic, "find"))
            {
                Canvas cv = ed.CanvasControl;
                Shape num = cv.Styles[Tool.Counter].Clone(); num.Pts.Clear(); num.Pts.Add(new PointF(50, 50));
                Shape sym = cv.Styles[Tool.Symbol].Clone(); sym.Pts.Clear(); sym.Pts.Add(new PointF(90, 50)); sym.Text = "1";
                Shape txt = cv.Styles[Tool.Text].Clone(); txt.Pts.Clear(); txt.Pts.Add(new PointF(50, 100)); txt.Pts.Add(new PointF(200, 130)); txt.Text = "wall 1";
                cv.Shapes.Add(num); cv.Shapes.Add(sym); cv.Shapes.Add(txt);
                string tabs = " " + Lang.T("Texts") + " (2) " + Lang.T("Measurements & counts") + " (1)|";
                check("Find: the Texts tab", ed.FindTab("1", null), "texts" + tabs + "1  Symbol marker|Text – wall 1");
                check("Find: the Measurements & counts tab", ed.FindTab("1", true), "counts" + tabs + "1  Number marker");
                check("Find: never an empty tab beside matches", ed.FindTab("wall", null).Split(' ')[0], "texts");
                string said = ed.ReplaceOnPictureRow("wall", "door");
                check("Find goes back to its width", ed.FindWidths("wall"), "True|True");
                check("Replace leaves other texts alone when a picture word is chosen", said + "|" + txt.Text, Lang.T("Only text you typed can be replaced") + "|wall 1");
                int stepsWas = cv.UndoCount;
                ed.ReplaceThen("wall", "wall", false); ed.ReplaceThen("wall", "wall", true);
                check("Replace with the same word: no undo step", (cv.UndoCount - stepsWas) + "|" + txt.Text, "0|wall 1");
                check("Replacing the last text stays on Texts, nothing to zoom to", ed.ReplaceThen("1", "9", false), "texts 0 -1");
                // a symbol marker is never left empty, and SnapMeasure's own picture tag is not text you typed
                Shape ptr = new Shape(); ptr.Kind = ShapeKind.Image; ptr.Text = "Mouse pointer"; ptr.Pts.Add(new PointF(5, 5)); ptr.Pts.Add(new PointF(15, 15));
                cv.Shapes.Add(ptr);
                sym.Text = "Ø"; txt.Text = "Ø 12";
                ed.CloseFind();
                ed.ReplaceThen("Ø", "", true);
                check("Replace never empties a symbol marker", sym.Text + "|" + txt.Text, "Ø| 12");
                ed.CloseFind();
                ed.ReplaceThen("Mouse", "x", true);
                check("Replace leaves the picture tag alone", ptr.Text, "Mouse pointer");
                cv.Shapes.Remove(ptr);
                sym.Text = "Ø"; txt.Text = "Ø 12";
                ed.CloseFind();
                ed.ReplaceThen("Ø", "", false);
                check("Replace goes on past a symbol marker it can't empty", sym.Text + "|" + txt.Text, "Ø| 12");
                int reads = 0;
                Func<Bitmap, TextRecognition.Result> realRead = ed.ReadPicture;
                ed.ReadPicture = b => { reads++; throw new TimeoutException("test"); };
                ed.FindInPicture("a"); ed.FindInPicture("ab"); ed.FindInPicture("abc");
                ed.ReadPicture = realRead;
                check("Failed picture reading is not repeated", reads.ToString(), "1");
                // Chinese text comes one character at a time
                TextRecognition.Result chinese = new TextRecognition.Result();
                List<TextRecognition.Word> signs = new List<TextRecognition.Word>();
                foreach (string w in new[] { "图", "纸", "比", "例", "1:50", "wall", "A", "벽", "체" }) signs.Add(new TextRecognition.Word { Text = w, Box = new Rectangle(20 * signs.Count, 0, 20, 20) });
                chinese.Lines.Add(signs);
                using (EditorForm zh = new EditorForm(Canvas.BlankImage(200, 50, Color.White), "zh"))
                {
                    zh.ReadPicture = b => chinese;
                    string where = "";
                    foreach (string q in new[] { "纸比", "wall A", "wall", "图例" }) { where += "|"; foreach (Rectangle r in zh.FindInPicture(q)) where += r.X + "-" + r.Right; }
                    check("Chinese picture text: no spaces inside, found where it is", chinese.Text + where, "图纸比例 1:50 wall A 벽 체|20-60|100-140|100-120|");
                }
                sym.Text = "1"; txt.Text = "wall 1";
                ed.CloseFind();                                         // so that it searches the new texts
                check("Replace all stays on the Texts tab", ed.ReplaceThen("1", "9", true) + "|" + sym.Text + "|" + txt.Text, "texts 0 -1|9|wall 9");
                ed.CloseFind();
                string wasLook = Settings.Get("Theme", "Auto");
                Settings.Set("Theme", "Light"); Theme.Reset();
                using (EditorForm light = new EditorForm(Canvas.BlankImage(200, 150, Color.White), "light"))
                {
                    string before = light.SearchFill().Name;
                    Settings.Set("Theme", "Dark"); Theme.Reset();
                    check("An open light window keeps its light search box", light.SearchFill().Name, before);
                }
                Settings.Set("Theme", wasLook); Theme.Reset();
                string wasPick = Settings.Get("PickedColor", null), wasExt = Settings.Get("ExtendColour", null);
                Settings.Set("ExtendColour", "0");
                ed.RememberPicked(Color.FromArgb(51, 102, 153));
                ed.StepCanvas(true);
                Color corner = ((Bitmap)cv.Image).GetPixel(0, 0);
                check("Ctrl+Plus adds canvas in the picked colour", corner.R + "," + corner.G + "," + corner.B, "51,102,153");
                Settings.Set("PickedColor", wasPick ?? "-1"); Settings.Set("ExtendColour", wasExt ?? "0");
            }
            using (Bitmap shot = Canvas.BlankImage(800, 600, Color.White))
            using (RegionSelector rs = new RegionSelector(shot, new Rectangle(0, 0, 800, 600), new List<Rectangle>()))
            {
                Rectangle at = rs.HintArea;
                string was = rs.HintShown.ToString();
                rs.PointerAt(new Point(at.X + at.Width / 2, at.Bottom + 300));
                was += "|" + rs.HintShown;
                rs.PointerAt(new Point(at.X + at.Width / 2, at.Bottom + 10));
                check("Capture hint leaves as the pointer comes near", was + "|" + rs.HintShown, "True|True|False");
            }
        }

        /// <summary>1.4.2: the search box for tools and commands, and the Fill icon in its group's colour.</summary>
        static void V142Search(Action<string, string, string> check)
        {
            using (Bitmap icon = Icons.Make(Tool.Fill, 64))
            {
                int red = 0, blue = 0;
                for (int y = 0; y < icon.Height; y++)
                    for (int x = 0; x < icon.Width; x++)
                    {
                        Color c = icon.GetPixel(x, y);
                        if (c.A < 200) continue;
                        if (c.R > c.B + 80 && c.R > c.G + 80) red++;
                        if (c.B > c.R + 60) blue++;
                    }
                check("Fill icon in the draw colour", (red > 200) + "|" + blue, "True|0");
            }
            check("Shortcut read from tooltips", ToolSearch.KeyOf("Rectangle (R)") + "|" + ToolSearch.KeyOf("Fill: click … (Shift+F)") + "|" +
                  ToolSearch.KeyOf("Focus: box (H, B = pixelate)") + "|" + ToolSearch.KeyOf("Ctrl+G") + "|" + ToolSearch.KeyOf("Open an image (or a page)"),
                  "R|Shift+F|H|Ctrl+G|");
            using (Bitmap pic = Canvas.BlankImage(400, 300, Color.White))
            using (EditorForm f = new EditorForm(pic, "search"))
            {
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(0, -20000); f.Size = new Size(1700, 900); f.ShowInTaskbar = false;
                f.Show(); Application.DoEvents();
                List<ToolSearch.Entry> all = f.SearchEntries();
                Func<string, string> first = q => { List<ToolSearch.Entry> m = ToolSearch.Match(all, q, 9); return m.Count > 0 ? m[0].Name : "-"; };
                check("Search finds tools", first("clo") + "|" + first("rect") + "|" + first("bucket") + "|" + first("rev cl") + "|" + first("qqq"),
                      "Revision cloud|Rectangle|Fill|Revision cloud|-");
                check("Search finds menu commands", first("gray") + "|" + first("rotate right") + "|" + first("save as") + "|" + first("replace"),
                      "Grayscale|Rotate right 90°|Save as|Find and replace");
                check("Search leaves out what is switched off", all.Exists(x => x.Name == "Undo") + "|" + all.Exists(x => x.Name == "Find"), "False|False");
                string got = f.TrySearch("clo");
                check("Search picks the tool", got + "|" + f.CanvasControl.CurrentTool, "Revision cloud|Cloud");
                f.CanvasControl.CurrentTool = Tool.Select;
                f.Size = new Size(f.MinimumSize.Width, f.Height); Application.DoEvents();
                got = f.TrySearch("ellipse");
                check("Search in a narrow window", got + "|" + f.CanvasControl.CurrentTool, "Ellipse|Ellipse");
                f.Hide();
            }
        }

        /// <summary>Checks for 1.3: highlighter pen, text frame = line width, 8-handle text box, text list edits, capture key names.</summary>
        static void V13(Canvas cv, string dir, Action<string, string, string> check)
        {
            List<Shape> saved = new List<Shape>(cv.Shapes);
            cv.Shapes.Clear();

            // highlighter pen: a see-through freehand stroke that survives save / paste and has no arrowheads
            Shape mk = Mk(cv, Tool.Marker, 100, 520, 180, 522, 300, 519);
            List<Shape> rt = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { mk }));
            check("Highlighter pen round-trip", rt.Count + "|" + (rt.Count > 0 ? rt[0].IsMarkerPen + "/" + rt[0].StrokeOpacity + "/" + rt[0].HasHeads + "/" + Canvas.ToolFor(rt[0]) : "-"),
                  "1|True/45/False/Marker");

            // text: line width is the frame; a 1.2 text without a frame loads with width 0, one with a frame keeps its width
            List<Shape> old = ProjectFile.ShapesFromXml("<shapes><shape kind=\"Text\" stroke=\"FFFF0000\" fill=\"FFFFFFFF\" width=\"2\" text=\"plain\"><p x=\"10\" y=\"10\"/></shape>" +
                                                        "<shape kind=\"Text\" stroke=\"FFFF0000\" fill=\"FFFFFFFF\" width=\"3\" frame=\"1\" text=\"framed\"><p x=\"10\" y=\"60\"/></shape></shapes>");
            check("1.2 text frame becomes line width", old.Count + "|" + (old.Count == 2 ? old[0].Width.ToString("F0") + "/" + old[1].Width.ToString("F0") : "-"), "2|0/3");
            check("New text has no frame", cv.Styles[Tool.Text].Width.ToString("F0"), "0");

            // text box: the bottom-right corner sets width and height; the text wraps and keeps its size
            Shape tb = Mk(cv, Tool.Text, 100, 100, 260, 100); tb.Text = "Box"; tb.FontSize = 20;
            Shape tb2 = tb.Clone();
            ShapeOps.DragHandle(tb2, tb, new Handle(PointF.Empty, HKind.Box, 4), new PointF(364, 202), false);
            SizeF sz = Renderer.TextSize(tb2);
            check("Text box corner handle", Renderer.WrapWidth(tb2).ToString("F0") + "x" + sz.Height.ToString("F0") + "|" + tb2.FontSize.ToString("F0"), "260x100|20");
            check("Text box has 8 handles", ShapeOps.Handles(tb2, 30f).FindAll(h => h.Kind == HKind.Box).Count.ToString(), "8");

            // the editor's text list changes a text as one undo step
            Shape bub = Mk(cv, Tool.Bubble, 400, 100, 560, 170); bub.Text = "Old";
            cv.SetShapeText(bub, "New\nline");
            string after = bub.Text;
            cv.Undo();
            check("Text list edit + undo", after.Replace("\n", "/") + "|" + cv.Shapes.Find(x => x.Kind == ShapeKind.Bubble).Text, "New/line|Old");

            // capture keys: shown in words, and keys that would block typing are refused
            check("Capture key names", Hotkeys.Text(Keys.PrintScreen) + "|" + Hotkeys.Text(Keys.Control | Keys.Shift | Keys.D1) + "|" + Hotkeys.Text(Keys.Alt | Keys.F9),
                  "PrtSc|Ctrl+Shift+1|Alt+F9");
            check("Keys that block typing are refused", Hotkeys.Usable(Keys.A) + "|" + Hotkeys.Usable(Keys.Shift | Keys.A) + "|" + Hotkeys.Usable(Keys.Control | Keys.A) + "|" + Hotkeys.Usable(Keys.F8),
                  "False|False|True|True");

            // radius / diameter: 3 points on a circle round (300,300) with radius 100 px = 1 m
            ScaleInfo sc = cv.Scale;
            Shape rad = Mk(cv, Tool.Radius, 200, 300, 300, 200, 400, 300);
            MeasureRow rr = Measure.Rows(cv.Shapes, sc, false).Find(r => r.Shape == rad);
            CultureInfo cc = CultureInfo.CurrentCulture;
            // new radius shapes show the diameter (1.3.2 default); the list row follows the label
            check("Radius Ø / arc length", rr == null ? "-" : rr.Name + "|" + rr.Display + "|" + (rr.Perimeter ?? 0).ToString("F2", CultureInfo.InvariantCulture),
                  "R1|" + (2.0).ToString("N2", cc) + " m|3.14");
            rad.Mode = 1;
            MeasureRow rr1 = Measure.Rows(cv.Shapes, sc, false).Find(r => r.Shape == rad);
            check("Radius R when set to Radius", rr1 == null ? "-" : rr1.Display, (1.0).ToString("N2", cc) + " m");
            rad.Mode = 2;
            Shape arc = Mk(cv, Tool.Arc, 500, 300, 600, 200, 700, 300);
            List<Shape> rt5 = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { rad, arc }));
            check("Arc and radius round-trip", rt5.Count + "|" + (rt5.Count == 2 ? rt5[0].Kind + "/" + rt5[1].Kind + "/" + rt5[1].Pts.Count : "-"), "2|Radius/Arc/3");
            check("Arc hit test", ShapeOps.Hit(arc, new PointF(600, 201), 3) + "|" + ShapeOps.Hit(arc, new PointF(600, 280), 3), "True|False");

            // polygon with Closed unticked = open polyline, with arrowheads possible
            Shape pl = Mk(cv, Tool.Polygon, 100, 600, 200, 650, 300, 600); pl.Mode = 1; pl.HeadEnd = (int)HeadStyle.Filled;
            List<Shape> rt6 = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { pl }));
            check("Open polygon (polyline)", pl.IsOpenPath + "|" + pl.HasHeads + "|" + pl.CanBeCloud + "|" + (rt6.Count == 1 ? rt6[0].Mode + "/" + rt6[0].HeadEnd : "-"), "True|True|False|1/1");

            // text underline / strike out, area label position, cloud only for closed shapes
            Shape tu = Mk(cv, Tool.Text, 100, 700); tu.Text = "U"; tu.Underline = true; tu.Strikeout = true;
            Shape ar = Mk(cv, Tool.Area, 600, 500, 800, 500, 800, 650, 600, 650); ar.LabelOffset = new PointF(150, -40);
            List<Shape> rt7 = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { tu, ar }));
            check("Text U/S and moved area label round-trip", rt7.Count == 2 ? rt7[0].Underline + "/" + rt7[0].Strikeout + "|" + P(rt7[1].LabelOffset) : "-", "True/True|150.00,-40.00");
            check("Cloud only round closed shapes", cv.Styles[Tool.Line].CanBeCloud + "|" + cv.Styles[Tool.Ellipse].CanBeCloud + "|" + cv.Styles[Tool.Freehand].CanBeCloud, "False|True|False");

            // a freehand arrow stops where its head begins
            List<PointF> line = new List<PointF> { new PointF(0, 0), new PointF(50, 0), new PointF(100, 0) };
            List<PointF> cut = Geo.TrimPath(line, 10, 20);
            check("Freehand stroke trimmed for its heads", P(cut[0]) + " " + P(cut[cut.Count - 1]), "10.00,0.00 80.00,0.00");

            // the captured mouse pointer is a separate picture that can be deleted
            using (Bitmap ptr = new Bitmap(12, 19))
            {
                int before = cv.Shapes.Count;
                cv.AddPointerPicture(new Bitmap(ptr), new Point(40, 40));
                Shape ps = cv.Shapes[cv.Shapes.Count - 1];
                check("Pointer is its own picture", (cv.Shapes.Count - before) + "|" + ps.Kind + "|" + ps.Text, "1|Image|Mouse pointer");
            }

            // area tool: show area + perimeter / area only / perimeter only (Q); Excel rows follow
            Shape aP = Mk(cv, Tool.Area, 1000, 100, 1200, 100, 1200, 200, 1000, 200); aP.Mode = 2;
            Shape aA = Mk(cv, Tool.Area, 1000, 300, 1200, 300, 1200, 400, 1000, 400); aA.Mode = 1;
            List<MeasureRow> rows13 = Measure.Rows(cv.Shapes, sc, false);
            MeasureRow rP = rows13.Find(r => r.Shape == aP), rA = rows13.Find(r => r.Shape == aA);
            check("Area tool: perimeter only", rP == null ? "-" : rP.Name + "|" + rP.Type + "|" + rP.Display + "|" + aP.ShowsArea + "/" + aP.ShowsPerimeter,
                  "P1|Perimeter|" + (6.0).ToString("N2", cc) + " m|False/True");
            check("Area tool: area only", rA == null ? "-" : rA.Type + "|" + aA.ShowsArea + "/" + aA.ShowsPerimeter, "Area|True/False");
            List<Shape> rt8 = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { aP }));
            check("Perimeter-only area round-trip", rt8.Count == 1 ? rt8[0].Kind + "/" + rt8[0].Mode : "-", "Area/2");

            // radius: diameter only, and its label moves from halfway along the radius line
            Shape rd = rad.Clone(); rd.Mode = 2;
            MeasureRow rdr = Measure.Rows(new List<Shape> { rd }, sc, false).Find(r => r.Shape == rd);
            check("Radius: diameter only", rdr == null ? "-" : rdr.Type + "|" + rdr.Display, "Diameter|" + (2.0).ToString("N2", cc) + " m");
            Shape rd2 = rd.Clone();
            ShapeOps.DragHandle(rd2, rd, new Handle(PointF.Empty, HKind.Label, 0), new PointF(400, 250), false);
            check("Radius label moves", P(ShapeOps.LabelAnchor(rd)) + "|" + P(rd2.LabelOffset), "300.00,250.00|100.00,0.00");

            // match properties: the look is copied, the text and points are not
            Shape mSrc = Mk(cv, Tool.Line, 0, 0, 10, 10); mSrc.Stroke = Color.FromArgb(255, 0, 128, 0); mSrc.Width = 7; mSrc.Dash = 1; mSrc.FontSize = 33; mSrc.Bold = true; mSrc.Shadow = true;
            Shape mT = Mk(cv, Tool.Bubble, 50, 50, 150, 100); mT.Text = "keep";
            Canvas.MatchProps(mSrc, mT);
            check("Match properties", mT.Stroke.G + "|" + mT.Width + "|" + mT.FontSize + "|" + mT.Bold + "|" + mT.Text + "|" + P(mT.Pts[0]), "128|7|33|True|keep|50.00,50.00");

            // focus strength: magnify factor and pixel size, round-trip, and older files keep their look
            Shape fz = Mk(cv, Tool.Highlight, 50, 700, 150, 760); fz.Mode = (int)HighlightMode.Magnify; fz.Strength = 6;
            Shape fp = Mk(cv, Tool.Highlight, 200, 700, 300, 760); fp.Mode = (int)HighlightMode.PixelateOutside; fp.Strength = 5;
            Shape fold = fp.Clone(); fold.Strength = 0; fold.Width = 3;
            List<Shape> rt9 = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { fz, fp, fold }));
            check("Focus strength", fz.MagnifyFactor.ToString("0.0", CultureInfo.InvariantCulture) + "|" + fp.PixelBlock + "|" + fold.PixelBlock + "|" +
                  fold.ShownStrength(false) + "|" + cv.Styles[Tool.Highlight].MagnifyFactor.ToString("0.0", CultureInfo.InvariantCulture) + "|" +
                  (rt9.Count == 3 ? rt9[0].Strength + "/" + rt9[1].Strength + "/" + rt9[2].Strength : "-"), "4.0|20|12|3|2.0|6/5/0");
            cv.Shapes.Remove(fz); cv.Shapes.Remove(fp);

            // focus on a pasted picture: grayscale / pixelate change it too; Cut blanks inside or outside
            using (Bitmap fb = new Bitmap(200, 100))
            using (Bitmap pic = new Bitmap(60, 60))
            {
                using (Graphics q = Graphics.FromImage(fb)) q.Clear(Color.FromArgb(200, 30, 30));
                using (Graphics q = Graphics.FromImage(pic)) q.Clear(Color.FromArgb(20, 60, 220));
                Shape ps = new Shape(); ps.Kind = ShapeKind.Image; ps.Img = pic; ps.FillOpacity = 100; ps.Width = 0;
                ps.Pts.Add(new PointF(20, 20)); ps.Pts.Add(new PointF(80, 80));
                Func<int, float[], Color[]> run = (mode, box) =>
                {
                    Shape h = cv.Styles[Tool.Highlight].Clone(); h.Pts.Clear(); h.Mode = mode; h.Angle = 0;
                    h.Pts.Add(new PointF(box[0], box[1])); h.Pts.Add(new PointF(box[2], box[3]));
                    using (Bitmap o = new Bitmap(200, 100))
                    using (Graphics q = Graphics.FromImage(o))
                    {
                        q.DrawImage(fb, 0, 0, 200, 100);
                        Renderer.DrawAll(q, new List<Shape> { ps, h }, fb, cv.Scale, null, true);
                        return new Color[] { o.GetPixel(50, 50), o.GetPixel(150, 50) };
                    }
                };
                Func<Color, string> gray = c => Math.Abs(c.R - c.G) < 4 && Math.Abs(c.G - c.B) < 4 ? "gray" : "colour";
                Color[] gIn = run((int)HighlightMode.GrayscaleInside, new float[] { 0, 0, 200, 100 });
                Color[] gOut = run((int)HighlightMode.Grayscale, new float[] { 120, 0, 200, 100 });
                check("Focus on pasted picture", gray(gIn[0]) + "|" + gray(gOut[0]) + "|" + gray(gOut[1]), "gray|gray|colour");

                // a picture pasted outside the captured picture (to the left of it) gets the same treatment
                Shape po = ps.Clone(); po.Img = pic; po.Pts.Clear(); po.Pts.Add(new PointF(-70, 20)); po.Pts.Add(new PointF(-10, 80));
                Func<int, float[], Color[]> runOut = (mode, box) =>
                {
                    Shape h = cv.Styles[Tool.Highlight].Clone(); h.Pts.Clear(); h.Mode = mode; h.Angle = 0;
                    h.Pts.Add(new PointF(box[0], box[1])); h.Pts.Add(new PointF(box[2], box[3]));
                    using (Bitmap o = new Bitmap(300, 100))
                    using (Graphics q = Graphics.FromImage(o))
                    {
                        q.TranslateTransform(100, 0);
                        q.DrawImage(fb, 0, 0, 200, 100);
                        Renderer.DrawAll(q, new List<Shape> { po, h }, fb, cv.Scale, null, true);
                        return new Color[] { o.GetPixel(60, 50), o.GetPixel(250, 50) };   // the outside picture, the captured picture
                    }
                };
                Color[] oOut = runOut((int)HighlightMode.Grayscale, new float[] { 120, 0, 200, 100 });
                Color[] oIn = runOut((int)HighlightMode.GrayscaleInside, new float[] { -90, 0, 200, 100 });
                Color[] oPix = runOut((int)HighlightMode.PixelateOutside, new float[] { 120, 0, 200, 100 });
                check("Focus on picture outside the capture", gray(oOut[0]) + "|" + gray(oIn[0]) + "|" + gray(oIn[1]) + "|" + (oPix[0].B > 150 ? "blue" : "lost"),
                      "gray|gray|gray|blue");
            }

            // focus perimeter: clicked corners, with a cut-out (X) that stays untouched
            using (Bitmap fb = new Bitmap(200, 200))
            {
                using (Graphics q = Graphics.FromImage(fb)) q.Clear(Color.FromArgb(200, 30, 30));
                Shape pf = cv.Styles[Tool.Highlight].Clone(); pf.Pts.Clear(); pf.Angle = 0;
                pf.Mode = (int)HighlightMode.GrayscaleInside; pf.Form = (int)HighlightForm.Perimeter;
                pf.Pts.AddRange(new[] { new PointF(10, 10), new PointF(190, 10), new PointF(190, 190), new PointF(10, 190) });
                pf.Holes = new List<List<PointF>> { new List<PointF> { new PointF(80, 80), new PointF(120, 80), new PointF(120, 120), new PointF(80, 120) } };
                Func<Color, string> gray2 = c => Math.Abs(c.R - c.G) < 4 && Math.Abs(c.G - c.B) < 4 ? "gray" : "colour";
                string px;
                using (Bitmap o = new Bitmap(200, 200))
                using (Graphics q = Graphics.FromImage(o))
                {
                    q.DrawImage(fb, 0, 0, 200, 200);
                    Renderer.DrawAll(q, new List<Shape> { pf }, fb, cv.Scale, null, true);
                    px = gray2(o.GetPixel(40, 40)) + "|" + gray2(o.GetPixel(100, 100)) + "|" + gray2(o.GetPixel(5, 5));
                }
                List<Shape> rtF = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { pf }));
                string rtS = rtF.Count == 1 ? rtF[0].IsFocusPoly + "/" + rtF[0].Pts.Count + "/" + (rtF[0].Holes != null ? rtF[0].Holes.Count : 0) : "-";
                check("Focus perimeter with cut-out", px + "|" + rtS + "|" + pf.IsPoly + "|" + ShapeOps.Hit(pf, new PointF(40, 40), 2) + "|" + Canvas.CanHaveHoles(pf),
                      "gray|colour|colour|True/4/1|True|True|True");
            }

            // focus border: every mode draws its outline in the line colour when it has a width (1.4.2: 0 by default)
            using (Bitmap fb = new Bitmap(100, 100))
            {
                using (Graphics q = Graphics.FromImage(fb)) q.Clear(Color.White);
                List<string> bd = new List<string>();
                foreach (int mode in new[] { (int)HighlightMode.Marker, (int)HighlightMode.Spotlight, (int)HighlightMode.Grayscale, (int)HighlightMode.Pixelate })
                {
                    Shape h = cv.Styles[Tool.Highlight].Clone(); h.Pts.Clear(); h.Mode = mode; h.Angle = 0; h.Stroke = Color.Blue; h.StrokeOpacity = 100; h.Width = 1;
                    h.Pts.Add(new PointF(20.5f, 20.5f)); h.Pts.Add(new PointF(80.5f, 80.5f));
                    using (Bitmap o = new Bitmap(100, 100))
                    using (Graphics q = Graphics.FromImage(o))
                    {
                        q.DrawImage(fb, 0, 0, 100, 100);
                        Renderer.DrawAll(q, new List<Shape> { h }, fb, cv.Scale, null, true);
                        Color c = o.GetPixel(50, 20);
                        bd.Add(c.B > 150 && c.R < 120 ? "border" : "none");
                    }
                }
                check("Focus border in every mode", string.Join("|", bd.ToArray()) + "|" + cv.Styles[Tool.Highlight].Width, "border|border|border|border|0");
            }

            // radius Show: all three values; capture keys include opening the clipboard picture (Ctrl+Shift+7)
            {
                ScaleInfo ra = new ScaleInfo();
                check("Radius label: all", Renderer.RadiusText(7, ra, 10f, 31.4159).Replace("\n", " | "),
                      Renderer.RadiusText(1, ra, 10f, 0) + " | " + Renderer.RadiusText(2, ra, 10f, 0) + " | " + Renderer.RadiusText(6, ra, 10f, 31.4159));
                int ci = Array.IndexOf(Hotkeys.Ids, "Clipboard");
                int ti = Array.IndexOf(Hotkeys.Ids, "Text");
                check("Capture text keys", Hotkeys.Text(Hotkeys.Default(ti, 0)) + "|" + Hotkeys.Text(Hotkeys.Default(ti, 1)), "Ctrl+Shift+T|Ctrl+Shift+6");
                check("Clipboard key", ci + "|" + Hotkeys.Text(Hotkeys.Default(ci, 1)) + "|" + Hotkeys.Labels.Length, "6|Ctrl+Shift+7|7");
            }

            // arrow: the tail end is cut flat (no round cap sticking out behind the start point)
            using (Bitmap ab = new Bitmap(120, 40))
            using (Graphics q = Graphics.FromImage(ab))
            {
                q.Clear(Color.White);
                Shape arT = cv.Styles[Tool.Arrow].Clone(); arT.Pts.Clear(); arT.Pts.Add(new PointF(30, 20)); arT.Pts.Add(new PointF(110, 20));
                arT.Width = 12; arT.HeadStart = 0; arT.Shadow = false;
                Renderer.Draw(q, arT, ab, cv.Scale, null);
                check("Arrow tail flat", (ab.GetPixel(27, 20).R > 240 ? "flat" : "round") + "|" + (ab.GetPixel(33, 20).G < 200 ? "drawn" : "missing"), "flat|drawn");
            }

            // angle with Shift: a tilted first arm still lets the second arm go level or plumb
            PointF snapH = Canvas.AngleArmSnap(new PointF(0, 0), new PointF(100, -58), new PointF(100, 6));
            PointF snapV = Canvas.AngleArmSnap(new PointF(0, 0), new PointF(100, -58), new PointF(-4, 100));
            check("Angle Shift snaps level / plumb", P(snapH) + "|" + P(snapV), "100.18,0.00|0.00,100.08");

            // markers: resizing one sizes its whole series (and the next ones), not the other series
            {
                Shape tmplN = cv.Styles[Tool.Counter].Clone(), tmplL = cv.Styles[Tool.Letter].Clone();
                Shape m1 = Mk(cv, Tool.Counter, 10, 10), m2 = Mk(cv, Tool.Counter, 60, 10), l1 = Mk(cv, Tool.Letter, 110, 10);
                float lf = l1.FontSize;
                m1.FontSize = 41;
                cv.MatchMarkerSeries(m1);
                check("Marker series size", m2.FontSize + "|" + cv.Styles[Tool.Counter].FontSize + "|" + (l1.FontSize == lf ? "letters kept" : "letters changed"), "41|41|letters kept");
                cv.Shapes.Remove(m1); cv.Shapes.Remove(m2); cv.Shapes.Remove(l1);
                cv.Styles[Tool.Counter] = tmplN; cv.Styles[Tool.Letter] = tmplL;
            }

            // strike-out as heavy as the letters (picture for a visual check), and a filled cloud polygon
            using (Bitmap sk = new Bitmap(700, 330))
            using (Graphics sg = Graphics.FromImage(sk))
            {
                sg.Clear(Color.Black);
                sg.SmoothingMode = SmoothingMode.AntiAlias; sg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                Shape st1 = cv.Styles[Tool.Text].Clone(); st1.Pts.Clear(); st1.Pts.Add(new PointF(10, 10)); st1.Text = "fvxzsdgsedxfxhgf";
                st1.FontSize = 60; st1.Bold = true; st1.Italic = true; st1.Strikeout = true; st1.Width = 0; st1.Stroke = Color.FromArgb(230, 30, 30);
                Shape st2 = st1.Clone(); st2.Pts[0] = new PointF(10, 100); st2.Bold = false; st2.Italic = false; st2.Text = "Regular struck text";
                Shape pc = cv.Styles[Tool.Polygon].Clone(); pc.Pts.Clear();
                pc.Pts.AddRange(new PointF[] { new PointF(20, 200), new PointF(330, 250), new PointF(560, 180), new PointF(640, 300), new PointF(30, 320) });
                pc.Dash = (int)LineStyle.Cloud; pc.Stroke = Color.Gold; pc.Fill = Color.Olive; pc.FillOpacity = 100;
                Renderer.Draw(sg, st1, sk, cv.Scale, null); Renderer.Draw(sg, st2, sk, cv.Scale, null); Renderer.Draw(sg, pc, sk, cv.Scale, null);
                sk.Save(Path.Combine(dir, "selftest_strike.png"), ImageFormat.Png);
            }

            // a plain revision cloud turns; one with a callout stays level
            Shape cl = cv.Styles[Tool.Cloud].Clone(); cl.Mode = 0;
            Shape clc = cl.Clone(); clc.Mode = 1;
            check("Cloud rotates (no callout)", cl.Rotatable + "|" + clc.Rotatable, "True|False");

            // lock: nothing is moved; a shape wholly outside is hidden (and cannot be picked), one sticking out stays
            if (cv.Image != null)
            {
                Shape lk = Mk(cv, Tool.Rect, cv.Image.Width - 40, 10, cv.Image.Width + 60, 50);
                Shape lo = Mk(cv, Tool.Rect, cv.Image.Width + 100, 10, cv.Image.Width + 200, 50);
                RectangleF lk0 = ShapeOps.Bounds(lk);
                cv.SetLock(true);
                cv.SelectAll();
                string r1 = (ShapeOps.Bounds(lk) == lk0) + "|" + cv.NotShown(lk) + "|" + cv.NotShown(lo) + "|" + cv.Sel.Contains(lo);
                cv.SetLock(false);
                cv.SelectAll();
                string r2 = cv.NotShown(lo) + "|" + cv.Sel.Contains(lo);
                check("Lock hides outside shapes, moves nothing", r1 + "|" + r2, "True|False|True|False|False|True");
                cv.Sel.Clear(); cv.Shapes.Remove(lk); cv.Shapes.Remove(lo);
            }

            // lock: zoomed in, the view cannot be scrolled past the picture's edge
            if (cv.Image != null && cv.Width > 100 && cv.Height > 100)
            {
                cv.SetLock(true);
                cv.ZoomCenter(8f);
                cv.PanBy(100000, 100000);       // try to drag the picture far right / down
                PointF tl = cv.ToScr(new PointF(0, 0));
                bool edge = Math.Abs(tl.X - cv.RulerSize) < 0.5f && Math.Abs(tl.Y - cv.RulerSize) < 0.5f;
                cv.PanBy(-200000, -200000);     // and far left / up
                PointF br = cv.ToScr(new PointF(cv.Image.Width, cv.Image.Height));
                edge = edge && Math.Abs(br.X - cv.Width) < 0.5f && Math.Abs(br.Y - cv.Height) < 0.5f;
                cv.SetLock(false);
                cv.Fit();
                check("Lock keeps the view on the picture", edge.ToString(), "True");
            }

            // 1.6: scale, lock, offset, subtract
            {
                Shape plan = Mk(cv, Tool.Rect, 100, 100, 200, 200), tag = Mk(cv, Tool.Counter, 100, 100);
                cv.Sel.Clear(); cv.Sel.Add(plan); cv.Sel.Add(tag);
                cv.ScaleSelection(2f);
                check("1.6 scale: a marker stays on its corner", Xy(plan.Pts[0]) + "|" + Xy(tag.Pts[0]), "50,50|50,50");
                cv.Undo(); cv.Shapes.RemoveAll(x => x.Kind == ShapeKind.Rect || x.Kind == ShapeKind.Counter);
                string moved = "";
                foreach (string op1 in new[] { "rotcw", "fliph", "scale", "align", "perspective", "past" })
                    using (Canvas lc = new Canvas { Image = Canvas.BlankImage(600, 400, Color.White) })
                    {
                        bool past = op1 == "past";      // the label lies beyond the horizon of the photo
                        Shape la = Mk(lc, Tool.Area, 100, 300, 400, 300, 400, 340, 100, 340);
                        la.LabelOffset = past ? new PointF(0, -250) : new PointF(120, 10);
                        if (op1 == "scale") { lc.Sel.Clear(); lc.Sel.Add(la); lc.ScaleSelection(0.5f); }
                        else if (op1 == "align") Canvas.Turn(la, new PointF(250, 320), 90);
                        else if (past) lc.PerspectiveApply(new[] { new PointF(250, 200), new PointF(350, 200), new PointF(600, 400), new PointF(0, 400) }, 600, 400, "mm");
                        else if (op1 == "perspective") lc.PerspectiveApply(new[] { new PointF(0, 0), new PointF(600, 0), new PointF(600, 400), new PointF(0, 400) }, 600, 800, "mm");
                        else { lc.Sel.Clear(); lc.ImageOp(op1); }
                        moved += Xy(lc.Shapes[0].LabelOffset) + " ";
                    }
                check("A moved label goes along when its shape is turned, mirrored, scaled or flattened", moved, "-10,120 -120,10 60,5 -10,120 120,20 0,0 ");
                Shape sq = Mk(cv, Tool.Area, 100, 100, 200, 100, 200, 200, 100, 200);
                cv.Sel.Clear(); cv.Sel.Add(sq);
                cv.ScaleSelection(2f);
                RectangleF sb = ShapeOps.Bounds(sq);
                string r1 = Math.Round(sb.Width) + "x" + Math.Round(sb.Height);
                cv.ToggleShapeLock();
                int before = cv.Shapes.Count;
                cv.DeleteSelected();
                List<Shape> lk = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { sq }));
                string r2 = (cv.Shapes.Count == before) + "|" + (lk.Count == 1 && lk[0].Locked) + "|" + ShapeOps.Handles(sq, 20f).Count;
                List<PointF> op = Canvas.OffsetPath(new List<PointF> { new PointF(0, 0), new PointF(100, 0), new PointF(100, 100), new PointF(0, 100) }, true, 10);
                float ox0 = float.MaxValue, ox1 = float.MinValue;
                foreach (PointF q in op) { ox0 = Math.Min(ox0, q.X); ox1 = Math.Max(ox1, q.X); }
                List<PointF> oi = Canvas.OffsetPath(new List<PointF> { new PointF(0, 0), new PointF(100, 0), new PointF(100, 100), new PointF(0, 100) }, true, -10);
                float ix0 = float.MaxValue, ix1 = float.MinValue;
                foreach (PointF q in oi) { ix0 = Math.Min(ix0, q.X); ix1 = Math.Max(ix1, q.X); }
                cv.ToggleShapeLock();
                Shape inner = Mk(cv, Tool.Area, 120, 120, 180, 120, 180, 180, 120, 180);
                cv.Sel.Clear(); cv.Sel.Add(sq); cv.Sel.Add(inner);
                cv.SubtractSelection();
                string r3 = (sq.Holes != null && sq.Holes.Count == 1) + "|" + cv.Shapes.Contains(inner);
                check("1.6 scale, lock, offset, subtract", r1 + "|" + r2 + "|" + Math.Round(ox0) + "," + Math.Round(ox1) + "|" + Math.Round(ix0) + "," + Math.Round(ix1) + "|" + r3,
                      "204x204|True|True|0|-10,110|10,90|True|False");     // 200 + the outline's width
                cv.Sel.Clear(); cv.Shapes.Remove(sq);
            }

            // 1.6: perspective – the 4 corners map to the quad, the flat picture keeps its colour, the typed size is read
            {
                PointF[] qq = { new PointF(10, 10), new PointF(90, 20), new PointF(80, 90), new PointF(0, 70) };
                double[] qm = Canvas.QuadMatrix(qq);
                string pc = "";
                double[][] uv = { new[] { 0.0, 0.0 }, new[] { 1.0, 0.0 }, new[] { 1.0, 1.0 }, new[] { 0.0, 1.0 } };
                for (int i = 0; i < 4; i++)
                {
                    double w = qm[6] * uv[i][0] + qm[7] * uv[i][1] + 1;
                    pc += Math.Round((qm[0] * uv[i][0] + qm[1] * uv[i][1] + qm[2]) / w) + "," + Math.Round((qm[3] * uv[i][0] + qm[4] * uv[i][1] + qm[5]) / w) + ";";
                }
                string px = "-";
                using (Bitmap red = new Bitmap(100, 100))
                {
                    using (Graphics rg = Graphics.FromImage(red)) rg.Clear(Color.Red);
                    double[] im = Canvas.QuadMatrix(new[] { new PointF(0, 0), new PointF(100, 0), new PointF(100, 100), new PointF(0, 100) });
                    using (Bitmap fl = Canvas.WarpQuad(red, im, 50, 40)) px = fl.Width + "x" + fl.Height + " " + fl.GetPixel(25, 20).ToArgb().ToString("X8");
                }
                double pw, ph; string pu;
                bool ok1 = Canvas.ParseSize("900 x 2100 mm", "px", out pw, out ph, out pu);
                string s1 = ok1 + "/" + pw + "/" + ph + "/" + pu;
                bool ok2 = Canvas.ParseSize("1200×800", "cm", out pw, out ph, out pu);
                string u2 = pu;
                check("1.6 size with a unit after both numbers", Canvas.ParseSize("900mm x 2100 mm", "px", out pw, out ph, out pu) + "," + pw + "," + ph + "," + pu + "," +
                      Canvas.ParseSize("3 ft x 6", "mm", out pw, out ph, out pu) + "," + pu + "," + Canvas.ParseSize("3 ft x 600 mm", "mm", out pw, out ph, out pu), "True,900,2100,mm,True,ft,False");
                bool ok3 = Canvas.ParseSize("5 x 6 parsec", "mm", out pw, out ph, out pu);
                check("1.6 perspective", pc + "|" + px + "|" + s1 + "|" + ok2 + "/" + u2 + "|" + ok3,
                      "10,10;90,20;80,90;0,70;|50x40 FFFF0000|True/900/2100/mm|True/cm|False");
            }

            // 1.6: hide all, chain, lock guards, copies, offset too far, crossed corners
            {
                Shape a1 = Mk(cv, Tool.Area, 300, 300, 400, 300, 400, 400, 300, 400);
                cv.Sel.Clear(); cv.ToggleHideAll();
                cv.SelectAll();
                string h1 = cv.Sel.Count + "";       // what is hidden cannot be selected
                cv.ToggleHideAll();
                cv.Sel.Clear(); cv.Sel.Add(a1); cv.ToggleShapeLock();
                cv.AddNode(a1, -1, 0, new PointF(350, 300));
                cv.RemoveNode(a1, -1, 0);
                string h2 = a1.Pts.Count + "";
                cv.DuplicateSelection();
                Shape dup = cv.Sel[0];
                string h3 = (dup != a1 && !dup.Locked) + "";
                cv.Shapes.Remove(dup); cv.Shapes.Remove(a1); cv.Sel.Clear();
                PointF[] sq = { new PointF(0, 0), new PointF(100, 0), new PointF(100, 100), new PointF(0, 100) };
                string h4 = (Canvas.OffsetPath(sq, true, -80) == null) + "";
                string h5 = (Canvas.QuadMatrix(new[] { new PointF(0, 0), new PointF(100, 100), new PointF(100, 0), new PointF(0, 90) }) == null) + "";
                check("1.6 guards", h1 + "|" + h2 + "|" + h3 + "|" + h4 + "|" + h5, "0|4|True|True|True");
                Shape d1 = Mk(cv, Tool.Dimension, 100, 500, 200, 500); d1.Text = "label";
                Shape nx = Canvas.ChainStart(d1);
                check("1.6 chain starts at the last end", nx.Pts.Count + "|" + nx.Pts[0].X + "|" + nx.Pts[1].X + "|" + nx.Text.Length, "2|200|200|0");
                cv.Shapes.Remove(d1);
            }

            // 1.6: list / Find pick shows hidden shapes, a locked marker keeps its size, an edit ends corner picking, offset neck and cut corner
            {
                Shape h1 = Mk(cv, Tool.Area, 600, 100, 650, 100, 650, 150);
                cv.ToggleHideAll(); cv.SelectShape(h1);
                string r1 = (!h1.Hidden) + "";
                cv.Sel.Clear(); cv.Shapes.Remove(h1);
                if (cv.AnyHidden) cv.ToggleHideAll();
                Shape m1 = Mk(cv, Tool.Counter, 620, 200), m2 = Mk(cv, Tool.Counter, 660, 200);
                m1.Locked = true; float w1 = m1.FontSize, w2 = m1.Width; m2.FontSize = w1 + 20; m2.Width = w2 + 5;
                cv.MatchMarkerSeries(m2);
                string r2 = (m1.FontSize == w1 && m1.Width == w2) + "";
                cv.Shapes.Remove(m1); cv.Shapes.Remove(m2);
                cv.BeginPerspective();
                string r3 = cv.PickingCorners + "";
                cv.NotifyDocChanged();
                r3 += "," + cv.PickingCorners;
                PointF[] neck = { new PointF(0, 0), new PointF(100, 0), new PointF(100, 45), new PointF(200, 45), new PointF(200, 0), new PointF(300, 0),
                                  new PointF(300, 100), new PointF(200, 100), new PointF(200, 55), new PointF(100, 55), new PointF(100, 100), new PointF(0, 100) };
                string r4 = (Canvas.OffsetPath(neck, true, -10) == null) + "," + (Canvas.OffsetPath(neck, true, -2) != null);
                List<PointF> chopped = Canvas.OffsetPath(new[] { new PointF(0, 0), new PointF(98, 0), new PointF(100, 2), new PointF(100, 100), new PointF(0, 100) }, true, -5);
                string r5 = chopped == null ? "-" : chopped.Count + " " + Math.Round(chopped[1].X) + "," + Math.Round(chopped[1].Y);
                check("1.6 review fixes", r1 + "|" + r2 + "|" + r3 + "|" + r4 + "|" + r5, "True|True|True,False|True,True|4 95,5");
                // the translations: real characters, not garbled ones
                string tr = "";
                foreach (string code in new[] { "es", "ja", "ko", "zh" })
                    using (System.IO.StreamReader langText = new System.IO.StreamReader(typeof(Lang).Assembly.GetManifestResourceStream("SnapMeasure." + code + ".txt"), System.Text.Encoding.UTF8))
                    {
                        string all = langText.ReadToEnd();
                        tr += (all.Contains("\nScale\u2026\t") && !all.Contains("\u00e2\u20ac")) + ",";
                    }
                check("1.6 translation encoding", tr, "True,True,True,True,");
            }

            // the wait after M ends with the canvas
            {
                Canvas gone = new Canvas { Image = Canvas.BlankImage(400, 300, Color.White), CurrentTool = Tool.Line };
                System.Reflection.BindingFlags own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                System.Windows.Forms.Timer wait = new System.Windows.Forms.Timer { Interval = 60000, Enabled = true };
                typeof(Canvas).GetField("mTimer", own).SetValue(gone, wait);
                gone.Dispose();
                check("1.6 the wait after M ends when the editor closes", wait.Enabled.ToString(), "False");
                wait.Dispose();
            }

            // 1.6 audit fixes: what hid the picture still hides it after a perspective correction; openings, locks, units, hidden shapes
            using (Canvas pv = new Canvas())
            {
                PointF[] quad = { new PointF(150, 50), new PointF(250, 50), new PointF(350, 250), new PointF(50, 250) };
                Func<Shape, int> shows = s =>
                {
                    // red stripes under the shape: how many clearly red pixels are left once the photo is made flat
                    pv.Image = Canvas.BlankImage(400, 300, Color.White);
                    using (Graphics g = Graphics.FromImage(pv.Image)) for (int x = 181; x < 219; x += 4) g.FillRectangle(Brushes.Red, x, 72, 2, 16);
                    pv.Shapes = new List<Shape> { s };
                    pv.PerspectiveApply((PointF[])quad.Clone(), 900, 900, "mm");
                    int n = 0;
                    using (Bitmap b = pv.Flatten(null))
                        for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) { Color c = b.GetPixel(x, y); if (c.R > 200 && c.G < 90 && c.B < 90) n++; }
                    return n;
                };
                Func<Tool, float, Shape> cover = (t, grow) =>
                {
                    Shape s = Mk(pv, t, 175 - grow, 65 - grow, 225 + grow, 95 + grow);
                    s.Fill = s.Stroke = Color.Black; s.FillOpacity = 100;
                    return s;
                };
                string leak = (shows(new Shape { Kind = ShapeKind.Note, Pts = { new PointF(10, 290) } }) > 0) + "|";     // nothing over it: seen
                leak += shows(cover(Tool.Rect, 0)) + ",";
                Shape turned = cover(Tool.Rect, 20); turned.Angle = 30;
                leak += shows(turned) + "," + shows(cover(Tool.Ellipse, 22)) + "," + shows(cover(Tool.Pixelate, 0)) + ",";
                foreach (HighlightMode hm in new[] { HighlightMode.Pixelate, HighlightMode.Blur })
                {
                    Shape s = cover(Tool.Highlight, 0); s.Mode = (int)hm;
                    leak += shows(s) + ",";
                }
                Shape pen = Mk(pv, Tool.Line, 170, 80, 230, 80); pen.Stroke = Color.Black; pen.Width = 24;
                leak += shows(pen);
                check("1.6 perspective keeps things hidden", leak, "True|0,0,0,0,0,0,0");

                // the same for a picture pasted on top of an outside blur or pixelate; on top of an inside one it stays a picture
                leak = "";
                foreach (HighlightMode hm in new[] { HighlightMode.PixelateOutside, HighlightMode.BlurOutside, HighlightMode.Blur })
                {
                    pv.Image = Canvas.BlankImage(400, 300, Color.White);
                    Shape far = Mk(pv, Tool.Highlight, 200, 150, 210, 155); far.Mode = (int)hm; far.Strength = 2; far.StrokeOpacity = 0;
                    Shape pic = new Shape { Kind = ShapeKind.Image, FillOpacity = 100, Img = Canvas.BlankImage(100, 60, Color.White), Pts = { new PointF(150, 40), new PointF(250, 100) } };
                    using (Graphics g = Graphics.FromImage(pic.Img)) for (int x = 0; x < 100; x += 8) g.FillRectangle(Brushes.Red, x, 0, 4, 60);
                    pv.Shapes = new List<Shape> { far, pic };
                    Func<int, int, int, bool> striped = (x0, x1, y) =>
                    {
                        int lo = 255, hi = 0;
                        using (Bitmap b = pv.Flatten(null)) for (int x = x0; x < x1; x++) { int v = b.GetPixel(x, y).G; lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                        return hi - lo > 20;
                    };
                    leak += striped(170, 230, 70) + ",";
                    pv.PerspectiveApply(new[] { new PointF(180, 50), new PointF(220, 50), new PointF(220, 90), new PointF(180, 90) }, 900, 900, "mm");
                    leak += striped(10, pv.Image.Width - 10, pv.Image.Height / 2) + "," + pv.Shapes.Exists(x => x.Kind == ShapeKind.Image) + "|";
                }
                check("1.6 perspective: an outside blur keeps hiding a picture pasted on top of it", leak, "False,False,False|False,False,False|True,True,True|");

                // a hidden pasted picture stays a hidden picture; under a blur nothing is done, and it says so
                leak = "";
                foreach (int x in new[] { 300, 160 })
                {
                    pv.Image = Canvas.BlankImage(400, 300, Color.White);
                    Shape pic = new Shape { Kind = ShapeKind.Image, FillOpacity = 100, Hidden = true, Img = Canvas.BlankImage(40, 40, Color.Red), Pts = { new PointF(x, 60), new PointF(x + 40, 100) } };
                    Shape blur = Mk(pv, Tool.Highlight, 150, 50, 210, 110); blur.Mode = (int)HighlightMode.Blur; blur.StrokeOpacity = 0;
                    pv.Shapes = new List<Shape> { pic, blur };
                    pv.BeginPerspective(); leak += pv.PickingCorners + ",";
                    pv.PerspectiveApply(new[] { new PointF(100, 20), new PointF(380, 20), new PointF(380, 200), new PointF(100, 200) }, 280, 180, "mm");
                    leak += pv.Flattened + "," + pv.Shapes.Exists(s => s.Kind == ShapeKind.Image && s.Hidden) + ",";
                    Color at = ((Bitmap)pv.Image).GetPixel(x == 300 ? 220 : 180, 60);
                    leak += at.G + "|";
                    pv.Flattened = false;
                }
                check("1.6 perspective: a hidden pasted picture is not drawn into the photo", leak, "True,True,True,255|False,False,True,255|");

                // a line that crosses the horizon is cut, a measurement up there goes, the origin's numbers follow the unit, one undo brings all back
                PointF[] steep = { new PointF(180, 150), new PointF(220, 150), new PointF(390, 290), new PointF(10, 290) };
                string said = "";
                pv.Message = t => said = t;
                pv.Image = Canvas.BlankImage(400, 300, Color.White);
                pv.Shapes = new List<Shape>();
                Mk(pv, Tool.Line, 200, 20, 200, 280); Mk(pv, Tool.Dimension, 20, 20, 380, 20);
                pv.Scale = new ScaleInfo { Unit = "mm", Upp = 5, OriginX = 1250 };
                pv.CropRect = new Rectangle(5, 5, 390, 290);
                pv.PerspectiveApply(steep, 0.9, 0.9, "m");
                Shape clipped = pv.Shapes.Count == 1 ? pv.Shapes[0] : new Shape { Pts = { PointF.Empty, PointF.Empty } };
                string hz = pv.Shapes.Count + "|" + (clipped.Pts[0].Y < 0 && clipped.Pts[0].Y > -20000 && clipped.Pts[1].Y > 0 && clipped.Pts[1].Y < pv.Image.Height) + "|" + pv.Scale.OriginX + pv.Scale.Unit + "|" + said.EndsWith("1 shape(s) too far outside the rectangle were removed.");
                pv.Undo();
                using (Canvas thin = new Canvas())
                {
                    string strips = "";
                    foreach (float[] t in new[] { new float[] { 6000, 100, 900, 15 }, new float[] { 10000, 50, 1000, 5 }, new float[] { 100, 6000, 15, 900 } })
                    {
                        thin.Image = Canvas.BlankImage(1200, 1000, Color.White);
                        thin.PerspectiveApply(new[] { new PointF(50, 50), new PointF(50 + t[2], 50), new PointF(50 + t[2], 50 + t[3]), new PointF(50, 50 + t[3]) }, t[0], t[1], "mm");
                        strips += Math.Round(thin.Image.Width * thin.Scale.Upp) + "x" + Math.Round(thin.Image.Height * thin.Scale.Upp) + " ";
                    }
                    check("1.6 perspective: a thin strip keeps both sizes", strips, "6000x100 10000x50 100x6000 ");
                }
                check("1.6 perspective at the horizon, origin unit, undo", hz + "|" + pv.Shapes.Count + "|" + pv.Scale.OriginX + pv.Scale.Unit + "|" + pv.CropRect.HasValue, "1|True|1.25m|True|2|1250mm|True");

                // a filled area over the horizon goes on covering; one without a fill is only a measurement and goes
                pv.Shapes = new List<Shape>(); pv.CropRect = null;
                Shape plate = Mk(pv, Tool.Area, 150, 160, 250, 160, 250, 280, 20, 5), bare = Mk(pv, Tool.Area, 150, 160, 250, 160, 250, 280, 20, 5);
                plate.Fill = Color.Black; plate.FillOpacity = 100; bare.FillOpacity = 0;
                pv.PerspectiveApply(steep, 0.9, 0.9, "m");
                string kept = pv.Shapes.Count + "" + pv.Shapes[0].Kind;
                using (Bitmap fb = pv.Flatten(null)) kept += "," + fb.GetPixel(pv.Image.Width / 2, pv.Image.Height / 2).R;
                check("1.6 perspective: a filled area over the horizon keeps covering", kept + "," + said.Contains("1 shape(s)") + said.Contains("1 area(s)"), "1Polygon,0,TrueTrue");
                pv.Undo();

                pv.Shapes = new List<Shape>(); pv.CropRect = null;
                Shape outer = Mk(pv, Tool.Area, 0, 0, 100, 0, 100, 100, 0, 100), inner = Mk(pv, Tool.Area, 20, 20, 80, 20, 80, 80, 20, 80);
                inner.Holes = new List<List<PointF>> { new List<PointF> { new PointF(40, 40), new PointF(60, 40), new PointF(60, 60), new PointF(40, 60) } };
                pv.Sel.Clear(); pv.Sel.Add(outer); pv.Sel.Add(inner);
                pv.SubtractSelection();
                int l1, l2;
                double big = Measure.NetArea(Canvas.OffsetCopy(inner, true, 10, out l1)), small = Measure.NetArea(Canvas.OffsetCopy(inner, true, -25, out l2));
                check("1.6 openings in subtract and offset", pv.Shapes.Count + "|" + (outer.Holes == null) + "|" + Math.Round(big) + "," + l1 + "|" + Math.Round(small) + "," + l2, "2|True|6000,0|100,1");

                pv.Shapes = new List<Shape>(); pv.Sel.Clear();
                Shape held = Mk(pv, Tool.Rect, 100, 100, 150, 150), free = Mk(pv, Tool.Rect, 340, 100, 390, 150);
                held.Locked = true; pv.LockInside = true; pv.Sel.Add(held); pv.Sel.Add(free);
                for (int i = 0; i < 5; i++) pv.Nudge(10, 0);
                string lk = held.Pts[0].X + "|" + (free.Pts[1].X <= 400);
                pv.LockInside = false; pv.Sel.Clear();
                Shape word = Mk(pv, Tool.Text, 20, 20); word.Text = "abc"; word.Locked = true;
                pv.DoubleClickSelect(new PointF(25, 28));
                lk += "|" + pv.IsEditingText;
                foreach (Control box in pv.Controls) if (box is TextBox) box.Text = "";
                pv.EndTextEdit(true);
                lk += "|" + pv.Shapes.Contains(word) + "," + word.Text;
                pv.HideAll();
                pv.FillAt(new PointF(125, 125));
                check("1.6 locks hold, a fill leaves hidden shapes hidden", lk + "|" + held.Hidden + "," + pv.Shapes.FindAll(x => !x.Hidden).Count, "100|True|True|True,abc|True,0");
            }

            // 1.6 hand test: hide / isolate with undo, pasted pictures, offset, subtract and dimension on every shape, lock icon, menu icons
            using (Canvas pv = new Canvas())
            {
                pv.Size = new Size(800, 600); pv.Dpi = 1; pv.ShowRulers = false;
                pv.Image = Canvas.BlankImage(800, 600, Color.White);
                using (Graphics g = Graphics.FromImage(pv.Image)) for (int x = 300; x < 400; x += 4) g.FillRectangle(Brushes.Red, x, 300, 2, 60);
                pv.Zoom = 1; pv.Pan = PointF.Empty;
                Func<string> seen = () => string.Concat(pv.Shapes.ConvertAll(x => x.Hidden ? "-" : "+").ToArray());
                Func<Bitmap, string> pixels = b => { using (b) using (System.IO.MemoryStream ms = new System.IO.MemoryStream()) { b.Save(ms, ImageFormat.Bmp); return Convert.ToBase64String(System.Security.Cryptography.SHA1.Create().ComputeHash(ms.ToArray())); } };
                Mk(pv, Tool.Area, 10, 10, 60, 10, 60, 60); Mk(pv, Tool.Rect, 100, 10, 150, 60);
                Mk(pv, Tool.Area, 200, 10, 260, 10, 260, 60); Mk(pv, Tool.Pixelate, 295, 295, 405, 365);
                string plain = pixels(pv.Flatten(null));
                pv.HideAll();
                string t1 = seen() + " " + (plain == pixels(pv.Flatten(null)));      // a hidden pixelate still hides in the saved picture
                pv.Undo(); t1 += " " + seen(); pv.Redo(); t1 += " " + seen();
                pv.InsertImage(Canvas.BlankImage(20, 20, Color.Blue), new PointF(500, 500)); t1 += " " + seen();
                pv.Undo(); pv.ToggleHideAll(); t1 += " " + seen();
                pv.Sel.Clear(); pv.Sel.Add(pv.Shapes[2]); pv.Isolate(); t1 += " " + seen() + " " + pv.Sel.Count;
                pv.SelectAll(); t1 += " " + pv.Sel.Count;
                using (Bitmap one = new Bitmap(800, 600)) using (Graphics g = Graphics.FromImage(one)) { g.Clear(Color.White); Renderer.DrawAll(g, pv.Shapes, pv.Image, pv.Scale, null); t1 += " " + (one.GetPixel(100, 30).ToArgb() == Color.White.ToArgb()); }
                pv.Undo(); t1 += " " + seen();
                check("1.6 hide all and isolate: undo, redo, paste, saved picture", t1, "---- True ++++ ---- ----+ ++++ --+- 1 1 True ++++");
                // the isolated second area is still drawn as A2: the same pixels round it as with everything shown
                Func<string> label = () =>
                {
                    using (Bitmap b = new Bitmap(800, 600)) { using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.White); Renderer.DrawAll(g, pv.Shapes, null, pv.Scale, null); } return pixels(b.Clone(new Rectangle(190, 0, 100, 80), b.PixelFormat)); }
                };
                pv.Shapes.Remove(pv.Shapes[1]);
                string all = label(); pv.Sel.Clear(); pv.Sel.Add(pv.Shapes[1]); pv.Isolate();
                check("1.6 isolate keeps the names", (all == label()) + "", "True");

                pv.Shapes = new List<Shape>(); pv.Sel.Clear();
                int lost;
                Func<Shape, double, string> off = (s, d) =>
                {
                    Shape c = Canvas.OffsetCopy(s, true, d, out lost);
                    if (c == null) return "none";
                    RectangleF b = Geo.Rect(c.Pts[0], c.Pts[1]);
                    return c.Kind + " " + Math.Round(b.X) + "," + Math.Round(b.Y) + "," + Math.Round(b.Width) + "x" + Math.Round(b.Height) + (c.Angle != 0 ? " @" + c.Angle : "");
                };
                Shape rc = Mk(pv, Tool.Rect, 200, 150, 100, 100); rc.Angle = 30;
                Shape el = Mk(pv, Tool.Ellipse, 100, 100, 200, 200);
                string t2 = off(rc, 10) + "|" + off(rc, -10) + "|" + off(rc, -25) + "|" + off(el, 10);
                Shape bow = Canvas.OffsetCopy(Mk(pv, Tool.Arc, 0, 100, 100, 0, 200, 100), true, 20, out lost), ring = Canvas.OffsetCopy(Mk(pv, Tool.Radius, 0, 100, 200, 100, 0, 100), true, -50, out lost);
                t2 += "|" + Math.Round(bow.Pts[0].X) + "," + Math.Round(bow.Pts[1].Y) + "|" + Math.Round(ring.Pts[0].X) + "," + Math.Round(ring.Pts[1].X) + "," + (ring.Pts[0] == ring.Pts[2]);
                // corners under 60°: the sides stay parallel, so a triangle's area grows or shrinks with its inner circle
                Func<double, string, string> tri = (d, xy) =>
                {
                    Shape s = Mk(pv, Tool.Area, Array.ConvertAll(xy.Split(' '), v => float.Parse(v, CultureInfo.InvariantCulture)));
                    double A = Measure.GrossArea(s), round = 0;
                    for (int i = 0; i < 3; i++) round += Geo.Dist(s.Pts[i], s.Pts[(i + 1) % 3]);
                    double f = 1 + d * round / (2 * A);
                    Shape c = Canvas.OffsetCopy(s, true, d, out lost);
                    return c == null ? "none" : Math.Abs(Measure.GrossArea(c) / (A * f * f) - 1) < 0.001 ? "ok" : Measure.GrossArea(c) + " not " + A * f * f;
                };
                const string gusset = "0 0 1000 0 0 1000", gable = "0 289 1000 289 500 0", needle = "0 0 2000 0 0 350";
                check("1.6 offset of sharp corners", tri(-50, gusset) + "," + tri(50, gusset) + "," + tri(-50, gable) + "," + tri(50, gable) + "," + tri(-50, needle) + "," + tri(-22, "989 1099 739 1279 1320 852"), "ok,ok,ok,ok,ok,none");
                // outside a corner of 10°: cut straight across 4 × the distance away, with two points on the parallel sides
                List<PointF> tip = Canvas.OffsetPath(new[] { new PointF(0, 0), new PointF(2000, 0), new PointF(0, 350) }, true, 50);
                float farthest = 0;
                foreach (PointF q in tip) if (q.X > 1500) farthest = Math.Max(farthest, Geo.Dist(q, new PointF(2000, 0)));
                check("1.6 offset outside a needle corner", tip.Count + "," + tip.Exists(q => q.X > 2100 && Math.Abs(q.Y + 50) < 0.1f) + "," + (farthest > 200 && farthest < 215), "4,True,True");
                // a line folded back on itself keeps going round its fold
                List<PointF> back = Canvas.OffsetPath(new[] { new PointF(0, 0), new PointF(100, 0), new PointF(0, 0.001f) }, false, 5);
                check("1.6 offset of a folded line", back.TrueForAll(q => !float.IsNaN(q.X) && Math.Abs(q.X) < 130 && Math.Abs(q.Y) < 6) + "", "True");

                Shape dia = Mk(pv, Tool.Highlight, 0, 0, 200, 200); dia.Form = (int)HighlightForm.Diamond;
                Shape dia2 = Canvas.OffsetCopy(dia, true, 10, out lost);
                t2 += "|" + dia2.IsFocusPoly + "," + dia2.Pts.Exists(q => Math.Abs(q.X - 214.14f) < 0.1f);
                check("1.6 offset of boxes, ovals, arcs and focus", t2, "Rect 90,90,120x70 @30|Rect 110,110,80x30 @30|none|Ellipse 90,90,120x120|-20,-20|50,150,True|True,True");

                Func<Shape, Shape, string> cut2 = (o, i) => { pv.Sel.Clear(); pv.Sel.Add(i); pv.Sel.Add(o); pv.SubtractSelection(); return pv.Shapes.Contains(i) + "," + (o.Holes == null ? 0 : o.Holes.Count); };
                pv.Shapes = new List<Shape>();
                Shape hall = Mk(pv, Tool.Area, 0, 0, 400, 0, 400, 400, 0, 400);
                string t3 = cut2(hall, Mk(pv, Tool.Ellipse, 100, 100, 200, 200));
                t3 += "," + (Math.Abs(Measure.NetArea(hall) - (160000 - Math.PI * 2500)) < 8);
                Shape tilt = Mk(pv, Tool.Rect, 250, 250, 300, 300); tilt.Angle = 45;
                t3 += "|" + cut2(hall, tilt) + "," + ShapeOps.Handles(hall, 30).FindAll(q => q.Kind == HKind.HolePoint).Count;     // the circle has no corner knobs
                Shape focus = Mk(pv, Tool.Highlight, 450, 0, 700, 300);
                t3 += "|" + cut2(focus, Mk(pv, Tool.Ellipse, 500, 100, 600, 200)) + "|" + cut2(focus, Mk(pv, Tool.Arc, 500, 250, 520, 230, 540, 250)) + "|" + cut2(focus, Mk(pv, Tool.Rect, 680, 250, 760, 290));
                check("1.6 subtract any closed shape from an area or focus", t3, "False,1,True|False,2,4|False,1|True,1|True,1");

                // several at once: all go in, or none; the biggest one is the outer; then hide selected and close
                pv.Shapes = new List<Shape>(); pv.Sel.Clear();
                Mk(pv, Tool.Rect, 20, 20, 60, 60); Mk(pv, Tool.Area, 0, 0, 400, 0, 400, 400, 0, 400); Mk(pv, Tool.Ellipse, 100, 100, 200, 200); Mk(pv, Tool.Area, 300, 300, 350, 300, 350, 350, 300, 350);
                Shape stray = Mk(pv, Tool.Rect, 380, 380, 450, 450);
                pv.SelectAll(); pv.SubtractSelection();
                string t6 = pv.Shapes.Count + ",";
                pv.Shapes.Remove(stray); pv.SelectAll(); pv.SubtractSelection();
                t6 += pv.Shapes.Count + "," + pv.Shapes[0].Holes.Count + ","; pv.Undo(); t6 += pv.Shapes.Count + "|";
                pv.Sel.Clear(); pv.Sel.Add(pv.Shapes[0]); pv.HideSelected(); pv.Sel.Add(pv.Shapes[2]); pv.HideSelected(); t6 += seen() + "|";
                pv.Shapes = new List<Shape>(); pv.Sel.Clear();
                Mk(pv, Tool.PolyDraw, 0, 0, 100, 0, 100, 100); Mk(pv, Tool.Polyline, 0, 0, 100, 0, 100, 100, 0, 0); Mk(pv, Tool.Perimeter, 0, 0, 100, 0, 100, 100); Mk(pv, Tool.PolyDraw, 0, 0, 100, 0);
                pv.SelectAll(); pv.CloseShapes();
                foreach (Shape s in pv.Shapes) t6 += s.Kind + " " + s.Pts.Count + (s.IsOpenPath ? " open," : " closed,");
                check("1.6 subtract several, hide selected, close", t6, "5,1,3,4|-+-+|Polygon 3 closed,Perimeter 3 closed,Perimeter 3 closed,Polygon 2 open,");

                // align parallel: the clicked side turns about its middle; touching = it also lies on the line; a turned box; undo; a miss keeps waiting
                Func<PointF[], PointF[], string> how = (a, b) =>
                {
                    double ux = b[1].X - b[0].X, uy = b[1].Y - b[0].Y, ul = Math.Sqrt(ux * ux + uy * uy), vx = a[1].X - a[0].X, vy = a[1].Y - a[0].Y;
                    bool par = Math.Abs(ux * vy - uy * vx) / ul / Math.Sqrt(vx * vx + vy * vy) < 0.0005;
                    return (par ? "parallel " : "- ") + Math.Round(Math.Abs((a[0].X - b[0].X) * uy - (a[0].Y - b[0].Y) * ux) / ul);
                };
                pv.Shapes = new List<Shape>(); pv.Sel.Clear();
                Shape rail = Mk(pv, Tool.Line, 480, 0, 540, 470), vee = Mk(pv, Tool.PolyDraw, 65, 165, 137, 387, 460, 431, 220, 132); rail.Locked = true;
                PointF[] line2 = rail.Pts.ToArray();
                double len0 = Geo.Perimeter(vee.Pts, false);
                pv.BeginAlign(vee, new PointF(342, 280)); pv.AlignClick(new PointF(200, 20), false);
                string t7 = pv.Aligning + "|"; pv.AlignClick(new PointF(510, 235), false);
                PointF[] leg = { vee.Pts[2], vee.Pts[3] };
                t7 += how(leg, line2).StartsWith("parallel") + "," + (Geo.Dist(Geo.Mid(leg[0], leg[1]), new PointF(340, 281.5f)) < 0.1f) + "," + (Math.Abs(Geo.Perimeter(vee.Pts, false) - len0) < 0.1) + "," + (leg[0].Y > leg[1].Y) + "," + pv.Aligning + "|";
                pv.BeginAlign(vee, Geo.Mid(leg[0], leg[1])); pv.AlignClick(new PointF(510, 235), true);
                t7 += how(new[] { vee.Pts[2], vee.Pts[3] }, line2) + "|";
                pv.Undo(); pv.Undo(); t7 += Math.Round(pv.Shapes[1].Pts[3].X) + "|";
                Shape crate = Mk(pv, Tool.Rect, 200, 480, 300, 520); crate.Angle = 20;
                pv.BeginAlign(crate, ShapeOps.Center(crate)); pv.AlignClick(new PointF(510, 235), true);
                PointF[] bo = ShapeOps.Outline(crate);
                string near = "";
                for (int i = 0; i < 4; i++) { string w = how(new[] { bo[i], bo[(i + 1) % 4] }, line2); if (w == "parallel 0") near += w; }
                t7 += near + " " + Math.Round(crate.Pts[1].X - crate.Pts[0].X) + "|" + pv.UndoCount;
                int steps = pv.UndoCount;
                pv.BeginAlign(rail, new PointF(500, 100)); t7 += "," + pv.Aligning;       // locked
                pv.BeginAlign(crate, new PointF(500, 100)); pv.CurrentTool = Tool.Line; t7 += "," + pv.Aligning + "," + (pv.UndoCount - steps); pv.CurrentTool = Tool.Select;
                check("1.6 align parallel and touching", System.Text.RegularExpressions.Regex.Replace(t7, @"\|\d+,(?=False)", "|"), "True|True,True,True,True,False|parallel 0|220|parallel 0 100|False,False,0");
                // a blur too: right-click inside it, beside a round opening (which is no side); an oval blur has no side; a blur's edge can be followed
                string alignedBlur = "";
                foreach (HighlightForm form in new[] { HighlightForm.Rectangle, HighlightForm.Rounded, HighlightForm.Perimeter, HighlightForm.Ellipse })
                {
                    pv.Shapes = new List<Shape> { rail }; pv.Sel.Clear();
                    Shape blur = new Shape { Kind = ShapeKind.Highlight, Mode = (int)HighlightMode.Blur, Form = (int)form, Strength = 2 };
                    blur.Pts.AddRange(form == HighlightForm.Perimeter ? new[] { new PointF(100, 100), new PointF(300, 100), new PointF(300, 250), new PointF(100, 250) } : new[] { new PointF(100, 100), new PointF(300, 250) });
                    blur.Holes = new List<List<PointF>> { new List<PointF>() };
                    for (int i = 0; i < 48; i++) blur.Holes[0].Add(Geo.Rot(new PointF(240, 175), new PointF(200, 175), i * 7.5f));
                    pv.Shapes.Add(blur);
                    pv.BeginAlign(blur, new PointF(243, 178)); alignedBlur += pv.Aligning;
                    if (!pv.Aligning) continue;
                    pv.AlignClick(new PointF(510, 235), false);
                    PointF mid = form == HighlightForm.Perimeter ? Geo.Centroid(blur.Pts) : ShapeOps.Center(blur);
                    double deg = form == HighlightForm.Perimeter ? Math.Atan2(blur.Pts[1].Y - blur.Pts[0].Y, blur.Pts[1].X - blur.Pts[0].X) * 180 / Math.PI : blur.Angle;
                    alignedBlur += deg.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + (Geo.Dist(Geo.Centroid(blur.Holes[0]), mid) < 0.5f) + "|";
                }
                Shape chase = Mk(pv, Tool.Line, 30, 300, 80, 330);
                pv.BeginAlign(chase, new PointF(55, 315)); pv.AlignClick(new PointF(200, 100), false); alignedBlur += "," + pv.Aligning;     // the oval's top is a curve
                pv.Shapes[1].Form = (int)HighlightForm.Rectangle; pv.AlignClick(new PointF(200, 100), false); alignedBlur += "," + pv.Aligning + Math.Round(chase.Pts[1].Y - chase.Pts[0].Y);
                check("1.6 align a blur, and to a blur", alignedBlur, "True-7.3True|True-7.3True|True-7.3True|False,True,False0");
                // a line at the picture's edge: the shape may stick out, but its side stays on the line
                bool lockWas = pv.LockInside; pv.LockInside = true;
                float edgeX = pv.Image.Width - 5;
                Shape border = Mk(pv, Tool.Line, edgeX, 50, edgeX, 300), hang = Mk(pv, Tool.Area, 100, 100, 200, 100, 200, 180, 100, 180);
                pv.BeginAlign(hang, new PointF(100, 140)); pv.AlignClick(new PointF(edgeX, 280), true);
                check("1.6 align touching at the picture's edge", (Math.Abs(hang.Pts[0].X - edgeX) < 0.01f) + "", "True");
                // 1.6 review: a level dimension of a slanted line at the top edge goes below it, its two points stay on the line
                pv.Shapes = new List<Shape>(); pv.Sel.Clear();
                Mk(pv, Tool.Line, 50, 5, 200, 80);
                int dirWas = pv.Styles[Tool.Dimension].DimDir; pv.Styles[Tool.Dimension].DimDir = 1;
                Shape low = pv.DimensionFor(new PointF(125, 42.5f));
                pv.Styles[Tool.Dimension].DimDir = dirWas;
                check("1.6 clicked dimension: room at the edge of a locked picture", low.Pts[0].Y + "," + low.Pts[1].Y + "," + (low.Pts[2].Y > 80), "5,80,True");
                // an exact copy that sticks out is not slid back
                Shape outside = new Shape { Kind = ShapeKind.Rect, Width = 2, Pts = { new PointF(-20, -20), new PointF(120, 90) } };
                typeof(Canvas).GetMethod("AddShape", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(pv, new object[] { outside, true });
                check("1.6 offset copy at the edge of a locked picture keeps its distance", outside.Pts[0].X + "," + outside.Pts[1].X, "-20,120");
                pv.LockInside = lockWas;
                // real mouse events: undo and a right-click only end the picking; a left click turns the shape
                pv.Shapes = new List<Shape>(); pv.Sel.Clear();
                Mk(pv, Tool.Line, 300, 50, 300, 250); Shape slant8 = Mk(pv, Tool.Line, 100, 100, 200, 200);
                Func<MouseButtons, float, MouseEventArgs> press = (b, py) => { PointF q = pv.ToScr(new PointF(300, py)); return new MouseEventArgs(b, 1, (int)q.X, (int)q.Y, 0); };
                int undos = pv.UndoCount;
                pv.BeginAlign(slant8, new PointF(150, 150)); pv.Undo(); string t8 = pv.Aligning + "," + (pv.UndoCount - undos) + "|";
                pv.BeginAlign(slant8, new PointF(150, 150)); Send(pv, "OnMouseDown", press(MouseButtons.Right, 150)); Send(pv, "OnMouseUp", press(MouseButtons.Right, 150)); t8 += pv.Aligning + "," + (pv.UndoCount - undos) + "|";
                pv.BeginAlign(slant8, new PointF(150, 150)); Send(pv, "OnMouseMove", press(MouseButtons.None, 150)); Send(pv, "OnMouseDown", press(MouseButtons.Left, 150)); Send(pv, "OnMouseUp", press(MouseButtons.Left, 150));
                t8 += pv.Aligning + "," + Math.Round(slant8.Pts[0].X) + "," + Math.Round(slant8.Pts[1].X);
                check("1.6 align with the mouse", t8, "False,0|False,0|False,150,150");
                // a double-click on the line to follow leaves that line alone; the next one works; Perspective ends the picking
                Shape bar8 = Mk(pv, Tool.PolyDraw, 300, 50, 300, 250, 380, 250); pv.Shapes.RemoveAt(0);
                pv.BeginAlign(slant8, new PointF(150, 150)); Send(pv, "OnMouseDown", press(MouseButtons.Left, 100)); Send(pv, "OnMouseUp", press(MouseButtons.Left, 100));
                MouseEventArgs second = press(MouseButtons.Left, 100); second = new MouseEventArgs(second.Button, 2, second.X, second.Y, 0);
                Send(pv, "OnMouseDown", second); Send(pv, "OnMouseUp", second); string t9 = bar8.Pts.Count + ",";
                Send(pv, "OnMouseDown", press(MouseButtons.Left, 100)); Send(pv, "OnMouseUp", press(MouseButtons.Left, 100)); Send(pv, "OnMouseDown", second); Send(pv, "OnMouseUp", second); t9 += bar8.Pts.Count + ",";
                pv.BeginAlign(slant8, new PointF(150, 150)); pv.BeginPerspective(); t9 += pv.Aligning; pv.Undo();
                check("1.6 align: double-click and perspective", t9, "3,4,False");
                // a handle under the padlock is dragged, not locked; beside it the padlock still works
                pv.Shapes = new List<Shape>(); pv.Sel.Clear();
                PointF topLeft = pv.ToImg(new Point((int)pv.ToScr(new PointF(150, 0)).X, (int)(pv.RulerSize + 15 * pv.Dpi)));
                float side8 = 40f * pv.Dpi / pv.Zoom;
                Shape tight = Mk(pv, Tool.Rect, topLeft.X, topLeft.Y, topLeft.X + side8, topLeft.Y + side8); pv.Sel.Add(tight);
                PointF corner8 = pv.ToScr(new PointF(topLeft.X + side8, topLeft.Y)); RectangleF pad8 = pv.LockIcon();
                Func<PointF, MouseEventArgs> left8 = q => new MouseEventArgs(MouseButtons.Left, 1, (int)q.X, (int)q.Y, 0);
                string t10 = pad8.Contains(corner8) + ",";
                Send(pv, "OnMouseDown", left8(corner8)); Send(pv, "OnMouseUp", left8(corner8)); t10 += tight.Locked + ",";
                foreach (PointF q in new[] { new PointF(pad8.X + 3, pad8.Y + pad8.Height / 2), new PointF(pad8.X + pad8.Width / 2, pad8.Bottom - 3), new PointF(pad8.X + pad8.Width / 2, pad8.Y + 3) })
                    if (!tight.Locked && pv.LockIcon().Contains(q)) { Send(pv, "OnMouseDown", left8(q)); Send(pv, "OnMouseUp", left8(q)); }
                check("1.6 a handle under the padlock", t10 + tight.Locked, "True,False,True");

                // Dimension tool: a click on a line, side or circle measures it; its end, a drag or the inside of a shape starts as before
                Func<int, int, MouseEventArgs> mouse = (x, y) => new MouseEventArgs(MouseButtons.Left, 1, x, y, 0);
                Func<int, int, string> press1 = (x, y) =>
                {
                    int n = pv.Shapes.Count;
                    pv.CurrentTool = Tool.Dimension;
                    Send(pv, "OnMouseMove", mouse(x, y)); Send(pv, "OnMouseDown", mouse(x, y)); Send(pv, "OnMouseUp", mouse(x, y));
                    string r = pv.CreatingShape != null ? "drawing" : pv.Shapes.Count == n ? "nothing" : "";
                    if (r == "") { Shape m = pv.Shapes[n]; r = m.Kind + " " + string.Join(" ", m.Pts.ConvertAll(q => Math.Round(q.X) + "," + Math.Round(q.Y)).ToArray()); pv.Shapes.RemoveAt(n); }
                    pv.CurrentTool = Tool.Select; pv.Sel.Clear();
                    return r;
                };
                pv.Shapes = new List<Shape>();
                Mk(pv, Tool.Line, 100, 100, 300, 100); Mk(pv, Tool.Ellipse, 400, 100, 500, 200);
                Shape solid = Mk(pv, Tool.Rect, 100, 300, 300, 400); solid.FillOpacity = 100;
                string t4 = press1(160, 101) + "|" + press1(200, 100) + "|" + press1(101, 100) + "|" + press1(150, 350) + "|" + press1(150, 400) + "|" + press1(500, 150);
                check("1.6 click a line or circle to measure it", t4,
                      "Dimension 100,100 300,100 100,76|Dimension 100,100 300,100 100,76|drawing|drawing|Dimension 300,400 100,400 300,424|Radius 400,150 500,150 400,150");

                pv.CurrentTool = Tool.Select; pv.Sel.Clear(); pv.Sel.Add(solid);
                RectangleF pad = pv.LockIcon();
                Point on = Point.Round(Geo.Center(pad));
                string t5 = (pad.X > 200 && pad.X < 230 && pad.Bottom < 300) + ",";
                Send(pv, "OnMouseDown", mouse(on.X, on.Y)); Send(pv, "OnMouseUp", mouse(on.X, on.Y)); t5 += solid.Locked + "," + pv.Sel.Count + ",";
                Send(pv, "OnMouseDown", mouse(on.X, on.Y)); Send(pv, "OnMouseUp", mouse(on.X, on.Y)); t5 += solid.Locked + "," + solid.Pts[0].X;
                check("1.6 lock icon on the canvas", t5, "True,True,1,False,100");

                string blank = "";
                foreach (KeyValuePair<string, object> mi in Canvas.MenuIcons)
                    using (Bitmap b = mi.Value is Tool ? Icons.Make((Tool)mi.Value, 16) : Icons.Cmd((string)mi.Value, 16))
                    {
                        bool ink = false;
                        for (int i = 0; i < 256; i++) ink |= b.GetPixel(i % 16, i / 16).A > 0;
                        if (!ink) blank += mi.Key + ";";
                    }
                check("1.6 every right-click icon is drawn", blank, "");
            }

            // area tool, Closed unticked: the area becomes an open length (kept through saving) and comes back when ticked
            {
                Shape ao = Mk(cv, Tool.Area, 600, 500, 800, 500, 800, 650, 600, 650); ao.Mode = 2;
                cv.Sel.Clear(); cv.Sel.Add(ao);
                ao.Kind = ShapeKind.Perimeter; ao.Mode = 1; ao.FromArea = 3;     // as 1.3.0 saved it
                List<Shape> rto = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { ao }));
                string o1 = ao.Kind + "|" + ao.IsOpenPath + "|" + (rto.Count == 1 ? rto[0].Kind + "/" + rto[0].FromArea : "-");
                cv.CloseOldAreas();
                check("Area tool open / closed", o1 + "|" + ao.Kind + "/" + ao.Mode + "/" + ao.FromArea, "Perimeter|True|Perimeter/3|Area/2/0");
                cv.Sel.Clear(); cv.Shapes.Remove(ao);
            }

            // pin: rotate and mirror carry the crop along (a marked pixel ends up where it should)
            {
                Bitmap pb = new Bitmap(40, 20);
                using (Graphics pg = Graphics.FromImage(pb)) pg.Clear(Color.White);
                pb.SetPixel(31, 2, Color.Red);
                using (PinForm pf = new PinForm(pb))
                {
                    pf.ShownPart = new Rectangle(30, 0, 10, 8);
                    bool a = pf.ShownPixel(1, 2).ToArgb() == Color.Red.ToArgb();
                    pf.Turn(RotateFlipType.Rotate90FlipNone);
                    string d1 = pf.Describe();
                    bool b = pf.ShownPixel(5, 1).ToArgb() == Color.Red.ToArgb();
                    pf.Turn(RotateFlipType.RotateNoneFlipX);
                    bool c = pf.ShownPixel(2, 1).ToArgb() == Color.Red.ToArgb();
                    pf.Turn(RotateFlipType.RotateNoneFlipX);
                    pf.Turn(RotateFlipType.Rotate270FlipNone);
                    string d2 = pf.Describe();
                    check("Pin rotates and mirrors", a + "|" + d1 + "|" + b + "|" + c + "|" + d2, "True|20x40 12,30,8,10|True|True|40x20 30,0,10,8");
                }
            }

            // saving over an existing file swaps a finished file in (no half-written file, no temp file left)
            string safeP = Path.Combine(dir, "selftest_safe.png");
            using (Bitmap sb1 = new Bitmap(30, 20)) Output.SaveBitmap(sb1, safeP);
            using (Bitmap sb2 = new Bitmap(40, 25)) Output.SaveBitmap(sb2, safeP);
            string safeR;
            using (Bitmap back = new Bitmap(safeP)) safeR = back.Width + "x" + back.Height;
            check("Safe save over a file", safeR + "|" + File.Exists(safeP + ".saving"), "40x25|False");

            // zoom to area: the middle of the chosen part comes to the middle of the window
            if (cv.Image != null && cv.Width > 100 && cv.Height > 100)
            {
                cv.ZoomToRect(new RectangleF(100, 100, 200, 100));
                PointF mid = cv.ToScr(new PointF(200, 150));
                check("Zoom to area", (Math.Abs(mid.X - (cv.Width + cv.RulerSize) / 2f) < 2 && Math.Abs(mid.Y - (cv.Height + cv.RulerSize) / 2f) < 2).ToString(), "True");
                cv.Fit();
            }

            string err = "ok";
            try { using (Bitmap fl = cv.Flatten(null)) fl.Save(Path.Combine(dir, "selftest_v13.png"), ImageFormat.Png); } catch (Exception ex) { err = ex.Message; }
            check("1.3 shapes draw", err, "ok");

            cv.Shapes.Clear();
            cv.Shapes.AddRange(saved);
            cv.Selected = null;
        }

        static void V12(Canvas cv, string dir, Action<string, string, string> check)
        {
            CultureInfo cc = CultureInfo.CurrentCulture;
            List<Shape> saved = new List<Shape>(cv.Shapes);
            ScaleInfo sc = cv.Scale;      // 100 px = 1 m
            cv.Shapes.Clear();

            // coordinates: origin at (100,350), Y counts upwards
            Shape org = Mk(cv, Tool.Coord, 100, 350); org.Kind = ShapeKind.Origin;
            Shape c1 = Mk(cv, Tool.Coord, 500, 100, 540, 70);
            Shape c2 = Mk(cv, Tool.Coord, 50, 400, 90, 370);
            check("Coordinate X / Y (Y up)", sc.Coord(c1.Pts[0], org.Pts[0]) + " | " + sc.Coord(c2.Pts[0], org.Pts[0]),
                  "X " + (4.0).ToString("N2", cc) + "   Y " + (2.5).ToString("N2", cc) + " m | X " + (-0.5).ToString("N2", cc) + "   Y " + (-0.5).ToString("N2", cc) + " m");
            org.Locked = true; cv.MakeOrigin(c2);
            check("A locked origin stays", org.Pts[0].X + "", "100");
            org.Locked = false; cv.MakeOrigin(c2);
            check("New origin moves every point", sc.Coord(c1.Pts[0], Renderer.Origin(cv.Shapes).Pts[0]),
                  "X " + (4.5).ToString("N2", cc) + "   Y " + (3.0).ToString("N2", cc) + " m");
            string xl = Measure.ExcelText(cv.Shapes, sc);
            check("Coordinates in Excel", xl.Contains("C1\tPoint\t\tm\t\t\t\t\t" + (4.5).ToString("F2", cc) + "\t" + (3.0).ToString("F2", cc)).ToString(), "True");
            Shape moved = c1.Clone();
            ShapeOps.DragHandle(moved, c1, new Handle(c1.Pts[0], HKind.Point, 0), new PointF(510, 110), false);
            check("Label follows the point", P(moved.Pts[1]), "550.00,80.00");
            List<Shape> rt = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { org, c1 }));
            check("Coordinates round-trip", rt.Count + "|" + rt[0].Kind + "|" + rt[1].Kind + "|" + rt[1].Pts.Count, "2|Origin|Coord|2");

            // line styles, cloud callout, highlight forms, text box, perimeter, freehand arrows
            Shape rc = Mk(cv, Tool.Rect, 120, 120, 300, 220); rc.Dash = (int)LineStyle.Cloud;
            Shape el = Mk(cv, Tool.Ellipse, 320, 120, 480, 220); el.Dash = (int)LineStyle.Dashed;
            Shape cl = Mk(cv, Tool.Cloud, 520, 140, 700, 260, 780, 320); cl.Mode = (int)CloudCallout.Triangle; cl.Text = "3";
            Shape cl2 = Mk(cv, Tool.Cloud, 120, 420, 300, 520, 380, 560); cl2.Mode = (int)CloudCallout.TextBox; cl2.Text = "Changed bracket";
            Shape hp = Mk(cv, Tool.Highlight, 600, 380, 760, 500); hp.Mode = (int)HighlightMode.Pixelate; hp.Form = (int)HighlightForm.Ellipse;
            Shape ht = Mk(cv, Tool.Highlight, 780, 380, 880, 500); ht.Form = (int)HighlightForm.Triangle; ht.Mode = (int)HighlightMode.Marker;
            Shape tx = Mk(cv, Tool.Text, 330, 260, 470, 260); tx.Text = "A long note that has to wrap inside the box"; tx.Frame = true; tx.Width = 2;
            check("Text frame takes line styles and cloud", tx.HasOutlineStyle + "|" + tx.CanBeCloud, "True|True");
            {
                // a cut-out's corners are handles: dragging one reshapes the cut-out (and the net area follows)
                Shape ar = rc.Clone(); ar.Kind = ShapeKind.Area; ar.Dash = 0; ar.Angle = 0;
                ar.Pts = new List<PointF> { new PointF(0, 0), new PointF(100, 0), new PointF(100, 100), new PointF(0, 100) };
                ar.Holes = new List<List<PointF>> { new List<PointF> { new PointF(20, 20), new PointF(40, 20), new PointF(40, 40), new PointF(20, 40) } };
                List<Handle> hh = ShapeOps.Handles(ar, 20f).FindAll(x => x.Kind == HKind.HolePoint);
                Shape ar2 = ar.Clone();
                ShapeOps.DragHandle(ar2, ar, hh[2], new PointF(60, 60), false);
                {
                    // a pasted picture goes in at its real size; Reset picture brings the size back; opacity from the menu
                    Tool wasTool = cv.CurrentTool;
                    Bitmap pz = new Bitmap(50, 40);
                    cv.InsertImage(pz, new PointF(200, 200));
                    Shape pic = cv.Shapes[cv.Shapes.Count - 1];
                    RectangleF r0 = Geo.Rect(pic.Pts[0], pic.Pts[1]);
                    pic.Pts[1] = new PointF(pic.Pts[1].X + 30, pic.Pts[1].Y + 10); pic.Angle = 20;
                    cv.ResetPicture(pic);
                    RectangleF r1 = Geo.Rect(pic.Pts[0], pic.Pts[1]);
                    cv.SetPictureOpacity(pic, 50);
                    check("Pasted picture: real size, reset, opacity", r0.Width + "x" + r0.Height + "|" + r1.Width + "x" + r1.Height + "|" + pic.Angle + "|" + pic.FillOpacity, "50x40|50x40|0|50");
                    cv.Shapes.Remove(pic);
                    cv.CurrentTool = wasTool;
                }
                {
                    // 1.4 blur: a hard black/white edge turns into a soft grey ramp
                    using (Bitmap bw = new Bitmap(60, 20, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(bw)) { g.Clear(Color.White); g.FillRectangle(Brushes.Black, 0, 0, 30, 20); }
                        using (Bitmap bl = Renderer.Blurred(bw, 9))
                        {
                            int mid = bl.GetPixel(30, 10).R, far = bl.GetPixel(2, 10).R, farW = bl.GetPixel(57, 10).R;
                            check("Blur softens an edge", (bl.Width == 60 && bl.Height == 20) + "|" + (mid > 60 && mid < 200) + "|" + (far < 40) + "|" + (farW > 215), "True|True|True|True");
                        }
                    }
                }
                {
                    // 1.4 font family: kept in the project file; a missing family falls back to Segoe UI
                    string pf = Path.Combine(dir, "selftest_font.snapm");
                    Shape ft = new Shape(); ft.Kind = ShapeKind.Text; ft.Pts.Add(new PointF(10, 10)); ft.Pts.Add(new PointF(10, 10));
                    ft.Text = "Font"; ft.FontSize = 22; ft.FontName = "Consolas";
                    using (Bitmap fimg = new Bitmap(100, 60)) ProjectFile.Save(pf, fimg, new List<Shape> { ft }, new ScaleInfo());
                    List<Shape> fb = new List<Shape>();
                    using (Bitmap i4 = ProjectFile.Load(pf, fb, new ScaleInfo())) { }
                    string fam;
                    using (Font miss = Renderer.GetFont(12, FontStyle.Regular, "No Such Font 123")) fam = miss.FontFamily.Name;
                    check("Font family saved, missing one falls back", fb[0].FontName + "|" + fb[0].FontSize.ToString(CultureInfo.InvariantCulture) + "|" + fam, "Consolas|22|Segoe UI");
                }
                {
                    // 1.4 remember my styles: what one editor used, the next one starts with; Reset goes back to the defaults
                    StylePrefs.TestPath = Path.Combine(dir, "selftest-styles.txt");
                    try
                    {
                        using (Canvas a = new Canvas())
                        {
                            a.Styles[Tool.Arrow].Stroke = Color.FromArgb(0, 128, 0); a.Styles[Tool.Arrow].HeadStart = (int)HeadStyle.HalfClosed;
                            a.Styles[Tool.Text].FontName = "Consolas"; a.Scale.MarkerReverse = true; a.Scale.MarkerStart = 12;
                            StylePrefs.Save(a);
                        }
                        string got, after;
                        using (Canvas b2 = new Canvas())
                        {
                            StylePrefs.Apply(b2);
                            Shape sa = b2.Styles[Tool.Arrow];
                            got = sa.Stroke.G + "|" + sa.HeadStart + "|" + b2.Styles[Tool.Text].FontName + "|" + b2.Scale.MarkerReverse + "|" + b2.Scale.MarkerStart + "|" + sa.Pts.Count;
                        }
                        StylePrefs.Reset();
                        using (Canvas c3 = new Canvas()) { StylePrefs.Apply(c3); after = c3.Styles[Tool.Arrow].Stroke.R + "|" + c3.Styles[Tool.Arrow].HeadStart; }
                        check("Remember my styles: save, apply, reset", got + "|" + after, "128|20|Consolas|True|1|0|230|10");      // the number start is back to 1
                    }
                    finally { StylePrefs.TestPath = null; }
                }
                {
                    // 1.4 extend canvas: picture grows, the new edge takes the colour, drawings move with the picture
                    using (Bitmap eimg = Canvas.BlankImage(100, 50, Color.White))
                    using (Canvas ec = new Canvas())
                    {
                        ec.Image = Effects.To32(eimg);
                        Shape er = new Shape(); er.Kind = ShapeKind.Rect; er.Pts.Add(new PointF(10, 10)); er.Pts.Add(new PointF(20, 20));
                        ec.Shapes.Add(er);
                        ec.ExtendCanvas(5, 10, 15, 20, Color.Red);
                        Color ex0 = ec.Image.GetPixel(0, 0), ex1 = ec.Image.GetPixel(50, 35);
                        check("Extend canvas", ec.Image.Width + "x" + ec.Image.Height + "|" + ex0.R + "," + ex0.G + "|" + ex1.R + "," + ex1.G + "|" + ec.Shapes[0].Pts[0].X + "," + ec.Shapes[0].Pts[0].Y,
                              "120x80|255,0|255,255|15,20");
                        // Ctrl+Minus: up to 10 px of the added room off each side, drawings follow
                        bool shrunk = ec.ShrinkCanvas(10);
                        string mid = ec.Image.Width + "x" + ec.Image.Height + "|" + ec.Shapes[0].Pts[0].X + "," + ec.Shapes[0].Pts[0].Y;
                        // 1.4.2: it stops at the original picture edge and never cuts the picture itself
                        bool rest = ec.ShrinkCanvas(40);
                        bool more = ec.ShrinkCanvas(10);
                        Color orig = ec.Image.GetPixel(0, 0);
                        check("Shrink canvas", shrunk + "|" + mid + "|" + rest + "|" + ec.Image.Width + "x" + ec.Image.Height + "|" + more + "|" + orig.G,
                              "True|105x60|10,10|True|100x50|False|255");
                        // undo brings back the room, and Ctrl+Minus works again
                        ec.Undo();
                        check("Shrink canvas undo", ec.Image.Width + "x" + ec.Image.Height + "|" + string.Join(",", Array.ConvertAll(ec.AddedRoom, x => x.ToString())), "105x60|0,0,5,10");
                    }
                }
                {
                    // 1.4.2 fill tool: inside a rectangle; through a 3 px gap in a hand-drawn outline it still stays inside
                    using (Bitmap fimg = Canvas.BlankImage(300, 300, Color.White))
                    using (Canvas fc = new Canvas())
                    {
                        fc.Image = Effects.To32(fimg);
                        Shape fr = new Shape(); fr.Kind = ShapeKind.Rect; fr.Width = 2; fr.Pts.Add(new PointF(100, 100)); fr.Pts.Add(new PointF(200, 200));
                        fc.Shapes.Add(fr);
                        bool ok1 = fc.FillAt(new PointF(150, 150));
                        Shape f1 = fc.Shapes[0];
                        double a1 = Math.Abs(Geo.SignedArea(f1.Pts));
                        Shape fg = new Shape(); fg.Kind = ShapeKind.Freehand; fg.Width = 2;
                        foreach (PointF p in new[] { new PointF(20, 220), new PointF(80, 220), new PointF(80, 280), new PointF(20, 280), new PointF(20, 223) }) fg.Pts.Add(p);
                        fc.Shapes.Add(fg);
                        bool ok2 = fc.FillAt(new PointF(50, 250));
                        double a2 = Math.Abs(Geo.SignedArea(fc.Shapes[0].Pts));
                        bool onLine = fc.FillAt(new PointF(100, 150));
                        check("Fill tool", ok1 + "|" + (f1.Kind == ShapeKind.Polygon) + "|" + (a1 > 9000 && a1 < 10500) + "|" + ok2 + "|" + (a2 > 3000 && a2 < 4000) + "|" + onLine + "|" + fc.Shapes.Count,
                              "True|True|True|True|True|False|4");
                        // undo takes the fill away again
                        fc.Undo();
                        check("Fill undo", fc.Shapes.Count + "|" + fc.Shapes[0].Kind, "3|Polygon");
                        // like Paint: the fill reaches under the line (no white gap), and works outside the picture too
                        RectangleF fb = ShapeOps.Bounds(f1);
                        Shape fo = new Shape(); fo.Kind = ShapeKind.Rect; fo.Width = 4; fo.Pts.Add(new PointF(400, 50)); fo.Pts.Add(new PointF(500, 150));
                        fc.Shapes.Add(fo);
                        bool okOut = fc.FillAt(new PointF(450, 100));
                        double aOut = okOut ? Math.Abs(Geo.SignedArea(fc.Shapes[0].Pts)) : 0;
                        bool open = fc.FillAt(new PointF(350, 350));
                        check("Fill reaches lines, outside picture", (fb.Left <= 100.5f && fb.Right >= 199.5f) + "|" + okOut + "|" + (aOut > 9500 && aOut < 10600) + "|" + open,
                              "True|True|True|False");
                    }
                    // text in the picture doesn't stop the fill (no holes round the letters)
                    using (Bitmap timg = Canvas.BlankImage(300, 300, Color.White))
                    using (Canvas tc = new Canvas())
                    {
                        using (Graphics tg = Graphics.FromImage(timg))
                        using (Font tf = new Font("Segoe UI", 14f, FontStyle.Regular, GraphicsUnit.Pixel))
                            tg.DrawString("Room A 12.5 m2", tf, Brushes.Black, 70, 140);
                        tc.Image = Effects.To32(timg);
                        Shape tr = new Shape(); tr.Kind = ShapeKind.Rect; tr.Width = 2; tr.Pts.Add(new PointF(50, 100)); tr.Pts.Add(new PointF(250, 200));
                        tc.Shapes.Add(tr);
                        bool okT = tc.FillAt(new PointF(60, 110));
                        check("Fill ignores text", okT + "|" + (tc.Shapes[0].Holes == null ? 0 : tc.Shapes[0].Holes.Count), "True|0");
                    }
                    {
                        // 1.4.2 symbol markers: a short symbol is a disc, a longer text a pill
                        Shape m1 = new Shape(); m1.Kind = ShapeKind.Counter; m1.Mode = 2; m1.FontSize = 18; m1.Text = "Ø"; m1.Pts.Add(new PointF(100, 100));
                        Shape m2 = m1.Clone(); m2.Text = "Ø125 mm";
                        RectangleF b1 = ShapeOps.Bounds(m1), b2 = ShapeOps.Bounds(m2);
                        check("Symbol marker pill", (Math.Abs(b1.Width - b1.Height) < 0.1f) + "|" + (b2.Width > b2.Height * 2) + "|" + (Math.Abs(b2.Height - b1.Height) < 0.1f), "True|True|True");
                        // text box: top / middle / bottom is kept in the file
                        Shape tvx = new Shape(); tvx.Kind = ShapeKind.Text; tvx.Text = "20"; tvx.VAlign = 1; tvx.Pts.Add(new PointF(10, 10)); tvx.Pts.Add(new PointF(80, 90));
                        List<Shape> vb = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { tvx }));
                        check("Text box middle", vb.Count + "|" + vb[0].VAlign, "1|1");
                    }
                    // 1.4.2 origin with its own coordinates; X ; Y typed in several ways
                    ScaleInfo so = new ScaleInfo(); so.OriginX = 1250; so.OriginY = 300;
                    double ox, oy, px2, py2;
                    bool p1 = Canvas.ParseXY("1250 ; 300", out ox, out oy), p2 = Canvas.ParseXY("12.5 3", out px2, out py2), p3 = Canvas.ParseXY("abc", out px2, out py2);
                    check("Origin coordinates", so.CoordX(new PointF(110, 90), new PointF(100, 100)) + "|" + so.CoordY(new PointF(110, 90), new PointF(100, 100)) + "|" + p1 + "|" + ox + "," + oy + "|" + p2 + "|" + p3,
                          "1260|310|True|1250,300|True|False");
                    // a polygon opened afterwards has no arrowhead nobody asked for
                    using (Canvas pc0 = new Canvas())
                    {
                        Shape pg = pc0.Styles[Tool.Polygon].Clone(); pg.Mode = 1;
                        check("Opened polygon has no arrowhead", pg.HeadStart + "|" + pg.HeadEnd + "|" + pg.HasHeads, "0|0|True");
                    }
                    // the Origin box: OK on what it offers changes nothing; a space after the comma is fine
                    {
                        System.Globalization.CultureInfo before = System.Threading.Thread.CurrentThread.CurrentCulture;
                        string got = "";
                        foreach (string name in new[] { "en-US", "de-DE" })
                        {
                            System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo(name);
                            using (Canvas oc = new Canvas())
                            {
                                Shape pt = new Shape(); pt.Kind = ShapeKind.Origin; pt.Pts.Add(new PointF(1, 1)); oc.Shapes.Add(pt);
                                oc.Scale.OriginX = 1250.125; oc.Scale.OriginY = 300;
                                string offered = "";
                                oc.AskText = (title, initial) => { offered = initial; return initial; };
                                oc.SetOriginValue();
                                got += offered + "|" + (oc.Scale.OriginX == 1250.125 && oc.Scale.OriginY == 300) + "|" + oc.CanUndo + "|";
                                oc.Scale.Decimals = 0; oc.Scale.OriginX = 1250;
                                oc.SetOriginValue();
                                got += oc.Scale.OriginX.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + oc.CanUndo + "|";
                            }
                        }
                        System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("en-US");
                        double ax, ay;
                        got += Canvas.ParseXY("1250, 300", out ax, out ay) + "|" + ax + "," + ay;
                        System.Threading.Thread.CurrentThread.CurrentCulture = before;
                        check("Origin box round-trip", got, "1250.125 ; 300|True|False|1250|False|1250,125 ; 300|True|False|1250|False|True|1250,300");
                        // only the Fill tool's own areas are fills; a borderless polygon you drew stays a polygon
                        Shape own = new Shape(); own.Kind = ShapeKind.Polygon; own.Width = 0;
                        Shape made = own.Clone(); made.Form = 1;
                        using (Canvas fc = new Canvas())
                            check("Borderless polygon is not a fill", Canvas.IsFillShape(own) + "|" + Canvas.IsFillShape(made) + "|" + fc.Styles[Tool.Fill].Form, "False|True|1");
                        List<Shape> marks = new List<Shape>();
                        for (int i = 0; i < 3; i++) { Shape m = new Shape(); m.Kind = ShapeKind.Counter; m.Mode = 2; m.Text = "Ø"; m.Pts.Add(new PointF(10 * i, 10)); marks.Add(m); }
                        check("Symbol count in Excel is whole", Measure.ExcelText(marks, new ScaleInfo()).Contains("\t3\t").ToString(), "True");
                    }
                    // 1.4.2 review fixes
                    {
                        // dimension label position is its own value: text alignment does not move it
                        Shape d1 = new Shape(); d1.Kind = ShapeKind.Dimension; d1.Align = 2; d1.Pts.Add(new PointF(0, 0)); d1.Pts.Add(new PointF(50, 0));
                        Shape d2 = d1.Clone(); d2.Align = 0; d2.LabelAt = 2;
                        List<Shape> db = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { d1, d2 }));
                        check("Dimension label position", db[0].LabelAt + "|" + db[1].LabelAt + "|" + d2.Clone().LabelAt, "0|2|2");
                        // a turned rectangle bounds a fill; filling it again changes the colour, no second fill
                        using (Bitmap rimg = Canvas.BlankImage(300, 300, Color.White))
                        using (Canvas rcv = new Canvas())
                        {
                            rcv.Image = Effects.To32(rimg);
                            Shape rr = new Shape(); rr.Kind = ShapeKind.Rect; rr.Width = 2; rr.Angle = 45; rr.Pts.Add(new PointF(100, 100)); rr.Pts.Add(new PointF(200, 200));
                            rcv.Shapes.Add(rr);
                            bool okR = rcv.FillAt(new PointF(150, 88));
                            double aR = okR ? Math.Abs(Geo.SignedArea(rcv.Shapes[0].Pts)) : 0;
                            Color wasFill = rcv.Styles[Tool.Fill].Fill;
                            rcv.Styles[Tool.Fill].Fill = Color.Red;
                            bool again = rcv.FillAt(new PointF(150, 150));
                            rcv.Styles[Tool.Fill].Fill = wasFill;
                            check("Fill turned shape, recolour", okR + "|" + (aR > 9000 && aR < 10600) + "|" + again + "|" + rcv.Shapes.Count + "|" + (rcv.Shapes[0].Fill.ToArgb() == Color.Red.ToArgb()), "True|True|True|2|True");
                        }
                        // Ctrl+Minus after a crop that lies in added room stops, it never makes an empty picture
                        using (Bitmap simg = Canvas.BlankImage(100, 50, Color.White))
                        using (Canvas sc2 = new Canvas())
                        {
                            sc2.Image = Effects.To32(simg);
                            sc2.ExtendCanvas(200, 0, 0, 0, Color.White);
                            sc2.CropRect = new Rectangle(0, 0, 150, 50);
                            for (int i = 0; i < 30; i++) sc2.ShrinkCanvas(10);
                            check("Shrink canvas after crop", (sc2.Image.Width >= 16) + "|" + sc2.Image.Height, "True|50");
                            // the added room is still there after saving and opening the project
                            string pr = Path.Combine(dir, "selftest_room.snapm");
                            ProjectExtras px = new ProjectExtras(); px.AddedRoom = new int[] { 3, 4, 5, 6 };
                            ProjectFile.Save(pr, sc2.Image, sc2.Shapes, sc2.Scale, px);
                            ProjectExtras back;
                            using (ProjectFile.Load(pr, new List<Shape>(), new ScaleInfo(), out back)) { }
                            check("Added room saved", back.AddedRoom == null ? "none" : string.Join(",", Array.ConvertAll(back.AddedRoom, v => v.ToString())), "3,4,5,6");
                        }
                        // origin typed with a decimal point on a decimal-comma Windows
                        System.Globalization.CultureInfo was = System.Threading.Thread.CurrentThread.CurrentCulture;
                        try
                        {
                            System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                            double a1, a2, b1x, b2x;
                            bool q1 = Canvas.ParseXY("1250.5 ; 300.25", out a1, out a2), q2 = Canvas.ParseXY("1250,5 ; 300", out b1x, out b2x);
                            check("Origin decimal comma", q1 + "|" + (a1 == 1250.5 && a2 == 300.25) + "|" + q2 + "|" + (b1x == 1250.5 && b2x == 300), "True|True|True|True");
                        }
                        finally { System.Threading.Thread.CurrentThread.CurrentCulture = was; }
                    }
                    {
                        // a marker saved as "symbol" without a character (1.4.1 slip) opens as a number marker
                        Shape k1 = new Shape(); k1.Kind = ShapeKind.Counter; k1.Mode = 2; k1.Text = ""; k1.Pts.Add(new PointF(5, 5));
                        Shape k2 = k1.Clone(); k2.Text = "Ø";
                        List<Shape> kb = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { k1, k2 }));
                        check("Old marker mode", kb[0].Mode + "|" + kb[1].Mode, "0|2");
                        // a line and an arc over it bound a fill
                        using (Bitmap aimg = Canvas.BlankImage(400, 300, Color.White))
                        using (Canvas acv = new Canvas())
                        {
                            acv.Image = Effects.To32(aimg);
                            Shape ln = new Shape(); ln.Kind = ShapeKind.Line; ln.Width = 2; ln.Pts.Add(new PointF(100, 200)); ln.Pts.Add(new PointF(300, 200));
                            Shape arcS = new Shape(); arcS.Kind = ShapeKind.Arc; arcS.Width = 2; arcS.Pts.Add(new PointF(100, 200)); arcS.Pts.Add(new PointF(200, 100)); arcS.Pts.Add(new PointF(300, 200));
                            acv.Shapes.Add(ln); acv.Shapes.Add(arcS);
                            bool okA = acv.FillAt(new PointF(200, 160));
                            double aA = okA ? Math.Abs(Geo.SignedArea(acv.Shapes[0].Pts)) : 0;
                            check("Fill bounded by an arc", okA + "|" + (aA > 14500 && aA < 16200), "True|True");
                        }
                    }
                    {
                        // fill: a far annotation changes nothing; a huge outline beside the picture is refused at once
                        using (Bitmap bimg2 = Canvas.BlankImage(400, 300, Color.White))
                        using (Canvas lim = new Canvas())
                        {
                            lim.Image = Effects.To32(bimg2);
                            Shape box = new Shape(); box.Kind = ShapeKind.Rect; box.Width = 2; box.Pts.Add(new PointF(50, 50)); box.Pts.Add(new PointF(250, 200));
                            lim.Shapes.Add(box);
                            lim.FillAt(new PointF(150, 120));
                            double near = Math.Abs(Geo.SignedArea(lim.Shapes[0].Pts)); int nearN = lim.Shapes[0].Pts.Count;
                            lim.Undo();
                            Shape stray = new Shape(); stray.Kind = ShapeKind.Line; stray.Width = 2; stray.Pts.Add(new PointF(-5000, -5000)); stray.Pts.Add(new PointF(-4900, -5000));
                            lim.Shapes.Add(stray);
                            bool okFar = lim.FillAt(new PointF(150, 120));
                            check("Fill ignores far annotations", okFar + "|" + (Math.Abs(Math.Abs(Geo.SignedArea(lim.Shapes[0].Pts)) - near) < 1) + "|" + (lim.Shapes[0].Pts.Count == nearN), "True|True|True");
                        }
                        using (Bitmap bimg3 = Canvas.BlankImage(1920, 1080, Color.White))
                        using (Canvas huge = new Canvas())
                        {
                            // a very large outline with a line across it: worked on at a smaller size, quickly
                            huge.Image = Effects.To32(bimg3);
                            Shape big = new Shape(); big.Kind = ShapeKind.Rect; big.Width = 2; big.Pts.Add(new PointF(-5900, -5900)); big.Pts.Add(new PointF(5900, 5900));
                            Shape cut = new Shape(); cut.Kind = ShapeKind.Line; cut.Width = 2; cut.Pts.Add(new PointF(0, -5900)); cut.Pts.Add(new PointF(0, 5900));
                            huge.Shapes.Add(big); huge.Shapes.Add(cut);
                            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                            bool filled = huge.FillAt(new PointF(3000, 3000));
                            sw.Stop();
                            double got = filled ? Math.Abs(Geo.SignedArea(huge.Shapes[0].Pts)) : 0;
                            check("Fill very large area", filled + "|" + (sw.ElapsedMilliseconds < 3000) + "|" + (Math.Abs(got / (5900.0 * 11800) - 1) < 0.01) + "|" + (filled && huge.Shapes[0].Pts.Count <= 8), "True|True|True|True");
                        }
                    }
                    // 1.4.2 highlight box: no border by default; the magenta guide shows in the editor only, never in a saved picture
                    using (Bitmap himg = Canvas.BlankImage(60, 60, Color.White))
                    using (Canvas hc = new Canvas())
                    {
                        Shape hb = hc.Styles[Tool.Highlight].Clone(); hb.Pts.Clear(); hb.Pts.Add(new PointF(10, 10)); hb.Pts.Add(new PointF(50, 50)); hb.FillOpacity = 0;
                        Func<bool, int> minG = exp =>
                        {
                            using (Bitmap o = new Bitmap(60, 60))
                            {
                                using (Graphics g = Graphics.FromImage(o)) { g.Clear(Color.White); Renderer.DrawAll(g, new List<Shape> { hb }, himg, hc.Scale, null, exp); }
                                int m = 255;
                                for (int x = 7; x <= 13; x++) m = Math.Min(m, o.GetPixel(x, 30).G);
                                return m;
                            }
                        };
                        check("Highlight guide line: editor only", hc.Styles[Tool.Highlight].Width + "|" + (minG(false) < 120) + "|" + (minG(true) > 200), "0|True|True");
                    }
                }
                check("Cut-out corners can be dragged", hh.Count + "|" + Measure.NetArea(ar).ToString("F0", CultureInfo.InvariantCulture) + "|" + Measure.NetArea(ar2).ToString("F0", CultureInfo.InvariantCulture), "4|9600|9200");
            }
            Shape fh = Mk(cv, Tool.Freehand, 20, 560, 60, 540, 100, 560, 140, 545); fh.HeadEnd = (int)HeadStyle.Filled;
            Shape po = Mk(cv, Tool.Perimeter, 600, 520, 700, 520, 700, 580);
            check("Perimeter open by default", po.IsOpenPath + "|" + Measure.Rows(cv.Shapes, sc, false).Find(r => r.Shape == po).Type, "True|Path length");
            po.Mode = 0;
            check("Perimeter closed", po.IsOpenPath + "|" + Measure.Rows(cv.Shapes, sc, false).Find(r => r.Shape == po).Type, "False|Perimeter");
            SizeF ts = Renderer.TextSize(tx);
            check("Text box wraps at its width", ts.Width.ToString("F0") + "|" + (ts.Height > tx.FontSize * 1.9f), "140|True");
            Shape tx2 = tx.Clone();
            ShapeOps.DragHandle(tx2, tx, new Handle(PointF.Empty, HKind.Box, 3), new PointF(534, 270), false);   // handle sits 4 px outside the text
            check("Text box width handle", Renderer.WrapWidth(tx2).ToString("F0"), "200");
            string err = "ok";
            try { using (Bitmap f = cv.Flatten(null)) f.Save(Path.Combine(dir, "selftest_v12.png"), ImageFormat.Png); } catch (Exception ex) { err = ex.Message; }
            check("1.2 shapes draw", err, "ok");
            check("Callout hit test", ShapeOps.Hit(cl, new PointF(780, 318), 2) + "|" + ShapeOps.Hit(cl2, new PointF(380, 560), 2), "True|True");
            List<Shape> rt2 = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { rc, cl, hp, tx, fh }));
            check("Styles round-trip", rt2[0].Dash + "|" + rt2[1].Mode + "/" + rt2[1].Text + "/" + rt2[1].Pts.Count + "|" + rt2[2].Mode + "/" + rt2[2].Form + "|" +
                  rt2[3].Frame + "/" + Renderer.WrapWidth(rt2[3]).ToString("F0") + "|" + rt2[4].HeadEnd, "5|1/3/3|4/1|True/140|1");
            List<Shape> old = ProjectFile.ShapesFromXml("<shapes><shape kind=\"Freehand\" stroke=\"FFFF0000\" fill=\"FFFFFF00\" heads=\"1\" headEnd=\"1\"><p x=\"1\" y=\"1\"/><p x=\"50\" y=\"9\"/></shape></shapes>");
            check("Older freehand gets no arrow", old[0].HeadStart + "/" + old[0].HeadEnd, "0/0");

            // a 2-point open path and a custom stamp must survive save / copy-paste
            Shape po2 = Mk(cv, Tool.Perimeter, 600, 600, 760, 600); po2.Mode = 1;
            List<Shape> rt3 = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { po2 }));
            check("2-point open path round-trip", rt3.Count + "|" + (rt3.Count > 0 ? rt3[0].Kind + "/" + rt3[0].Mode + "/" + rt3[0].Pts.Count : "-"), "1|Perimeter/1/2");
            Shape stc = Mk(cv, Tool.Stamp, 100, 600, 260, 660); stc.Mode = Stamps.Custom; stc.Text = "MY STAMP";
            List<Shape> rt4 = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { stc }));
            check("Custom stamp round-trip", rt4.Count + "|" + (rt4.Count > 0 ? (rt4[0].Mode == Stamps.Custom) + "/" + rt4[0].Text : "-"), "1|True/MY STAMP");

            // a capture saved straight to disk (Settings → Capture → save, without the editor)
            using (Bitmap b = new Bitmap(64, 40))
            {
                using (Graphics g = Graphics.FromImage(b)) g.Clear(Color.SteelBlue);
                string res = "";
                foreach (string ext in new string[] { "png", "jpg", "pdf" })
                {
                    string p = Path.Combine(dir, "capture_direct." + ext);
                    Output.SaveBitmap(b, p);
                    res += ext + "=" + (File.Exists(p) && new FileInfo(p).Length > 50) + " ";
                }
                check("Save capture without the editor", res.Trim(), "png=True jpg=True pdf=True");
            }

            cv.Shapes.Clear();
            cv.Shapes.AddRange(saved);
            cv.Selected = null;
        }

        /// <summary>Checks for the 1.1 features: line ends, quantities, cut-outs, counts, presets, notes, stitching, PDF, OCR, update check.</summary>
        static void V11(Canvas cv, string dir, Action<string, string, string> check)
        {
            CultureInfo cc = CultureInfo.CurrentCulture, inv = CultureInfo.InvariantCulture;
            List<Shape> saved = new List<Shape>(cv.Shapes);
            ScaleInfo sc = cv.Scale;      // 100 px = 1 m

            // line ends
            Shape ar = Mk(cv, Tool.Arrow, 20, 20, 300, 20);
            ar.HeadStart = (int)HeadStyle.Slash; ar.HeadEnd = (int)HeadStyle.Dot;
            Shape dm = Mk(cv, Tool.Dimension, 20, 60, 300, 60, 160, 50);
            dm.HeadStart = dm.HeadEnd = (int)HeadStyle.Tick;
            List<Shape> rt = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { ar, dm }));
            check("Line ends round-trip", rt[0].HeadStart + "/" + rt[0].HeadEnd + "|" + rt[1].HeadStart + "/" + rt[1].HeadEnd, "4/6|5/5");
            List<Shape> old = ProjectFile.ShapesFromXml("<shapes><shape kind=\"Arrow\" stroke=\"FFFF0000\" fill=\"FFFFFF00\" heads=\"3\"><p x=\"1\" y=\"1\"/><p x=\"50\" y=\"1\"/></shape>" +
                                                         "<shape kind=\"Dimension\" stroke=\"FFFF0000\" fill=\"FFFFFF00\"><p x=\"1\" y=\"1\"/><p x=\"50\" y=\"1\"/></shape></shapes>");
            check("1.0 files: heads kept", old[0].HeadStart + "/" + old[0].HeadEnd + "|" + old[1].HeadStart + "/" + old[1].HeadEnd, "1/1|1/1");
            // every end style draws without trouble
            string bad = "";
            using (Bitmap b = new Bitmap(200, 40))
            using (Graphics g = Graphics.FromImage(b))
                for (int st = 0; st <= 21; st++)
                    try { Renderer.DrawHead(g, new PointF(100, 20), new PointF(1, 0), st, Color.Red, 3, 30, 16); Renderer.HeadBack(st, 3, 30, 16); } catch (Exception ex) { bad += st + ":" + ex.GetType().Name + " "; }
            check("All 22 line ends draw", bad == "" ? "ok" : bad, "ok");
            // AutoCAD's list: 16 entries, names and numbers match, new ends survive Save/Load, older ends still map
            Shape ac = Mk(cv, Tool.Arrow, 20, 20, 300, 20);
            ac.HeadStart = (int)HeadStyle.DatumTriangleFilled; ac.HeadEnd = (int)HeadStyle.Open30;
            List<Shape> rtAc = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { ac }));
            check("AutoCAD line ends: list + round-trip",
                  Icons.HeadMenu.Length + "/" + Icons.HeadNames.Length + "/" + Icons.HeadIndex(10) + "/" + Icons.HeadIndex(8) + "/" + rtAc[0].HeadStart + "/" + rtAc[0].HeadEnd,
                  "15/15/0/-1/19/14");
            using (Bitmap sl = new Bitmap(120, 30))
            using (Graphics gs = Graphics.FromImage(sl))
            {
                gs.Clear(Color.White);
                Renderer.DrawHead(gs, new PointF(100, 15), new PointF(1, 0), (int)HeadStyle.ClosedFilled, Color.Black, 1.5f, 33, 18);
                // a slender head: long (about 30 px) and narrow (under 14 px) at the base
                int baseX = 100 - 30, dark = 0;
                for (int y = 0; y < 30; y++) if (sl.GetPixel(baseX + 2, y).GetBrightness() < 0.5f) dark++;
                check("Closed filled is slender (3 : 1)", (dark >= 8 && dark <= 14).ToString(), "True");
            }

            // path length, perimeter
            Shape pl = Mk(cv, Tool.Polyline, 100, 380, 400, 380, 400, 780);
            check("Path length (3 + 4 m)", sc.Len(Geo.Perimeter(pl.Pts, false)), (7.0).ToString("N2", cc) + " m");
            Shape pm = Mk(cv, Tool.Perimeter, 600, 100, 700, 100, 700, 200, 600, 200);
            pm.Mode = 0;    // closed
            check("Perimeter (4 × 1 m)", sc.Len(Geo.Perimeter(pm.Pts, true)), (4.0).ToString("N2", cc) + " m");
            Dictionary<Shape, string> names = Renderer.Labels(cv.Shapes, sc);
            check("Path / perimeter names", names[pl] + "|" + names[pm], "L1|P1");

            // area with a cut-out: 4 × 2.5 m minus 1 × 1 m
            Shape area = Mk(cv, Tool.Area, 100, 100, 500, 100, 500, 350, 100, 350);
            area.Text = "Spandrel";
            area.Holes = new List<List<PointF>> { new List<PointF> { new PointF(200, 150), new PointF(300, 150), new PointF(300, 250), new PointF(200, 250) } };
            check("Net area with cut-out", sc.Area(Measure.NetArea(area)) + "|" + sc.Area(Measure.GrossArea(area)) + "|" + sc.Area(Measure.HolesArea(area)),
                  (9.0).ToString("N2", cc) + " m²|" + (10.0).ToString("N2", cc) + " m²|" + (1.0).ToString("N2", cc) + " m²");
            Shape moved = area.Clone(); moved.Offset(10, 5);
            check("Cut-out moves with the area", P(moved.Holes[0][0]) + "|" + P(area.Holes[0][0]), "210.00,155.00|200.00,150.00");
            List<Shape> rta = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { area }));
            check("Cut-out round-trip", rta.Count + "|" + (rta[0].Holes != null ? rta[0].Holes.Count + "|" + sc.Area(Measure.NetArea(rta[0])) : "none"), "1|1|" + (9.0).ToString("N2", cc) + " m²");

            // a polygon with a hollow (1.3.1): the hole is kept, saved and left unfilled
            {
                Shape poly = new Shape { Kind = ShapeKind.Polygon, Fill = Color.Black, FillOpacity = 100, StrokeOpacity = 0 };
                poly.Pts.AddRange(new[] { new PointF(10, 10), new PointF(90, 10), new PointF(90, 90), new PointF(10, 90) });
                poly.Holes = new List<List<PointF>> { new List<PointF> { new PointF(30, 30), new PointF(70, 30), new PointF(70, 70), new PointF(30, 70) } };
                List<Shape> rtp = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { poly }));
                string px;
                using (Bitmap hb = new Bitmap(100, 100))
                {
                    using (Graphics hg = Graphics.FromImage(hb)) { hg.Clear(Color.White); Renderer.Draw(hg, rtp[0], hb, sc, null); }
                    px = hb.GetPixel(20, 20).R + "/" + hb.GetPixel(50, 50).R;
                }
                check("Polygon hollow: kept and unfilled", (rtp[0].Holes != null ? rtp[0].Holes.Count : 0) + "|" + Canvas.CanHaveHoles(poly) + "|" + px, "1|True|0/255");
            }
            // area Show: None hides the label, the area is still listed
            {
                Shape an = area.Clone(); an.Mode = 3;
                using (Bitmap hb = new Bitmap(600, 400)) using (Graphics hg = Graphics.FromImage(hb)) Renderer.Draw(hg, an, hb, sc, "A9");
                List<MeasureRow> nrow = Measure.Rows(new List<Shape> { an }, sc, false);
                check("Area Show: None", an.LabelRect.IsEmpty + "|" + nrow.Count + "|" + (nrow.Count > 0 ? nrow[0].Type : "-"), "True|1|Area (net)");
            }

            // counts, labels and the Excel export
            int numbers = Measure.Count(cv.Shapes, false);
            sc.NumberLabel = "Blind panel";
            List<MeasureRow> rows = Measure.Rows(cv.Shapes, sc, true);
            MeasureRow cnt = rows.Find(r => r.Type == "Count");
            check("Marker count row", cnt != null ? cnt.Name + "|" + cnt.Value + "|" + cnt.Label : "none", "Numbers|" + numbers + "|Blind panel");
            string xl = Measure.ExcelText(cv.Shapes, sc);
            string netTxt = (9.0).ToString("F2", cc), grossTxt = (10.0).ToString("F2", cc), cutTxt = (1.0).ToString("F2", cc);
            check("Excel: header, net area, counts",
                  xl.StartsWith("Name\tType\tValue\tUnit\tPerimeter\tGross\tCut-outs\tLabel").ToString() + "|" +
                  xl.Contains("\tArea (net)\t" + netTxt + "\tm²\t") + "|" + xl.Contains("\t" + grossTxt + "\t" + cutTxt + "\tSpandrel") + "|" +
                  xl.Contains("Numbers\tCount\t" + numbers + "\tnr\t\t\t\tBlind panel") + "|" + xl.Contains("L1\tPath length\t" + (7.0).ToString("F2", cc)),
                  "True|True|True|True|True");
            ScaleInfo sc3 = new ScaleInfo();
            string p3 = Path.Combine(dir, "selftest_v11.snapm");
            ProjectFile.Save(p3, cv.Image, cv.Shapes, sc);
            using (Bitmap i3 = ProjectFile.Load(p3, new List<Shape>(), sc3)) { }
            check("Series label saved", sc3.NumberLabel, "Blind panel");
            sc.NumberLabel = "";

            // non-printing note
            Shape note = Mk(cv, Tool.Note, 820, 520);
            note.Text = "Check bracket type with the engineer";
            RectangleF nr = Renderer.NoteRect(note);
            Point nc = Point.Round(Geo.Center(nr));
            Color with, without;
            using (Bitmap f1 = cv.Flatten(Color.White)) with = f1.GetPixel(nc.X, nc.Y);
            cv.Shapes.Remove(note);
            using (Bitmap f2 = cv.Flatten(Color.White)) without = f2.GetPixel(nc.X, nc.Y);
            cv.Shapes.Add(note);
            check("Note left out of saved pictures", (with.ToArgb() == without.ToArgb()).ToString(), "True");
            check("Note in the Excel export", Measure.ExcelText(cv.Shapes, sc).Contains("Note\tNote\t\t\t\t\t\tCheck bracket type with the engineer").ToString(), "True");

            // markup, cloud, stamp
            Shape cl = Mk(cv, Tool.Cloud, 560, 300, 860, 460);
            Shape stp = Mk(cv, Tool.Stamp, 600, 480, 830, 560); stp.Text = Canvas.StampText(1, "");
            Shape mk1 = Mk(cv, Tool.Markup, 108, 515, 330, 545);
            Shape mk2 = Mk(cv, Tool.Markup, 108, 465, 330, 500); mk2.Mode = (int)MarkupMode.StrikeOut;
            check("Stamp text", stp.Text.Split('\n')[0] + "|" + stp.Text.Split('\n')[1].Length, "REVISE|10");
            string err = "ok";
            try { using (Bitmap f3 = cv.Flatten(null)) f3.Save(Path.Combine(dir, "selftest_v11.png"), ImageFormat.Png); } catch (Exception ex) { err = ex.Message; }
            check("Cloud / stamp / markup / path draw", err, "ok");
            check("Stamp and cloud hit test", ShapeOps.Hit(stp, new PointF(700, 520), 2) + "|" + ShapeOps.Hit(cl, new PointF(700, 380), 2) + "|" + ShapeOps.Hit(cl, Renderer.CloudOutline(cl)[5], 2), "True|False|True");

            // drawing-scale presets
            check("1:50, A1 landscape across 841 px", ScalePresets.Upp(ScalePresets.SheetWidthMm(1, true) / 841.0, 50, "m").ToString("G6", inv), "0.05");
            check("1:100 at 300 dpi (mm per px)", ScalePresets.Upp(25.4 / 300, 100, "mm").ToString("F4", inv), "8.4667");
            check("1:20 PDF at 150 dpi (m per px)", ScalePresets.Upp(25.4 / 150, 20, "m").ToString("G6", inv), "0.00338667");

            // update check (offline parts)
            check("Release tag", UpdateCheck.ParseTag("v1.1") + "|" + UpdateCheck.ParseTag("1.0.2") + "|" + (UpdateCheck.ParseTag("latest") == null), "1.1.0|1.0.2|True");
            check("Newer?", UpdateCheck.IsNewer(new Version(1, 1, 0), new Version(1, 0, 1, 0)) + "|" + UpdateCheck.IsNewer(new Version(1, 1, 0), new Version(1, 1, 0, 0)), "True|False");
            check("Tag from GitHub answer", UpdateCheck.TagFromJson("{\"url\":\"x\",\"tag_name\":\"v1.2\",\"name\":\"SnapMeasure 1.2\"}"), "v1.2");

            // scrolling capture: frames cut from a tall page, with a sticky header, join back together
            using (Bitmap page = new Bitmap(320, 1400, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(page))
                {
                    g.Clear(Color.White);
                    Random rnd = new Random(7);
                    for (int y = 0; y < 1400; y += 7)
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256)))) g.FillRectangle(b, rnd.Next(0, 200), y, rnd.Next(20, 120), 5);
                }
                List<Bitmap> frames = new List<Bitmap>();
                foreach (int top in new int[] { 0, 260, 520, 780 })
                {
                    Bitmap fr = new Bitmap(320, 400, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(fr))
                    {
                        g.DrawImage(page, new Rectangle(0, 0, 320, 400), new Rectangle(0, top, 320, 400), GraphicsUnit.Pixel);
                        g.FillRectangle(Brushes.SteelBlue, 0, 0, 320, 30);      // sticky header bar
                    }
                    frames.Add(fr);
                }
                using (Bitmap st = ScrollCapture.Stitch(frames))
                {
                    bool same = true;
                    for (int y = 40; y < st.Height && same; y += 13)
                        for (int x = 0; x < 320; x += 17)
                            if (st.GetPixel(x, y).ToArgb() != page.GetPixel(x, y).ToArgb()) { same = false; break; }
                    check("Scrolling capture stitch", st.Width + "x" + st.Height + "|" + same, "320x1180|True");
                }
                // the same frames under a see-through window's shading (Notepad's Mica): a soft tint that stays on
                // the screen and changes strength from frame to frame must not stop the capture
                int[] tint = { 30, 90, 10, 70 };
                for (int i = 0; i < frames.Count; i++)
                    using (Graphics g = Graphics.FromImage(frames[i]))
                    using (System.Drawing.Drawing2D.LinearGradientBrush lb = new System.Drawing.Drawing2D.LinearGradientBrush(
                        new Rectangle(0, 0, 320, 400), Color.FromArgb(tint[i], 120, 70, 40), Color.FromArgb(tint[i] / 3, 120, 70, 40), 30f))
                        g.FillRectangle(lb, 0, 30, 320, 370);
                using (Bitmap st = ScrollCapture.Stitch(frames))
                    check("Scrolling capture under a changing tint", st.Width + "x" + st.Height, "320x1180");
                foreach (Bitmap fr in frames) fr.Dispose();
            }

            // PDF page import (Windows PDF renderer) – the PDF written by the export check above: 675 × 450 pt
            string pdfPath = Path.Combine(dir, "export.pdf");
            if (File.Exists(pdfPath))
            {
                string res;
                try
                {
                    PdfImport.Info info = PdfImport.Read(pdfPath);
                    double dpi = 72;
                    SizeF mm;
                    using (Bitmap pg = PdfImport.Render(pdfPath, 0, ref dpi, out mm))
                    {
                        // on scaled displays Windows renders larger than asked; Render compensates, which may be
                        // a pixel off after rounding, so check the size loosely and the reported resolution exactly
                        bool sizeOk = Math.Abs(pg.Width - 675) <= 2 && Math.Abs(pg.Height - 450) <= 2;
                        bool dpiOk = Math.Abs(pg.Width * 25.4 / dpi - mm.Width) < 0.05;
                        res = info.Pages + "|" + (sizeOk ? "675x450" : pg.Width + "x" + pg.Height) + "|" + mm.Width.ToString("F1", inv) + "x" + mm.Height.ToString("F1", inv)
                            + (dpiOk ? "" : "|dpi " + dpi.ToString("F2", inv));
                    }
                }
                catch (Exception ex) { res = ex.GetType().Name + ": " + ex.Message; }
                check("PDF page import", res, "1|675x450|238.1x158.8");
            }

            // OCR (needs a Windows text-recognition language – there is one on every normal install)
            if (TextRecognition.Available)
                using (Bitmap tb = new Bitmap(700, 120, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(tb))
                    {
                        g.Clear(Color.White);
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        g.DrawString("Blind panel BP-14 RAL 7016", new Font("Segoe UI", 34, FontStyle.Regular, GraphicsUnit.Pixel), Brushes.Black, 20, 30);
                    }
                    string t;
                    int words;
                    try { TextRecognition.Result r = TextRecognition.Read(tb, null); t = r.Text; words = r.Boxes.Count; }
                    catch (Exception ex) { t = "error " + ex.Message; words = 0; }
                    check("OCR reads text", (t.Contains("Blind panel") && t.Contains("7016")) + "|" + (words >= 4), "True|True");
                }
            else check("OCR reads text", "no OCR language installed", "no OCR language installed");

            // the window keeps answering while Windows works (else Windows shows "not responding" and the Store counts a hang)
            {
                int ticks = 0, ran = 0;
                for (int go = 0; go < 2 && ticks < 3; go++)        // a busy PC gets a second try
                using (System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 20 })
                {
                    tm.Tick += (s, e) => ticks++;
                    tm.Start();
                    ran = WinRt.Run(() => { Thread.Sleep(2000); return 7; });      // greying the windows alone can take 0.4 s
                }
                check("Window answers during a Windows call", ran + "|" + (ticks >= 3), "7|True");

                // hotkeys, the tray menu and Exit are left alone while it waits, and again free afterwards
                bool during = WinRt.Run(() => { Thread.Sleep(400); return WinRt.IsWaiting; });
                check("Hotkeys wait while Windows works", during + "|" + WinRt.IsWaiting, "True|False");

                // a quick call does not grey out the forms (flicker, every tray-menu open); a long one does
                bool quickOn = WinRt.Run(() => { Thread.Sleep(30); return Application.OpenForms.Count > 0 && Application.OpenForms[0].Enabled; });
                bool slowOn = WinRt.Run(() => { Thread.Sleep(400); return Application.OpenForms.Count > 0 && Application.OpenForms[0].Enabled; });
                check("Forms stay enabled in a quick Windows call only", quickOn + "|" + slowOn + "|" + Application.OpenForms[0].Enabled, "True|False|True");

                // Esc gives up waiting for a stuck Windows call: the windows come back at once instead of after 60 s
                {
                    string esc; int t0 = Environment.TickCount; Func<bool> realKey = WinRt.StopKey;
                    using (System.Windows.Forms.Timer press = new System.Windows.Forms.Timer { Interval = 1300 })
                    {
                        press.Tick += (s, e) => { press.Stop(); WinRt.StopKey = () => true; };      // stands in for the Esc key
                        press.Start();
                        try { WinRt.Run(() => { Thread.Sleep(6000); return 0; }); esc = "no error"; }
                        catch (TimeoutException) { esc = "stopped"; }
                        finally { WinRt.StopKey = realKey; }
                    }
                    int took = unchecked(Environment.TickCount - t0);
                    check("Esc stops waiting for Windows", esc + "|" + (took < 4000) + "|" + WinRt.IsWaiting + "|" + Application.OpenForms[0].Enabled, "stopped|True|False|True");
                }

                // a PDF copy a crashed run left in temp goes (made more than a day ago, whatever the drawing's own date);
                // a fresh copy of an old drawing stays (File.Copy keeps the drawing's old last-write time)
                string oldCopy = Path.Combine(Path.GetTempPath(), "SnapMeasure-pdf-selftestold.pdf"), newCopy = Path.Combine(Path.GetTempPath(), "SnapMeasure-pdf-selftestnew.pdf");
                File.WriteAllText(oldCopy, "x"); File.WriteAllText(newCopy, "x");
                File.SetCreationTimeUtc(oldCopy, DateTime.UtcNow.AddDays(-3));
                File.SetLastWriteTimeUtc(newCopy, DateTime.UtcNow.AddDays(-30));
                PdfImport.DeleteOldCopies();
                check("Old PDF copies in temp are removed", File.Exists(oldCopy) + "|" + File.Exists(newCopy), "False|True");
                try { File.Delete(newCopy); File.Delete(oldCopy); } catch (Exception) { }

                // the scrolling-capture search on a 4K frame keeps the Stop bar answering (it takes a second or more)
                {
                    const int fh = 2160, bins = 480, sh = 100;
                    Random rnd = new Random(7);
                    float[][] prev = new float[fh][], cur = new float[fh][];
                    for (int y = 0; y < fh; y++) { prev[y] = new float[bins]; for (int i = 0; i < bins; i++) prev[y][i] = (float)(rnd.NextDouble() * 200); }
                    for (int y = 0; y < fh; y++) cur[y] = y + sh < fh ? prev[y + sh] : prev[y];
                    int tk = 0, hd, ft, got;
                    using (System.Windows.Forms.Timer tm2 = new System.Windows.Forms.Timer { Interval = 20 })
                    {
                        tm2.Tick += (s, e) => tk++;
                        tm2.Start();
                        got = ScrollCapture.FindShift(prev, cur, out hd, out ft);
                    }
                    check("Scroll search keeps the window answering", got + "|" + (tk >= 3), sh + "|True");

                    // the Stop button ends the search at once instead of after a second or two
                    ScrollCapture.StopSearch = true;
                    int stopped;
                    try { stopped = ScrollCapture.FindShift(prev, cur, out hd, out ft); } finally { ScrollCapture.StopSearch = false; }
                    check("Stop ends the scroll search", stopped.ToString(), "-1");
                }
            }

            // a long code Windows leaves half out is read again in pieces, also with ruled lines beside it
            if (TextRecognition.Available)
                using (Bitmap tb = new Bitmap(440, 24, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(tb))
                    {
                        g.Clear(Color.FromArgb(241, 242, 248));
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                        g.DrawString("PRJ_2041_FACADE Curtain_Wall-Unitised:UCW-TYPE-03:5521907 rev_C final", new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel), Brushes.DimGray, 3, 3);
                    }
                    Func<string> read = () =>
                    {
                        try
                        {
                            string s = TextRecognition.Read(tb, null, true).Text;
                            // not "Curtain_Wall": an underline that touches the "_" swallows it
                            return (s.Contains("5521907") && s.Contains("Unitised")) + "|" + s.Split('\n').Length;
                        }
                        catch (Exception ex) { return ex.Message; }
                    };
                    check("OCR re-reads a skipped code", read(), "True|1");
                    using (Graphics g = Graphics.FromImage(tb))
                    {
                        g.DrawLine(Pens.DimGray, 0, 19, 439, 19);
                        g.DrawLine(Pens.DimGray, 439, 0, 439, 23);
                    }
                    check("OCR re-read with an underline and an edge line", read(), "True|1");
                }

            cv.Shapes.Clear();
            cv.Shapes.AddRange(saved);
            cv.Selected = null;
        }

        static string P(PointF p) { return p.X.ToString("F2", CultureInfo.InvariantCulture) + "," + p.Y.ToString("F2", CultureInfo.InvariantCulture); }

        /// <summary>The checks of a group; when one fails, the whole group once more. The checks use real windows: somebody working on
        /// the PC meanwhile can disturb them. What needed the second try is noted; what is really broken fails twice.</summary>
        static void Again(Action<string, string, string> check, Action<Action<string, string, string>> group)
        {
            List<string[]> seen = null;
            for (int go = 0; go < 2; go++)
            {
                List<string[]> bad = seen == null ? null : seen.FindAll(x => x[1] != x[2]);
                if (bad != null && bad.Count == 0) break;
                if (bad != null) foreach (string[] x in bad) log.AppendLine("NOTE  second try for " + x[0] + ": got '" + x[1] + "', expected '" + x[2] + "'");
                List<string[]> now = seen = new List<string[]>();
                // a menu closed by another window stops a group: tried again like a failed check, and a FAIL when it stops twice
                try { group((name, got, want) => now.Add(new[] { name, got, want })); }
                catch (Exception ex) { now.Add(new[] { "The group ran to its end", (ex.InnerException ?? ex).ToString(), "" }); }
            }
            foreach (string[] x in seen) check(x[0], x[1], x[2]);
        }

        public static void Run(string dir)
        {
            Directory.CreateDirectory(dir);
            ErrorLog.FilePath = Path.Combine(dir, "selftest-app-error.log");      // some checks cause errors on purpose: not in the user's own log
            log.Clear();     // the shared log: Main writes it to selftest_error.txt if a check throws
            WinRt.StopKey = () => false;      // Esc pressed in another program meanwhile must not stop a check
            Action<string, string, string> check = (name, got, want) =>
                log.AppendLine((got == want ? "PASS  " : "FAIL  ") + name + ": got '" + got + "', expected '" + want + "'");
            CultureInfo cc = CultureInfo.CurrentCulture;

            Bitmap img = new Bitmap(900, 600, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(img))
            {
                g.Clear(Color.White);
                using (Pen grid = new Pen(Color.FromArgb(225, 230, 235)))
                {
                    for (int x = 0; x <= 900; x += 50) g.DrawLine(grid, x, 0, x, 600);
                    for (int y = 0; y <= 600; y += 50) g.DrawLine(grid, 0, y, 900, y);
                }
                using (Pen wall = new Pen(Color.Black, 4)) g.DrawRectangle(wall, 100, 100, 400, 250);
                using (Pen wall = new Pen(Color.Black, 3))
                    g.DrawPolygon(wall, new Point[] { new Point(600, 150), new Point(850, 150), new Point(850, 300), new Point(750, 300), new Point(750, 450), new Point(600, 450) });
                g.DrawString("Secret serial: SN-4471-XQ", new Font("Segoe UI", 14), Brushes.DarkBlue, 110, 470);
                g.DrawString("Important note to highlight", new Font("Segoe UI", 12), Brushes.Black, 110, 520);
                g.DrawString("Plan view – grid 50 px", new Font("Segoe UI", 11), Brushes.Gray, 610, 520);
            }

            EditorForm f = new EditorForm(img, "Self test");
            Canvas cv = f.CanvasControl;
            cv.Scale.Upp = 0.01; cv.Scale.Unit = "m"; cv.Scale.Decimals = 2;     // 100 px = 1 m

            Shape dh = Mk(cv, Tool.Dimension, 100, 100, 500, 100, 300, 65);      // 4.00 m
            Shape dv = Mk(cv, Tool.Dimension, 500, 100, 500, 350, 545, 225);     // 2.50 m
            dv.Text = "H =";
            Shape a = Mk(cv, Tool.Area, 100, 100, 500, 100, 500, 350, 100, 350); // 10.00 m², P 13.00 m
            a.Text = "Room 1";
            Shape poly = Mk(cv, Tool.Polygon, 600, 150, 850, 150, 850, 300, 750, 300, 750, 450, 600, 450);
            poly.Shadow = true;
            Shape arrow = Mk(cv, Tool.Arrow, 520, 570, 640, 480); arrow.Shadow = true;
            Shape m1 = Mk(cv, Tool.Counter, 130, 135);
            Shape m2 = Mk(cv, Tool.Counter, 470, 135);
            Shape m3 = Mk(cv, Tool.Counter, 625, 175);
            m3.Shadow = true;
            Mk(cv, Tool.Pixelate, 230, 466, 380, 498);
            Shape hl = Mk(cv, Tool.Highlight, 106, 518, 318, 546); hl.Mode = (int)HighlightMode.Marker;   // text marker (from 1.2 files)
            Shape mag = Mk(cv, Tool.Highlight, 20, 380, 90, 440); mag.Mode = (int)HighlightMode.Magnify;
            Shape rr = Mk(cv, Tool.Rect, 220, 180, 380, 260); rr.Angle = 30; rr.FillOpacity = 25; rr.Shadow = true;
            Shape el = Mk(cv, Tool.Ellipse, 30, 30, 80, 80); el.Fill = Color.Lime; el.FillOpacity = 40;
            Shape txt = Mk(cv, Tool.Text, 640, 470); txt.Text = "Rotated text\nwith shadow"; txt.Angle = -8; txt.Shadow = true;
            Shape bub = Mk(cv, Tool.Bubble, 700, 20, 880, 95, 640, 140); bub.Text = "Check this\ncorner!"; bub.Shadow = true;

            // ---- measurements ----
            check("Horizontal dimension", cv.Scale.Len(Geo.Dist(dh.Pts[0], dh.Pts[1])), (4.0).ToString("N2", cc) + " m");
            check("Vertical dimension", cv.Scale.Len(Geo.Dist(dv.Pts[0], dv.Pts[1])), (2.5).ToString("N2", cc) + " m");
            check("Area", cv.Scale.Area(Math.Abs(Geo.SignedArea(a.Pts))), (10.0).ToString("N2", cc) + " m²");
            check("Perimeter", cv.Scale.Len(Geo.Perimeter(a.Pts, true)), (13.0).ToString("N2", cc) + " m");
            check("L-polygon area (px2)", Math.Abs(Geo.SignedArea(poly.Pts)).ToString("F0"), (250 * 150 + 150 * 150).ToString());
            check("Hit inside polygon", ShapeOps.Hit(poly, new PointF(650, 400), 3).ToString(), "True");
            check("Hit in L-notch (outside)", ShapeOps.Hit(poly, new PointF(800, 400), 3).ToString(), "False");

            // ---- long paths (over 259 characters) ----
            {
                string lp = Path.GetFullPath(dir), lpRoot = Path.Combine(lp, "long-folder-name-for-test");
                while (lp.Length < 320) lp = Path.Combine(lp, "long-folder-name-for-test");
                // Explorer and Directory.Delete cannot remove a path this long from the top: wipe it from the deepest folder upwards
                Action wipe = () => { for (string w = lp; Directory.Exists(Output.LongPath(w)); w = Path.GetDirectoryName(w)) { Directory.Delete(Output.LongPath(w), true); if (w == lpRoot) break; } };
                wipe();       // left by an earlier run
                Directory.CreateDirectory(Output.LongPath(lp));
                string pic = Path.Combine(lp, "p.png");
                using (Bitmap t = new Bitmap(8, 6))
                using (MemoryStream ms = new MemoryStream()) { t.Save(ms, ImageFormat.Png); File.WriteAllBytes(Output.LongPath(pic), ms.ToArray()); }
                Bitmap got = Canvas.LoadImageFile(pic);
                check("Picture opens from a path over 259 characters", pic.Length > 259 && got != null ? got.Width + "x" + got.Height : "failed", "8x6");
                if (got != null) got.Dispose();
                // saving there: a picture (twice, so the swap over an existing file runs) and a project
                string pic2 = Path.Combine(lp, "saved.png"), prj = Path.Combine(lp, "saved.snapm");
                using (Bitmap t = new Bitmap(10, 4)) { Output.SaveBitmap(t, pic2); Output.SaveBitmap(t, pic2); ProjectFile.Save(prj, t, new List<Shape>(), new ScaleInfo()); }
                Bitmap got2 = Canvas.LoadImageFile(pic2);
                check("Picture saves to a path over 259 characters", got2 != null ? got2.Width + "x" + got2.Height : "failed", "10x4");
                if (got2 != null) got2.Dispose();
                // a PDF in a long folder opens (Windows' own PDF reader only takes short paths: a short copy is made)
                string shortPdf = Path.Combine(Path.GetTempPath(), "selftest-long-" + Guid.NewGuid().ToString("N") + ".pdf");
                using (Bitmap t = new Bitmap(60, 40)) Output.SavePdf(t, shortPdf, 80);
                string longPdf = Path.Combine(lp, "plan.pdf");
                File.Copy(shortPdf, Output.LongPath(longPdf), true);
                string pdfSeen;
                try { PdfImport.Info pi = PdfImport.Read(longPdf); double mmDpi = 96; SizeF mm; using (Bitmap pb = PdfImport.Render(longPdf, 0, ref mmDpi, out mm)) pdfSeen = pi.Pages + "|" + (pb.Width > 0); }
                catch (Exception ex) { pdfSeen = ex.Message; }
                File.Delete(shortPdf);
                check("A PDF opens from a path over 259 characters", longPdf.Length > 259 ? pdfSeen : "path too short", "1|True");
                // names are still checked in a folder over 259 characters: the second one gets a number
                string uniq = Path.GetFileName(Output.UniqueBase(lp, "p", "png", false));
                check("A name already taken is found in a long folder", uniq, "p (2)");
                string unc = @"\\server\share\" + new string('x', 250) + @"\a.pdf";
                check("The \\\\?\\ form is added and taken off again", (Output.PlainPath(Output.LongPath(lp)) == lp) + "|" + (Output.PlainPath(Output.LongPath(unc)) == unc) + "|" + Output.LongPath(unc).StartsWith(@"\\?\UNC\server\"), "True|True|True");
                check("Project saves to a path over 259 characters, no .saving left", File.Exists(Output.LongPath(prj)) + " " + Directory.GetFiles(Output.LongPath(lp), "*.saving").Length, "True 0");
                wipe();
            }

            // ---- markers renumber + letters ----
            Func<Shape, string> lab = s => Renderer.Labels(cv.Shapes, cv.Scale)[s];
            check("Markers 1-2-3", lab(m1) + lab(m2) + lab(m3), "123");
            cv.Shapes.Remove(m2);
            check("Renumber after delete", lab(m1) + lab(m3), "12");
            cv.Shapes.Insert(cv.Shapes.IndexOf(m3), m2);
            cv.Scale.MarkerStart = 5;
            check("Start at 5", lab(m1) + lab(m2) + lab(m3), "567");
            cv.Scale.MarkerStart = 1;
            // letter markers are a separate series next to the numbers
            Shape l1 = Mk(cv, Tool.Letter, 300, 300), l2 = Mk(cv, Tool.Letter, 340, 300);
            check("Two series: numbers + letters", lab(m1) + lab(l1) + lab(m2) + lab(l2) + lab(m3), "1A2B3");
            cv.Scale.LetterStart = 3;
            check("Letters from C", lab(l1) + lab(l2), "CD");
            cv.Scale.LetterStart = 26;
            check("Letters go on Z-AA", lab(l1) + "," + lab(l2) + "," + ScaleInfo.LetterName(51) + "," + ScaleInfo.LetterName(701) + "," + ScaleInfo.LetterNumber("ab"), "Z,AA,AZ,ZZ,28");
            cv.Scale.LetterStart = 1;
            cv.Shapes.Remove(l1); cv.Shapes.Remove(l2);

            // ---- 1.4.2 symbol markers: any character, never counted, styled on their own ----
            {
                Shape s1 = Mk(cv, Tool.Symbol, 400, 300), s2 = Mk(cv, Tool.Symbol, 420, 300);
                s1.Text = "Ø"; s2.Text = "3";
                int symRows = Measure.Rows(cv.Shapes, cv.Scale, false).FindAll(r => r.Type == "Symbol marker").Count;
                check("Symbol markers don't count", lab(m1) + "," + lab(s1) + "," + lab(m2) + "," + lab(s2) + "," + lab(m3) + "|" + Measure.Count(cv.Shapes, false) + "|" + symRows + "|" + Canvas.ToolFor(s1),
                      "1,Ø,2,3,3|3|2|Symbol");
                Color s1Fill = s1.Fill;
                Canvas.MatchProps(m1, s2);          // a hand-placed "3" made to look like the counted ③
                cv.MatchMarkerSeries(s2);           // a symbol marker has no series: s1 keeps its look
                check("Match properties across markers", (s2.Fill == m1.Fill) + "|" + s2.Text + "|" + s2.Mode + "|" + (s1.Fill == s1Fill) + "|" + (s1.Fill.ToArgb() == Icons.SymbolFill.ToArgb()),
                      "True|3|2|True|True");
                Shape mx = Mk(cv, Tool.Counter, 600, 600);
                Canvas.MatchProps(s1, mx);          // and the other way round: a number marker takes a symbol marker's look
                check("Match properties symbol → number", (mx.Fill == s1.Fill) + "|" + lab(mx) + "|" + mx.Mode, "True|4|0");
                cv.Shapes.Remove(s1); cv.Shapes.Remove(s2); cv.Shapes.Remove(mx);
            }

            // ---- angle (3 points) ----
            Shape ang = Mk(cv, Tool.Angle, 760, 520, 700, 560, 860, 560);
            check("Angle 3-point", Geo.AngleAt(ang.Pts[0], ang.Pts[1], ang.Pts[2]).ToString("F1", CultureInfo.InvariantCulture), "33.7");
            check("Angle label", lab(ang), "∠1");
            check("Right angle", Geo.AngleAt(new PointF(0, -10), PointF.Empty, new PointF(10, 0)).ToString("F1", CultureInfo.InvariantCulture), "90.0");

            // ---- arrowhead grows with line width ----
            float hl1, hw1, hl2, hw2;
            Geo.HeadSize(1.5f, 1000, out hl1, out hw1); Geo.HeadSize(20f, 1000, out hl2, out hw2);
            check("Arrowhead scales with width", (hl2 / hl1 > 8f).ToString() + "|" + (hw1 / hl1).ToString("F2", CultureInfo.InvariantCulture), "True|0.55");

            // ---- rotation handle + rotated hit test ----
            PointF rc = ShapeOps.Center(rr);
            check("Rotated rect centre", P(rc), "300.00,220.00");
            PointF corner = Geo.Rot(new PointF(380, 260), rc, 30);
            check("Hit rotated corner", ShapeOps.Hit(rr, corner, 2).ToString(), "True");
            check("Miss unrotated corner", ShapeOps.Hit(rr, new PointF(379, 259), 1).ToString(), "False");
            Shape rot = rr.Clone();
            ShapeOps.DragHandle(rot, rr, new Handle(PointF.Empty, HKind.Rotate, 0), new PointF(rc.X + 100, rc.Y), false);
            check("Rotate knob to the right = 90°", rot.Angle.ToString("F1", CultureInfo.InvariantCulture), "90.0");
            Shape cen = el.Clone();
            ShapeOps.DragHandle(cen, el, new Handle(PointF.Empty, HKind.Center, 0), new PointF(500, 350), false);
            check("Move circle by centre", P(ShapeOps.Center(cen)), "500.00,350.00");

            // ---- render ----
            f.Show();
            Application.DoEvents();
            using (Bitmap flat = cv.Flatten(null)) flat.Save(Path.Combine(dir, "selftest_render.png"), ImageFormat.Png);

            // ---- project round-trip ----
            string proj = Path.Combine(dir, "selftest.snapm");
            ProjectFile.Save(proj, cv.Image, cv.Shapes, cv.Scale);
            List<Shape> back = new List<Shape>();
            ScaleInfo sc2 = new ScaleInfo();
            using (Bitmap img2 = ProjectFile.Load(proj, back, sc2))
            {
                check("Project shape count", back.Count.ToString(), cv.Shapes.Count.ToString());
                check("Project scale", sc2.Len(Geo.Dist(back[0].Pts[0], back[0].Pts[1])), cv.Scale.Len(400));
                check("Project image size", img2.Width + "x" + img2.Height, "900x600");
                int ri = cv.Shapes.IndexOf(rr), bi = cv.Shapes.IndexOf(bub);
                check("Project angle/shadow/bubble", back[ri].Angle + "|" + back[ri].Shadow + "|" + back[bi].Text.Replace("\n", "/") + "|" + back[bi].Pts.Count,
                      "30|True|Check this/corner!|3");
            }

            // ---- image rotate / mirror round trips ----
            string d0 = P(dh.Pts[0]) + " " + P(dh.Pts[1]), r0 = P(ShapeOps.Center(rr));
            cv.ImageOp("rotcw");
            check("Rotate right: size", cv.Image.Width + "x" + cv.Image.Height, "600x900");
            int ir = 0; for (int i = 0; i < cv.Shapes.Count; i++) if (cv.Shapes[i].Kind == ShapeKind.Rect) ir = i;
            check("Rotate right: shape angle", cv.Shapes[ir].Angle.ToString("F0"), "120");
            check("Rotate right: dimension length", cv.Scale.Len(Geo.Dist(cv.Shapes[0].Pts[0], cv.Shapes[0].Pts[1])), (4.0).ToString("N2", cc) + " m");
            using (Bitmap flat = cv.Flatten(null)) flat.Save(Path.Combine(dir, "selftest_rotated.png"), ImageFormat.Png);
            cv.ImageOp("rotccw");
            check("Rotate back: dimension points", P(cv.Shapes[0].Pts[0]) + " " + P(cv.Shapes[0].Pts[1]), d0);
            check("Rotate back: rect centre", P(ShapeOps.Center(cv.Shapes[ir])), r0);
            cv.ImageOp("fliph"); cv.ImageOp("fliph");
            check("Mirror twice: unchanged", P(cv.Shapes[0].Pts[0]) + " " + P(ShapeOps.Center(cv.Shapes[ir])) + " " + cv.Shapes[ir].Angle.ToString("F0"),
                  P(dh.Pts[0]) + " " + r0 + " 30");

            // ---- effects ----
            cv.ImageOp("border");
            check("Border adds 4 px each side", cv.Image.Width + "x" + cv.Image.Height, "908x608");
            check("Border moves annotations", P(cv.Shapes[0].Pts[0]), "104.00,104.00");
            cv.ImageOp("torn");
            cv.ImageOp("shadow");
            check("Drop shadow canvas", cv.Image.Width + "x" + cv.Image.Height, (908 + Effects.ShadowOffset + Effects.ShadowBlur) + "x" + (608 + Effects.ShadowOffset + Effects.ShadowBlur));
            using (Bitmap flat = cv.Flatten(null)) flat.Save(Path.Combine(dir, "selftest_effects.png"), ImageFormat.Png);
            cv.Undo(); cv.Undo(); cv.Undo();
            check("Undo effects", cv.Image.Width + "x" + cv.Image.Height, "900x600");

            // undo / redo over picture changes must never reach a freed (disposed) picture
            string ur;
            try
            {
                cv.ImageOp("rotcw"); cv.ImageOp("border");
                cv.Undo(); cv.Undo(); cv.Redo(); cv.Redo();
                using (Bitmap fl = cv.Flatten(null)) { }
                string a1 = cv.Image.Width + "x" + cv.Image.Height;
                cv.Undo(); cv.Undo();
                cv.ImageOp("gray");                                   // a new step drops the redo pictures
                cv.Undo();
                for (int i = 0; i < 305; i++) cv.PushUndo(cv.Snapshot());   // past the 300-step limit
                for (int i = 0; i < 5; i++) cv.Undo();
                cv.Redo();
                using (Bitmap fl = cv.Flatten(null)) { }
                ur = a1 + "|" + cv.Image.Width + "x" + cv.Image.Height;
            }
            catch (Exception ex) { ur = ex.GetType().Name + ": " + ex.Message; }
            check("Undo / redo after rotate + border", ur, "608x908|900x600");

            // Grayscale is a switch: the second go brings the colour picture back (the same one, not a copy), and undo / redo follow it
            {
                string sw;
                try
                {
                    Bitmap col = cv.Image;
                    cv.ImageOp("gray"); bool on = cv.IsGray; Bitmap gimg = cv.Image;
                    cv.ImageOp("gray"); bool off = ReferenceEquals(cv.Image, col) && !cv.IsGray;
                    cv.Undo(); bool u1 = ReferenceEquals(cv.Image, gimg) && cv.IsGray;
                    cv.Undo(); bool u2 = ReferenceEquals(cv.Image, col);
                    cv.Redo(); cv.Redo();
                    using (Bitmap fl = cv.Flatten(null)) { }
                    sw = on + "|" + off + "|" + u1 + "|" + u2 + "|" + ReferenceEquals(cv.Image, col);
                }
                catch (Exception ex) { sw = ex.GetType().Name + ": " + ex.Message; }
                check("Grayscale switches on and off", sw, "True|True|True|True|True");
            }
            using (Canvas gc = new Canvas())
            {
                // changed after it was made gray: switched off, it looks as if the colour picture had been changed
                string sw = "", said = "";
                foreach (bool crop in new[] { false, true })
                    foreach (string op in new[] { "rotcw", "fliph", "invert", "border", "shadow", "torn", "extend", "shrink" })
                    {
                        Func<bool, Bitmap> run = gray =>
                        {
                            gc.Image = Canvas.BlankImage(60, 40, Color.Red); gc.AddedRoom = new[] { 5, 5, 5, 5 }; gc.CropRect = crop ? new Rectangle(2, 3, 50, 30) : (Rectangle?)null;
                            using (Graphics g = Graphics.FromImage(gc.Image)) g.FillRectangle(Brushes.Blue, 5, 5, 20, 10);
                            if (gray) gc.ImageOp("gray");
                            for (int i = 0; i < 2; i++) if (op == "extend") gc.ExtendCanvas(3, 4, 5, 6, Color.Lime); else if (op == "shrink") gc.ShrinkCanvas(2); else gc.ImageOp(op);
                            if (gray) { sw += gc.IsGray ? "" : op + " not gray "; gc.ImageOp("gray"); }
                            return new Bitmap(gc.Image);
                        };
                        using (Bitmap want = run(false)) using (Bitmap got = run(true))
                        {
                            bool same = want.Size == got.Size;
                            for (int x = 0; same && x < want.Width; x++) for (int y = 0; y < want.Height; y++) same &= want.GetPixel(x, y) == got.GetPixel(x, y);
                            if (!same) sw += op + (crop ? " cropped" : "") + " differs ";
                        }
                    }
                check("Grayscale can be switched off after the picture was changed", sw, "");

                // big pictures: the step with the colour picture is dropped from Undo, the colours still come back
                string big = "";
                using (Canvas uc = new Canvas())
                {
                    uc.Image = Canvas.BlankImage(100, 100, Color.Red); uc.UndoByteLimit = 4 * 40000;
                    uc.ImageOp("gray"); for (int i = 0; i < 8; i++) uc.ImageOp("rotcw");
                    big += uc.IsGray + ","; uc.ImageOp("gray"); big += uc.Image.GetPixel(5, 5).G + "," + uc.IsGray + "|";
                    uc.ImageOp("invert"); uc.Undo(); uc.Undo(); big += uc.IsGray + ","; uc.ImageOp("gray"); big += uc.Image.GetPixel(5, 5).G + "|";
                    for (int i = 0; i < 8; i++) uc.ImageOp("invert");
                    uc.ImageOp("gray"); big += uc.IsGray;
                }
                check("Grayscale can be switched off when Undo dropped the colour picture", big, "True,0,False|True,0|True");

                // a border or shadow must not make a picture that a project can be saved with but not opened again
                gc.Message = m => said += m + "|";
                foreach (string op in new[] { "border", "shadow", "invert" })
                {
                    gc.CropRect = null; gc.Image = Canvas.BlankImage(ProjectFile.MaxImageSide, 4, Color.White); int steps = gc.UndoCount;
                    bool done = gc.ImageOp(op);
                    said += done + "," + (gc.UndoCount - steps) + "," + gc.Image.Width + " ";
                }
                check("Border and shadow keep to the largest picture size", said, string.Format("{0}|False,0,30000 {1}|False,0,30000 True,1,30000 ",
                      string.Format(Lang.T("The image is too large ({0} × {1} px)."), 30008, 12), string.Format(Lang.T("The image is too large ({0} × {1} px)."), 30018, 22)));
                gc.creating = Mk(gc, Tool.Area, 1, 1, 9, 1, 9, 3); gc.ImageOp("border");
                check("A refused border keeps the outline being drawn", (gc.creating != null) + "", "True");
                gc.creating = null;
            }

            // undo keeps the edited shape selected, so the style panel shows its restored values
            {
                Shape hs = Mk(cv, Tool.Highlight, 10, 10, 100, 40); hs.Mode = (int)HighlightMode.Marker;
                cv.Shapes.Add(hs); cv.Selected = hs;
                cv.PushUndo(cv.Snapshot()); hs.Mode = (int)HighlightMode.Spotlight;
                cv.Undo();
                check("Undo keeps selection", cv.Selected != null ? ((HighlightMode)cv.Selected.Mode).ToString() : "none", "Marker");
                cv.Shapes.Remove(cv.Selected); cv.Selected = null;
            }

            // ---- multi-select, clipboard-free duplicate, draw order ----
            {
                int n0 = cv.Shapes.Count;
                cv.SelectAll();
                check("Select all", cv.Sel.Count.ToString(), n0.ToString());
                // (image operations above replaced the shapes with copies, so pick the current markers)
                List<Shape> marks = cv.Shapes.FindAll(x => x.Kind == ShapeKind.Counter);
                cv.Selected = marks[0];
                cv.Sel.Add(marks[1]);
                cv.DuplicateSelection();
                check("Duplicate 2 shapes", (cv.Shapes.Count - n0) + "|" + cv.Sel.Count + "|" + P(cv.Sel[0].Pts[0]), "2|2|" + P(new PointF(marks[0].Pts[0].X + 12, marks[0].Pts[0].Y + 12)));
                Shape dup = cv.Sel[0];
                cv.Selected = dup;
                cv.Order(3);
                check("Send to back", (cv.Shapes.IndexOf(dup) == 0).ToString(), "True");
                cv.Order(0);
                check("Bring to front", (cv.Shapes.IndexOf(dup) == cv.Shapes.Count - 1).ToString(), "True");
                cv.Undo(); cv.Undo(); cv.Undo();
                check("Undo duplicate + order", cv.Shapes.Count.ToString(), n0.ToString());
                string xml = ProjectFile.ShapesToXml(new Shape[] { txt, bub });
                List<Shape> back2 = ProjectFile.ShapesFromXml(xml);
                check("Shape XML round-trip", back2.Count + "|" + back2[1].Text.Replace("\n", "/") + "|" + back2[1].Align, "2|Check this/corner!|1");
                cv.Selected = null;
            }

            // ---- arrowheads, pasted pictures ----
            {
                Shape ln = Mk(cv, Tool.Line, 10, 10, 200, 10);
                Shape ar = Mk(cv, Tool.Arrow, 10, 40, 200, 40);
                check("Default heads: line none, arrow = Closed filled at the start, none at the end", ln.Heads + "|" + ar.Heads + "|" + ar.HeadStart + "/" + ar.HeadEnd, "0|2|10/0");
                ar.Heads = 3;
                using (Bitmap pic = new Bitmap(40, 20)) { using (Graphics pg = Graphics.FromImage(pic)) pg.Clear(Color.Teal); cv.InsertImage((Bitmap)pic.Clone(), new PointF(450, 300)); }
                Shape im = cv.Selected;
                check("Picture inserted", im.Kind + "|" + P(ShapeOps.Center(im)), "Image|450.00,300.00");
                Shape drag = im.Clone();
                ShapeOps.DragHandle(drag, im, new Handle(PointF.Empty, HKind.Box, 4), new PointF(530, 400), true);
                RectangleF rr2 = Geo.Rect(drag.Pts[0], drag.Pts[1]);
                check("Picture corner + Shift keeps proportions", (rr2.Width / rr2.Height).ToString("F2", CultureInfo.InvariantCulture), "2.00");
                Shape drag2 = im.Clone();
                ShapeOps.DragHandle(drag2, im, new Handle(PointF.Empty, HKind.Box, 4), new PointF(530, 400), false);
                RectangleF rr3 = Geo.Rect(drag2.Pts[0], drag2.Pts[1]);
                check("Picture corner stretches freely", rr3.Width.ToString("F0", CultureInfo.InvariantCulture) + "x" + rr3.Height.ToString("F0", CultureInfo.InvariantCulture), "100x110");
                List<Shape> back3 = ProjectFile.ShapesFromXml(ProjectFile.ShapesToXml(new Shape[] { ar, im }));
                check("Heads + picture round-trip", back3.Count + "|" + back3[0].Heads + "|" + (back3[1].Img != null ? back3[1].Img.Width + "x" + back3[1].Img.Height : "none"), "2|3|40x20");
                using (Bitmap flat = cv.Flatten(null)) flat.Save(Path.Combine(dir, "selftest_heads.png"), ImageFormat.Png);
                // a sheet of every offered line end, drawn through the real renderer (for a look by eye)
                using (Bitmap sheet = new Bitmap(720, 330))
                using (Graphics sg = Graphics.FromImage(sheet))
                using (Font sf = new Font("Segoe UI", 11f, GraphicsUnit.Pixel))
                {
                    sg.Clear(Color.White);
                    sg.SmoothingMode = SmoothingMode.AntiAlias;
                    for (int i = 0; i < Icons.HeadMenu.Length; i++)
                    {
                        int cx = 20 + (i % 3) * 235, cy = 28 + (i / 3) * 50;
                        Shape hs = new Shape(); hs.Kind = ShapeKind.Line; hs.Stroke = Color.Black; hs.Width = 3; hs.StrokeOpacity = 100;
                        hs.Pts.Add(new PointF(cx, cy)); hs.Pts.Add(new PointF(cx + 120, cy));
                        hs.HeadStart = 0; hs.HeadEnd = Icons.HeadMenu[i];
                        Renderer.Draw(sg, hs, null, null, "");
                        sg.DrawString(Icons.HeadNames[i], sf, Brushes.Black, cx + 135, cy - 7);
                    }
                    // the half arrows on a thick line (the line must not poke out past the slant)
                    int[] thick = { (int)HeadStyle.HalfClosed, (int)HeadStyle.HalfOpen, (int)HeadStyle.ClosedFilled };
                    for (int i = 0; i < thick.Length; i++)
                    {
                        Shape hs = new Shape(); hs.Kind = ShapeKind.Line; hs.Stroke = Color.Black; hs.Width = 12; hs.StrokeOpacity = 100;
                        hs.Pts.Add(new PointF(20 + i * 235, 290)); hs.Pts.Add(new PointF(200 + i * 235, 290));
                        hs.HeadStart = 0; hs.HeadEnd = thick[i];
                        Renderer.Draw(sg, hs, null, null, "");
                    }
                    sheet.Save(Path.Combine(dir, "selftest_lineends.png"), ImageFormat.Png);
                }
                // every paper type of New blank canvas, side by side
                using (Bitmap psheet = new Bitmap(4 * 190 + 10, 3 * 130 + 10))
                using (Graphics pg2 = Graphics.FromImage(psheet))
                using (Font pf = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    pg2.Clear(Color.FromArgb(120, 120, 120));
                    for (int i = 0; i < Papers.Names.Length; i++)
                    {
                        using (Bitmap pp = Canvas.BlankImage(180, 120, Papers.BackColor(Papers.Names[i])))
                        {
                            Papers.Decorate(pp, Papers.Names[i]);
                            int px = 10 + (i % 4) * 190, py = 10 + (i / 4) * 130;
                            pg2.DrawImage(pp, px - 5, py - 5);
                            pg2.DrawString(Papers.Names[i], pf, Brushes.Red, px, py);
                        }
                    }
                    psheet.Save(Path.Combine(dir, "selftest_papers.png"), ImageFormat.Png);
                }
                check("Paper types: 12, old choice kept", Papers.Names.Length + "|" + Papers.BackColor("Transparent").A + "|" + Papers.BackColor("Black").R, "12|0|0");
                cv.Shapes.Remove(ln); cv.Shapes.Remove(ar); cv.Shapes.Remove(im); cv.Selected = null;
            }

            // ---- 1.3.2: rounding, radius labels, reverse markers, project preview, language table ----
            {
                Func<double, string> inv = v => v.ToString("0.######", CultureInfo.InvariantCulture);
                check("Ceil rounds up", inv(ScaleInfo.RoundTo(1.231, 2, 1)), "1.24");
                check("Floor rounds down", inv(ScaleInfo.RoundTo(1.239, 2, 2)), "1.23");
                check("Ceil ignores float noise", inv(ScaleInfo.RoundTo(0.1 * 3, 1, 1)) + "|" + inv(ScaleInfo.RoundTo(2.3, 2, 1)), "0.3|2.3");
                check("Floor ignores float noise", inv(ScaleInfo.RoundTo(0.7 + 0.1, 1, 2)), "0.8");
                check("Ceil of a negative, no -0", inv(ScaleInfo.RoundTo(-1.231, 2, 1)) + "|" + inv(ScaleInfo.RoundTo(-0.004, 2, 1)), "-1.23|0");
                check("Nearest unchanged", inv(ScaleInfo.RoundTo(1.23456, 2, 0)), "1.23456");

                ScaleInfo rs = new ScaleInfo();
                rs.Unit = "mm"; rs.Upp = 1; rs.Decimals = 1;
                check("Radius label: diameter", Renderer.RadiusText(2, rs, 10f, 31.4159).Replace("\n", " | "), "Ø = " + (20.0).ToString("N1") + " mm");
                check("Radius label: diameter + arc", Renderer.RadiusText(3, rs, 10f, 31.4159).Replace("\n", " | "), "Ø = " + (20.0).ToString("N1") + " mm | Arc = " + (31.4).ToString("N1") + " mm");
                check("Radius label: radius + arc", Renderer.RadiusText(4, rs, 10f, 31.4159).Replace("\n", " | "), "R = " + (10.0).ToString("N1") + " mm | Arc = " + (31.4).ToString("N1") + " mm");
                check("Radius label: none", Renderer.RadiusText(5, rs, 10f, 31.4159), "");
                rs.Rounding = 1;
                check("Radius label rounds up", Renderer.RadiusText(1, rs, 10.01f, 0), "R = " + (10.1).ToString("N1") + " mm");

                ScaleInfo mk = new ScaleInfo();
                mk.LetterStart = 26; mk.LetterReverse = true;
                check("Letters count down Z→A, then wrap", mk.MarkerLabel(0, true) + mk.MarkerLabel(1, true) + mk.MarkerLabel(25, true) + mk.MarkerLabel(26, true), "ZYAZ");
                mk.MarkerStart = 10; mk.MarkerReverse = true;
                check("Numbers count down 10→1, never below 1", mk.MarkerLabel(0, false) + "," + mk.MarkerLabel(9, false) + "," + mk.MarkerLabel(12, false), "10,1,1");
                mk.LetterReverse = mk.MarkerReverse = false; mk.LetterStart = 1; mk.MarkerStart = 1;
                check("Markers count up as before", mk.MarkerLabel(0, true) + mk.MarkerLabel(27, true) + "," + mk.MarkerLabel(4, false), "AAB,5");

                // project keeps the new settings, and stores a preview first in the file
                string pj = Path.Combine(dir, "selftest_132.snapm");
                ScaleInfo ps = new ScaleInfo(); ps.Rounding = 2; ps.LetterReverse = true; ps.MarkerReverse = true; ps.LetterStart = 26; ps.MarkerStart = 9;
                Shape pr = new Shape(); pr.Kind = ShapeKind.Rect; pr.Pts.Add(new PointF(10, 10)); pr.Pts.Add(new PointF(200, 120)); pr.Width = 6;
                using (Bitmap pimg = new Bitmap(1600, 900, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(pimg)) g.Clear(Color.SteelBlue);
                    ProjectFile.Save(pj, pimg, new List<Shape> { pr }, ps);
                }
                ScaleInfo back132 = new ScaleInfo();
                List<Shape> backShapes = new List<Shape>();
                using (Bitmap bimg = ProjectFile.Load(pj, backShapes, back132)) { }
                check("Project keeps rounding + reverse", back132.Rounding + "|" + back132.LetterReverse + "|" + back132.MarkerReverse + "|" + back132.LetterStart + "|" + back132.MarkerStart + "|" + backShapes.Count,
                      "2|True|True|26|9|1");
                string firstChild = "";
                using (XmlReader xr = XmlReader.Create(pj))
                {
                    xr.ReadToFollowing("snapmeasure");
                    while (xr.Read()) if (xr.NodeType == XmlNodeType.Element) { firstChild = xr.Name; break; }
                }
                check("Preview stored before the picture", firstChild, "preview");
                using (FileStream fs = File.OpenRead(pj))
                using (Bitmap pv = ProjectFile.ReadPreview(fs))
                {
                    Color mid = pv.GetPixel(pv.Width / 2, pv.Height / 2), edge = pv.GetPixel(Math.Min(pv.Width - 1, (int)(12 * pv.Width / 1600f)), Math.Min(pv.Height - 1, (int)(60 * pv.Height / 900f)));
                    check("Preview size and markups", pv.Width + "x" + pv.Height + "|" + (mid.B > 100 && mid.R < 120) + "|" + (edge.R > 150 && edge.B < 100),
                          ProjectFile.PreviewSize + "x" + (ProjectFile.PreviewSize * 900 / 1600) + "|True|True");
                    pv.Save(Path.Combine(dir, "selftest_preview.png"), ImageFormat.Png);
                }
                // Explorer's stream wrapper: disposing it twice must not free its native memory twice
                string twice;
                try { ComReadStream crs = new ComReadStream(null); crs.Dispose(); crs.Dispose(); twice = "ok"; }
                catch (Exception ex) { twice = ex.GetType().Name; }
                check("Explorer stream can be disposed twice", twice, "ok");
                // protractor at 315°: inside 45°, other side 315° (it showed 45° for both)
                double inside = ProtractorOverlay.Inside(315);
                check("Protractor other side past 180°", inside.ToString("0.0", CultureInfo.InvariantCulture) + "|" + (360 - inside).ToString("0.0", CultureInfo.InvariantCulture), "45.0|315.0");

                // the on-screen ruler: nothing it draws falls outside its window (upright or short, the readout is wider); the length commands mean screen pixels
                System.Reflection.BindingFlags inside2 = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                string ruled = "";
                using (RulerOverlay ro = new RulerOverlay(new Point(500, 400)))
                {
                    typeof(LayeredOverlay).GetField("k", inside2).SetValue(ro, 1.5f);
                    typeof(RulerOverlay).GetField("thick", inside2).SetValue(ro, 96f);
                    typeof(RulerOverlay).GetField("pivot", inside2).SetValue(ro, new PointF(400, 500));
                    Action<string, object> call = (n, v) => typeof(RulerOverlay).GetMethod(n, inside2).Invoke(ro, new[] { v });
                    foreach (int turn in new[] { 0, -90, -37 })
                        foreach (float px in new[] { 300f, 120f })
                        {
                            typeof(RulerOverlay).GetField("ang", inside2).SetValue(ro, (double)turn);
                            typeof(RulerOverlay).GetField("len", inside2).SetValue(ro, px);
                            typeof(RulerOverlay).GetField("mark", inside2).SetValue(ro, px / 2);
                            Rectangle win = (Rectangle)typeof(RulerOverlay).GetMethod("ComputeBounds", inside2).Invoke(ro, null);
                            using (Bitmap rb = new Bitmap(1000, 700, PixelFormat.Format32bppArgb))
                            {
                                using (Graphics rg = Graphics.FromImage(rb)) { rg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; call("Render", rg); rg.SetClip(win); rg.Clear(Color.Transparent); }
                                int outside = 0;
                                for (int y = 0; y < 700; y += 2) for (int x = 0; x < 1000; x++) if (rb.GetPixel(x, y).A > 0) outside++;
                                ruled += outside + ",";
                            }
                        }
                    typeof(RulerOverlay).GetMethod("SetLen", inside2).Invoke(ro, new object[] { 600f });
                    ruled += typeof(RulerOverlay).GetField("len", inside2).GetValue(ro);
                }
                check("On-screen ruler: all of it inside its window, length in screen pixels", ruled, "0,0,0,0,0,0,600");

                string dragged = "";
                foreach (LayeredOverlay o in new LayeredOverlay[] { new RulerOverlay(new Point(500, 400)), new ProtractorOverlay(new Point(500, 400)) })
                    using (o)
                    {
                        IntPtr made = o.Handle;
                        System.Reflection.FieldInfo drag = typeof(LayeredOverlay).GetField("drag", inside2);
                        o.GetType().GetMethod("OnMouseDown", inside2).Invoke(o, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 60, 60, 0) });
                        dragged += drag.GetValue(o);
                        o.Capture = false;
                        dragged += drag.GetValue(o) + ",";
                    }
                check("On-screen ruler and protractor: a drag ends when another window takes the mouse", dragged, "10,10,");
                // two monitors, the main one 353 px below the top of the other: the size label stays on the monitor of the area
                Rectangle second = new Rectangle(1440, 353, 2560, 1440);
                check("Capture size label stays on its monitor", RegionSelector.LabelAt(new Rectangle(1440, 353, 2560, 1400), 200, second, 1f) + "|" + RegionSelector.LabelAt(new Rectangle(3950, 600, 40, 40), 200, second, 1f).Location,
                      "{X=1440,Y=357,Width=200,Height=26}|{X=3800,Y=572}");

                // the Korean table loads and translates, keys in brackets kept; English stays as written
                string was = SnapMeasure.Settings.Get("Language", "en");
                SnapMeasure.Settings.Set("Language", "ko");
                string k1 = Lang.T("Rectangle (R)"), k2 = Lang.T("Save as…"), k3 = Lang.T("no such text"), f1 = Lang.UiFamily;
                SnapMeasure.Settings.Set("Language", "en");
                string e1 = Lang.T("Rectangle (R)"), f2 = Lang.UiFamily;
                SnapMeasure.Settings.Set("Language", was);
                check("Korean table", k1 + "|" + k2 + "|" + k3 + "|" + f1, "사각형 (R)|다른 이름으로 저장…|no such text|Malgun Gothic");
                check("English unchanged", e1 + "|" + f2, "Rectangle (R)|Segoe UI");
                ScaleInfo sa = new ScaleInfo(); sa.Unit = "m"; sa.Upp = 0.01; sa.Decimals = 1;
                string arcOnly = Renderer.RadiusText(6, sa, 100f, 314.159);
                sa.Rounding = 1; string angUp = sa.Angle(33.69);
                sa.Rounding = 2; string angDown = sa.Angle(33.69);
                sa.Rounding = 0; sa.Decimals = 0; string angNear = sa.Angle(126.7);
                check("Arc length only + angle decimals/rounding", arcOnly + "|" + angUp + "|" + angDown + "|" + angNear,
                      "Arc = " + (3.1).ToString("N1") + " m|" + (33.7).ToString("N1") + "°|" + (33.6).ToString("N1") + "°|127°");
                PointF arm = Canvas.SnapArm(new PointF(0, 0), new PointF(10, 0), new PointF(3.09f, 9.51f), 45);   // 72° → 90°
                PointF arm2 = Canvas.SnapArm(new PointF(0, 0), new PointF(10, 10), new PointF(10, 1), 45);       // 45° arm, p at 5.7° → 0°
                check("Angle Shift snaps to 45° steps", Math.Round(Geo.AngleAt(new PointF(10, 0), new PointF(0, 0), arm), 3) + "|" +
                      Math.Round(Geo.AngleAt(new PointF(10, 10), new PointF(0, 0), arm2), 3) + "|" + Math.Round(Geo.Dist(new PointF(0, 0), arm), 2), "90|45|10");
                check("CAD apps get the crosshair step", ScreenCapture.IsCadApp("acadlt") + "|" + ScreenCapture.IsCadApp("ACAD") + "|" + ScreenCapture.IsCadApp("chrome") + "|" + ScreenCapture.IsCadApp(null), "True|True|False|False");
                // pixelate: every block solid and opaque, edges included (the outer blocks used to be half see-through)
                using (Bitmap pz = new Bitmap(100, 60, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(pz)) { g.Clear(Color.White); g.FillRectangle(Brushes.Black, 0, 0, 4, 60); g.FillRectangle(Brushes.Black, 96, 0, 4, 60); }
                    using (Bitmap bl = Renderer.Blocks(pz, new Rectangle(0, 0, 100, 60), 40))
                    {
                        Color pa = bl.GetPixel(0, 0), pb = bl.GetPixel(39, 39), pc = bl.GetPixel(99, 59), pd = bl.GetPixel(80, 40);
                        check("Pixelate edge blocks are solid", pa.A + "|" + (pa == pb) + "|" + pc.A + "|" + (pc == pd) + "|" + pa.R, "255|True|255|True|229");
                    }
                }
                Shape mkS = new Shape(); mkS.Kind = ShapeKind.Counter; mkS.FontSize = 18; mkS.Pts.Add(new PointF(100, 100));
                Shape mkD = mkS.Clone();
                ShapeOps.DragHandle(mkD, mkS, new Handle(PointF.Empty, HKind.Box, 4), new PointF(127, 118), false);
                check("Marker stretches by its corner", ShapeOps.Handles(mkS, 20).Count + "|" + mkD.FontSize.ToString("F0", CultureInfo.InvariantCulture), "4|30");
                check("Title drops file extension", Output.MakeName("${title}", DateTime.Now, "plan A.snapm", 1) + "|" + Output.MakeName("${title}", DateTime.Now, "photo.JPG", 1) + "|" + Output.MakeName("${title}", DateTime.Now, "Chrome", 1), "plan A|photo|Chrome");
            }

            // ---- security: hostile project files and clipboard data ----
            {
                string evil = Path.Combine(dir, "evil.snapm");
                string secret = Path.Combine(dir, "secret.txt");
                File.WriteAllText(secret, "TOPSECRET");
                File.WriteAllText(evil, "<?xml version=\"1.0\"?><!DOCTYPE s [<!ENTITY x SYSTEM \"file:///" + secret.Replace('\\', '/') + "\">]>" +
                                        "<snapmeasure unit=\"px\"><image>&x;</image></snapmeasure>");
                string res;
                try { ProjectFile.Load(evil, new List<Shape>(), new ScaleInfo()); res = "loaded"; }
                catch (XmlException) { res = "blocked"; }
                catch (Exception ex) { res = ex.Message.Contains("TOPSECRET") ? "LEAKED" : "blocked"; }
                check("XXE / DTD blocked", res, "blocked");

                string bad = "<shapes>" +
                    "<shape kind=\"Rect\" stroke=\"FFFF0000\" fill=\"FFFFFF00\" width=\"NaN\" font=\"1e30\"><p x=\"1\" y=\"1\"/><p x=\"NaN\" y=\"5\"/></shape>" +   // NaN point -> dropped
                    "<shape kind=\"Dimension\" stroke=\"FFFF0000\" fill=\"FFFFFF00\"><p x=\"1\" y=\"1\"/></shape>" +                                          // too few points -> dropped
                    "<shape kind=\"99\" stroke=\"FFFF0000\" fill=\"FFFFFF00\"><p x=\"1\" y=\"1\"/><p x=\"2\" y=\"2\"/></shape>" +                            // unknown kind -> dropped
                    "<shape kind=\"Rect\" stroke=\"zz\" fill=\"FFFFFF00\"><p x=\"1\" y=\"1\"/><p x=\"2\" y=\"2\"/></shape>" +                                 // bad colour -> dropped
                    "<shape kind=\"Line\" stroke=\"FFFF0000\" fill=\"FFFFFF00\" width=\"1e9\" heads=\"77\"><p x=\"1e30\" y=\"1\"/><p x=\"2\" y=\"2\"/></shape>" + // clamped
                    "<shape kind=\"Image\" stroke=\"FFFF0000\" fill=\"FFFFFF00\"><p x=\"1\" y=\"1\"/><p x=\"2\" y=\"2\"/><img>bm90IGFuIGltYWdl</img></shape>" + // not an image -> dropped
                    "</shapes>";
                List<Shape> got = ProjectFile.ShapesFromXml(bad);
                check("Damaged shapes skipped, rest clamped", got.Count + "|" + (got.Count > 0 ? got[0].Width + "|" + got[0].Heads + "|" + got[0].Pts[0].X : ""),
                      "1|200|1|1000000");
                string err;
                try { ProjectFile.CheckImageSize(40000, 10); err = "accepted"; } catch (InvalidDataException) { err = "rejected"; }
                check("Oversized image rejected", err, "rejected");
                // drawing a degenerate shape must not throw
                Shape weird = Mk(cv, Tool.Arrow, 5, 5, 5, 5); weird.Width = 0.01f;
                Shape weird2 = Mk(cv, Tool.Angle, 5, 5, 5, 5, 5, 5);
                try { using (Bitmap b2 = cv.Flatten(null)) { } res = "ok"; } catch (Exception ex) { res = ex.GetType().Name; }
                check("Degenerate shapes draw safely", res, "ok");
                cv.Shapes.Remove(weird); cv.Shapes.Remove(weird2);
            }

            // ---- output file names ----
            {
                DateTime t0 = new DateTime(2026, 11, 18, 14, 5, 33);
                check("Name pattern", Output.MakeName("${capturetime:yyyy-MM-dd HH_mm_ss}-${title}", t0, "Region 120×80", 1), "2026-11-18 14_05_33-Region 120×80");
                check("Name tokens", Output.MakeName("Shot_${date}_${time}_${n}", t0, "", 7), "Shot_2026-11-18_14-05-33_007");
                check("Name can't leave the folder", Output.MakeName("..\\..\\Windows\\${title}", t0, "a/b:c", 1), "_._Windows_a_b_c");
                check("Reserved name made safe", Output.MakeName("CON", t0, "", 1), "_CON");
                check("Empty name falls back", Output.MakeName("   ", t0, "", 1), "SnapMeasure");
                string od = Path.Combine(dir, "out"); Directory.CreateDirectory(od);
                File.WriteAllText(Path.Combine(od, "shot.png"), "x");
                check("No overwrite", Path.GetFileName(Output.UniqueBase(od, "shot", "png", true)), "shot (2)");
            }

            // ---- window title for file names (like Greenshot) ----
            {
                List<Rectangle> ws = new List<Rectangle> { new Rectangle(0, 0, 500, 400), new Rectangle(0, 0, 1920, 1080) };
                List<string> ts = new List<string> { "SnapMeasure – old", "Autodesk AutoCAD LT 2026 - [QF01012-R00.dwg]" };
                check("Title of captured app", ScreenCapture.TitleFor(new Rectangle(100, 100, 50, 50), ws, ts, "Slack"), "Autodesk AutoCAD LT 2026 - [QF01012-R00.dwg]");
                check("Falls back to active app", ScreenCapture.TitleFor(new Rectangle(3000, 100, 50, 50), ws, ts, "Rhino 8 Commercial - [Parallel]"), "Rhino 8 Commercial - [Parallel]");
                check("Greenshot-style default name",
                      Output.MakeName(Output.DefaultPattern, new DateTime(2026, 11, 18, 11, 34, 9), "Autodesk AutoCAD LT 2026 - [QF01012-R00.dwg]", 0),
                      "2026-11-18 11_34_09-Autodesk AutoCAD LT 2026 - [QF01012-R00.dwg]");
            }

            // ---- extra export formats ----
            using (Bitmap flat = cv.Flatten(Color.White))
            {
                string bx = Path.Combine(dir, "export");
                Output.SaveGif(flat, bx + ".gif");
                flat.Save(bx + ".tif", ImageFormat.Tiff);
                Output.SaveIco(flat, bx + ".ico");
                Output.SavePdf(flat, bx + ".pdf", 90);
                string sizes = "";
                foreach (string e in new string[] { ".gif", ".tif" })
                    using (Image im = Image.FromFile(bx + e)) sizes += e + "=" + im.Width + "x" + im.Height + " ";
                byte[] ico = File.ReadAllBytes(bx + ".ico");
                int entries = ico[4] | ico[5] << 8, last = ico[6 + 16 * (entries - 1)];
                sizes += ".ico=" + entries + " sizes, largest " + (last == 0 ? 256 : last);
                check("GIF / TIFF / ICO export", sizes.Trim(), ".gif=900x600 .tif=900x600 .ico=7 sizes, largest 256");
                using (Bitmap g2 = new Bitmap(bx + ".gif"))
                {
                    Color c = g2.GetPixel(475, 25);   // white background (between grid lines) stays white
                    check("GIF keeps colours (±3)", (c.R >= 252 && c.G >= 252 && c.B >= 252).ToString(), "True");
                }
                string pdf = File.ReadAllText(bx + ".pdf", Encoding.ASCII);
                check("PDF export", (pdf.StartsWith("%PDF-1.4") && pdf.Contains("/MediaBox [0 0 675 450]") && pdf.TrimEnd().EndsWith("%%EOF")).ToString(), "True");
            }

            V11(cv, dir, check);
            V12(cv, dir, check);
            V13(cv, dir, check);

            // ---- adjustable crop ----
            {
                cv.CropRect = new Rectangle(100, 100, 400, 250);
                using (Bitmap flat = cv.Flatten(null))
                {
                    check("Crop export size", flat.Width + "x" + flat.Height, "400x250");
                    flat.Save(Path.Combine(dir, "selftest_crop.png"), ImageFormat.Png);
                }
                cv.ImageOp("rotcw");
                check("Crop follows rotation", cv.CropRect.HasValue ? cv.CropRect.Value.ToString() : "none", new Rectangle(250, 100, 250, 400).ToString());
                cv.Undo();
                cv.ImageOp("border");
                check("Border bakes the crop", cv.Image.Width + "x" + cv.Image.Height + "|" + cv.CropRect.HasValue, "408x258|False");
                cv.Undo();
                check("Undo restores crop", cv.Image.Width + "x" + cv.Image.Height + "|" + (cv.CropRect.HasValue ? cv.CropRect.Value.ToString() : "none"),
                      "900x600|" + new Rectangle(100, 100, 400, 250).ToString());
                cv.CropRect = null;
            }

            // spotlight + grayscale highlight render
            Shape sp = Mk(cv, Tool.Highlight, 90, 90, 510, 360); sp.Mode = (int)HighlightMode.Spotlight; sp.FillOpacity = 55;
            Shape gr = Mk(cv, Tool.Highlight, 590, 140, 860, 460); gr.Mode = (int)HighlightMode.Grayscale;
            using (Bitmap flat = cv.Flatten(null)) flat.Save(Path.Combine(dir, "selftest_spotlight.png"), ImageFormat.Png);
            cv.Shapes.Remove(sp); cv.Shapes.Remove(gr);

            // ---- editor UI snapshot ----
            cv.CurrentTool = Tool.Select;
            cv.SelectShape(rr);
            f.RefreshAll();
            cv.Fit();
            Application.DoEvents();
            using (Bitmap ui = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(ui, new Rectangle(0, 0, f.Width, f.Height));
                ui.Save(Path.Combine(dir, "selftest_ui.png"), ImageFormat.Png);
            }
            f.Hide();
            f.Dispose();

            // ---- 1.4: what the 100th capture looks like, and the menu after a capture ----
            try
            {
                Usage.DemoCount = 100;
                using (Bitmap pic = Canvas.BlankImage(900, 500, Color.White))
                using (EditorForm fn = new EditorForm(pic, "capture 100"))
                {
                    fn.Show();
                    fn.TopMost = true; fn.Activate();
                    fn.DemoNote();
                    string dup = fn.DuplicateMenuItems();
                    check("Top bar menus list each item once", dup == "" ? "ok" : dup, "ok");
                    Application.DoEvents(); Thread.Sleep(400); Application.DoEvents();
                    using (Bitmap sn = new Bitmap(fn.Width, fn.Height))
                    using (Graphics sg = Graphics.FromImage(sn))
                    {
                        fn.DrawToBitmap(sn, new Rectangle(0, 0, fn.Width, fn.Height));       // not the screen: another window may be on top
                        sn.Save(Path.Combine(dir, "selftest_100th_capture.png"), ImageFormat.Png);
                    }
                    fn.Hide();
                }
                Usage.DemoCount = 0;
                Bitmap demo = Canvas.BlankImage(640, 360, Color.White);
                ContextMenuStrip cm = App.ShowCaptureMenu(demo, "demo", null, Point.Empty);
                Application.DoEvents(); Thread.Sleep(400); Application.DoEvents();
                Rectangle mb = cm.Bounds;
                using (Bitmap sn = new Bitmap(mb.Width, mb.Height))
                using (Graphics sg = Graphics.FromImage(sn))
                {
                    sg.CopyFromScreen(mb.Left, mb.Top, 0, 0, mb.Size);
                    sn.Save(Path.Combine(dir, "selftest_capture_menu.png"), ImageFormat.Png);
                }
                int shown = 0; foreach (string mk in App.MenuKeys) if (App.MenuHas(mk)) shown++;
                bool other = (App.MenuHas("paint") || App.MenuHas("print")) && shown > (App.MenuHas("paint") ? 1 : 0) + (App.MenuHas("print") ? 1 : 0);
                check("After-capture menu items", cm.Items.Count.ToString(), (shown + 2 + (other ? 1 : 0)).ToString());
                // 1.4.4: a CAD program gets the focus back only after the menu has closed
                int handed = 0;
                var pending = typeof(App).GetField("captureMenuClosed", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                pending.SetValue(null, (Action)(() => handed++));
                int early = handed;
                cm.Close();                  // closed without a choice: keeps nothing
                for (int i = 0; i < 10; i++) { Thread.Sleep(60); Application.DoEvents(); }
                check("Capture menu: focus handed back once, after closing", early + "|" + handed + "|" + (pending.GetValue(null) == null), "0|1|True");
            }
            catch (Exception ex) { check("1.4 snapshots", ex.Message, "ok"); }
            finally { Usage.DemoCount = 0; }

            // ---- dark mode snapshots: the editor and the settings box, drawn dark whatever Windows is set to ----
            try
            {
                Theme.ForceDark = true; Theme.Init();
                using (Bitmap pic = Canvas.BlankImage(900, 600, Color.White))
                using (EditorForm fd = new EditorForm(pic, "dark mode"))
                {
                    fd.Show();
                    fd.TopMost = true; fd.Activate();
                    fd.CanvasControl.CurrentTool = Tool.Arrow;
                    Application.DoEvents(); Thread.Sleep(400); Application.DoEvents();
                    using (Bitmap uid = new Bitmap(fd.Width, fd.Height))
                    using (Graphics ug = Graphics.FromImage(uid))
                    {
                        ug.CopyFromScreen(fd.Left, fd.Top, 0, 0, fd.Size);        // what is really on the screen (DrawToBitmap ignores some native colours)
                        uid.Save(Path.Combine(dir, "selftest_ui_dark.png"), ImageFormat.Png);
                    }
                    // nothing to style (Select tool): the switched-off Line / Fill / Shadow / Text must still be readable
                    fd.CanvasControl.CurrentTool = Tool.Select;
                    Application.DoEvents(); Thread.Sleep(300); Application.DoEvents();
                    using (Bitmap uid = new Bitmap(fd.Width, fd.Height))
                    using (Graphics ug = Graphics.FromImage(uid))
                    {
                        ug.CopyFromScreen(fd.Left, fd.Top, 0, 0, fd.Size);
                        uid.Save(Path.Combine(dir, "selftest_ui_dark_off.png"), ImageFormat.Png);
                    }
                    fd.Hide();
                }
                System.Windows.Forms.Timer shot = new System.Windows.Forms.Timer();
                shot.Interval = 700;
                shot.Tick += (s2, e2) =>
                {
                    shot.Stop();
                    foreach (Form of in Application.OpenForms)
                        if (of.Text == "SnapMeasure settings")
                        {
                            for (int tab = 0; tab < 6; tab++)
                            {
                                TabControl tcs = null;
                                foreach (Control ctl in of.Controls) if (ctl is TabControl) tcs = (TabControl)ctl;
                                if (tcs == null) break;
                                tcs.SelectedIndex = tab;
                                of.TopMost = true; of.Activate();
                                Application.DoEvents(); Thread.Sleep(300); Application.DoEvents();
                                using (Bitmap sb = new Bitmap(of.Width, of.Height))
                                using (Graphics sgx = Graphics.FromImage(sb))
                                {
                                    sgx.CopyFromScreen(of.Left, of.Top, 0, 0, of.Size);
                                    sb.Save(Path.Combine(dir, "selftest_settings_dark_" + tab + ".png"), ImageFormat.Png);
                                }
                            }
                            of.DialogResult = DialogResult.Cancel;
                            break;
                        }
                };
                shot.Start();
                Dialogs.ShowSettings(null, 0);
                shot.Dispose();
            }
            catch (Exception ex) { log.AppendLine("dark snapshot: " + ex.Message); }
            finally { Theme.ForceDark = false; Theme.Init(); }
            Again(check, c => V142Search(c));
            Again(check, c => V142Fill(c));
            Again(check, c => V143Saving(c, dir));
            Again(check, c => V143Review(c, dir));
            Again(check, c => V143Drawing(c, dir));
            Again(check, c => V143Settings(c, dir));
            Again(check, c => V143Egg(c, dir));
            Again(check, c => V143PrtSc(c));
            Again(check, c => V16Festivals(c, dir));
            Again(check, c => V16HandTest(c));
            Again(check, c => V16Focus(c));
            Again(check, c => V16Drags(c));
            Again(check, c => V143PrtScAbout(c, dir));
            Again(check, c => V143FillCap(c));
            Again(check, c => V143Ini(c));
            Again(check, c => V143Side(c));
            Again(check, c => V143Tools(c, dir));
            Again(check, c => V143Small(c));
            Again(check, c => V144Drawing(c));
            Again(check, c => V150Store(c));
            Again(check, c => V144Files(c, dir));
            Again(check, c => V144Languages(c));
            Again(check, c => V16Stacked(c));
            Again(check, c => V16InLine(c));
            Again(check, c => V16DimAndLeader(c));
            Again(check, c => V161(c, dir));
            Again(check, c => V16ShareAndBar(c));
            Again(check, c => V16Cad(c));
            Again(check, c => V144Fixes(c, dir));
            Again(check, c => V144Switches(c));
            Again(check, c => V144Review(c, dir));
            Again(check, c => V16Adjust(c, dir));
            V144Pictures(dir);
            File.WriteAllText(Path.Combine(dir, "selftest.txt"), log.ToString());
        }
    }
}
#endif
