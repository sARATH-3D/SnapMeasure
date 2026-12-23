using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace SnapMeasure
{
    /// <summary>Drawing-scale presets: 1:N at a known resolution or sheet size, plus scales the user saves.</summary>
    internal static class ScalePresets
    {
        public static readonly int[] Ratios = { 1, 2, 5, 10, 20, 25, 50, 75, 100, 125, 200, 250, 500, 1000, 1250, 2500 };
        public static readonly string[] Sheets = { "A0", "A1", "A2", "A3", "A4" };
        static readonly float[,] SheetMm = { { 841, 1189 }, { 594, 841 }, { 420, 594 }, { 297, 420 }, { 210, 297 } };

        /// <summary>Paper width in mm of a sheet (landscape = long side across).</summary>
        public static float SheetWidthMm(int sheet, bool landscape)
        {
            sheet = Math.Max(0, Math.Min(Sheets.Length - 1, sheet));
            return landscape ? SheetMm[sheet, 1] : SheetMm[sheet, 0];
        }

        static double MmPerUnit(string unit)
        {
            switch (unit)
            {
                case "mm": return 1;
                case "cm": return 10;
                case "m": return 1000;
                case "in": return 25.4;
                case "ft": return 304.8;
                default: return 1;
            }
        }

        /// <summary>Real units per image pixel for a drawing at 1:ratio, when one pixel is paperMmPerPx on paper.</summary>
        public static double Upp(double paperMmPerPx, double ratio, string unit)
        {
            return paperMmPerPx * ratio / MmPerUnit(unit);
        }

        public class Saved { public string Name, Unit; public double Upp; }

        public static List<Saved> Load()
        {
            List<Saved> list = new List<Saved>();
            foreach (string e in Settings.Get("ScalePresets", "").Split(';'))
            {
                string[] p = e.Split('|');
                double v;
                if (p.Length != 3 || p[0].Trim().Length == 0 || Array.IndexOf(ScaleInfo.Units, p[1]) < 0) continue;
                if (!double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out v) || v <= 0 || double.IsInfinity(v)) continue;
                Saved s = new Saved(); s.Name = p[0]; s.Unit = p[1]; s.Upp = v;
                list.Add(s);
            }
            return list;
        }

        public static void Store(List<Saved> list)
        {
            List<string> parts = new List<string>();
            foreach (Saved s in list)
                parts.Add(s.Name.Replace("|", "/").Replace(";", ",") + "|" + s.Unit + "|" + s.Upp.ToString("R", CultureInfo.InvariantCulture));
            Settings.Set("ScalePresets", string.Join(";", parts.ToArray()));
        }
    }

    /// <summary>A short camera-shutter click, made in memory (no sound file needed).</summary>
    internal static class Shutter
    {
        static byte[] wav;

        static byte[] Make()
        {
            const int rate = 22050;
            int n = rate * 16 / 100;                 // 0.16 s
            short[] s = new short[n];
            Random r = new Random(5);
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                // two quick clicks of filtered noise, like a shutter opening and closing
                double env = Math.Exp(-t * 90) + (t > 0.07 ? 0.8 * Math.Exp(-(t - 0.07) * 110) : 0);
                s[i] = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, (r.NextDouble() * 2 - 1) * env * 14000));
            }
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(new char[] { 'R', 'I', 'F', 'F' }); w.Write(36 + n * 2); w.Write(new char[] { 'W', 'A', 'V', 'E' });
                w.Write(new char[] { 'f', 'm', 't', ' ' }); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(new char[] { 'd', 'a', 't', 'a' }); w.Write(n * 2);
                foreach (short v in s) w.Write(v);
                w.Flush();
                return ms.ToArray();
            }
        }

        static System.Media.SoundPlayer player;

        public static void Play()
        {
            try
            {
                // Play() is asynchronous, so the player must live on: keep one and reuse it
                if (player == null)
                {
                    if (wav == null) wav = Make();
                    System.Media.SoundPlayer p = new System.Media.SoundPlayer(new MemoryStream(wav));
                    p.Load();
                    player = p;
                }
                player.Play();
            }
            catch (Exception) { }
        }
    }

    /// <summary>"Check for updates": asks GitHub for the newest release. Only runs when the user clicks it.</summary>
    internal static class UpdateCheck
    {
        public const string ApiUrl = "https://api.github.com/repos/sARATH-3D/SnapMeasure/releases/latest";

        /// <summary>Version from a release tag like "v1.1" or "1.0.2"; null if it isn't one.</summary>
        public static Version ParseTag(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            Match m = Regex.Match(tag.Trim(), @"^[vV]?(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return null;
            int a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), b = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            int c = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
            return new Version(a, b, c);
        }

        /// <summary>The tag_name field of GitHub's latest-release answer.</summary>
        public static string TagFromJson(string json)
        {
            Match m = Regex.Match(json ?? "", "\"tag_name\"\\s*:\\s*\"([^\"]{1,40})\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        public static bool IsNewer(Version latest, Version current)
        {
            if (latest == null) return false;
            Version c = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
            return latest > c;
        }

        /// <summary>Downloads the latest tag (blocking, ~1 s). Throws on network errors.</summary>
        public static string LatestTag()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;    // TLS 1.2
            HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(ApiUrl);
            rq.UserAgent = "SnapMeasure-update-check";
            rq.Accept = "application/vnd.github+json";
            rq.Timeout = 10000;
            rq.ReadWriteTimeout = 10000;
            rq.AllowAutoRedirect = true;
            using (HttpWebResponse rs = (HttpWebResponse)rq.GetResponse())
            using (StreamReader sr = new StreamReader(rs.GetResponseStream()))
            {
                char[] buf = new char[200000];
                int n = sr.ReadBlock(buf, 0, buf.Length);
                return TagFromJson(new string(buf, 0, n));
            }
        }

        /// <summary>Runs the check in the background and reports back on the UI thread.</summary>
        public static void Start(Control owner, Action<string> report)
        {
            Version cur = typeof(UpdateCheck).Assembly.GetName().Version;
            Thread t = new Thread(() =>
            {
                string msg;
                bool newer = false;
                try
                {
                    string tag = LatestTag();
                    Version v = ParseTag(tag);
                    if (v == null) msg = Lang.T("Couldn't read the latest version from GitHub.");
                    else if (IsNewer(v, cur)) { msg = string.Format(Lang.T("SnapMeasure {0} is available."), tag.TrimStart('v', 'V')); newer = true; }
                    else msg = string.Format(Lang.T("You have the latest version ({0})."), AppInfo.Version);
                }
                catch (Exception ex) { msg = Lang.T("Couldn't reach GitHub:") + " " + ex.Message; }
                try
                {
                    if (!owner.IsDisposed)
                        owner.BeginInvoke((Action)(() =>
                        {
                            if (owner.IsDisposed) return;       // the window closed while GitHub was answering
                            report(msg);
                            if (newer && MessageBox.Show(owner, msg + "\n\n" + Lang.T("Open the download page?"), AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                                AppInfo.OpenUrl(AppInfo.ReleasesUrl);
                        }));
                }
                catch (InvalidOperationException) { }
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    /// <summary>Scrolling capture: scrolls the window under a region and stitches the frames into one tall picture.</summary>
    internal static class ScrollCapture
    {
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        const uint MOUSEEVENTF_WHEEL = 0x0800;

        /// <summary>Makes the window under the point the active one: many apps ignore the wheel otherwise.</summary>
        static void Activate(Point at)
        {
            try
            {
                POINT p = new POINT { X = at.X, Y = at.Y };
                IntPtr h = WindowFromPoint(p);
                if (h == IntPtr.Zero) return;
                IntPtr root = GetAncestor(h, 2);    // GA_ROOT
                SetForegroundWindow(root != IntPtr.Zero ? root : h);
            }
            catch (Exception) { }
        }
        public const int MaxHeight = 30000;
        /// <summary>All the screens kept for joining; the join and the finished picture need room on top.</summary>
        const long MaxFrameBytes = 1L << 30;
        /// <summary>Steps in a row without movement before the page counts as finished (each retry waits longer; about 5 s at the real end).</summary>
        const int MaxStill = 4;


        /// <summary>
        /// A brightness profile per pixel row (average of 48 strips across the row). Comparing profiles instead
        /// of exact pixels copes with apps that scroll by fractions of a pixel and redraw text slightly differently.
        /// </summary>
        public static float[][] RowHashes(Bitmap b)
        {
            int w = b.Width, h = b.Height;
            float[][] rows = new float[h][];
            int Bins = Math.Max(16, Math.Min(512, w / 4));     // one strip per ~4 px, so different digits still differ
            BitmapData d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int[] row = new int[w];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(IntPtr.Add(d.Scan0, y * d.Stride), row, 0, w);
                    float[] p = new float[Bins];
                    int[] n = new int[Bins];
                    for (int x = 0; x < w; x++)
                    {
                        int c = row[x], bin = x * Bins / w;
                        p[bin] += ((c >> 16) & 255) * 0.299f + ((c >> 8) & 255) * 0.587f + (c & 255) * 0.114f;
                        n[bin]++;
                    }
                    for (int i = 0; i < Bins; i++) if (n[i] > 0) p[i] /= n[i];
                    rows[y] = HighPass(p);
                }
            }
            finally { b.UnlockBits(d); }
            return rows;
        }

        /// <summary>
        /// Each strip minus the average of its neighbours (about ±8 strips). Keeps text and edges, drops slow shading:
        /// see-through windows (Notepad's Mica, say) tint their background by the wallpaper and by focus, the tint
        /// stays on the screen while the content scrolls, and it changes from one frame to the next.
        /// </summary>
        static float[] HighPass(float[] p)
        {
            int n = p.Length, k = 8;
            float[] sum = new float[n + 1];
            for (int i = 0; i < n; i++) sum[i + 1] = sum[i] + p[i];
            float[] r = new float[n];
            for (int i = 0; i < n; i++)
            {
                int a = Math.Max(0, i - k), b = Math.Min(n, i + k + 1);
                r[i] = p[i] - (sum[b] - sum[a]) / (b - a);
            }
            return r;
        }

        static float RowDiff(float[] a, float[] b)
        {
            float s = 0;
            for (int i = 0; i < a.Length; i++) s += Math.Abs(a[i] - b[i]);
            return s / a.Length;
        }

        /// <summary>
        /// Like RowDiff, but only over the strips listed in 'use' (null = all), and blind to the whole row being a
        /// little brighter or darker: see-through windows (Notepad's Mica, say) tint their background by the
        /// wallpaper and by focus, and that tint stays on the screen while the content scrolls.
        /// </summary>
        static float RowDiff(float[] a, float[] b, int[] use)
        {
            int n = use != null ? use.Length : a.Length;
            float m = 0;
            if (use != null) foreach (int i in use) m += a[i] - b[i];
            else for (int i = 0; i < a.Length; i++) m += a[i] - b[i];
            m /= n;
            float s = 0;
            if (use != null) foreach (int i in use) s += Math.Abs(a[i] - b[i] - m);
            else for (int i = 0; i < a.Length; i++) s += Math.Abs(a[i] - b[i] - m);
            return s / n;
        }

        /// <summary>
        /// The strips that have something in them in either frame. A strip that is one flat colour from top to bottom
        /// (a margin, a see-through window edge showing the wallpaper) says nothing about scrolling, yet its colour may
        /// change between frames (Windows tints see-through edges by focus), which would spoil the match. Null = use all.
        /// </summary>
        static int[] ContentStrips(float[][] prev, float[][] cur)
        {
            int h = Math.Min(prev.Length, cur.Length);
            if (h < 4) return null;
            int bins = prev[0].Length;
            List<int> use = new List<int>();
            for (int i = 0; i < bins; i++)
            {
                if (Spread(prev, i, h) > 2f || Spread(cur, i, h) > 2f) use.Add(i);
            }
            return use.Count >= Math.Max(4, bins / 20) ? use.ToArray() : null;
        }

        /// <summary>Range of one strip's brightness down the frame, ignoring the most extreme 1 % at each end.</summary>
        static float Spread(float[][] rows, int bin, int h)
        {
            float[] v = new float[h];
            for (int y = 0; y < h; y++) v[y] = rows[y][bin];
            Array.Sort(v);
            int cut = h / 100;
            return v[h - 1 - cut] - v[cut];
        }

        /// <summary>
        /// How far the content moved up between two frames of the same size. header/footer = rows that stayed
        /// put (sticky bars). Returns 0 if nothing moved, -1 if the frames don't line up.
        /// </summary>
        /// <summary>A row that stayed put: nearly all of it unchanged. A sticky bar may still show something that changes
        /// (the pointer position, a page number), so up to ~8 % of the row may differ.</summary>
        static bool RowStill(float[] a, float[] b)
        {
            int off = 0, lim = Math.Max(1, a.Length / 12);
            for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 2f && ++off > lim) return false;
            return true;
        }

        public static int FindShift(float[][] prev, float[][] cur, out int header, out int footer)
        {
            int h = Math.Min(prev.Length, cur.Length);
            // fixed bars at the top and bottom (at most a third of the height each)
            header = 0;
            while (header < h / 3 && RowStill(prev[header], cur[header])) header++;
            footer = 0;
            while (footer < h / 3 && RowStill(prev[h - 1 - footer], cur[h - 1 - footer])) footer++;
            if (header + footer >= h - 2) return 0;
            // strips (columns) that carry content decide the match, not plain margins
            int[] use = ContentStrips(prev, cur);
            int best = -1;
            double bestErr = double.MaxValue;
            for (int d = 1; d < h - header - footer; d++)
            {
                int n = h - footer - d - header;
                if (n < 12) break;
                if (d % 32 == 0)
                {
                    if (StopSearch || (GetAsyncKeyState(0x1B) & 0x8000) != 0) return -1;      // Esc or Stop: this search can take a second or two on a tall area
                    Application.DoEvents();     // and the Stop bar must keep answering meanwhile (else Windows says "not responding" after 5 s)
                }
                double err = 0;
                int cnt = 0;
                int step = n > 400 ? 2 : 1;
                for (int i = header; i < h - footer - d; i += step) { err += RowDiff(cur[i], prev[i + d], use); cnt++; }
                err /= Math.Max(1, cnt);
                if (err < bestErr) { bestErr = err; best = d; }
            }
            // also check that the match is clearly better than no movement at all
            double still = 0;
            int c2 = 0;
            for (int i = header; i < h - footer; i += 2) { still += RowDiff(cur[i], prev[i], use); c2++; }
            still /= Math.Max(1, c2);
            if (still < 0.2) return 0;                                // nothing moved (end of the page)
            // a near-perfect match is always good; otherwise it must clearly beat "nothing moved"
            return bestErr < 0.8 || (bestErr < 3.0 && bestErr < still * 0.6) ? best : -1;
        }

        /// <summary>Stitches frames (all the same size). Used by the capture and by the self-test.</summary>
        public static Bitmap Stitch(List<Bitmap> frames)
        {
            List<float[][]> hashes = frames.ConvertAll(RowHashes);
            List<int[]> steps = new List<int[]>();      // shift, fixed top bar, fixed bottom bar
            for (int i = 1; i < frames.Count; i++)
            {
                int hd, ft;
                int d = FindShift(hashes[i - 1], hashes[i], out hd, out ft);
                if (d <= 0) break;
                steps.Add(new int[] { d, hd, ft });
            }
            return Stitch(frames, steps);
        }

        /// <summary>The capture has compared each screen with the one before already: it hands the results over.</summary>
        static Bitmap Stitch(List<Bitmap> frames, List<int[]> steps)
        {
            if (frames.Count == 0) return null;
            int w = frames[0].Width, h = frames[0].Height;
            // the shifts first; the fixed bars are what stayed put in every step (content that only looks still for
            // one step – a long vertical line, say – moves in another one)
            List<int> shifts = new List<int>();
            int header = h, footer = h;
            foreach (int[] s in steps)
            {
                shifts.Add(s[0]);
                header = Math.Min(header, s[1]); footer = Math.Min(footer, s[2]);
            }
            // pieces: (frame index, first row, row count)
            List<int[]> pieces = new List<int[]>();
            int total = 0, lastEnd = -1, lastFrame = 0;     // output so far ends at row 'lastEnd' of frame 'lastFrame'
            for (int i = 1; i <= shifts.Count; i++)
            {
                int d = shifts[i - 1], ft = footer;
                if (lastEnd < 0)
                {
                    lastEnd = h - ft;                         // the first frame, without any fixed bottom bar
                    pieces.Add(new int[] { 0, 0, lastEnd });
                    total = lastEnd;
                }
                int from = lastEnd - d, to = h - ft;           // the same place in the new frame, then the new rows
                if (from < header) from = header;              // never the fixed top bar again
                if (to <= from) { lastEnd = Math.Max(0, lastEnd - d); lastFrame = i; continue; }
                if (total + (to - from) > MaxHeight) break;
                pieces.Add(new int[] { i, from, to - from });
                total += to - from;
                lastEnd = to; lastFrame = i;
            }
            if (pieces.Count == 0) return Effects.To32(frames[0]);
            if (lastEnd < h) { pieces.Add(new int[] { lastFrame, lastEnd, h - lastEnd }); total += h - lastEnd; }    // fixed bottom bar, once
            Bitmap result = new Bitmap(w, total, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(result))
            {
                int y = 0;
                foreach (int[] p in pieces)
                {
                    g.DrawImage(frames[p[0]], new Rectangle(0, y, w, p[2]), new Rectangle(0, p[1], w, p[2]), GraphicsUnit.Pixel);
                    y += p[2];
                }
            }
            return result;
        }

        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);

        /// <summary>The small "Stop" bar shown while scrolling. It never takes the focus (the wheel must keep going to
        /// the app) and is left out of screen grabs, so it may sit over the area.</summary>
        sealed class StopBar : Form
        {
            public bool Stopped;
            readonly Label l;
            const string RunText = "Scrolling…  move the mouse to pause, Esc or Stop to finish";
            const string PausedText = "Paused – Stop to finish, or point back at the page to go on";
            public void Paused(bool on) { l.Text = Lang.T(on ? PausedText : RunText); l.Refresh(); }
            public StopBar(Rectangle r)
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false; TopMost = true;
                StartPosition = FormStartPosition.Manual;
                BackColor = Color.FromArgb(32, 32, 32);
                float k = Native.ScaleAt(r.Location);         // the scaling of the monitor the area is on
                AutoScaleMode = AutoScaleMode.None;
                Font = Native.UiFont("Segoe UI", 10f, k);
                string run = Lang.T(RunText), paused = Lang.T(PausedText);
                l = new Label { Text = paused, ForeColor = Color.White, AutoSize = true, Location = new Point((int)(12 * k), (int)(10 * k)) };
                Button b = new Button { Text = Lang.T("■  Stop"), FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(200, 40, 40), AutoSize = true };
                b.FlatAppearance.BorderSize = 0;
                b.Click += (s, e) => { Stopped = true; StopSearch = true; };
                Controls.Add(l); Controls.Add(b);
                int lw = Math.Max(TextRenderer.MeasureText(run, Font).Width, TextRenderer.MeasureText(paused, Font).Width);
                b.Location = new Point(l.Left + lw + (int)(12 * k), (int)(5 * k));
                ClientSize = new Size(b.Right + (int)(6 * k), (int)(36 * k));
                l.Text = run;       // sized for the longer text, so the bar never changes size
                // under the area if there is room, else above it, else inside its bottom edge
                Rectangle wa = Screen.FromRectangle(r).WorkingArea;
                int x = Math.Max(wa.Left, Math.Min(wa.Right - Width, r.X + (r.Width - Width) / 2));
                int y = r.Bottom + 8 + Height <= wa.Bottom ? r.Bottom + 8 : r.Top - 8 - Height >= wa.Top ? r.Top - 8 - Height : r.Bottom - Height - 8;
                Location = new Point(x, y);
            }
            protected override void Dispose(bool disposing)
            {
                Font f = disposing ? Font : null;
                base.Dispose(disposing);
                if (f != null) f.Dispose();
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008;    // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST
                    return cp;
                }
            }
            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                try { SetWindowDisplayAffinity(Handle, 0x11); } catch (Exception) { }    // WDA_EXCLUDEFROMCAPTURE (Windows 10 2004+)
            }
        }

        /// <summary>Waits while keeping the Stop bar clickable; true = the user asked to stop.</summary>
        static bool Wait(int ms, StopBar bar)
        {
            int end = Environment.TickCount + ms;
            do
            {
                if ((GetAsyncKeyState(0x1B) & 0x8000) != 0) return true;       // Esc
                Application.DoEvents();
                if (bar.Stopped) return true;
                Thread.Sleep(10);
            } while (unchecked(Environment.TickCount - end) < 0);
            return false;
        }

        static bool busy;
        /// <summary>Set by the Stop button: the frame search (which can take a second or two) ends at once.</summary>
        internal static volatile bool StopSearch;

        /// <summary>Scrolls the window under 'r' with the mouse wheel and stitches. Esc or the Stop button stops early.</summary>
        public static Bitmap Capture(Rectangle r)
        {
            if (busy) return null;
            busy = true; StopSearch = false;
            List<Bitmap> frames = new List<Bitmap>();
            Point oldCursor = Cursor.Position;
            StopBar bar = new StopBar(r);
            try
            {
                SetCursorPos(r.X + r.Width / 2, r.Y + r.Height / 2);
                Activate(new Point(r.X + r.Width / 2, r.Y + r.Height / 2));
                bar.Show();
                if (Wait(350, bar)) return null;         // let the area picker fade away first
                frames.Add(ScreenCapture.Grab(r));
                float[][] prevHash = RowHashes(frames[0]);
                int height = r.Height, still = 0;
                List<int[]> steps = new List<int[]>();
                Point home = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                for (int step = 0; step < 200 && height < MaxHeight; step++)
                {
                    // the user took the mouse away (on the way to the Stop button, say): pause and leave the pointer alone.
                    // Stop or Esc finishes; putting the pointer back on the area carries on scrolling.
                    Point now = Cursor.Position;
                    if (step > 0 && (Math.Abs(now.X - home.X) > 40 || Math.Abs(now.Y - home.Y) > 40))
                    {
                        bar.Paused(true);
                        bool stop = false;
                        while (!(stop = Wait(100, bar)))
                        {
                            Point q = Cursor.Position;
                            if (r.Contains(q) && !bar.Bounds.Contains(q)) break;
                        }
                        if (stop) break;
                        bar.Paused(false);
                        home = Cursor.Position;          // carry on from where the pointer came back
                        if (Wait(250, bar)) break;
                    }
                    // newer apps only route the wheel to what's under a mouse that has moved, so nudge it first;
                    // after a step that did not move, nudge further and give the app longer: some (Notepad, say)
                    // now and then skip a wheel step or are slow to redraw, which is not the end of the page
                    int nudge = still == 0 ? 6 : 12 * still;            // physical pixels: 6 is 2–3 units even at 200 %
                    SetCursorPos(home.X + (step % 2 == 0 ? nudge : -nudge), home.Y + 1);
                    if (Wait(still == 0 ? 30 : 120, bar)) break;
                    SetCursorPos(home.X, home.Y);
                    if (Wait(still == 0 ? 30 : 120, bar)) break;
                    mouse_event(MOUSEEVENTF_WHEEL, 0, 0, -120 * 3, UIntPtr.Zero);
                    if (Wait(600 + 400 * still, bar)) break;           // smooth scrolling has to come to rest
                    Bitmap f = ScreenCapture.Grab(r);
                    float[][] hsh = RowHashes(f);
                    int hd, ft;
                    int d = FindShift(prevHash, hsh, out hd, out ft);
                    if (d == 0) { f.Dispose(); if (++still >= MaxStill) break; continue; }    // bottom reached
                    if (d < 0) { f.Dispose(); break; }                                    // can't line up: stop here
                    still = 0;
                    frames.Add(f);
                    steps.Add(new int[] { d, hd, ft });
                    prevHash = hsh;
                    height += d;
                    if ((frames.Count + 1L) * r.Width * r.Height * 3 > MaxFrameBytes)
                    {
                        if (App.Notify != null) App.Notify("Scrolling capture stopped here to save memory.");
                        break;
                    }
                }
                return Stitch(frames, steps);
            }
            finally
            {
                foreach (Bitmap b in frames) b.Dispose();
                bool stopped = bar.Stopped;
                bar.Close(); bar.Dispose();
                if (!stopped) SetCursorPos(oldCursor.X, oldCursor.Y);
                busy = false;
            }
        }
    }

    /// <summary>The card behind three clicks on the logo in About: sARATH and YOU move together while the distance
    /// between them counts down, then a cup of coffee and the Ko-fi link appear. It covers the shortcut list;
    /// a click or Esc closes it.</summary>
    internal class CoffeeCard : Form
    {
        const int MoveMs = 1800, SteamMs = 5000;      // the steam stops after a while: no endless movement
        readonly float k;                             // the layout below is for a 512 x 220 card
        readonly Font me, you, number, ask, small;
        readonly LinkLabel link;
        readonly string youText = Lang.T("YOU"), question = Lang.T("Close enough for a coffee?");
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15 };
        readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();
        float drawn, steam;
        internal Action Open = () => AppInfo.OpenUrl(AppInfo.SupportUrl);     // the self-test counts instead

        /// <summary>How far the two have come together, 0 to 1.</summary>
        internal float Drawn
        {
            get { return drawn; }
            set { drawn = value; link.Visible = value >= 1f; Invalidate(); }
        }

        /// <summary>'area' is where the card goes, in screen pixels.</summary>
        public CoffeeCard(Rectangle area)
        {
            k = area.Width / 512f;
            me = Native.UiFont("Segoe UI", 22.5f, k, FontStyle.Bold);
            you = Native.UiFont("Segoe UI", 33f, k, FontStyle.Bold);
            number = Native.UiFont("Segoe UI", 12f, k);
            ask = Native.UiFont("Segoe UI", 12.75f, k);
            small = Native.UiFont("Segoe UI", 8.25f, k);
            Text = question;
            AccessibleDescription = AppInfo.Author + ", " + youText + ". " + Lang.T("Rev") + " " + AppInfo.Version;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            DoubleBuffered = true;
            Bounds = new Rectangle(area.X, area.Y, area.Width, (int)Math.Round(220 * k));      // its own height: the list under it may be shorter
            BackColor = Theme.MapBack(Color.White);

            link = new LinkLabel { Text = Lang.T("Yes, on Ko-fi"), Font = Native.UiFont("Segoe UI", 10f, k), AutoSize = false, Visible = false };
            link.TextAlign = ContentAlignment.MiddleCenter;
            link.LinkColor = link.ActiveLinkColor = link.VisitedLinkColor = Theme.Link;
            // only a Yes: there is no "No" to click (Esc, a right click or clicking elsewhere closes the card)
            Size ls = TextRenderer.MeasureText(link.Text, link.Font);
            link.SetBounds((Width - ls.Width - (int)(8 * k)) / 2, (int)(148 * k), ls.Width + (int)(8 * k), (int)(20 * k));
            link.LinkClicked += (s, e) => { Open(); Close(); };
            Controls.Add(link);

            timer.Tick += (s, e) =>
            {
                long ms = clock.ElapsedMilliseconds;
                if (drawn < 1f) Drawn = Math.Min(1f, ms / (float)MoveMs);
                else { steam = -(ms % 1200) / 1200f; Invalidate(); }
                if (ms >= MoveMs + SteamMs) timer.Stop();
            };
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); clock.Start(); timer.Start(); }

        /// <summary>The dimension line's two ends, in card pixels: always the same distance either side of the middle.</summary>
        internal void LineEnds(float p, out float left, out float right)
        {
            float ease = 1f - (float)Math.Pow(1 - p, 3);
            float widest = Math.Max(WidthOf(AppInfo.Author, me), WidthOf(youText, you));
            float from = Math.Max(130 * k, ClientSize.Width - 2 * (widest + 24 * k)), to = 112 * k;
            float gap = from + (to - from) * ease;
            left = ClientSize.Width / 2f - gap / 2 + 12 * k;
            right = ClientSize.Width / 2f + gap / 2 - 12 * k;
        }

        static int WidthOf(string t, Font f) { return TextRenderer.MeasureText(t, f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width; }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            float p = drawn, mid = ClientSize.Width / 2f, left, right;
            LineEnds(p, out left, out right);
            Color ink = Theme.MapFore(Color.FromArgb(28, 28, 30)), soft = Theme.MapFore(Color.FromArgb(110, 110, 115));
            Color edge = Theme.Dark ? Color.FromArgb(110, 110, 115) : Color.FromArgb(150, 150, 155);
            const TextFormatFlags One = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
            Func<float, float, Rectangle> row = (y, h) => new Rectangle(0, (int)(y * k), ClientSize.Width, (int)(h * k));

            // the names, each just outside its end of the line
            int end = (int)Math.Round(left - 12 * k), start = (int)Math.Round(right + 12 * k);
            TextRenderer.DrawText(g, AppInfo.Author, me, new Rectangle(0, (int)(50 * k), end, (int)(60 * k)), ink, One | TextFormatFlags.Right);
            TextRenderer.DrawText(g, youText, you, new Rectangle(start, (int)(50 * k), ClientSize.Width - start, (int)(60 * k)), Theme.Link, One);

            // the line runs between the names, and drops below the cup once they have arrived
            float drop = Math.Max(0f, Math.Min(1f, (p - 0.6f) / 0.4f));
            float y0 = (80 + 26 * drop * drop * (3 - 2 * drop)) * k, t = 8 * k;       // slides down smoothly over the last part of the move
            using (Pen pen = new Pen(Theme.Link, Math.Max(1f, k)))
            {
                g.DrawLine(pen, left, y0, right, y0);
                g.DrawLine(pen, left, y0 - t, left, y0 + t);
                g.DrawLine(pen, right, y0 - t, right, y0 + t);
            }

            if (p < 1f)
            {
                int km = (int)Math.Round(8000 * Math.Pow(1 - p, 3));      // an invented distance, counting down
                TextRenderer.DrawText(g, string.Format(Lang.T("{0} km"), km.ToString("N0", CultureInfo.CurrentCulture)), number, row(48, 24), Theme.Link,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            else
            {
                DrawCup(g, mid, ink, soft);
                TextRenderer.DrawText(g, question, ask, row(112, 28), ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            TextRenderer.DrawText(g, Lang.T("Rev") + " " + AppInfo.Version, small, row(184, 18), soft,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            using (Pen pen = new Pen(edge, Math.Max(1f, k)))
            {
                g.DrawRectangle(pen, 14 * k, 14 * k, ClientSize.Width - 28 * k, ClientSize.Height - 28 * k);
                g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            }
        }

        /// <summary>A mug with its handle, centred as a whole on 'mid', and three wisps of steam over it.</summary>
        void DrawCup(Graphics g, float mid, Color ink, Color soft)
        {
            System.Drawing.Drawing2D.GraphicsState state = g.Save();
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TranslateTransform(mid - 16.5f * k, -24 * k);
            g.ScaleTransform(k, k);                       // from here in card units, x = 0 at the mug's left side
            using (Pen pen = new Pen(ink, 2f))
            using (System.Drawing.Drawing2D.GraphicsPath body = new System.Drawing.Drawing2D.GraphicsPath())
            {
                pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                body.AddLine(0, 97, 26, 97);
                body.AddArc(8, 102, 18, 18, 0, 90);
                body.AddArc(0, 102, 18, 18, 90, 90);
                body.CloseFigure();
                g.DrawPath(pen, body);
                g.DrawArc(pen, 20, 100, 13, 12, -90, 180);
            }
            using (Pen pen = new Pen(soft, 1.5f))
            {
                pen.StartCap = pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.DashPattern = new float[] { 4, 3 };
                pen.DashOffset = steam * 7;
                for (int i = 0; i < 3; i++)
                {
                    float sx = 6 + i * 7;
                    g.DrawBezier(pen, sx, 92, sx - 4, 87, sx + 4, 85, sx, 79);
                }
            }
            g.Restore(state);
        }

        // a left click on the card does nothing (the animation keeps going); right or middle click, No, Esc, or clicking elsewhere closes it
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button != MouseButtons.Left) Close(); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (!IsDisposed && !Disposing) Close(); }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); me.Dispose(); you.Dispose(); number.Dispose(); ask.Dispose(); small.Dispose(); link.Font.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
