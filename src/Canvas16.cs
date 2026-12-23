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
            List<Shape> list = Sel.FindAll(x => !x.Locked && x.Pts.Count > 0), sized = list.FindAll(x => x.Pts.Count >= 2);
            if (sized.Count == 0 || f <= 0f || f == 1f) return;      // 100 %: no empty undo step
            PointF c = Geo.Center(GroupBounds(sized));               // markers and other single points only move along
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
            if (Image == null || HiddenUnderBlur()) return;
            EndTextEdit(true);
            EndAlign();
            EndMatch();                        // the brush and zoom to area would take the clicks
            if (zoomBox) EndZoomBox();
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
            string typed = null;
            string[] parts = s.Trim().Replace('×', 'x').Replace('*', 'x').Split(new[] { 'x', 'X' }, 2);
            if (parts.Length != 2) return false;
            for (int j = 0; j < 2; j++)      // the unit may stand after either number, or after both
            {
                string t = parts[j].Trim();
                int i = t.Length;
                while (i > 0 && char.IsLetter(t[i - 1])) i--;
                string u = t.Substring(i).ToLowerInvariant();
                parts[j] = t.Substring(0, i);
                if (u.Length == 0) continue;
                if (Array.IndexOf(new[] { "mm", "cm", "m", "in", "ft" }, u) < 0 || (typed != null && typed != u)) return false;
                unit = typed = u;
            }
            return Geo.TryNumber(parts[0], out w) && Geo.TryNumber(parts[1], out h) && w > 0 && h > 0;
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

        /// <summary>Focus boxes that hide the picture: blur and pixelate, inside or outside.</summary>
        static bool HidesPicture(Shape s)
        {
            return s.Kind == ShapeKind.Pixelate || (s.Kind == ShapeKind.Highlight && (s.Mode == (int)HighlightMode.Pixelate || s.Mode == (int)HighlightMode.Blur ||
                   s.Mode == (int)HighlightMode.PixelateOutside || s.Mode == (int)HighlightMode.BlurOutside));
        }

        /// <summary>True, and said so, when a blur or pixelate lies over a hidden pasted picture: drawn into the photo the picture would show
        /// again, and left out it would lose its blur when enlarged.</summary>
        bool HiddenUnderBlur()
        {
            for (int i = 0; i < Shapes.Count; i++)
            {
                Shape p = Shapes[i];
                if (!p.Hidden || p.Kind != ShapeKind.Image) continue;
                for (int j = 0; j < Shapes.Count; j++)
                {
                    Shape s = Shapes[j];
                    if (!HidesPicture(s) || !(Renderer.IsGlobalFocus(s) || (j > i && ShapeOps.Bounds(s).IntersectsWith(ShapeOps.Bounds(p))))) continue;
                    if (Message != null) Message("A hidden picture lies under a blur or pixelate – show it first (Ctrl+Shift+H)");
                    return true;
                }
            }
            return false;
        }

        internal void PerspectiveApply(PointF[] q, double rw, double rh, string unit)
        {
            double[] m = QuadMatrix(q);
            if (m == null || Image == null) { if (Message != null) Message(WrongCorners); return; }
            if (HiddenUnderBlur()) return;      // hidden while the corners were picked
            float top = Geo.Dist(q[0], q[1]), bot = Geo.Dist(q[3], q[2]);
            // both sides grow or shrink together: there is one scale for width and height. A short side under 100 px is
            // enlarged, or rounding it to whole pixels would change what it measures
            double ow = Math.Max(top, bot), oh = ow * rh / rw;
            double grow = Math.Min(Math.Max(1, 100 / Math.Min(ow, oh)), 8000 / Math.Max(ow, oh));
            ow = Math.Max(1, Math.Round(ow * grow)); oh = Math.Max(1, Math.Round(oh * grow));
            EndTextEdit(true);
            creating = null;
            // enlarging the picture would make a blur readable again: blur and pixelate are drawn into the picture first,
            // with the pasted pictures they lie on
            int last = Shapes.FindLastIndex(HidesPicture);
            // an outside blur or pixelate also hides the pictures pasted on top of it
            if (Shapes.Exists(s => HidesPicture(s) && Renderer.IsGlobalFocus(s))) last = Math.Max(last, Shapes.FindLastIndex(s => s.Kind == ShapeKind.Image));
            List<Shape> bake = Shapes.GetRange(0, last + 1).FindAll(s => HidesPicture(s) || (s.Kind == ShapeKind.Image && !s.Hidden))
                .ConvertAll(s => { Shape c = s.Clone(); if (HidesPicture(s)) c.StrokeOpacity = 0; return c; });       // the border stays on the shape
            List<Shape> ns = new List<Shape>();
            Bitmap src = null, nb;
            Cursor.Current = Cursors.WaitCursor;                      // a big picture takes a second or two
            try
            {
                if (bake.Count > 0 || CropRect.HasValue) src = Renderer.Flatten(Image, bake, Scale, null, CropRect);
                Point o = CropRect.HasValue ? CropRect.Value.Location : Point.Empty;
                nb = WarpQuad(src ?? Image, QuadMatrix(Array.ConvertAll(q, p => new PointF(p.X - o.X, p.Y - o.Y))), (int)ow, (int)oh);
            }
            finally
            {
                foreach (Shape s in bake) s.ClearCache();
                if (src != null) { Renderer.ReleaseCache(src); src.Dispose(); }
                Cursor.Current = Cursors.Default;
            }
            Flattener flat = new Flattener(Inv3(m), q, ow, oh);
            int lost = 0, bare = 0;
            for (int i = 0; i < Shapes.Count; i++)
            {
                if (i <= last && Shapes[i].Kind == ShapeKind.Image && !Shapes[i].Hidden) continue;      // in the picture now
                Shape c = flat.Correct(Shapes[i]);
                if (c != null) ns.Add(c); else lost++;
                if (c != null && c.Kind != ShapeKind.Area && Shapes[i].Kind == ShapeKind.Area) bare++;
            }
            PushUndo(Snapshot());
            CropRect = null;
            HGuides.Clear(); VGuides.Clear();
            Image = nb;
            Flattened = true;
            Shapes = ns;
            AddedRoom = new int[4];
            Scale.Upp = rw / ow; Scale.SetUnit(unit);
            Sel.Clear();
            Fit(); FireDoc(); FireSel();
            if (Message == null) return;
            string done = "Perspective corrected – the scale is set from the size you typed (Ctrl+Z undoes it)";
            string more = "";
            if (lost > 0) more += " " + string.Format(Lang.T("{0} shape(s) too far outside the rectangle were removed."), lost);
            if (bare > 0) more += " " + string.Format(Lang.T("{0} area(s) reach too far outside the rectangle: only their fill is kept, without a measurement."), bare);
            Message(more.Length == 0 ? done : Lang.T(done) + more);
        }

        /// <summary>Moves shapes along with a perspective correction. What covered a part of the picture still covers it.</summary>
        class Flattener
        {
            readonly double[] inv;
            readonly double ow, oh, near;      // 'near': points closer to the horizon than this have no place on the flat picture

            public Flattener(double[] inverse, PointF[] q, double w, double h)
            {
                inv = inverse; ow = w; oh = h;
                near = double.MaxValue;
                foreach (PointF p in q) near = Math.Min(near, W(p) * 0.05);
            }

            // above 0 on the rectangle's side of the horizon (its corners all turn the same way, so Inv3 keeps the sign)
            double W(PointF p) { return inv[6] * p.X + inv[7] * p.Y + inv[8]; }

            PointF Map(PointF p)
            {
                double w = W(p);
                return new PointF((float)((inv[0] * p.X + inv[1] * p.Y + inv[2]) / w * ow), (float)((inv[3] * p.X + inv[4] * p.Y + inv[5]) / w * oh));
            }

            /// <summary>The part of an outline or line on the rectangle's side of the horizon.</summary>
            List<PointF> Clip(List<PointF> pts, bool closed)
            {
                List<PointF> r = new List<PointF>();
                for (int i = 0; i < pts.Count; i++)
                {
                    PointF p = pts[i], a = pts[(i + pts.Count - 1) % pts.Count];
                    double d = W(p) - near, e = W(a) - near;
                    if ((i > 0 || closed) && (d >= 0) != (e >= 0))
                    {
                        double t = e / (e - d);
                        r.Add(new PointF((float)(a.X + (p.X - a.X) * t), (float)(a.Y + (p.Y - a.Y) * t)));
                    }
                    if (d >= 0) r.Add(p);
                }
                return r;
            }

            /// <summary>How much larger the picture gets along these points, at most (never below 1).</summary>
            double Stretch(List<PointF> pts, bool closed)
            {
                double k = 1;
                for (int i = closed || pts.Count == 1 ? 0 : 1; i < pts.Count; i++)
                    for (int j = 0; j < 8; j++)
                    {
                        PointF a = pts[(i + pts.Count - 1) % pts.Count], b = pts[i];
                        PointF p = new PointF(b.X + (a.X - b.X) * j / 8f, b.Y + (a.Y - b.Y) * j / 8f), c = Map(p);
                        if (c.X < 0 || c.Y < 0 || c.X > ow || c.Y > oh) continue;
                        foreach (PointF d in new[] { new PointF(1, 0), new PointF(0, 1), new PointF(0.7071f, 0.7071f), new PointF(0.7071f, -0.7071f) })
                        {
                            PointF n = new PointF(p.X + d.X, p.Y + d.Y);
                            if (W(n) >= near) k = Math.Max(k, Geo.Dist(Map(n), c));
                        }
                    }
                return k;
            }

            /// <summary>The corners of a box or focus shape, turned as drawn (curves as short straight pieces).</summary>
            internal static List<PointF> Outline(Shape s, float flat = 0.1f)
            {
                Shape h = s.Clone();
                h.Holes = null;
                if (s.Kind != ShapeKind.Highlight) { h.Kind = ShapeKind.Highlight; h.Form = (int)(s.Kind == ShapeKind.Ellipse ? HighlightForm.Ellipse : HighlightForm.Rectangle); }
                using (System.Drawing.Drawing2D.GraphicsPath p = Renderer.HighlightPath(h))
                {
                    if (p.PointCount == 0)      // a box without width or height gives no path: its four corners
                    {
                        RectangleF b = Geo.Rect(s.Pts[0], s.Pts[1]);
                        return Turned(new List<PointF> { b.Location, new PointF(b.Right, b.Top), new PointF(b.Right, b.Bottom), new PointF(b.Left, b.Bottom) }, s.Angle, b);
                    }
                    p.Flatten(null, flat);
                    List<PointF> r = new List<PointF>(p.PathPoints);
                    if (r.Count > 3 && Geo.Dist(r[0], r[r.Count - 1]) < 0.1f) r.RemoveAt(r.Count - 1);
                    return r;
                }
            }

            /// <summary>The shape on the flat picture, or null when it lies at or beyond the horizon.</summary>
            public Shape Correct(Shape s)
            {
                Shape c = s.Clone();
                if (W(ShapeOps.LabelPlace(s)) < near) c.LabelOffset = PointF.Empty;      // a label past the horizon goes back to the middle
                if (s.Kind == ShapeKind.Rect || s.Kind == ShapeKind.Ellipse || (s.Kind == ShapeKind.Highlight && !s.IsFocusPoly))
                {
                    // a box seen at an angle has slanted sides on the flat picture: it becomes an outline of its own
                    if (s.Pts.Count < 2) return null;
                    c.Pts = Outline(s);
                    c.Angle = 0f;
                    if (s.Kind == ShapeKind.Highlight) c.Form = (int)HighlightForm.Perimeter;
                    else { c.Kind = ShapeKind.Polygon; c.Mode = c.Form = c.HeadStart = c.HeadEnd = 0; }
                }
                // a filled area may hide something: past the horizon it cannot be measured, but its fill stays
                Predicate<PointF> beyond = p => W(p) < near;
                if (s.Kind == ShapeKind.Area && s.FillOpacity > 0 && (s.Pts.Exists(beyond) || (s.Holes != null && s.Holes.Exists(h => h.Exists(beyond)))))
                {
                    c.Kind = ShapeKind.Polygon; c.Mode = c.Form = c.HeadStart = c.HeadEnd = 0;
                }
                if (c.Kind == ShapeKind.Polygon || c.IsFocusPoly || c.Kind == ShapeKind.Line || c.Kind == ShapeKind.Arrow || c.Kind == ShapeKind.Freehand)
                {
                    bool closed = c.IsPoly && !c.IsOpenPath;
                    c.Pts = Clip(c.Pts, closed);
                    if (c.Pts.Count < Math.Min(s.Pts.Count, closed ? 3 : 2)) return null;
                    // a thick line can hide something too: it grows with the picture under it
                    if (c.Kind != ShapeKind.Arrow && c.Kind != ShapeKind.Highlight) c.Width = (float)Math.Min(200, c.Width * Stretch(c.Pts, closed));
                    if (c.Holes != null)
                    {
                        c.Holes = c.Holes.ConvertAll(h => Clip(h, true)).FindAll(h => h.Count >= 3);
                        if (c.Holes.Count == 0) c.Holes = null;
                    }
                    c.MapPoints(Map);
                    return c;
                }
                bool cover = s.Kind == ShapeKind.Text && s.FillOpacity > 0;
                if (cover || (s.IsBox && s.Kind != ShapeKind.Stamp && s.Pts.Count >= 2))
                {
                    RectangleF r = ShapeOps.LocalRect(s);
                    PointF mid = Geo.Center(r);
                    List<PointF> box = Clip(new List<PointF> { Geo.Rot(new PointF(r.Left, r.Top), mid, s.Angle), Geo.Rot(new PointF(r.Right, r.Top), mid, s.Angle),
                                                               Geo.Rot(new PointF(r.Right, r.Bottom), mid, s.Angle), Geo.Rot(new PointF(r.Left, r.Bottom), mid, s.Angle) }, true);
                    if (box.Count < 3) return null;
                    // the smallest box, turned as before, round where its corners went
                    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                    foreach (PointF p in box)
                    {
                        PointF t = Geo.Rot(Map(p), PointF.Empty, -s.Angle);
                        x0 = Math.Min(x0, t.X); y0 = Math.Min(y0, t.Y); x1 = Math.Max(x1, t.X); y1 = Math.Max(y1, t.Y);
                    }
                    PointF at = Geo.Rot(new PointF((x0 + x1) / 2f, (y0 + y1) / 2f), PointF.Empty, s.Angle);
                    float hw = (x1 - x0) / 2f, hh = (y1 - y0) / 2f;
                    if (cover)
                    {
                        float k = (float)Stretch(box, true);
                        c.FontSize = Math.Min(1000f, s.FontSize * k);
                        c.Landing = s.Landing * k;
                        hw = Math.Max(hw, r.Width * k / 2f + 1f);        // the words keep their line breaks
                    }
                    List<PointF> np = new List<PointF> { new PointF(at.X - hw, at.Y - hh), new PointF(at.X + hw, at.Y + hh) };
                    for (int i = 2; i < s.Pts.Count; i++) np.Add(W(s.Pts[i]) >= near ? Map(s.Pts[i]) : at);      // a bubble's tip
                    c.Pts = np;
                    return c;
                }
                List<PointF> all = s.Rotatable ? new List<PointF> { ShapeOps.Center(s) } : new List<PointF>(s.Pts);
                if (!s.Rotatable && s.Holes != null) foreach (List<PointF> h in s.Holes) all.AddRange(h);
                if (all.Exists(p => W(p) < near)) return null;          // cutting a measurement would change its value
                ShapeOps.Transform(c, Map, 0f, false);
                return c;
            }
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

        // ---------- Adjust on pasted pictures ----------
        /// <summary>The pasted pictures that Adjust changes: the selection, when it holds nothing else. Empty = the whole picture.</summary>
        internal List<Shape> SelectedPictures()
        {
            List<Shape> s = SelInOrder();
            return s.TrueForAll(x => x.Kind == ShapeKind.Image && x.Img != null && x.Pts.Count >= 2) ? s : new List<Shape>();
        }

        bool IsGrayPicture(Shape s) { GrayOf g; return grays.TryGetValue(s.Img, out g); }
        internal static bool HasBorder(Shape s) { return s.Width > 0 && s.StrokeOpacity > 0; }

        /// <summary>One Adjust command on pasted pictures. Border, shadow and grayscale are switches: once all have it, it goes.</summary>
        bool PictureOp(List<Shape> pics, string op)
        {
            pics = pics.FindAll(x => !x.Locked);
            if (pics.Count == 0) { if (Message != null) Message("Locked – it cannot be moved, resized or deleted"); return false; }
            bool gray = pics.TrueForAll(IsGrayPicture), border = pics.TrueForAll(HasBorder), shadow = pics.TrueForAll(x => x.Shadow);
            // always a new bitmap: undo steps and copies still show the old one. All made first: too big = nothing has changed
            Func<Shape, Func<Bitmap, Bitmap>> change = s =>
            {
                if (op != "torn") return Effects.Turn(op);
                float shown = Math.Max(1f, Math.Abs(s.Pts[1].X - s.Pts[0].X));
                // a big photo shown small gets bigger teeth, so they can be seen
                return b => { using (Bitmap c = Effects.To32(b)) return Effects.TornEdge(c, Math.Max(1f, c.Width / shown)); };
            };
            List<Bitmap> made = pics.ConvertAll(s =>
            {
                GrayOf was;
                bool isGray = grays.TryGetValue(s.Img, out was);
                if (op == "gray" && isGray) return gray ? was.Colour() : s.Img;
                Func<Bitmap, Bitmap> fx = op == "gray" ? Effects.Grayscale : change(s);
                if (fx == null) return s.Img;
                Bitmap nb = fx(s.Img);
                if (op == "gray") grays.Add(nb, new GrayOf { From = s.Img }); else if (isGray) grays.Add(nb, was.Then(fx));
                return nb;
            });
            PushUndo(Snapshot());
            for (int i = 0; i < pics.Count; i++)
            {
                Shape s = pics[i];
                s.Img = made[i];
                if (op == "shadow") s.Shadow = !shadow;
                else if (op == "border" && (border || !HasBorder(s))) { s.Width = border ? 0 : 4; s.Stroke = Color.FromArgb(70, 70, 70); s.StrokeOpacity = 100; }
                else if (op == "fliph" || op == "flipv") s.Angle = Geo.NormAngle(-s.Angle);
                else if (op == "rotcw" || op == "rotccw")      // the picture itself turns, so its box only swaps width and height
                {
                    RectangleF r = Geo.Rect(s.Pts[0], s.Pts[1]);
                    PointF c = Geo.Center(r);
                    s.Pts[0] = new PointF(c.X - r.Height / 2, c.Y - r.Width / 2);
                    s.Pts[1] = new PointF(c.X + r.Height / 2, c.Y + r.Width / 2);
                }
                s.ClearCache();
            }
            FireDoc(); FireSel(); Invalidate();
            return true;
        }

        // ---------- Chain dimensions ----------
        public bool ChainDims;

        /// <summary>Chain on: after a dimension is placed, the next one starts at its end point (same style).</summary>
        void ChainNext(Shape c)
        {
            if (!ChainDims || c.Kind != ShapeKind.Dimension || creating != null || c.Pts.Count < 2) return;
            if (c != chainOf)
            {
                chainDir = c == placing && dimWant < 3 ? dimWant : c.DimDir;
                if (c.Pts.Count > 2) chainRow = c.Pts[2]; else chainDir = 0;
            }
            creating = ChainStart(c);
            creating.DimDir = chainDir;      // a piece straight up has no width and is aligned: the one after it is level again
            chainOf = chainDir > 0 ? creating : null;
        }

        Shape chainOf;          // the dimension being drawn that goes in the same row as the one before (level and upright ones)
        PointF chainRow;
        int chainDir;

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
            if (s == null || s.Locked || s.Pts.Count < 2 || IsFillShape(s)) return false;
            return s.IsPoly || s.Kind == ShapeKind.Line || s.Kind == ShapeKind.Arrow || IsPlainBox(s) || ((s.Kind == ShapeKind.Arc || s.Kind == ShapeKind.Radius) && s.Pts.Count >= 3);
        }

        /// <summary>Drawn as a box, oval or cloud between two corners (not a text box, stamp or picture).</summary>
        static bool IsPlainBox(Shape s)
        {
            return s.Kind == ShapeKind.Rect || s.Kind == ShapeKind.Ellipse || s.Kind == ShapeKind.Cloud || s.Kind == ShapeKind.Pixelate || (s.Kind == ShapeKind.Highlight && !s.IsFocusPoly);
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
            PointF[][] cut = new PointF[n][];        // the two points that take the place of a very sharp corner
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
                double sx = (double)n0.X + n1.X, sy = (double)n0.Y + n1.Y;
                double dot = (double)n0.X * n1.X + (double)n0.Y * n1.Y, cross = (double)n0.Y * n1.X - (double)n0.X * n1.Y;
                double k = dot < 0 ? cross * cross / (1 - dot) : 1 + dot;                   // 1 + cos(turn), exact for needles too
                bool sharp = k < 0.125;                                                     // the mitre is longer than 4 × d (a corner under 29°)
                if (sharp && cross * dd <= 0)
                {
                    // on the outer side: both edges stay parallel and are cut straight across, 4 × d from the corner
                    double e = Math.Abs(dd) * (4 - Math.Sqrt(k / 2)) / Math.Sqrt(1 - k / 2);
                    cut[i] = new[] { new PointF((float)(p.X + n0.X * dd - n0.Y * e), (float)(p.Y + n0.Y * dd + n0.X * e)),
                                     new PointF((float)(p.X + n1.X * dd + n1.Y * e), (float)(p.Y + n1.Y * dd - n1.X * e)) };
                }
                if (k < 1e-8) { res.Add(new PointF(p.X + n1.X * dd, p.Y + n1.Y * dd)); continue; }      // a hairpin: keep to one edge
                double m = sharp && !closed ? 4 / Math.Sqrt(2 * k) : 1 / k;                 // an open line has no edges to drop: not further than 4 × d
                res.Add(new PointF((float)(p.X + sx * dd * m), (float)(p.Y + sy * dd * m)));
            }
            if (!closed) return CutCorners(res, cut);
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
            res = CutCorners(res, cut);
            return SelfCrosses(res) ? null : res;        // two parts ran through each other (a narrow neck)
        }

        static List<PointF> CutCorners(List<PointF> pts, PointF[][] cut)
        {
            List<PointF> r = new List<PointF>();
            for (int i = 0; i < pts.Count; i++) if (cut[i] != null) r.AddRange(cut[i]); else r.Add(pts[i]);
            return r;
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

        /// <summary>A copy of 's' offset by px pixels, with the openings that still fit ('lost' = those left out); null when it cannot be done.</summary>
        internal static Shape OffsetCopy(Shape s, bool closed, double px, out int lost)
        {
            lost = 0;
            Shape c = s.Clone();
            c.Locked = false; c.LabelOffset = PointF.Empty;
            PointF o; float rad;
            if (s.Kind == ShapeKind.Arc || s.Kind == ShapeKind.Radius)
            {
                // the same centre and sweep, another radius
                if (!Geo.Circle3(s.Pts[0], s.Pts[1], s.Pts[2], out o, out rad) || rad + px < 1) return null;
                float k = (float)((rad + px) / rad);
                c.MapPoints(p => new PointF(o.X + (p.X - o.X) * k, o.Y + (p.Y - o.Y) * k));
                return c;
            }
            if (IsPlainBox(s) && !(s.Kind == ShapeKind.Highlight && (s.Form == (int)HighlightForm.Triangle || s.Form == (int)HighlightForm.Diamond)))
            {
                // shortcut: a true parallel of an oval is not quite an oval; exact for circles, close for the rest
                RectangleF r = Geo.Rect(s.Pts[0], s.Pts[1]);
                r.Inflate((float)px, (float)px);
                if (r.Width < 1 || r.Height < 1) return null;
                c.Pts = new List<PointF> { r.Location, new PointF(r.Right, r.Bottom) };
                if (s.Kind == ShapeKind.Cloud) { c.Mode = (int)CloudCallout.None; c.Text = ""; }      // the callout stays with the first cloud
            }
            else
            {
                List<PointF> np = OffsetPath(IsPlainBox(s) ? Flattener.Outline(s) : s.Pts, closed, px);
                if (np == null) return null;
                c.Pts = np;
                if (IsPlainBox(s)) { c.Form = (int)HighlightForm.Perimeter; c.Angle = 0; }     // a triangle or diamond
            }
            if (s.Holes == null) return c;
            c.Holes = new List<List<PointF>>();
            List<PointF> edge = ClosedOutline(c) ?? c.Pts;
            foreach (List<PointF> h in s.Holes)
                if (Measure.CutoutProblem(edge, c.Holes, h) == null) c.Holes.Add(new List<PointF>(h)); else lost++;
            if (c.Holes.Count == 0) c.Holes = null;
            return c;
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
            int lost;
            Shape c = OffsetCopy(s, closed, v / Scale.Upp, out lost);
            if (c == null) { if (Message != null) Message(closed && v < 0 ? "Too far inside – the shape would vanish" : "This shape cannot be offset"); return; }
            if (NotShown(c)) { if (Message != null) Message("Not copied – the copy would lie outside the locked picture"); return; }
            AddShape(c, true);
            if (lost > 0 && Message != null) Message(string.Format(Lang.T("{0} opening(s) do not fit the copy and were left out"), lost));
        }

        // ---------- Align parallel ----------
        Shape alignShape;               // the shape waiting to be turned (null = not picking)
        PointF[] alignSide, alignTo;    // its side, and the side under the pointer
        bool clickTaken;              // the last click is used up: a second one right after it (a double-click) does nothing
        bool skipUp;                  // the mouse button now down is dealt with: its release does nothing
        internal bool Aligning { get { return alignShape != null; } }

        static bool CanAlign(Shape s)
        {
            float any = float.MaxValue;
            return s != null && !s.Locked && !IsFillShape(s) && (s.Kind == ShapeKind.Line || s.Kind == ShapeKind.Arrow || s.Kind == ShapeKind.Rect || s.Kind == ShapeKind.Highlight || s.IsPoly) &&
                   s.Pts.Count > 0 && NearestSide(s, s.Pts[0], ref any) != null;
        }

        /// <summary>Whether e is one of the short pieces of a curve: it runs on smoothly at both ends and is no longer than the pieces beside it.</summary>
        static bool OnCurve(List<PointF[]> all, PointF[] e)
        {
            PointF[] a = all.Find(x => x[1] == e[0]), b = all.Find(x => x[0] == e[1]);
            if (a == null || b == null || Geo.Dist(e[0], e[1]) > 3f * Math.Max(Geo.Dist(a[0], a[1]), Geo.Dist(b[0], b[1]))) return false;
            foreach (PointF[] n in new[] { a, b })
            {
                double ux = e[1].X - e[0].X, uy = e[1].Y - e[0].Y, vx = n[1].X - n[0].X, vy = n[1].Y - n[0].Y;
                if (Math.Abs(Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy)) > 25 * Math.PI / 180) return false;
            }
            return true;
        }

        /// <summary>The straight side of s nearest to p (not shorter than a pixel), or null.</summary>
        static PointF[] NearestSide(Shape s, PointF p, ref float reach)
        {
            PointF[] best = null;
            List<PointF[]> all = Segments(s);
            List<PointF> o = s.Kind == ShapeKind.Highlight ? ClosedOutline(s) : null;      // a focus gives no snap lines, but it has sides
            for (int i = 0; o != null && i < o.Count; i++) all.Add(new[] { o[i], o[(i + 1) % o.Count] });
            foreach (PointF[] e in all)
            {
                float d = Geo.SegDist(p, e[0], e[1]);
                if (d > reach || Geo.Dist(e[0], e[1]) < 1f || ((o != null || s.Holes != null) && OnCurve(all, e))) continue;
                reach = d; best = e;
            }
            return best;
        }

        /// <summary>The side of another shape under p, or null.</summary>
        PointF[] SideAt(PointF p)
        {
            float reach = Tol + 2f * Dpi / Zoom;
            PointF[] best = null;
            foreach (Shape s in Shapes)
                if (s != alignShape && !NotShown(s)) best = NearestSide(s, p, ref reach) ?? best;
            return best;
        }

        /// <summary>1.6: turns s so its side nearest to ip becomes parallel to the side clicked next.</summary>
        internal void BeginAlign(Shape s, PointF ip)
        {
            if (!CanAlign(s)) return;
            EndTextEdit(true);
            float any = float.MaxValue;
            alignSide = NearestSide(s, ip, ref any);
            if (alignSide == null) return;
            alignShape = s; alignTo = null;
            FireState(); Invalidate();
        }

        void EndAlign()
        {
            if (alignShape == null) return;
            alignShape = null; alignTo = null;
            Cursor = Cursors.Default;
            FireState(); Invalidate();
        }

        /// <summary>The second click. touch = the turned shape also moves straight across until its side lies on the line clicked.</summary>
        internal void AlignClick(PointF ip, bool touch)
        {
            PointF[] to = SideAt(ip);
            if (to == null) { if (Message != null) Message("Click a straight line or side of another shape (Esc cancels)"); return; }
            Shape s = alignShape;
            clickTaken = true;
            PointF pivot = Geo.Mid(alignSide[0], alignSide[1]);
            double tx = to[1].X - to[0].X, ty = to[1].Y - to[0].Y, len = Math.Sqrt(tx * tx + ty * ty);
            double deg = (Math.Atan2(ty, tx) - Math.Atan2(alignSide[1].Y - alignSide[0].Y, alignSide[1].X - alignSide[0].X)) * 180.0 / Math.PI;
            deg -= 180.0 * Math.Round(deg / 180.0);        // the short way round: a line has no direction
            double off = touch ? ((to[0].X - pivot.X) * -ty + (to[0].Y - pivot.Y) * tx) / len : 0;
            EndAlign();
            if (Math.Abs(deg) < 0.001 && Math.Abs(off) < 0.01) { if (Message != null) Message("Already lined up"); return; }
            PushUndo(Snapshot());
            Turn(s, pivot, (float)deg);
            s.Offset((float)(-ty / len * off), (float)(tx / len * off));
            s.ClearCache();
            if (!touch || NotShown(s)) KeepInside(new List<Shape> { s });      // pulled back in, it would leave the line it has to lie on
            FireDoc(); FireSel(); Invalidate();
        }

        internal static void Turn(Shape s, PointF pivot, float deg)
        {
            if (s.Rotatable) ShapeOps.Transform(s, p => Geo.Rot(p, pivot, deg), deg, false);      // a box keeps its corners and has an angle of its own
            else s.MapPoints(p => Geo.Rot(p, pivot, deg));
        }

        void DrawAlign(Graphics g)
        {
            using (Pen p = new Pen(Color.FromArgb(40, 190, 70), 3f * Dpi)) g.DrawLine(p, ToScr(alignSide[0]), ToScr(alignSide[1]));
            if (alignTo != null) using (Pen p = new Pen(Color.FromArgb(255, 150, 0), 3f * Dpi)) g.DrawLine(p, ToScr(alignTo[0]), ToScr(alignTo[1]));
        }

        // ---------- Subtract ----------
        /// <summary>The outline of a closed shape as drawn (curves as short straight pieces, the first point not repeated); null for the rest.</summary>
        static List<PointF> ClosedOutline(Shape s)
        {
            if (s.IsPoly) return s.IsOpenPath || s.Pts.Count < 3 ? null : new List<PointF>(s.Pts);
            if (s.Pts.Count < 2) return null;
            if (s.Kind == ShapeKind.Rect || s.Kind == ShapeKind.Ellipse || s.Kind == ShapeKind.Highlight) return Flattener.Outline(s, 0.03f);
            if (s.Kind != ShapeKind.Cloud && s.Kind != ShapeKind.Arc && s.Kind != ShapeKind.Radius && s.Kind != ShapeKind.Freehand) return null;
            List<PointF> e = SnapOutline(s);
            if (e == null || e.Count < 4 || Geo.Dist(e[0], e[e.Count - 1]) > 1f) return null;       // an open arc or stroke
            e.RemoveAt(e.Count - 1);
            return e;
        }

        bool CanSubtract { get { return Sel.Count >= 2 && Sel.Exists(OpenToCutouts) && Sel.TrueForAll(x => !x.Locked && ClosedOutline(x) != null); } }

        /// <summary>The closed shapes wholly inside the biggest selected area, polygon or focus become openings in it: all of them, or none.</summary>
        public void SubtractSelection()
        {
            if (!CanSubtract)
            {
                if (Message != null) Message("Select an area, polygon or focus, and closed shapes inside it");
                return;
            }
            Shape outer = null;
            double biggest = -1;
            foreach (Shape s in Sel)
            {
                double size = OpenToCutouts(s) ? Math.Abs(Geo.SignedArea(ClosedOutline(s))) : -1;
                if (size > biggest) { biggest = size; outer = s; }
            }
            List<Shape> inner = Sel.FindAll(x => x != outer);
            List<PointF> edge = ClosedOutline(outer);
            List<List<PointF>> holes = new List<List<PointF>>(outer.Holes ?? new List<List<PointF>>());
            foreach (Shape s in inner)
            {
                List<PointF> cut = ClosedOutline(s);
                string wrong = s.Holes != null && s.Holes.Count > 0 ? "The inner shape has openings of its own – remove them first (right-click → Remove cut-outs)"
                             : Measure.CutoutProblem(edge, holes, cut);
                if (wrong != null)
                {
                    if (Message != null) Message(wrong);
                    return;
                }
                holes.Add(cut);
            }
            PushUndo(Snapshot());
            outer.Holes = holes;
            outer.ClearCache();
            Shapes.RemoveAll(inner.Contains);
            Selected = outer;
            FireDoc(); FireSel(); Invalidate();
            if (Message != null) Message("Subtracted – the inner shapes are now openings (Ctrl+Z undoes it)");
        }

        // ---------- Lock icon on the canvas ----------
        /// <summary>Where the padlock of the selected shapes is (screen); empty while it is not shown.</summary>
        internal RectangleF LockIcon()
        {
            if (tool != Tool.Select || Sel.Count == 0 || Image == null || editBox != null || matchSource != null || perspPts != null || alignShape != null || dragH.HasValue || (dragBody && changedDuringDrag) || marquee) return RectangleF.Empty;
            RectangleF b = GroupBounds(Sel);
            PointF a = ToScr(b.Location), c = ToScr(new PointF(b.Right, b.Bottom));
            float rs = RulerSize, d = 22f * Dpi, gap = 13f * Dpi;
            if (c.X < rs || c.Y < rs || a.X > Width || a.Y > Height) return RectangleF.Empty;       // scrolled out of view
            // above the middle of the shape, beside the green rotate knob when there is one (a locked shape hides its knob: same place)
            float mid = (a.X + c.X) / 2f, x = mid - d / 2f, y = a.Y - gap - d;
            if (Sel.Count == 1)
            {
                Shape free = Selected.Clone();
                free.Locked = false;
                foreach (Handle h in ShapeOps.Handles(free, RotDist))
                    if (h.Kind == HKind.Rotate) { PointF k = ToScr(h.Pos); mid = k.X; x = mid + gap; y = k.Y - d / 2f; }
            }
            if (y < rs + 2) x = mid + gap;       // no room above: clear of the middle handle
            return new RectangleF(Math.Max(rs + 2, Math.Min(Width - 2 - d, x)), Math.Max(rs + 2, Math.Min(Height - 2 - d, y)), d, d);
        }

        void DrawLockIcon(Graphics g)
        {
            RectangleF r = LockIcon();
            if (r.IsEmpty) return;
            bool locked = Sel.TrueForAll(x => x.Locked);
            Color ink = locked ? Color.FromArgb(200, 70, 0) : Color.FromArgb(0, 120, 215);
            g.FillEllipse(Brushes.White, r);
            using (Pen p = new Pen(ink, 1.2f * Dpi)) g.DrawEllipse(p, r);
            System.Drawing.Drawing2D.GraphicsState st = g.Save();
            float k = r.Width * 0.58f / 16f;
            g.TranslateTransform(r.X + r.Width * 0.21f, r.Y + r.Height * 0.18f);
            g.ScaleTransform(k, k);
            Icons.Padlock(g, ink, !locked);
            g.Restore(st);
        }

        // ---------- Dimension of a shape already drawn ----------
        Shape dimOf;            // Dimension tool: what a click here (without a drag) adds
        bool dimPicked;

        /// <summary>A click measures the shape under it, unless it starts on an exact point (an end, a crossing, a centre, a guide), Alt is held or Chain is on.</summary>
        bool PickToMeasure()
        {
            return !ChainDims && (ModifierKeys & Keys.Alt) == 0 && (!snapPt.HasValue || snapKind == SnapKind.Mid || snapKind == SnapKind.Quad || snapKind == SnapKind.Nearest);
        }

        /// <summary>The measurement of the line, side, circle or arc under ip: a dimension beside a straight piece, a radius shape on a round one; null when there is none.</summary>
        internal Shape DimensionFor(PointF ip)
        {
            float ends = 9f * Dpi / Zoom;
            for (int i = Shapes.Count - 1; i >= 0; i--)
            {
                Shape s = Shapes[i];
                if (NotShown(s) || s.IsMarkerPen || s.Kind == ShapeKind.Dimension || s.Kind == ShapeKind.Angle || s.Kind == ShapeKind.Radius) continue;
                float tol = Tol + s.Width / 2f;
                if (s.Kind == ShapeKind.Ellipse || s.Kind == ShapeKind.Arc)
                {
                    PointF o; float rad;
                    List<PointF> pts;
                    if (s.Kind == ShapeKind.Ellipse)
                    {
                        RectangleF r = Geo.Rect(s.Pts[0], s.Pts[1]);
                        if (Math.Abs(r.Width - r.Height) > Math.Max(1f, r.Width * 0.01f)) continue;      // an oval has no one radius
                        o = Geo.Center(r); rad = (r.Width + r.Height) / 4f;
                        float far = Geo.Dist(o, ip);
                        if (far < 1f || Math.Abs(far - rad) > tol) continue;
                        float ux = (ip.X - o.X) / far * rad, uy = (ip.Y - o.Y) / far * rad;
                        PointF back = new PointF(o.X - ux, o.Y - uy);
                        pts = new List<PointF> { back, new PointF(o.X + ux, o.Y + uy), back };
                    }
                    else
                    {
                        if (s.Pts.Count < 3 || !Geo.Circle3(s.Pts[0], s.Pts[1], s.Pts[2], out o, out rad)) continue;
                        List<PointF> e = SnapOutline(s);
                        bool on = false;
                        for (int j = 0; j + 1 < e.Count; j++) on |= Geo.SegDist(ip, e[j], e[j + 1]) <= tol;
                        if (!on) continue;
                        pts = new List<PointF>(s.Pts);
                    }
                    Shape m = NewShape(Tool.Radius, pts[0]);
                    m.Pts = pts;
                    if (s.Width > 0 && s.StrokeOpacity > 0) { m.Stroke = s.Stroke; m.Width = s.Width; }      // drawn over the shape: keep its look
                    return m;
                }
                foreach (PointF[] e in Segments(s))
                {
                    PointF a = e[0], b = e[1];
                    if (Geo.SegDist(ip, a, b) > tol || Geo.Dist(ip, a) <= ends || Geo.Dist(ip, b) <= ends) continue;
                    // beside the line: above it (left of an upright one), or outside a closed shape
                    float len = Geo.Dist(a, b);
                    if (len < 1f) continue;
                    float nx = (b.Y - a.Y) / len, ny = -(b.X - a.X) / len;
                    if (ny > 0.001f || (Math.Abs(ny) <= 0.001f && nx > 0)) { nx = -nx; ny = -ny; }
                    PointF mid = Geo.Mid(a, b);
                    List<PointF> edge = ClosedOutline(s);
                    if (edge != null && Geo.InPolygon(new PointF(mid.X + nx, mid.Y + ny), edge)) { nx = -nx; ny = -ny; }
                    Shape d = NewShape(Tool.Dimension, a);
                    float off = Math.Max(24f * Dpi / Zoom, d.FontSize * 1.6f);
                    d.Pts.Add(b);
                    d.DimDir = d.DimDir == 3 ? 0 : Geo.DimDirFor(d.DimDir, a, b, a);
                    Func<float, PointF> line = o => d.DimDir == 1 ? new PointF(a.X, ny * o <= 0 ? Math.Min(a.Y, b.Y) - Math.Abs(o) : Math.Max(a.Y, b.Y) + Math.Abs(o))
                                                  : d.DimDir == 2 ? new PointF(nx * o <= 0 ? Math.Min(a.X, b.X) - Math.Abs(o) : Math.Max(a.X, b.X) + Math.Abs(o), a.Y)
                                                  : new PointF(a.X + nx * o, a.Y + ny * o);
                    if (LockInside && !KeepArea.Contains(line(off))) off = -off;      // no room on that side
                    d.Pts.Add(Keep(line(off)));
                    return d;
                }
            }
            return null;
        }
    }
}
