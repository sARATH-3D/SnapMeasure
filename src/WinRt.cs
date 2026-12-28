using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace SnapMeasure
{
    /// <summary>
    /// Small bridge to the parts of Windows 10/11 that SnapMeasure uses without installing anything:
    /// the PDF renderer (Windows.Data.Pdf) and text recognition (Windows.Media.Ocr).
    /// Every call runs on its own background thread and waits for the result.
    /// </summary>
    internal static class WinRt
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        /// <summary>True while Esc is held (the whole desktop's key state). A field so the self-test can stand in for the key.</summary>
        internal static Func<bool> StopKey = () => (GetAsyncKeyState(0x1B) & 0x8000) != 0;

        /// <summary>Windows is closing the app and the drawings are kept: nothing waits for an answer any more.</summary>
        internal static bool Ending;

        static int waiting;
        /// <summary>True while the window thread waits for Windows (PDF, text): hotkeys, the tray menu and Exit are left alone meanwhile.</summary>
        public static bool IsWaiting { get { return waiting > 0; } }

        public static R Wait<R>(IAsyncOperation<R> op)
        {
            using (ManualResetEvent ev = new ManualResetEvent(false))
            {
                op.Completed = (i, s) => { try { ev.Set(); } catch (ObjectDisposedException) { } };
                if (!ev.WaitOne(60000)) throw new TimeoutException(Lang.T("Windows did not answer in time."));
            }
            if (op.Status != AsyncStatus.Completed)
                throw new IOException(op.ErrorCode != null ? op.ErrorCode.Message : Lang.T("The Windows component reported:") + " " + op.Status);
            return op.GetResults();
        }

        public static void Wait(IAsyncAction op)
        {
            using (ManualResetEvent ev = new ManualResetEvent(false))
            {
                op.Completed = (i, s) => { try { ev.Set(); } catch (ObjectDisposedException) { } };
                if (!ev.WaitOne(60000)) throw new TimeoutException(Lang.T("Windows did not answer in time."));
            }
            if (op.Status != AsyncStatus.Completed)
                throw new IOException(op.ErrorCode != null ? op.ErrorCode.Message : Lang.T("The Windows component reported:") + " " + op.Status);
        }

        /// <summary>Runs f on a background (MTA) thread and returns its result; exceptions are passed on.</summary>
        public static T Run<T>(Func<T> f)
        {
            // thread-pool threads are MTA, which is what the Windows components want
            System.Threading.Tasks.Task<T> task = System.Threading.Tasks.Task.Factory.StartNew(f, CancellationToken.None,
                System.Threading.Tasks.TaskCreationOptions.LongRunning, System.Threading.Tasks.TaskScheduler.Default);
            System.Windows.Forms.Cursor old = System.Windows.Forms.Cursor.Current;
            System.Windows.Forms.Cursor.Current = System.Windows.Forms.Cursors.WaitCursor;
            // On the window thread keep handling messages while waiting, or Windows marks the app "not responding" after 5 s (a Store "hang").
            // The forms are disabled meanwhile so a click cannot start a second action.
            // MessageLoop: also with only the tray icon (text capture), when no form is open
            bool ui = System.Windows.Forms.Application.MessageLoop || System.Windows.Forms.Application.OpenForms.Count > 0 && !System.Windows.Forms.Application.OpenForms[0].InvokeRequired;
            List<System.Windows.Forms.Form> off = new List<System.Windows.Forms.Form>();
            System.Windows.Forms.Form active = null;
            System.Windows.Forms.Control focus = null;
            bool counted = false;
            try
            {
                // a quick call (most are) is simply waited for: greying the forms for a few ms would only flicker
                if (ui && !task.Wait(150))
                {
                    active = System.Windows.Forms.Form.ActiveForm;
                    focus = active;
                    while (focus is System.Windows.Forms.ContainerControl && ((System.Windows.Forms.ContainerControl)focus).ActiveControl != null)
                        focus = ((System.Windows.Forms.ContainerControl)focus).ActiveControl;     // the control that has the keyboard
                    waiting++; counted = true;
                    foreach (System.Windows.Forms.Form fm in System.Windows.Forms.Application.OpenForms)
                        if (fm.Enabled) { fm.Enabled = false; off.Add(fm); }
                    int since = Environment.TickCount;
                    bool told = false;
                    while (!task.Wait(40))
                    {
                        System.Windows.Forms.Application.DoEvents();
                        if (Ending) Environment.Exit(0);      // the call cannot be cancelled, and Windows records a hang after 30 s
                        int waited = unchecked(Environment.TickCount - since);
                        if (!told && waited > 5000) { told = true; if (App.Notify != null) App.Notify("Waiting for Windows… press Esc to stop waiting."); }
                        if (waited > 1000 && StopKey())       // Esc: the windows come back (a stuck Windows call cannot be cancelled; its answer is dropped)
                        {
                            task.ContinueWith(t => { Exception ignored = t.Exception; });
                            throw new TimeoutException(Lang.T("Stopped waiting for Windows."));
                        }
                    }
                }
                else task.Wait();
            }
            catch (AggregateException ae) { throw ae.InnerException ?? ae; }
            finally
            {
                if (counted) waiting--;
                foreach (System.Windows.Forms.Form fm in off) { try { fm.Enabled = true; } catch (Exception) { } }
                if (active != null && !active.IsDisposed) { try { active.Activate(); } catch (Exception) { } }
                if (focus != null && !focus.IsDisposed && focus != active) { try { focus.Focus(); } catch (Exception) { } }      // enabling a form does not give the keyboard back
                System.Windows.Forms.Cursor.Current = old;
            }
            return task.Result;
        }

        public static byte[] ReadAll(IRandomAccessStream ms)
        {
            ulong n = ms.Size;
            if (n > 400UL * 1024 * 1024) throw new InvalidDataException(Lang.T("The rendered page is too large."));
            using (IInputStream input = ms.GetInputStreamAt(0))
            using (DataReader dr = new DataReader(input))
            {
                Wait(dr.LoadAsync((uint)n));
                byte[] bytes = new byte[n];
                dr.ReadBytes(bytes);
                return bytes;
            }
        }

        /// <summary>A Windows memory stream holding 'data'. The caller disposes it.</summary>
        public static InMemoryRandomAccessStream FromBytes(byte[] data)
        {
            InMemoryRandomAccessStream ms = new InMemoryRandomAccessStream();
            try
            {
                using (DataWriter dw = new DataWriter(ms))
                {
                    dw.WriteBytes(data);
                    Wait(dw.StoreAsync());
                    dw.DetachStream();          // so disposing the writer leaves the stream open
                }
                ms.Seek(0);
                return ms;
            }
            catch { ms.Dispose(); throw; }
        }
    }

    /// <summary>Opens pages of a PDF as pictures, using the PDF renderer built into Windows.</summary>
    internal static class PdfImport
    {
        public class Info
        {
            public int Pages;
            public double WidthDip, HeightDip;   // size of the first page in Windows units (1/96 inch)
        }

        public static Info Read(string path)
        {
            return WinRt.Run(() =>
            {
                Windows.Data.Pdf.PdfDocument d = Open(path);
                Info i = new Info();
                i.Pages = (int)d.PageCount;
                if (i.Pages > 0)
                {
                    using (Windows.Data.Pdf.PdfPage p = d.GetPage(0))
                    { i.WidthDip = p.Size.Width; i.HeightDip = p.Size.Height; }
                }
                return i;
            });
        }

        static string longPdf, longCopy;       // the last long-path PDF and its short-named copy (one copy, reused for every page)
        static DateTime longStamp;
        static readonly List<string> allCopies = new List<string>();      // every copy made: one still open in Windows can only be deleted later

        /// <summary>Deletes the copies it can (all of them at exit; those still open are tried again at the next one).</summary>
        static void DeleteCopies(bool keepCurrent)
        {
            allCopies.RemoveAll(c =>
            {
                if (keepCurrent && c == longCopy) return false;
                try { File.Delete(c); return true; } catch (Exception) { return !File.Exists(c); }
            });
        }

        /// <summary>Copies a crashed or killed run left behind (they hold someone's drawing): the ones made more than a day ago go
        /// (the made-on date: File.Copy keeps the drawing's own last-write time, which says nothing about when the copy was made).</summary>
        internal static void DeleteOldCopies()
        {
            try
            {
                foreach (string f in Directory.GetFiles(Path.GetTempPath(), "SnapMeasure-pdf-*.pdf"))
                    try { if (File.GetCreationTimeUtc(f) < DateTime.UtcNow.AddDays(-1) && !allCopies.Contains(f)) File.Delete(f); } catch (Exception) { }
            }
            catch (Exception) { }
        }

        /// <summary>Windows' file API refuses paths of 260+ characters: a copy under a short name in the temp folder is opened instead.</summary>
        static string ShortCopy(string path)
        {
            lock (typeof(PdfImport))
            {
                string src = Output.LongPath(path);
                DateTime stamp = File.GetLastWriteTimeUtc(src);
                if (longPdf == path && longStamp == stamp && longCopy != null && File.Exists(longCopy)) return longCopy;
                if (allCopies.Count == 0 && longCopy == null)
                {
                    AppDomain.CurrentDomain.ProcessExit += (s, e) => DeleteCopies(false);
                    DeleteOldCopies();
                }
                string copy = Path.Combine(Path.GetTempPath(), "SnapMeasure-pdf-" + Guid.NewGuid().ToString("N") + ".pdf");
                File.Copy(src, copy, true);
                allCopies.Add(copy);
                longPdf = path; longStamp = stamp; longCopy = copy;
                DeleteCopies(true);        // the older ones, now that a new one is in use
                return copy;
            }
        }

        static Windows.Data.Pdf.PdfDocument Open(string path)
        {
            try
            {
                Windows.Storage.StorageFile f = WinRt.Wait(Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path.Length >= 240 ? ShortCopy(path) : path)));
                return WinRt.Wait(Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(f));
            }
            catch (FileNotFoundException) { throw; }
            catch (Exception ex) { throw new InvalidDataException(Lang.T("Windows could not open this PDF (it may be password-protected or damaged).") + "\n" + ex.Message); }
        }

        /// <summary>Largest resolution that keeps the page inside SnapMeasure's picture size limits.</summary>
        public static double SafeDpi(double wDip, double hDip, double dpi)
        {
            double w = wDip / 96.0 * dpi, h = hDip / 96.0 * dpi, f = 1.0;
            if (w > 16000) f = Math.Min(f, 16000 / w);
            if (h > 16000) f = Math.Min(f, 16000 / h);
            if (w * h * f * f > 120e6) f = Math.Min(f, Math.Sqrt(120e6 / (w * h)));
            return Math.Max(20, dpi * f);
        }

        /// <summary>How much larger than asked Windows renders this page (1 = exactly as asked).</summary>
        static double RenderFactor(Windows.Data.Pdf.PdfPage p, double w, double h)
        {
            try
            {
                const uint probe = 200;
                Windows.Data.Pdf.PdfPageRenderOptions o = new Windows.Data.Pdf.PdfPageRenderOptions();
                o.DestinationWidth = probe;
                o.DestinationHeight = (uint)Math.Max(1, Math.Round(probe * h / Math.Max(1.0, w)));
                byte[] png;
                using (InMemoryRandomAccessStream ms = new InMemoryRandomAccessStream())
                {
                    WinRt.Wait(p.RenderToStreamAsync(ms, o));
                    png = WinRt.ReadAll(ms);
                }
                using (MemoryStream s = new MemoryStream(png))
                using (Image im = Image.FromStream(s, false, false))
                {
                    double k = im.Width / (double)probe;
                    return Math.Abs(k - 1) > 0.05 && k > 0.125 && k < 8 ? k : 1.0;
                }
            }
            catch (Exception) { return 1.0; }
        }

        /// <summary>Renders page 'index' (0-based). Returns the picture and the page size in mm.</summary>
        public static Bitmap Render(string path, int index, ref double dpi, out SizeF pageMm)
        {
            double useDpi = dpi;
            SizeF mm = SizeF.Empty;
            byte[] png = WinRt.Run(() =>
            {
                Windows.Data.Pdf.PdfDocument d = Open(path);
                if (index < 0 || index >= d.PageCount) throw new ArgumentOutOfRangeException("index", string.Format(Lang.T("The PDF has {0} page(s)."), d.PageCount));
                using (Windows.Data.Pdf.PdfPage p = d.GetPage((uint)index))
                {
                    double w = p.Size.Width, h = p.Size.Height;          // 1/96 inch (DIPs), not PDF points
                    mm = new SizeF((float)(w / 96.0 * 25.4), (float)(h / 96.0 * 25.4));
                    useDpi = SafeDpi(w, h, useDpi);
                    // On scaled displays Windows may enlarge the rendered picture beyond the size asked for
                    // (seen: 1.8–2×). A tiny test render tells by how much, so the real render can ask for less.
                    double k = RenderFactor(p, w, h);
                    Windows.Data.Pdf.PdfPageRenderOptions o = new Windows.Data.Pdf.PdfPageRenderOptions();
                    o.DestinationWidth = (uint)Math.Max(1, Math.Round(w / 96.0 * useDpi / k));
                    o.DestinationHeight = (uint)Math.Max(1, Math.Round(h / 96.0 * useDpi / k));
                    using (InMemoryRandomAccessStream ms = new InMemoryRandomAccessStream())
                    {
                        WinRt.Wait(p.RenderToStreamAsync(ms, o));
                        return WinRt.ReadAll(ms);
                    }
                }
            });
            pageMm = mm;
            using (MemoryStream s = new MemoryStream(png))
            using (Image im = Image.FromStream(s, false, true))
            {
                ProjectFile.CheckImageSize(im.Width, im.Height);
                // the resolution actually delivered, so measurements stay right whatever Windows did
                dpi = mm.Width > 0 ? im.Width * 25.4 / mm.Width : useDpi;
                // flatten onto white: PDF pages may come out transparent
                Bitmap b = new Bitmap(im.Width, im.Height, PixelFormat.Format32bppArgb);
                try
                {
                    using (Graphics g = Graphics.FromImage(b))
                    {
                        g.Clear(Color.White);
                        g.DrawImage(im, new Rectangle(0, 0, im.Width, im.Height), new Rectangle(0, 0, im.Width, im.Height), GraphicsUnit.Pixel);
                    }
                }
                catch { b.Dispose(); throw; }
                return b;
            }
        }
    }

    /// <summary>Text recognition (OCR) built into Windows 10/11.</summary>
    internal static class TextRecognition
    {
        public class Word
        {
            public string Text;
            public Rectangle Box;       // in the coordinates of the picture that was read
        }

        public class Result
        {
            public readonly List<List<Word>> Lines = new List<List<Word>>();
            public string Text
            {
                get
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (List<Word> l in Lines)
                    {
                        sb.AppendLine(Join(l));
                    }
                    return sb.ToString().TrimEnd();
                }
            }
            public List<Rectangle> Boxes
            {
                get { List<Rectangle> r = new List<Rectangle>(); foreach (List<Word> l in Lines) foreach (Word w in l) r.Add(w.Box); return r; }
            }
        }

        /// <summary>The words as one line. Windows gives each Chinese or Japanese character as a word of its own: no space between those.</summary>
        internal static string Join(List<Word> line)
        {
            string s = "";
            foreach (Word w in line) s += (s.Length > 0 && w.Text.Length > 0 && !(NoSpace(s[s.Length - 1]) && NoSpace(w.Text[0])) ? " " : "") + w.Text;
            return s;
        }

        /// <summary>Chinese and Japanese characters and their full-width signs (Korean is written with spaces).</summary>
        static bool NoSpace(char c) { return (c >= 0x3000 && c <= 0x30FF) || (c >= 0x3400 && c <= 0x9FFF) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF00 && c <= 0xFFEF); }

        static bool available;

        /// <summary>True if Windows has a text-recognition language installed. Only a yes is remembered: a language
        /// installed while SnapMeasure runs is found at the next try, without a restart.</summary>
        public static bool Available
        {
            get
            {
                if (!available)
                {
                    try { available = WinRt.Run(() => Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages() != null); }
                    catch (Exception) { }
                }
                return available;
            }
        }

        /// <summary>Reads the text in 'area' of the picture (null = all). Boxes are returned in picture coordinates.</summary>
        /// <param name="reread">also read again, in short pieces, the text Windows skipped beside words it did read</param>
        public static Result Read(Bitmap img, Rectangle? area, bool reread = false)
        {
            Rectangle r = area.HasValue ? area.Value : new Rectangle(0, 0, img.Width, img.Height);
            r.Intersect(new Rectangle(0, 0, img.Width, img.Height));
            Result res = new Result();
            if (r.Width < 2 || r.Height < 2) return res;
            // small text reads better a little larger; very large pictures must be scaled down
            float scale = 1f;
            if (Math.Min(r.Width, r.Height) < 60) scale = 3f;
            else if (Math.Min(r.Width, r.Height) < 200) scale = 2f;
            float maxDim = 9500f;
            if (r.Width * scale > maxDim) scale = maxDim / r.Width;
            if (r.Height * scale > maxDim) scale = Math.Min(scale, maxDim / r.Height);
            int w = Math.Max(1, (int)Math.Round(r.Width * scale)), h = Math.Max(1, (int)Math.Round(r.Height * scale));
            byte[] png;
            using (Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.Clear(Color.White);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(img, new Rectangle(0, 0, w, h), r, GraphicsUnit.Pixel);
                }
                using (MemoryStream ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); png = ms.ToArray(); }
            }
            Windows.Media.Ocr.OcrResult ocr = WinRt.Run(() =>
            {
                Windows.Media.Ocr.OcrEngine eng = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
                if (eng == null) throw new InvalidOperationException(Lang.T("Windows has no text-recognition language installed (Settings → Time & language → Language)."));
                using (InMemoryRandomAccessStream s = WinRt.FromBytes(png))
                {
                    Windows.Graphics.Imaging.BitmapDecoder dec = WinRt.Wait(Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(s));
                    using (Windows.Graphics.Imaging.SoftwareBitmap sb = WinRt.Wait(dec.GetSoftwareBitmapAsync(
                        Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied)))
                        return WinRt.Wait(eng.RecognizeAsync(sb));
                }
            });
            foreach (Windows.Media.Ocr.OcrLine line in ocr.Lines)
            {
                List<Word> words = new List<Word>();
                foreach (Windows.Media.Ocr.OcrWord ow in line.Words)
                {
                    Rect br = ow.BoundingRect;
                    Word wd = new Word();
                    wd.Text = ow.Text;
                    wd.Box = Rectangle.Round(new RectangleF((float)(r.X + br.X / scale), (float)(r.Y + br.Y / scale), (float)(br.Width / scale), (float)(br.Height / scale)));
                    words.Add(wd);
                }
                if (words.Count > 0) res.Lines.Add(words);
            }
            if (reread)
            {
                int reads = 30;     // shared by all lines, so a busy picture cannot take for ever
                foreach (List<Word> l in res.Lines)
                    // the extra pass must never cost the text Windows already returned
                    try { ReadSkipped(img, r, l, res.Lines, ref reads); }
                    catch (TimeoutException) { break; }      // Esc, or Windows is stuck: no more tries
                    catch (Exception) { }
            }
            return res;
        }

        // Windows leaves out long codes such as "QPAC_REF_JG" or "Metal-AJSHS:RS175X75" but reads short pieces of
        // them. So: walk outwards and between the words it did read, and read the ink there again piece by piece.
        // shortcut: a line Windows skipped completely stays skipped; scan for unread rows if that is ever reported.
        static void ReadSkipped(Bitmap img, Rectangle area, List<Word> line, List<List<Word>> all, ref int reads)
        {
            Rectangle band = line[0].Box;
            foreach (Word w in line) band = Rectangle.Union(band, w.Box);
            int h = band.Height;
            if (h < 6) return;
            int top = Math.Max(area.Top, band.Top - 3), bottom = Math.Min(area.Bottom, band.Bottom + 3);
            Color bg = img.GetPixel(Math.Min(img.Width - 1, Math.Max(0, line[0].Box.Left)), top);
            float back = bg.GetBrightness();
            // the rows of this line in one go: GetPixel for each point made a full 4K picture take 1.5 s longer
            int wide = img.Width;
            int[] px = new int[wide * (bottom - top)];
            BitmapData bd = img.LockBits(new Rectangle(0, top, wide, bottom - top), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, px, 0, px.Length); }       // 32 bits a pixel: no gap between rows
            finally { img.UnlockBits(bd); }
            Func<int, int, bool> dark = (x, y) => Math.Abs(Color.FromArgb(px[(y - top) * wide + x]).GetBrightness() - back) > 0.25f;
            List<int> rows = new List<int>();
            for (int y = top; y < bottom; y++)
            {
                int n = 0;
                for (int x = Math.Max(0, band.Left); x < band.Right && x < img.Width; x++) if (dark(x, y)) n++;
                if (n < band.Width * 9 / 10) rows.Add(y);      // a row inked nearly all along is an underline or table line
            }
            Func<int, bool> ink = x =>
            {
                int n = 0;
                foreach (int y in rows) if (dark(x, y)) n++;
                return n > 0 && n < rows.Count;      // ink from edge to edge is a ruled line, not a letter
            };
            int space = Math.Max(3, h / 4);          // blank columns that make a space; inside a word there are fewer

            // words Windows put on another "line" at the same height are read already: stop in front of them
            List<Rectangle> others = new List<Rectangle>();
            foreach (List<Word> l in all)
                if (l != line) foreach (Word w in l) if (w.Box.Bottom > band.Top && w.Box.Top < band.Bottom) others.Add(w.Box);

            List<Word> found = new List<Word>();
            int from = area.Left;
            for (int i = 0; i <= line.Count; i++)
            {
                int to = i < line.Count ? line[i].Box.Left : area.Right;
                // the ink in this hole that runs on from the neighbouring word (a wider blank ends it)
                bool backwards = i == 0;
                int first = -1, last = -1, blank = 0;
                for (int k = 0; k < to - from && blank <= h * 3 / 2; k++)
                {
                    int x = backwards ? to - 1 - k : from + k;
                    if (others.Exists(o => x >= o.Left && x < o.Right)) break;
                    if (!ink(x)) { blank++; continue; }
                    blank = 0;
                    if (first < 0 || x < first) first = x;
                    if (x > last) last = x;
                }
                int end = from;      // the column after the text so far
                if (i < line.Count) from = Math.Max(from, line[i].Box.Right);
                if (first < 0 || last - first < h * 2) continue;

                int start = first, piece = h * 7 / 2;
                Word joined = i > 0 ? line[i - 1] : null;      // text that touches a word is part of it
                while (start <= last && reads > 0)
                {
                    int cut = last;
                    if (last - start > piece * 13 / 10)
                    {
                        cut = start + piece;
                        for (int d = 0; d < piece / 2; d++)     // the blank column nearest the wanted width
                        {
                            if (!ink(start + piece - d)) { cut = start + piece - d; break; }
                            if (start + piece + d <= last && !ink(start + piece + d)) { cut = start + piece + d; break; }
                        }
                    }
                    int lead = start, tail = cut;
                    while (lead < cut && !ink(lead)) lead++;
                    while (tail > lead && !ink(tail)) tail--;
                    int gap = lead - end;
                    end = tail + 1;
                    Rectangle part = new Rectangle(start, top, cut - start + 1, bottom - top);
                    start = cut + 1;
                    reads--;
                    string text = ReadPiece(img, part, bg);
                    if (text.Trim('1', 'l', 'I', '|', '-', '.', ' ').Length == 0) { joined = null; continue; }
                    if (joined != null && gap < space)
                    {
                        joined.Text += text;
                        joined.Box = Rectangle.Union(joined.Box, part);
                    }
                    else found.Add(joined = new Word { Text = text, Box = part });
                }
                if (i < line.Count && joined != null && found.Contains(joined) && line[i].Box.Left - end < space)
                {
                    line[i].Text = joined.Text + line[i].Text;
                    line[i].Box = Rectangle.Union(joined.Box, line[i].Box);
                    found.Remove(joined);
                }
            }
            line.AddRange(found);
            line.Sort((a, b) => a.Box.Left.CompareTo(b.Box.Left));
        }

        /// <summary>One piece of a line, with a wide margin around it: without the margin Windows reads much less.</summary>
        static string ReadPiece(Bitmap img, Rectangle part, Color bg)
        {
            using (Bitmap b = new Bitmap(part.Width + 80, part.Height + 80, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.Clear(bg);
                    g.DrawImage(img, new Rectangle(40, 40, part.Width, part.Height), part, GraphicsUnit.Pixel);
                }
                return Read(b, null).Text.Replace("\r", "").Replace('\n', ' ');
            }
        }
    }
}
