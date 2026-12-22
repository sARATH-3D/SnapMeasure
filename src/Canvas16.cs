using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;

namespace SnapMeasure
{
    // 1.6: Scale shape, Offset, Subtract
    public partial class Canvas
    {
        // ---------- Scale ----------
        /// <summary>Scales the selected shapes by a factor about the middle of the group (locked shapes stay).</summary>
        public void ScaleSelection(float f)
        {
            List<Shape> list = Sel.FindAll(x => !x.Locked && x.Pts.Count >= 2);
            if (list.Count == 0 || f <= 0f) return;
            PointF c = Geo.Center(GroupBounds(list));
            PushUndo(Snapshot());
            foreach (Shape s in list) ShapeOps.ScaleFrom(s, s.Clone(), c, f, f);
            KeepInside(list);
            FireDoc(); FireSel(); Invalidate();
        }

        void ScaleDialog()
        {
            if (!Sel.Exists(x => !x.Locked && x.Pts.Count >= 2)) { if (Message != null) Message("Nothing here can be scaled"); return; }
            string a = Dialogs.Ask(FindForm(), Lang.T("Scale (%) – 50 = half, 200 = twice as big"), "100", false);
            if (a == null) return;
            double v;
            if (!Geo.TryNumber(a.Replace("%", "").Trim(), out v) || v < 1 || v > 10000)
            {
                Dialogs.Report(FindForm(), "Scale", new[] { "Enter a number from 1 to 10000, for example 150" }, null);
                return;
            }
            ScaleSelection((float)(v / 100.0));
        }

        // ---------- Perspective correction ----------
        List<PointF> perspPts;       // the corners clicked so far (null = not picking)
        internal bool PickingCorners { get { return perspPts != null; } }
        const string WrongCorners = "Click the corners clockwise: top-left, top-right, bottom-right, bottom-left (lines must not cross)";

        public void BeginPerspective()
        {
            if (Image == null) return;
            EndTextEdit(true);
            creating = null;
            perspPts = new List<PointF>();
            Invalidate();
        }

        void PerspectiveClick(PointF ip, bool left)
        {
            if (!left) { perspPts = null; Invalidate(); return; }
            perspPts.Add(Keep(ip));
            Invalidate();
            if (perspPts.Count < 4) return;
            PointF[] q = perspPts.ToArray();
            perspPts = null;
            Invalidate();
            if (QuadMatrix(q) == null) { if (Message != null) Message(WrongCorners); return; }
            string a = Dialogs.Ask(FindForm(), Lang.T("Real size of that rectangle: width x height, e.g. 900 x 2100 mm"), "", false);
            if (a == null) return;
            double rw, rh; string unit;
            if (!ParseSize(a, Scale.Unit, out rw, out rh, out unit))
            {
                Dialogs.Report(FindForm(), "Correct perspective", new[] { "Enter the width and height, for example 900 x 2100 mm (units: mm, cm, m, in, ft)" }, null);
                return;
            }
            PerspectiveApply(q, rw, rh, unit);
        }

        /// <summary>"900 x 2100 mm" → 900, 2100, "mm" (no unit typed: the current unit, or mm while the scale is still in pixels).</summary>
        internal static bool ParseSize(string s, string current, out double w, out double h, out string unit)
        {
            w = h = 0; unit = current == "px" ? "mm" : current;
            string[] parts = s.Trim().Replace('×', 'x').Replace('*', 'x').Split(new[] { 'x', 'X' }, 2);
            if (parts.Length != 2) return false;
            string second = parts[1].Trim();
            int i = 0;
            while (i < second.Length && (char.IsDigit(second[i]) || second[i] == '.' || second[i] == ',' || second[i] == ' ')) i++;
            string num2 = second.Substring(0, i).Trim(), u = second.Substring(i).Trim().ToLowerInvariant();
            if (u.Length > 0)
            {
                if (Array.IndexOf(new[] { "mm", "cm", "m", "in", "ft" }, u) < 0) return false;
                unit = u;
            }
            return Geo.TryNumber(parts[0].Trim(), out w) && Geo.TryNumber(num2, out h) && w > 0 && h > 0;
        }

