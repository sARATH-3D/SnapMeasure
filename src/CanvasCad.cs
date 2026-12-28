using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SnapMeasure
{
    // 1.6: AutoCAD habits – window and crossing selection, move and copy from a base point, quick distance, mid between 2 points
    public partial class Canvas
    {
        // ---------- box selection: to the right = window (wholly inside), to the left = crossing (touched) ----------
        /// <summary>For the status bar: 0 = no box, 1 = window, 2 = crossing.</summary>
        internal int BoxSelect { get { return !marquee ? 0 : marqB.X < marqA.X ? 2 : 1; } }

        /// <summary>The lines of a shape as drawn; curves as short pieces. Value boxes do not count.</summary>
        static List<PointF[]> DrawnLines(Shape s)
        {
            List<List<PointF>> paths = new List<List<PointF>>();
            Action<IEnumerable<PointF>, bool> path = (p, closed) => { List<PointF> l = new List<PointF>(p); if (closed) l.Add(l[0]); paths.Add(l); };
            Action<RectangleF> box = r => path(new[] { r.Location, new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom) }, true);
            List<PointF> round = s.Kind == ShapeKind.Dimension || s.IsFocusPoly ? null : SnapOutline(s);
            if (s.Kind == ShapeKind.Dimension && s.Pts.Count >= 2)
            {
                PointF a, b, n; float d;
                Geo.Dim(s, out a, out b, out n, out d);
                path(new[] { s.Pts[0], a, b, s.Pts[1] }, false);
            }
            else if (s.Kind == ShapeKind.Bubble && s.Pts.Count >= 2)
            {
                using (GraphicsPath gp = Renderer.BubblePath(Geo.Rect(s.Pts[0], s.Pts[1]), s.Pts.Count > 2 ? (PointF?)s.Pts[2] : null)) { gp.Flatten(); path(gp.PathPoints, true); }      // with its tail
            }
            else if (round != null) path(round, false);
            else if (s.Kind == ShapeKind.Freehand || s.IsFocusPoly) path(s.Pts, s.IsFocusPoly);
            else if (s.Kind == ShapeKind.Highlight && s.Pts.Count >= 2) path(Flattener.Outline(s, 0.3f), true);
            else if (s.Kind == ShapeKind.Text && (s.FillOpacity > 0 || (s.IsLeader ? s.Frame : s.Width > 0)))
            {
                RectangleF r = ShapeOps.LocalRect(s);      // the frame is drawn a little outside the text
                PointF c = Geo.Center(r);
                float w = s.IsLeader ? Math.Max(1f, s.Width) : s.Width;
                if (Renderer.IsCloudStyle(s) && w > 0)
                {
                    r.Inflate(4f + w / 2f, 2f + w / 2f);
                    using (GraphicsPath gp = Renderer.CloudPath(r, w)) { gp.Flatten(); path(gp.PathPoints, true); }      // the scallops
                }
                else { r.Inflate(4f + w, 2f + w); box(r); }
                paths[0] = paths[0].ConvertAll(p => Geo.Rot(p, c, s.Rotatable ? s.Angle : 0f));
            }
            else if (s.Kind == ShapeKind.Text || (s.IsBox && s.Pts.Count >= 2)) path(ShapeOps.Outline(s), true);
            else box(ShapeOps.Bounds(s));
            if (s.Kind == ShapeKind.Cloud && s.Mode != (int)CloudCallout.None && s.Pts.Count >= 3) { box(Renderer.CalloutRect(s)); path(Renderer.CalloutLine(s), false); }
            if (s.IsLeader && s.Pts.Count > 2) path(Renderer.LeaderPath(s), false);
            if (s.Holes != null) foreach (List<PointF> h in s.Holes) if (h.Count > 0) path(h, true);
            List<PointF[]> lines = new List<PointF[]>();
            foreach (List<PointF> p in paths)
            {
                if (p.Count == 1) lines.Add(new[] { p[0], p[0] });
                for (int i = 0; i + 1 < p.Count; i++) lines.Add(new[] { p[i], p[i + 1] });
            }
            return lines;
        }

        /// <summary>Whether a box drawn from a to b selects the shape.</summary>
        internal static bool BoxTakes(Shape s, PointF a, PointF b)
        {
            RectangleF r = Geo.Rect(a, b);
            Predicate<PointF> inside = p => p.X >= r.Left && p.X <= r.Right && p.Y >= r.Top && p.Y <= r.Bottom;
            List<PointF[]> lines = DrawnLines(s);
            if (b.X >= a.X) return lines.TrueForAll(l => inside(l[0]) && inside(l[1]));
            PointF tl = r.Location, tr = new PointF(r.Right, r.Top), br = new PointF(r.Right, r.Bottom), bl = new PointF(r.Left, r.Bottom);
            return lines.Exists(l => inside(l[0]) || inside(l[1]) || Cross(l[0], l[1], tl, tr).HasValue || Cross(l[0], l[1], tr, br).HasValue ||
                                     Cross(l[0], l[1], br, bl).HasValue || Cross(l[0], l[1], bl, tl).HasValue);
        }

        void DrawBoxSelect(Graphics g)
        {
            RectangleF r = Geo.Rect(ToScr(marqA), ToScr(marqB));
            bool crossing = BoxSelect == 2;
            Color c = crossing ? Color.FromArgb(0, 160, 60) : Color.FromArgb(0, 120, 215);
            using (SolidBrush br = new SolidBrush(Color.FromArgb(45, c))) g.FillRectangle(br, r);
            using (Pen p = new Pen(c, 1f)) { if (crossing) p.DashStyle = DashStyle.Dash; g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height); }
        }

        // ---------- move and copy from a base point: tools with two clicks, like a line ----------
        static bool IsBaseTool(Tool t) { return t == Tool.MoveBase || t == Tool.CopyBase; }
        /// <summary>Two clicks that draw no shape of their own.</summary>
        static bool IsHelper(Tool t) { return IsBaseTool(t) || t == Tool.Dist; }
        int copies;                 // copies placed since the tool was started: Ctrl+Z takes them back one by one
        List<Shape> ghosts;         // what follows the pointer, where the shapes are now; null = make them again

        internal void BeginBase(bool copy)
        {
            string no = Sel.Count == 0 ? "Select the shapes first" : !copy && Sel.TrueForAll(x => x.Locked) ? "Locked shapes cannot be moved – unlock them first" : null;
            if (no != null) { if (Message != null) Message(no); return; }
            CurrentTool = copy ? Tool.CopyBase : Tool.MoveBase;
            copies = 0; ghosts = null;
            Focus();
            FireState();
        }

        List<Shape> BaseShapes()
        {
            List<Shape> l = SelInOrder();
            return tool == Tool.CopyBase ? l : l.FindAll(x => !x.Locked);
        }

        Shape Copied(Shape s, float dx, float dy)
        {
            Shape c = s.Clone();
            c.Locked = false;
            CopiedOrigin(c);
            c.Offset(dx, dy);
            return c;
        }

        /// <summary>The move from the base point to the pointer, shortened to stay inside a locked picture. Shapes move whole, a leader with its tip.</summary>
        SizeF BaseMove(List<Shape> list, PointF from, PointF to)
        {
            SizeF d = new SizeF(to.X - from.X, to.Y - from.Y);
            return LockInside ? d + Pull(list, d.Width, d.Height, true) : d;
        }

        void PlaceBase(PointF from, PointF to)
        {
            List<Shape> list = BaseShapes();
            ClearMarked();
            clickTaken = true;
            if (list.Count == 0) { CurrentTool = Tool.Select; return; }      // deleted in the meantime
            SizeF d = BaseMove(list, from, to);
            DocState was = Snapshot();
            if (tool == Tool.CopyBase)
            {
                List<Shape> put = list.ConvertAll(x => Copied(x, d.Width, d.Height));
                if (put.TrueForAll(c => Shapes.Exists(x => SamePlace(x, c)))) { if (Message != null) Message("Not copied – the copy would lie exactly on top of the same shape"); }
                else
                {
                    Shapes.AddRange(put);
                    PushUndo(was);
                    copies++;
                    FireDoc();
                }
                creating = NewShape(tool, from);        // the next copy, from the same point
                creating.Pts.Add(to);
            }
            else
            {
                foreach (Shape s in list) { s.Offset(d.Width, d.Height); s.ClearCache(); }
                CurrentTool = Tool.Select;
                if (Moved(was)) { PushUndo(was); FireDoc(); }
            }
            FireSel(); FireState(); Invalidate();
        }

        /// <summary>Two of a kind on the same points: only one of them can be seen, both would be counted.</summary>
        static bool SamePlace(Shape a, Shape b)
        {
            if (a.Kind != b.Kind || a.Pts.Count != b.Pts.Count) return false;
            for (int i = 0; i < a.Pts.Count; i++) if (Geo.Dist(a.Pts[i], b.Pts[i]) > 0.5f) return false;
            return true;
        }

        void DrawGhosts(Graphics g)
        {
            if (ghosts == null) ghosts = BaseShapes().ConvertAll(x => tool == Tool.CopyBase ? Copied(x, 0, 0) : x.Clone());
            if (ghosts.Count == 0) return;
            SizeF d = BaseMove(ghosts, creating.Pts[0], creating.Pts[1]);
            GraphicsState st = g.Save();
            g.TranslateTransform(d.Width, d.Height);
            foreach (Shape s in ghosts)
            {
                if (s.Kind != ShapeKind.Highlight && s.Kind != ShapeKind.Pixelate) { Renderer.Draw(g, s, Image, Scale, null); continue; }
                // a focus or blur works on the picture under it: only its outline moves along
                using (Pen p = new Pen(Color.FromArgb(0, 120, 215), 1.5f / Zoom))
                {
                    p.DashStyle = DashStyle.Dash;
                    foreach (PointF[] l in DrawnLines(s)) g.DrawLine(p, l[0], l[1]);
                }
            }
            g.Restore(st);
        }

        /// <summary>A dashed helper line that is never part of the drawing (screen points).</summary>
        void HelperLine(Graphics g, PointF a, PointF b)
        {
            using (Pen under = new Pen(Color.FromArgb(200, Color.White), 3f * Dpi)) g.DrawLine(under, a, b);
            using (Pen p = new Pen(Color.FromArgb(0, 120, 215), 1.4f * Dpi)) { p.DashStyle = DashStyle.Dash; g.DrawLine(p, a, b); }
        }

        void DrawHelpers(Graphics g)
        {
            if (creating != null && IsHelper(tool)) HelperLine(g, ToScr(creating.Pts[0]), ToScr(creating.Pts[1]));
            if (measured != null)
            {
                PointF a = ToScr(measured[0]), b = ToScr(measured[1]);
                HelperLine(g, a, b);
                float r = 3f * Dpi;
                foreach (PointF q in new[] { a, b }) using (SolidBrush d = new SolidBrush(Color.FromArgb(0, 120, 215))) g.FillEllipse(d, q.X - r, q.Y - r, 2 * r, 2 * r);
                if (creating == null) ReadoutBox(g, MeasuredText + "\n" + Lang.T(DistHint), measured[1]);
            }
            if (m2p != 2) return;
            PointF one = ToScr(m2pFirst), two = ToScr(M2PSecond), mid = Geo.Mid(one, two);
            float k = 7f * Dpi;
            HelperLine(g, one, two);
            using (Pen p = new Pen(Color.FromArgb(230, 0, 150), 2f * Dpi)) { g.DrawLine(p, mid.X - k, mid.Y, mid.X + k, mid.Y); g.DrawLine(p, mid.X, mid.Y - k, mid.X, mid.Y + k); }
        }

        // ---------- quick distance: measures and leaves nothing behind ----------
        internal const string DistHint = "Click to measure again · Ctrl+C = copy value · Esc = done";
        PointF[] measured;          // the finished measurement on show; never part of the drawing, its undo steps or its files

        string DistText(PointF a, PointF b)
        {
            return Scale.Len(Geo.Dist(a, b)) + "  |  ΔX " + Scale.Num(b.X - a.X) + "  ΔY " + Scale.Num(a.Y - b.Y) + "  ∠ " + Geo.AngleDeg(a, b).ToString("N1") + "°";      // Y up, as in CAD
        }

        /// <summary>What the quick distance measured, or null.</summary>
        internal string MeasuredText { get { return measured == null ? null : DistText(measured[0], measured[1]); } }
        internal string MeasuredLength { get { return measured == null ? null : Scale.Len(Geo.Dist(measured[0], measured[1])); } }

        // ---------- mid between 2 points: one point for the tool in use ----------
        int m2p;                    // 0 = off, 1 = waits for the first point, 2 = for the second
        internal int MidOfTwo { get { return m2p; } }
        PointF m2pFirst;
        /// <summary>Where a click now would put the second point.</summary>
        internal PointF M2PSecond { get { return Keep(snapPt ?? mouseImg); } }
        PointF? forced;             // the middle, while it is handed to the tool as its click

        /// <summary>The tool in use places points by clicking (calibrating and clouds are drawn by dragging).</summary>
        bool TakesPoint { get { return Image != null && editBox == null && SnapTool && tool != Tool.Select && tool != Tool.Freehand && tool != Tool.Calibrate && tool != Tool.Cloud; } }

        internal void BeginM2P()
        {
            if (!TakesPoint) return;
            m2p = 1;
            typedFor = null;
            FireState(); InvalidateLight();
        }

        void EndM2P()
        {
            if (m2p == 0) return;
            m2p = 0;
            FireState(); InvalidateLight();
        }

        void M2PClick(MouseEventArgs e, PointF ip)
        {
            skipUp = clickTaken = true;
            if (e.Button != MouseButtons.Left) { EndM2P(); return; }
            PointF p = Snap(ip);
            if (m2p == 1) { m2pFirst = p; m2p = 2; FireState(); InvalidateLight(); return; }
            EndM2P();
            forced = Geo.Mid(m2pFirst, p);
            skipUp = false;
            // press and release at once: the real mouse is somewhere else, so its own release must not end the shape
            try { MouseDownCore(new MouseEventArgs(MouseButtons.Left, 1, e.X, e.Y, 0)); if (!skipUp) MouseUpCore(); }
            finally { forced = null; skipUp = clickTaken = true; }
        }

        /// <summary>Once a menu has closed. When its window went first (Windows ends the app with a menu open) there is nothing left to
        /// tidy, and BeginInvoke would crash.</summary>
        void AfterMenu(Action a) { if (IsHandleCreated) BeginInvoke(a); }

        void ShowSnapMenu(Point at)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Font = Native.UiFont("Segoe UI", 9f, Dpi);
            m.Items.Add(new ToolStripMenuItem("Mid between 2 points (M2P)", null, (s, e) => BeginM2P()));
            m.Closed += (s, e) => AfterMenu((Action)(() => { Font mf = m.Font; m.Dispose(); mf.Dispose(); }));
            Lang.Apply(m.Items);
            LastMenu = m;
            m.Show(this, at);
        }

        // "m2p" typed in the middle of a drawing. M alone is still the Area tool: it waits a moment for the 2
        System.Windows.Forms.Timer mTimer;
        bool mAlone;

        bool M2PKey(Keys k, string t)
        {
            if (k == Keys.M && t.Length == 0 && DynInput && TakesPoint && !mAlone && ModifierKeys == Keys.None)
            {
                SetTyped("m");
                if (mTimer == null) { mTimer = new System.Windows.Forms.Timer { Interval = 700 }; mTimer.Tick += (s, e) => MWaited(); }
                mTimer.Stop(); mTimer.Start();
                return true;
            }
            if (k == Keys.P && t == "m2") { SetTyped("m2p"); return true; }
            if (k == Keys.Enter && t == "m2p") { BeginM2P(); return true; }
            return false;
        }

        internal void MWaited()
        {
            mTimer.Stop();
            if (Typed != "m") return;
            typedFor = null; mAlone = true;
            try { OnKeyDown(new KeyEventArgs(Keys.M)); } finally { mAlone = false; }
        }

        // ---------- centre snap ----------
        /// <summary>The middle a shape can be snapped to: boxes, circles, ovals, arcs and closed outlines; null for the rest.</summary>
        internal static PointF? CentreOf(Shape s)
        {
            if (s.Kind == ShapeKind.Rect || s.Kind == ShapeKind.Ellipse || s.Kind == ShapeKind.Bubble || s.Kind == ShapeKind.Image) return ShapeOps.Center(s);
            PointF c; float rx, ry, turn; double start, sweep;
            if (s.Kind == ShapeKind.Arc || s.Kind == ShapeKind.Radius) return Round(s, out c, out rx, out ry, out turn, out start, out sweep) ? c : (PointF?)null;
            if (!LineSnapShape(s.Kind) || !s.IsPoly || s.IsOpenPath || s.Pts.Count < 3 || IsFillShape(s)) return null;
            // the centroid, worked out from the first corner so a small outline far from the picture's corner is exact
            double area = 0, x = 0, y = 0;
            PointF o = s.Pts[0];
            for (int i = 1; i + 1 < s.Pts.Count; i++)
            {
                double ax = s.Pts[i].X - o.X, ay = s.Pts[i].Y - o.Y, bx = s.Pts[i + 1].X - o.X, by = s.Pts[i + 1].Y - o.Y, t = ax * by - bx * ay;
                area += t; x += (ax + bx) * t; y += (ay + by) * t;
            }
            if (Math.Abs(area) < 1) return null;
            return new PointF((float)(o.X + x / (3 * area)), (float)(o.Y + y / (3 * area)));
        }
    }
}
