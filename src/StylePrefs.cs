using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace SnapMeasure
{
    /// <summary>
    /// Settings → Styles (1.4): "Remember my styles". The style of every tool (colours, widths, line ends, text, font,
    /// marker look) and the marker numbering (count down, start) are kept in a small file next to the settings file,
    /// and new editors start with them. Saved when an editor closes, or at once with "Save current styles".
    /// </summary>
    internal static class StylePrefs
    {
        /// <summary>Settings → Styles → "Remember my styles" (off unless switched on).</summary>
        public static bool On { get { return TestPath != null || Settings.GetBool("RememberStyles", false); } }

        /// <summary>Self-test only: use this file instead (and act as if switched on).</summary>
        internal static string TestPath = null;

        static string FilePath
        {
            get
            {
                if (TestPath != null) return TestPath;
                string dir = string.IsNullOrEmpty(Settings.FilePath) ? null : Path.GetDirectoryName(Settings.FilePath);
                if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnapMeasure");
                return Path.Combine(dir, "SnapMeasure-styles.txt");
            }
        }


        /// <summary>Writes the canvas's tool styles and numbering. Returns false (quietly) if the file can't be written.</summary>
        public static bool Save(Canvas cv)
        {
            try
            {
                List<string> lines = new List<string>();
                lines.Add("# SnapMeasure styles – written by Settings → Styles. Delete this file to start from the defaults.");
                ScaleInfo sc = cv.Scale;
                lines.Add("numbering=" + (sc.LetterReverse ? "1" : "0") + "," + (sc.MarkerReverse ? "1" : "0") + "," +
                          sc.LetterStart.ToString(CultureInfo.InvariantCulture) + "," + sc.MarkerStart.ToString(CultureInfo.InvariantCulture));
                lines.Add("numbers=" + sc.NumberStyle.ToString(CultureInfo.InvariantCulture));      // a line of its own: 1.6.0 reads "numbering" only with four parts
                foreach (KeyValuePair<Tool, Shape> kv in cv.Styles)
                {
                    Shape s = kv.Value.Clone();
                    s.Pts.Clear(); s.Pts.Add(new PointF(0, 0)); s.Pts.Add(new PointF(10, 0)); s.Pts.Add(new PointF(10, 10));   // areas and angles need 3 to be valid
                    s.Text = ""; s.Holes = null; s.Img = null;
                    lines.Add(kv.Key + "=" + ProjectFile.ShapesToXml(new Shape[] { s }));
                }
                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                Output.WriteSafely(path, tmp => File.WriteAllLines(tmp, lines.ToArray()));
                return true;
            }
            catch (Exception ex) { ErrorLog.Write("save styles", ex); return false; }
        }

        /// <summary>Puts the saved styles into a new canvas (only when "Remember my styles" is on). A damaged or missing
        /// file, or a tool this version doesn't know, simply keeps the default.</summary>
        public static void Apply(Canvas cv)
        {
            if (!On) return;
            try
            {
                string path = FilePath;
                if (!File.Exists(path) || new FileInfo(path).Length > 1024 * 1024) return;
                foreach (string line in File.ReadAllLines(path))
                {
                    if (line.StartsWith("#", StringComparison.Ordinal)) continue;
                    int eq = line.IndexOf('=');
                    if (eq < 1) continue;
                    string key = line.Substring(0, eq), val = line.Substring(eq + 1);
                    if (key == "numbering")
                    {
                        string[] p = val.Split(',');
                        int ls;
                        if (p.Length == 4 && int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ls))
                        {
                            // the number start (p[3]) is not brought back: a new editor always counts from 1
                            cv.Scale.LetterReverse = p[0] == "1"; cv.Scale.MarkerReverse = p[1] == "1";
                            cv.Scale.LetterStart = Math.Max(1, Math.Min(18278, ls));
                        }
                        continue;
                    }
                    if (key == "numbers")
                    {
                        int ns;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out ns)) cv.Scale.NumberStyle = Math.Max(0, Math.Min(2, ns));
                        continue;
                    }
                    Tool t;
                    if (!Enum.TryParse(key, false, out t) || !cv.Styles.ContainsKey(t)) continue;
                    List<Shape> got;
                    try { got = ProjectFile.ShapesFromXml(val); } catch (Exception) { continue; }
                    if (got.Count != 1 || got[0].Kind != cv.Styles[t].Kind) continue;
                    Shape s = got[0];
                    s.Pts.Clear();
                    // each marker tool keeps its own kind (the Symbol style has no character of its own)
                    if (s.Kind == ShapeKind.Counter) s.Mode = t == Tool.Symbol ? 2 : t == Tool.Letter ? 1 : 0;
                    if (s.Kind == ShapeKind.Text) s.Leader = t == Tool.Leader;
                    if (t == Tool.Fill) s.Form = 1;
                    cv.Styles[t] = s;
                }
            }
            catch (Exception ex) { ErrorLog.Write("load styles", ex); }
        }

        /// <summary>Back to SnapMeasure's own styles for new editors (the saved file goes).</summary>
        public static void Reset()
        {
            try { if (File.Exists(FilePath)) File.Delete(FilePath); }
            catch (Exception ex) { ErrorLog.Write("reset styles", ex); }
        }
    }
}