        /// <summary>Square (0,0)-(1,1) → the quad q0 q1 q2 q3 (top-left, top-right, bottom-right, bottom-left), as 3 × 3 matrix rows a b c / d e f / g h 1.</summary>
        internal static double[] QuadMatrix(PointF[] q)
        {
            // top-left, top-right, bottom-right, bottom-left turn the same way (clockwise on screen) at every corner: not crossed, not mirrored
            for (int i = 0; i < 4; i++)
            {
                PointF a = q[i], b = q[(i + 1) % 4], c = q[(i + 2) % 4];
                if ((double)(b.X - a.X) * (c.Y - b.Y) - (double)(b.Y - a.Y) * (c.X - b.X) <= 0) return null;
            }
            double x0 = q[0].X, y0 = q[0].Y, x1 = q[1].X, y1 = q[1].Y, x2 = q[2].X, y2 = q[2].Y, x3 = q[3].X, y3 = q[3].Y;
            double sx = x0 - x1 + x2 - x3, sy = y0 - y1 + y2 - y3;
            double g = 0, h = 0;
            if (Math.Abs(sx) > 1e-9 || Math.Abs(sy) > 1e-9)
            {
                double dx1 = x1 - x2, dx2 = x3 - x2, dy1 = y1 - y2, dy2 = y3 - y2;
                double den = dx1 * dy2 - dx2 * dy1;
                if (Math.Abs(den) < 1e-12) return null;      // the corners lie on one line
                g = (sx * dy2 - dx2 * sy) / den;
                h = (dx1 * sy - sx * dy1) / den;
            }
            return new double[] { x1 - x0 + g * x1, x3 - x0 + h * x3, x0, y1 - y0 + g * y1, y3 - y0 + h * y3, y0, g, h, 1 };
        }

        static PointF QuadAt(double[] m, double u, double v)
        {
            double w = m[6] * u + m[7] * v + 1;
            return new PointF((float)((m[0] * u + m[1] * v + m[2]) / w), (float)((m[3] * u + m[4] * v + m[5]) / w));
        }

        /// <summary>The inverse of a 3 × 3 matrix (row by row), or null.</summary>
        static double[] Inv3(double[] m)
        {
            double a = m[0], b = m[1], c = m[2], d = m[3], e = m[4], f = m[5], g = m[6], h = m[7], i = m[8];
            double det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
            if (Math.Abs(det) < 1e-18) return null;
            return new double[] { (e * i - f * h) / det, (c * h - b * i) / det, (b * f - c * e) / det,
                                  (f * g - d * i) / det, (a * i - c * g) / det, (c * d - a * f) / det,
                                  (d * h - e * g) / det, (b * g - a * h) / det, (a * e - b * d) / det };
        }

        /// <summary>The picture inside the quad, made flat: ow × oh pixels, sampled smoothly (edges are clamped).</summary>
        internal static Bitmap WarpQuad(Bitmap src, double[] m, int ow, int oh)
        {
            int sw = src.Width, sh = src.Height;
            byte[] sp = new byte[sw * sh * 4];
            BitmapData sd = src.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < sh; y++) System.Runtime.InteropServices.Marshal.Copy(new IntPtr(sd.Scan0.ToInt64() + (long)y * sd.Stride), sp, y * sw * 4, sw * 4);
            }
            finally { src.UnlockBits(sd); }
            byte[] dp = new byte[ow * oh * 4];
            for (int y = 0; y < oh; y++)
                for (int x = 0; x < ow; x++)
                {
                    PointF p = QuadAt(m, (x + 0.5) / ow, (y + 0.5) / oh);
                    float fx = Math.Max(0f, Math.Min(sw - 1f, p.X - 0.5f)), fy = Math.Max(0f, Math.Min(sh - 1f, p.Y - 0.5f));
                    int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(sw - 1, x0 + 1), y1 = Math.Min(sh - 1, y0 + 1);
                    float tx = fx - x0, ty = fy - y0;
                    int o = (y * ow + x) * 4;
                    for (int k = 0; k < 4; k++)
                    {
                        float top = sp[(y0 * sw + x0) * 4 + k] * (1 - tx) + sp[(y0 * sw + x1) * 4 + k] * tx;
                        float bot = sp[(y1 * sw + x0) * 4 + k] * (1 - tx) + sp[(y1 * sw + x1) * 4 + k] * tx;
                        dp[o + k] = (byte)(top * (1 - ty) + bot * ty + 0.5f);
                    }
                }
            Bitmap nb = new Bitmap(ow, oh, PixelFormat.Format32bppArgb);
            BitmapData dd = nb.LockBits(new Rectangle(0, 0, ow, oh), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < oh; y++) System.Runtime.InteropServices.Marshal.Copy(dp, y * ow * 4, new IntPtr(dd.Scan0.ToInt64() + (long)y * dd.Stride), ow * 4);
            }
            finally { nb.UnlockBits(dd); }
            return nb;
        }

        void PerspectiveApply(PointF[] q, double rw, double rh, string unit)
        {
            double[] m = QuadMatrix(q);
            if (m == null || Image == null) { if (Message != null) Message(WrongCorners); return; }
            float top = Geo.Dist(q[0], q[1]), bot = Geo.Dist(q[3], q[2]);
            double ow = Math.Max(20, Math.Round(Math.Max(top, bot))), oh = Math.Max(20, Math.Round(ow * rh / rw));
            double big = Math.Max(ow, oh);
            if (big > 8000) { ow = Math.Round(ow * 8000 / big); oh = Math.Round(oh * 8000 / big); }
            ProjectFile.CheckImageSize((int)ow, (int)oh);             // too big: throws before anything changes
            EndTextEdit(true);
            creating = null;
            PushUndo(Snapshot());
            Rectangle? crop = CropRect;
            Bitmap preBake = Image;
            BakeCrop();
            Bitmap baked = ReferenceEquals(preBake, Image) ? null : Image;
            if (crop.HasValue) for (int i = 0; i < 4; i++) q[i] = new PointF(q[i].X - crop.Value.X, q[i].Y - crop.Value.Y);
            m = QuadMatrix(q);
            double[] inv = Inv3(m);
            Bitmap nb;
            Cursor.Current = Cursors.WaitCursor;                      // a big picture takes a second or two
            try { nb = WarpQuad(Image, m, (int)ow, (int)oh); }
            finally { Cursor.Current = Cursors.Default; }
            Func<PointF, PointF> map = p =>
            {
                double w = inv[6] * p.X + inv[7] * p.Y + inv[8];
                return new PointF((float)((inv[0] * p.X + inv[1] * p.Y + inv[2]) / w * ow), (float)((inv[3] * p.X + inv[4] * p.Y + inv[5]) / w * oh));
            };
            List<Shape> ns = new List<Shape>();
            foreach (Shape s in Shapes) { Shape c = s.Clone(); c.ClearCache(); ShapeOps.Transform(c, map, 0f, false); ns.Add(c); }
            HGuides.Clear(); VGuides.Clear();
            Image = nb;
            if (baked != null) ReleaseImage(baked);
            Shapes = ns;
            AddedRoom = new int[4];
            Scale.Upp = rw / ow; Scale.Unit = unit;
            Sel.Clear();
            Fit(); FireDoc(); FireSel();
            if (Message != null) Message("Perspective corrected – the scale is set from the size you typed (Ctrl+Z undoes it)");
        }

        void DrawPerspective(Graphics g)
        {
            string[] names = { "1", "2", "3", "4" };
            using (Pen p = new Pen(Color.FromArgb(0, 150, 255), 1.5f))
            using (Font f = new Font("Segoe UI", 8f * Dpi, FontStyle.Bold))
            {
                for (int i = 0; i < perspPts.Count; i++)
                {
                    PointF a = ToScr(perspPts[i]);
                    if (i > 0) g.DrawLine(p, ToScr(perspPts[i - 1]), a);
                    if (i == 3) g.DrawLine(p, a, ToScr(perspPts[0]));
                    g.FillEllipse(Brushes.White, a.X - 5, a.Y - 5, 10, 10);
                    g.DrawEllipse(p, a.X - 5, a.Y - 5, 10, 10);
                    g.DrawString(names[i], f, Brushes.DeepSkyBlue, a.X + 7, a.Y - 16);
                }
            }
        }

        // ---------- Chain dimensions ----------
        public bool ChainDims;

        /// <summary>Chain on: after a dimension is placed, the next one starts at its end point (same style).</summary>
        void ChainNext(Shape c)
        {
            if (!ChainDims || c.Kind != ShapeKind.Dimension || creating != null || c.Pts.Count < 2) return;
            creating = ChainStart(c);
        }

        internal static Shape ChainStart(Shape c)
        {
            Shape n = c.Clone();
            PointF e = c.Pts[1];
            n.Pts = new List<PointF> { e, e };
            n.Locked = false; n.Text = ""; n.ClearCache();
            return n;
        }

        // ---------- Offset ----------
        static bool CanOffset(Shape s)
        {
            return s != null && !s.Locked && s.Pts.Count >= 2 && (s.IsPoly || s.Kind == ShapeKind.Line || s.Kind == ShapeKind.Arrow) && s.Kind != ShapeKind.Freehand && !IsFillShape(s);
        }

        /// <summary>A parallel copy of a closed outline (d &gt; 0 outside, d &lt; 0 inside) or of an open line (d &gt; 0 on the left of its direction).
        /// Corners are mitred; a very sharp corner is cut at 4 × d so it cannot shoot away.</summary>
        internal static List<PointF> OffsetPath(IList<PointF> pts, bool closed, double d)
        {
            int n = pts.Count;
            List<PointF> src = new List<PointF>();
            foreach (PointF p in pts) if (src.Count == 0 || Geo.Dist(src[src.Count - 1], p) > 1e-3f) src.Add(p);
            if (closed && src.Count > 1 && Geo.Dist(src[0], src[src.Count - 1]) <= 1e-3f) src.RemoveAt(src.Count - 1);
            n = src.Count;
            if (n < 2 || (closed && n < 3)) return null;
            int edges = closed ? n : n - 1;
            PointF[] nm = new PointF[edges];
            for (int i = 0; i < edges; i++)
            {
                PointF a = src[i], b = src[(i + 1) % n];
                float len = Geo.Dist(a, b);
                nm[i] = new PointF((b.Y - a.Y) / len, -(b.X - a.X) / len);        // left of the direction on screen
            }
            double sign = 1.0;
            if (closed)
            {
                // positive = outside: point the normals away from the inside
                PointF a = src[0], b = src[1];
                PointF t = new PointF((a.X + b.X) / 2f + nm[0].X * 0.01f, (a.Y + b.Y) / 2f + nm[0].Y * 0.01f);
                sign = Geo.InPolygon(t, src) ? -1.0 : 1.0;
            }
            float dd = (float)(d * sign);
            List<PointF> res = new List<PointF>();
            for (int i = 0; i < n; i++)
            {
                if (!closed && (i == 0 || i == n - 1))
                {
                    PointF nn = nm[i == 0 ? 0 : edges - 1];
                    res.Add(new PointF(src[i].X + nn.X * dd, src[i].Y + nn.Y * dd));
                    continue;
                }
                PointF n0 = nm[(i - 1 + edges) % edges], n1 = nm[i % edges];
                PointF p = src[i];
                // mitre: along the sum of the two normals, long enough to stay dd away from both edges
                float sx = n0.X + n1.X, sy = n0.Y + n1.Y;
                float k = 1f + n0.X * n1.X + n0.Y * n1.Y;                           // 1 + cos(turn)
                if (k < 0.06f) { res.Add(new PointF(p.X + n1.X * dd, p.Y + n1.Y * dd)); continue; }   // a hairpin: keep to one edge
                float m = Math.Min(4f, 2f / k);                                      // mitre factor, capped at 4
                res.Add(new PointF(p.X + sx * dd * m / 2f, p.Y + sy * dd * m / 2f));
            }
            if (!closed) return res;
            // an edge that points backwards is too short for this distance (a small cut corner): drop it, let its neighbours meet, try again
            int flip = -1;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                if ((res[j].X - res[i].X) * (src[j].X - src[i].X) + (res[j].Y - res[i].Y) * (src[j].Y - src[i].Y) > 0) continue;
                if (flip < 0 || Geo.Dist(src[i], src[j]) < Geo.Dist(src[flip], src[(flip + 1) % n])) flip = i;
            }
            if (flip >= 0)
            {
                if (n <= 3) return null;
                int next = (flip + 1) % n;
                PointF a = src[(flip - 1 + n) % n], b = src[flip], c = src[next], e = src[(next + 1) % n];
                double ux = b.X - a.X, uy = b.Y - a.Y, vx = e.X - c.X, vy = e.Y - c.Y, den = ux * vy - uy * vx;
                if (Math.Abs(den) < 1e-6 * Geo.Dist(a, b) * Geo.Dist(c, e)) return null;        // the neighbours never meet: too far
                double t = ((c.X - a.X) * vy - (c.Y - a.Y) * vx) / den;
                List<PointF> less = new List<PointF>(src);
                less[flip] = new PointF((float)(a.X + ux * t), (float)(a.Y + uy * t));
                less.RemoveAt(next);
                return OffsetPath(less, true, d);
            }
            return SelfCrosses(res) ? null : res;        // two parts ran through each other (a narrow neck)
        }

        /// <summary>Whether two edges of a closed outline that are not neighbours cross.</summary>
        static bool SelfCrosses(List<PointF> p)
        {
            int n = p.Count;
            for (int i = 0; i < n; i++)
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue;
                    PointF a = p[i], b = p[i + 1], c = p[j], e = p[(j + 1) % n];
                    if (Side(a, b, c) * Side(a, b, e) < 0 && Side(c, e, a) * Side(c, e, b) < 0 || On(a, b, c) || On(a, b, e) || On(c, e, a) || On(c, e, b)) return true;
                }
            return false;
        }

        /// <summary>Whether p lies on the edge a-b, between its ends.</summary>
        static bool On(PointF a, PointF b, PointF p)
        {
            return Side(a, b, p) == 0 && ((double)(p.X - a.X) * (p.X - b.X) + (double)(p.Y - a.Y) * (p.Y - b.Y)) < 0;
        }

        static int Side(PointF a, PointF b, PointF p)
        {
            return Math.Sign((double)(b.X - a.X) * (p.Y - a.Y) - (double)(b.Y - a.Y) * (p.X - a.X));
        }

        void OffsetDialog(Shape s)
        {
            if (!CanOffset(s)) return;
            bool closed = !s.IsOpenPath && s.Kind != ShapeKind.Line && s.Kind != ShapeKind.Arrow;
            string title = string.Format(Lang.T(closed ? "Offset distance ({0}) – negative = inside" : "Offset distance ({0}) – negative = other side"), Scale.Unit);
            string a = Dialogs.Ask(FindForm(), title, "", false);
            if (a == null) return;
            double v;
            if (!Geo.TryNumber(a, out v) || v == 0 || Scale.Upp <= 0)
            {
                Dialogs.Report(FindForm(), "Offset", new[] { "Enter a number that is not zero, for example 150" }, null);
                return;
            }
            double px = v / Scale.Upp;
            List<PointF> np = OffsetPath(s.Pts, closed, px);
            if (np == null) { if (Message != null) Message(closed && v < 0 ? "Too far inside – the shape would vanish" : "This shape cannot be offset"); return; }
            Shape c = s.Clone();
            c.Pts = np; c.Holes = null; c.Locked = false; c.LabelOffset = PointF.Empty;
            c.ClearCache();
            AddShape(c);
        }

        // ---------- Subtract ----------
        static bool CanSubtract(Shape s) { return s != null && !s.Locked && (s.Kind == ShapeKind.Area || s.Kind == ShapeKind.Polygon) && s.Pts.Count >= 3; }

        /// <summary>Two areas, one wholly inside the other: the inner one becomes an opening in the outer one.</summary>
        public void SubtractSelection()
        {
            if (Sel.Count != 2 || !CanSubtract(Sel[0]) || !CanSubtract(Sel[1]))
            {
                if (Message != null) Message("Select two areas (or polygons), one inside the other");
                return;
            }
            Shape outer = Sel[0], inner = Sel[1];
            if (Measure.CutoutProblem(outer.Pts, outer.Holes ?? new List<List<PointF>>(), inner.Pts) != null)
            {
                outer = Sel[1]; inner = Sel[0];
                if (Measure.CutoutProblem(outer.Pts, outer.Holes ?? new List<List<PointF>>(), inner.Pts) != null)
                {
                    if (Message != null) Message("Subtract needs one shape wholly inside the other (not touching its edge)");
                    return;
                }
            }
            PushUndo(Snapshot());
            if (outer.Holes == null) outer.Holes = new List<List<PointF>>();
            outer.Holes.Add(new List<PointF>(inner.Pts));
            outer.ClearCache();
            Shapes.Remove(inner);
            Selected = outer;
            FireDoc(); FireSel(); Invalidate();
            if (Message != null) Message("Subtracted – the inner shape is now an opening (Remove cut-outs undoes it)");
        }
    }
}
