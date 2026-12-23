using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SnapMeasure
{
    // 1.4.4: snapping to drawn lines, typed length / angle, marker alignment, calibration check
    public partial class Canvas
    {
        internal enum SnapKind { None, End, Mid, Nearest, Perp, Intersect, Quad, Tan, Center }

        SnapKind snapKind;

        // ---------- snap to the lines you drew ----------
        /// <summary>Shapes whose lines or curves can be snapped to.</summary>
        static bool Geometry(ShapeKind k)
        {
            return LineSnapShape(k) || k == ShapeKind.Polygon || k == ShapeKind.Rect || k == ShapeKind.Ellipse || k == ShapeKind.Arc || k == ShapeKind.Radius ||
                   k == ShapeKind.Cloud || k == ShapeKind.Freehand;
        }

        /// <summary>A number, letter or symbol marker is being placed or dragged: it never snaps onto another marker.</summary>
        bool MarkerSnap { get { return tool == Tool.Counter || tool == Tool.Letter || tool == Tool.Symbol || (dragBody && markerDrag != null); } }

        static bool LineSnapShape(ShapeKind k)
        {
            return k == ShapeKind.Line || k == ShapeKind.Arrow || k == ShapeKind.Dimension || k == ShapeKind.Perimeter || k == ShapeKind.Polyline ||
                   k == ShapeKind.Area || k == ShapeKind.Angle || k == ShapeKind.Polygon;
        }

        /// <summary>Drawing or point-dragging with one of the tools that gets the object snaps.</summary>
        bool LineSnapOn
        {
            get
            {
                if (tool == Tool.Select)
                    return (dragBody && markerDrag != null) || (dragH.HasValue && Selected != null && (dragH.Value.Kind == HKind.HolePoint ||
                           (dragH.Value.Kind == HKind.Box && (Selected.Kind == ShapeKind.Rect || Selected.Kind == ShapeKind.Ellipse || Selected.Kind == ShapeKind.Cloud)) ||
                           (dragH.Value.Kind == HKind.Tail && Selected.IsLeader) ||
                           (dragH.Value.Kind == HKind.Point && (LineSnapShape(Selected.Kind) || Selected.Kind == ShapeKind.Arc || Selected.Kind == ShapeKind.Radius))));
                Tool t = PolyAs;
                return IsHelper(t) || t == Tool.Line || t == Tool.Arrow || t == Tool.Leader || t == Tool.Dimension || t == Tool.Perimeter || t == Tool.Polyline || t == Tool.Area || t == Tool.Angle ||
                       t == Tool.Cutout || t == Tool.Arc || t == Tool.Radius || t == Tool.Freehand || MarkerSnap ||
                       t == Tool.Rect || t == Tool.Ellipse || t == Tool.Cloud || t == Tool.Polygon || t == Tool.PolyDraw;
            }
        }

        /// <summary>The points joined to the line end or corner being dragged (empty when none is).</summary>
        List<PointF> DragAnchors()
        {
            List<PointF> r = new List<PointF>();
            if (tool != Tool.Select || !dragH.HasValue || Selected == null) return r;
            Handle h = dragH.Value;
            Shape s = Selected;
            List<PointF> pts = s.Pts;
            int i = h.Index, n = pts.Count;
            bool closed = s.IsPoly && !s.IsOpenPath;
            if (h.Kind == HKind.HolePoint && s.Holes != null) { pts = s.Holes[i / ShapeOps.HoleStride]; i %= ShapeOps.HoleStride; n = pts.Count; closed = true; }
            else if (h.Kind != HKind.Point || !LineSnapShape(s.Kind)) return r;
            else if (s.Kind == ShapeKind.Line || s.Kind == ShapeKind.Arrow || s.Kind == ShapeKind.Dimension) n = Math.Min(n, 2);     // a dimension's third point is its offset
            if (i >= n || n < 2) return r;
            if (i > 0 || closed) r.Add(pts[(i + n - 1) % n]);
            if (i < n - 1 || closed) r.Add(pts[(i + 1) % n]);
            return r;
        }

        /// <summary>The straight pieces of a drawn shape (curves and cloud outlines have none).</summary>
        static List<PointF[]> Segments(Shape s)
        {
            List<PointF[]> r = new List<PointF[]>();
            if (s.Pts.Count < 2) return r;
            switch (s.Kind)
            {
                case ShapeKind.Dimension:
                    if (s.DimDir == 0) r.Add(new[] { s.Pts[0], s.Pts[1] });          // the measured points, not the offset handle
                    else { PointF a, b, n; float d; Geo.Dim(s, out a, out b, out n, out d); r.Add(new[] { a, b }); }      // level or upright: nothing is drawn between those
                    break;
                case ShapeKind.Line: case ShapeKind.Arrow: case ShapeKind.Angle:
                case ShapeKind.Polygon: case ShapeKind.Area: case ShapeKind.Perimeter: case ShapeKind.Polyline: case ShapeKind.Rect:
                    List<PointF> e = SnapOutline(s);
                    if (e != null && Renderer.CloudOutline(s) == null)
                        for (int i = 0; i + 1 < e.Count; i++) r.Add(new[] { e[i], e[i + 1] });
                    break;
            }
            if (s.Holes != null)
                foreach (List<PointF> h in s.Holes)
                    for (int i = 0; i < h.Count; i++) r.Add(new[] { h[i], h[(i + 1) % h.Count] });
            return r;
        }

        /// <summary>Where the two pieces cross, or null.</summary>
        internal static PointF? Cross(PointF a, PointF b, PointF c, PointF d)
        {
            float rx = b.X - a.X, ry = b.Y - a.Y, sx = d.X - c.X, sy = d.Y - c.Y;
            float den = rx * sy - ry * sx;
            if (Math.Abs(den) < 1e-6f) return null;
            float t = ((c.X - a.X) * sy - (c.Y - a.Y) * sx) / den, u = ((c.X - a.X) * ry - (c.Y - a.Y) * rx) / den;
            if (t < -1e-4f || t > 1.0001f || u < -1e-4f || u > 1.0001f) return null;
            return new PointF(a.X + t * rx, a.Y + t * ry);
        }

        /// <summary>Intersection, midpoint or perpendicular within 'tol' of p (in that order); 'nearest' gets the closest spot on a line.</summary>
        internal static PointF? FindLineSnap(List<PointF[]> segs, PointF p, PointF? anchor, float tol, out SnapKind kind, out PointF? nearest, List<List<PointF>> curves = null)
        {
            kind = SnapKind.None;
            nearest = null;
            List<PointF[]> near = segs.FindAll(g => Geo.SegDist(p, g[0], g[1]) < tol);     // only lines under the pointer are tested further
            // curves are many short pieces: they give intersections and "nearest", never a midpoint or a right angle
            int straight = near.Count;
            List<int> curveOf = new List<int>();
            for (int i = 0; i < straight; i++) curveOf.Add(-1);
            for (int c = 0; curves != null && c < curves.Count; c++)
                for (int i = 0; i + 1 < curves[c].Count; i++)
                    if (Geo.SegDist(p, curves[c][i], curves[c][i + 1]) < tol) { near.Add(new[] { curves[c][i], curves[c][i + 1] }); curveOf.Add(c); }
            if (near.Count == 0) return null;
            float bestX = tol, bestM = tol, bestP = tol, bestN = tol;
            PointF? x = null, m = null, perp = null;
            for (int i = 0; i < near.Count; i++)
            {
                PointF a = near[i][0], b = near[i][1];
                for (int j = i + 1; j < near.Count; j++)
                {
                    if (curveOf[i] >= 0 && curveOf[i] == curveOf[j]) continue;      // a curve does not cross itself at its joints
                    PointF? c = Cross(a, b, near[j][0], near[j][1]);
                    if (c.HasValue && Geo.Dist(c.Value, p) < bestX) { bestX = Geo.Dist(c.Value, p); x = c; }
                }
                PointF mid = new PointF((a.X + b.X) / 2f, (a.Y + b.Y) / 2f);
                if (i < straight && Geo.Dist(mid, p) < bestM) { bestM = Geo.Dist(mid, p); m = mid; }
                if (i < straight && anchor.HasValue)
                {
                    PointF f = Geo.Project(anchor.Value, a, b);
                    // the foot must lie inside the piece (at a clamped end it is not perpendicular)
                    if (Geo.Dist(f, a) > 0.01f && Geo.Dist(f, b) > 0.01f && Geo.Dist(f, anchor.Value) > 0.01f && Geo.Dist(f, p) < bestP) { bestP = Geo.Dist(f, p); perp = f; }
                }
                PointF q = Geo.Project(p, a, b);
                if (Geo.Dist(q, p) < bestN) { bestN = Geo.Dist(q, p); nearest = q; }
            }
            if (x.HasValue) { kind = SnapKind.Intersect; return x; }
            if (m.HasValue) { kind = SnapKind.Mid; return m; }
            if (perp.HasValue) { kind = SnapKind.Perp; return perp; }
            return null;
        }

        // ---------- quadrant and tangent: circles, ovals, arcs and radius shapes ----------
        /// <summary>The shape as part of an oval: centre, half axes, turn (degrees) and the drawn sweep (radians). False for anything else.</summary>
        static bool Round(Shape s, out PointF c, out float rx, out float ry, out float turn, out double start, out double sweep)
        {
            c = PointF.Empty; rx = ry = turn = 0; start = 0; sweep = 2 * Math.PI;
            if (s.Kind == ShapeKind.Ellipse && s.Pts.Count >= 2 && Renderer.CloudOutline(s) == null)
            {
                RectangleF r = Geo.Rect(s.Pts[0], s.Pts[1]);
                c = Geo.Center(r); rx = r.Width / 2f; ry = r.Height / 2f; turn = s.Angle;
            }
            else if ((s.Kind == ShapeKind.Arc || s.Kind == ShapeKind.Radius) && s.Pts.Count >= 3 && Geo.Circle3(s.Pts[0], s.Pts[1], s.Pts[2], out c, out rx))
            {
                ry = rx;
                Geo.ArcAngles(s.Pts[0], s.Pts[1], s.Pts[2], c, out start, out sweep);
            }
            return rx >= 0.5f && ry >= 0.5f;
        }

        static bool InSweep(double t, double start, double sweep)
        {
            double d = (sweep >= 0 ? t - start : start - t) % (2 * Math.PI);
            if (d < 0) d += 2 * Math.PI;
            return d <= Math.Abs(sweep) + 1e-4 || d >= 2 * Math.PI - 1e-4;
        }

        static PointF OnOval(PointF c, float rx, float ry, float turn, double t)
        {
            return Geo.Rot(new PointF(c.X + rx * (float)Math.Cos(t), c.Y + ry * (float)Math.Sin(t)), c, turn);
        }

        /// <summary>The ends of the two axes (they turn with the oval); on an arc only those that are drawn.</summary>
        internal static List<PointF> Quadrants(Shape s)
        {
            List<PointF> r = new List<PointF>();
            PointF c; float rx, ry, turn; double start, sweep;
            if (!Round(s, out c, out rx, out ry, out turn, out start, out sweep)) return r;
            for (int i = 0; i < 4; i++)
                if (InSweep(i * Math.PI / 2, start, sweep)) r.Add(OnOval(c, rx, ry, turn, i * Math.PI / 2));
            return r;
        }

        /// <summary>Where a line from 'from' just touches the shape: none from inside, otherwise one each side.</summary>
        internal static List<PointF> Tangents(Shape s, PointF from)
        {
            List<PointF> r = new List<PointF>();
            PointF c; float rx, ry, turn; double start, sweep;
            if (!Round(s, out c, out rx, out ry, out turn, out start, out sweep)) return r;
            // squeezed to a circle of radius 1: touching stays touching
            PointF f = Geo.Rot(from, c, -turn);
            double ux = (f.X - c.X) / rx, uy = (f.Y - c.Y) / ry, d = Math.Sqrt(ux * ux + uy * uy);
            if (d <= 1.001) return r;
            foreach (double side in new[] { -1.0, 1.0 })
            {
                double t = Math.Atan2(uy, ux) + side * Math.Acos(1 / d);
                if (InSweep(t, start, sweep)) r.Add(OnOval(c, rx, ry, turn, t));
            }
            return r;
        }

        List<PointF[]> DrawnSegments()
        {
            List<PointF[]> segs = new List<PointF[]>();
            foreach (Shape s in Shapes)
            {
                if (s.Hidden || s == creating || (Sel.Contains(s) && (dragH.HasValue || dragBody))) continue;
                segs.AddRange(Segments(s));
            }
            return segs;
        }

        /// <summary>The outlines of curved shapes (circles, arcs, clouds, freehand strokes).</summary>
        List<List<PointF>> DrawnCurves()
        {
            List<List<PointF>> r = new List<List<PointF>>();
            foreach (Shape s in Shapes)
            {
                if (s.Hidden || s == creating || (Sel.Contains(s) && (dragH.HasValue || dragBody)) || s.Pts.Count < 2 || s.IsMarkerPen || !Geometry(s.Kind)) continue;
                if (s.Kind == ShapeKind.Ellipse || s.Kind == ShapeKind.Arc || s.Kind == ShapeKind.Radius || s.Kind == ShapeKind.Cloud || s.Kind == ShapeKind.Freehand ||
                    Renderer.CloudOutline(s) != null)
                {
                    List<PointF> e = StrokeOutline(s);
                    if (e != null) r.Add(e);
                }
            }
            return r;
        }

        // ---------- SNAP (F3) and ORTHO (F8), as in AutoCAD ----------
        internal bool SnapOn = true, OrthoOn;
        internal bool LoupeOn = true;       // the magnifier at the pointer (status-bar button)
        internal bool DynInput = true;     // F12: the box at the pointer (length, angle, hints); typing shows it even when off

        /// <summary>The angle step in force: ORTHO = level or upright, Shift flips it, as in AutoCAD. 0 = free.</summary>
        internal static double AngleStep(bool ortho, bool shift) { return ortho != shift ? 90 : 0; }

        /// <summary>Shift is holding an angle right now: the angle wins, so nothing is snapped to.</summary>
        bool ShiftHolds
        {
            get
            {
                if (OrthoOn || (ModifierKeys & Keys.Shift) == 0) return false;
                if (dragH.HasValue) return dragH.Value.Kind == HKind.Point || dragH.Value.Kind == HKind.HolePoint || dragH.Value.Kind == HKind.Box;
                if (creating == null) return false;
                Tool t = PolyAs;
                return TwoPointTool || t == Tool.Calibrate || t == Tool.Area || t == Tool.Polyline || t == Tool.Perimeter || t == Tool.PolyDraw || t == Tool.Polygon ||
                       t == Tool.Cutout || t == Tool.Angle || t == Tool.Arc || t == Tool.Radius || t == Tool.Rect || t == Tool.Ellipse || t == Tool.Cloud;
            }
        }

        /// <summary>Snapped to a point or line (a guide alone does not count).</summary>
        bool PointSnapped { get { return snapPt.HasValue && !guideHit; } }

        /// <summary>p held to the angle from 'from'. A snapped point stays where it is (as in AutoCAD).</summary>
        PointF Held(PointF from, PointF p, bool shift)
        {
            double step = AngleStep(OrthoOn, shift);
            if (step <= 0 || PointSnapped) return p;
            if (step == 90 && snapPt.HasValue)
            {
                // on a guide under ORTHO: the line stays level or upright and keeps the guide's other coordinate
                PointF q = Math.Abs(p.X - from.X) >= Math.Abs(p.Y - from.Y) ? new PointF(p.X, from.Y) : new PointF(from.X, p.Y);
                snapPt = q;
                return q;
            }
            return Math.Abs(p.X - from.X) >= Math.Abs(p.Y - from.Y) ? new PointF(p.X, from.Y) : new PointF(from.X, p.Y);      // the end stays straight above, below or beside the pointer
        }

        /// <summary>The same for point n-1 of a shape drawn click by click (arcs: only Shift; angles: 45° with Shift).</summary>
        PointF HeldCorner(Shape c, int n, PointF p, bool shift)
        {
            if (PointSnapped || n < 2) return p;
            if (c.Kind == ShapeKind.Arc || c.Kind == ShapeKind.Radius) return shift ? ShiftSnap(c, n, p) : p;
            if (c.Kind == ShapeKind.Angle)
            {
                if (AngleStep(OrthoOn, shift) == 0) return p;
                return OrthoOn ? Held(c.Pts[n >= 3 ? 1 : 0], p, shift) : ShiftSnap(c, n, p);
            }
            return Held(c.Pts[n - 2], p, shift);
        }

        /// <summary>The mouse point for a typed length: ORTHO gives its direction.</summary>
        PointF TypedAim()
        {
            snapPt = null; snapKind = SnapKind.None;
            return TwoPointTool ? Held(creating.Pts[0], mouseImg, false) : HeldCorner(creating, creating.Pts.Count, mouseImg, false);
        }

        /// <summary>Angle between the line being drawn and a drawn line it touches at 'touch'; null when it touches none.</summary>
        internal static double? TouchAngle(List<PointF[]> segs, PointF touch, PointF other)
        {
            if (Geo.Dist(touch, other) < 0.5f) return null;
            foreach (PointF[] g in segs)
            {
                if (Geo.Dist(g[0], g[1]) < 0.5f || Geo.SegDist(touch, g[0], g[1]) > 0.5f) continue;
                if (Geo.Dist(touch, g[0]) <= 0.5f) return Geo.AngleAt(g[1], touch, other);
                if (Geo.Dist(touch, g[1]) <= 0.5f) return Geo.AngleAt(g[0], touch, other);
                double a = Geo.AngleAt(g[1], touch, other);
                return Math.Min(a, 180.0 - a);      // touching in the middle: the smaller of the two angles
            }
            return null;
        }

        void DrawSnapMark(Graphics g)
        {
            PointF s = ToScr(snapPt.Value);
            float r = 5f * Dpi;
            using (Pen p = new Pen(Color.Lime, 2f))
                switch (snapKind)
                {
                    case SnapKind.Mid:
                        g.DrawPolygon(p, new[] { new PointF(s.X, s.Y - r), new PointF(s.X + r, s.Y + r), new PointF(s.X - r, s.Y + r) });
                        break;
                    case SnapKind.Nearest:
                        g.DrawPolygon(p, new[] { new PointF(s.X - r, s.Y - r), new PointF(s.X + r, s.Y - r), new PointF(s.X - r, s.Y + r), new PointF(s.X + r, s.Y + r) });
                        break;
                    case SnapKind.Quad:
                        g.DrawPolygon(p, new[] { new PointF(s.X, s.Y - r), new PointF(s.X + r, s.Y), new PointF(s.X, s.Y + r), new PointF(s.X - r, s.Y) });
                        break;
                    case SnapKind.Center:
                        g.DrawEllipse(p, s.X - r, s.Y - r, 2 * r, 2 * r);
                        g.DrawLine(p, s.X - r * 0.4f, s.Y, s.X + r * 0.4f, s.Y); g.DrawLine(p, s.X, s.Y - r * 0.4f, s.X, s.Y + r * 0.4f);
                        break;
                    case SnapKind.Tan:
                        g.DrawEllipse(p, s.X - r * 0.7f, s.Y - r * 0.5f, r * 1.4f, r * 1.4f);
                        g.DrawLine(p, s.X - r, s.Y - r * 0.5f, s.X + r, s.Y - r * 0.5f);
                        break;
                    case SnapKind.Intersect:
                        g.DrawLine(p, s.X - r, s.Y - r, s.X + r, s.Y + r);
                        g.DrawLine(p, s.X - r, s.Y + r, s.X + r, s.Y - r);
                        break;
                    case SnapKind.Perp:
                        g.DrawLines(p, new[] { new PointF(s.X - r, s.Y - r), new PointF(s.X - r, s.Y + r), new PointF(s.X + r, s.Y + r) });
                        g.DrawLines(p, new[] { new PointF(s.X - r, s.Y), new PointF(s.X, s.Y), new PointF(s.X, s.Y + r) });
                        break;
                    default:
                        g.DrawRectangle(p, s.X - r, s.Y - r, 2 * r, 2 * r);
                        break;
                }
            if (snapKind == SnapKind.None) return;
            string name = Lang.T(snapKind == SnapKind.End ? "Endpoint" : snapKind == SnapKind.Mid ? "Midpoint" : snapKind == SnapKind.Nearest ? "Nearest" :
                                 snapKind == SnapKind.Perp ? "Perpendicular" : snapKind == SnapKind.Quad ? "Quadrant" : snapKind == SnapKind.Tan ? "Tangent" : snapKind == SnapKind.Center ? "Center" : "Intersection");
            SizeF sz = g.MeasureString(name, Font);
            RectangleF box = new RectangleF(s.X - sz.Width - r - 4, s.Y - sz.Height - r - 2, sz.Width + 4, sz.Height);     // up-left: the readout sits down-right
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(225, 40, 40, 40))) g.FillRectangle(bg, box);
            g.DrawString(name, Font, Brushes.Lime, box.X + 2, box.Y);
        }

        // ---------- typed length and angle: "1200", "1200<45", "<45" ----------
        string typed = "";
        Shape typedFor;
        int typedAt;

        /// <summary>What has been typed for the point being placed now (empty once the point is placed or the shape dropped).</summary>
        internal string Typed { get { return creating != null && creating == typedFor && creating.Pts.Count == typedAt ? typed : ""; } }

        bool TwoPointTool { get { return tool == Tool.Line || tool == Tool.Arrow || tool == Tool.Leader || tool == Tool.Dimension || IsHelper(tool); } }

        // ---------- 1.5.0: a rectangle or oval by click, move, click, with a typed size "1200" or "1200x800" ----------
        Shape clickBox;      // the rectangle or oval started by a click (not a drag)
        PointF boxStart;     // its first click: a corner of a rectangle, the centre of an oval

        /// <summary>"1200" or "1200x800": a width (and height) read like a typed length, so "1,200" is refused and "2,5" is 2.5
        /// in Spanish. With upp, a size too big to draw is refused too.</summary>
        internal static bool BoxReadable(string text, double upp = 0)
        {
            string[] p = text.Split('x');
            double d;
            if (p.Length > 2) return false;
            foreach (string s in p) if (!Geo.TryNumber(s, out d) || d <= 0 || !Drawable(d, upp)) return false;
            return true;
        }

        /// <summary>A typed length of this many pixels can still be drawn (Windows' drawing gives up far beyond).</summary>
        static bool Drawable(double len, double upp) { return upp <= 0 || len / upp <= 1e6; }

        /// <summary>The two corners for a typed size (one number = a square or circle). A rectangle grows from 'from' toward the mouse;
        /// an oval sits around 'from'. Null when the text can't be read.</summary>
        internal static PointF[] TypedBox(string text, PointF from, PointF mouse, double upp, bool centred)
        {
            if (upp <= 0 || !BoxReadable(text, upp)) return null;
            string[] p = text.Split('x');
            double w, h;
            Geo.TryNumber(p[0], out w);
            if (p.Length == 2) Geo.TryNumber(p[1], out h); else h = w;
            float x = (float)(w / upp), y = (float)(h / upp);
            if (centred) return new[] { new PointF(from.X - x / 2, from.Y - y / 2), new PointF(from.X + x / 2, from.Y + y / 2) };
            return new[] { from, new PointF(from.X + (mouse.X < from.X ? -x : x), from.Y + (mouse.Y < from.Y ? -y : y)) };
        }

        /// <summary>Sets the click-started rectangle or oval for the mouse at p: a typed size wins, Shift = square or circle.</summary>
        void BoxFollow(PointF p, bool shift)
        {
            PointF[] t = Typed.Length > 0 ? TypedBox(Typed, boxStart, p, Scale.Upp, tool == Tool.Ellipse) : null;
            if (t == null)
            {
                if (shift)
                {
                    float dx = p.X - boxStart.X, dy = p.Y - boxStart.Y, d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    p = new PointF(boxStart.X + (dx < 0 ? -d : d), boxStart.Y + (dy < 0 ? -d : d));
                }
                t = tool == Tool.Ellipse ? new[] { new PointF(2 * boxStart.X - p.X, 2 * boxStart.Y - p.Y), p } : new[] { boxStart, p };
            }
            creating.Pts[0] = t[0]; creating.Pts[1] = t[1];
        }

        bool CanType
        {
            get
            {
                if (creating == null || creating.Pts.Count < 2 || PlacingDim || m2p > 0) return false;
                Tool t = PolyAs;
                return TwoPointTool || creating == clickBox || t == Tool.Area || t == Tool.Polyline || t == Tool.Perimeter || t == Tool.PolyDraw || t == Tool.Polygon || t == Tool.Cutout || t == Tool.Angle;
            }
        }

        /// <summary>Whether every part that was typed ("length", "length&lt;angle", "&lt;angle") can be read.</summary>
        internal static bool TypedReadable(string text, double upp = 0)
        {
            int lt = text.IndexOf('<');
            string len = lt < 0 ? text : text.Substring(0, lt), ang = lt < 0 ? "" : text.Substring(lt + 1);
            double d;
            if (len.Length == 0 && ang.Length == 0) return false;
            return (len.Length == 0 || (Geo.TryNumber(len, out d) && d > 0 && Drawable(d, upp))) && (ang.Length == 0 || Geo.TryNumber(ang, out d));
        }

        /// <summary>True (and said so) when something is typed that can't be read: no point may then be placed.</summary>
        bool TypedRefused()
        {
            if (Typed == "m") { MWaited(); return true; }      // not a number: the Area tool
            bool box = creating == clickBox;
            if (Typed.Length == 0 || (box ? BoxReadable(Typed, Scale.Upp) : TypedReadable(Typed, Scale.Upp))) return false;
            if (Message != null) Message(box ? "Can't read that size – type it like 1200x800 or 1200" : "Can't read that number – type it like 1200 or 12.5");
            return true;
        }

        /// <summary>The point the typed text asks for. Length in real units (upp per pixel), angle in degrees, counter-clockwise
        /// from the right as in CAD. A part not typed follows the mouse.</summary>
        internal static PointF TypedPoint(string text, PointF from, PointF mouse, double upp)
        {
            int lt = text.IndexOf('<');
            double len, ang;
            bool hasLen = Geo.TryNumber(lt < 0 ? text : text.Substring(0, lt), out len) && len > 0 && upp > 0;
            bool hasAng = lt >= 0 && Geo.TryNumber(text.Substring(lt + 1), out ang);
            if (!hasLen && !hasAng) return mouse;
            double px = hasLen ? len / upp : Geo.Dist(from, mouse);
            double rad;
            if (hasAng) { Geo.TryNumber(text.Substring(lt + 1), out ang); rad = -ang * Math.PI / 180.0; }
            else rad = Math.Atan2(mouse.Y - from.Y, mouse.X - from.X);
            return new PointF((float)(from.X + px * Math.Cos(rad)), (float)(from.Y + px * Math.Sin(rad)));
        }

        PointF WithTyped(PointF mouse)
        {
            string t = Typed;
            if (t.Length == 0) return mouse;
            PointF from = TwoPointTool ? creating.Pts[0] : creating.Pts[creating.Pts.Count - 2];
            return TypedPoint(t, from, mouse, Scale.Upp);
        }

        void SetTyped(string t)
        {
            typed = t; typedFor = creating; typedAt = creating.Pts.Count;
            if (creating == clickBox) { BoxFollow(mouseImg, false); Invalidate(); return; }
            int i = TwoPointTool ? 1 : creating.Pts.Count - 1;
            creating.Pts[i] = WithTyped(TypedAim());
            Invalidate();
        }

        int dimWant;      // the Direction asked for the dimension being placed
        Shape placing;    // the dimension whose two points are there, while its line follows the pointer
        internal bool PlacingDim { get { return creating != null && creating == placing; } }

        /// <summary>1.6: both points of a level, upright or auto dimension are there: its line follows the pointer.</summary>
        void PlaceDim(PointF p)
        {
            creating.Pts[2] = p;
            creating.DimDir = Geo.DimDirFor(dimWant, creating.Pts[0], creating.Pts[1], p);
        }

        /// <summary>Both points of a line, arrow, dimension or leader are placed.</summary>
        void FinishTwoPoint(Shape c)
        {
            if (IsBaseTool(tool)) { PlaceBase(c.Pts[0], c.Pts[1]); return; }
            if (tool == Tool.Dist) { ClearMarked(); clickTaken = true; measured = c.Pts.ToArray(); return; }
            if (c.IsLeader)
            {
                // the text goes beside the bend, on the far side from the tip
                PointF tip = c.Pts[0], bend = c.Pts[1];
                c.Pts = new List<PointF> { bend, bend, tip };
                SizeF z = Renderer.TextSize(c);
                float gap = c.FontSize + 4f + Math.Max(1f, c.Width) / 2f;
                c.Pts[0] = c.Pts[1] = new PointF(bend.X < tip.X ? bend.X - gap - z.Width : bend.X + gap, bend.Y - z.Height / 2f);
                ClearMarked();
                BeginTextEdit(c, true);
                return;
            }
            if (c.Kind == ShapeKind.Dimension && c.DimDir > 0)
            {
                if (c != chainOf)
                {
                    dimWant = c.DimDir;
                    creating = placing = c;
                    typedFor = null;
                    if (c.Pts.Count < 3) c.Pts.Add(c.Pts[1]);
                    PlaceDim(c.Pts[1]);
                    return;
                }
                c.Pts.Add(chainRow);      // chain: in the same row as the one before
                c.DimDir = Geo.DimDirFor(c.DimDir, c.Pts[0], c.Pts[1], chainRow);
                if (c.DimDir == 0) c.Pts[2] = c.Pts[1];      // a step straight up: drawn at the step, the row is no place for it
            }
            AddShape(c); ChainNext(c);
        }

        /// <summary>Finishes a Line, Arrow or Dimension at p (the second click, or Enter after typing).</summary>
        void EndTwoPoint(PointF p)
        {
            Shape c = creating;
            creating = null;
            c.Pts[1] = p;
            if (Geo.Dist(c.Pts[0], p) >= 3f / Zoom || ((typedFor == c || IsHelper(tool)) && Geo.Dist(c.Pts[0], p) > 0.01f)) FinishTwoPoint(c);
            typedFor = null;
            snapPt = null;
            Invalidate();
        }

        /// <summary>Places a corner of the shape being drawn at p, as a click does.</summary>
        void PlaceCorner(PointF p)
        {
            int n = creating.Pts.Count;
            if (PolyAs == Tool.Angle)
            {
                creating.Pts[n - 1] = p;
                if (n >= 3)
                {
                    Shape c = creating;
                    creating = null;
                    if (Geo.Dist(c.Pts[0], c.Pts[1]) > 1f && Geo.Dist(c.Pts[2], c.Pts[1]) > 1f) AddShape(c);
                }
                else creating.Pts.Add(p);
            }
            else
            {
                if (n > 3 && !creating.IsOpenPath && Geo.Dist(p, creating.Pts[0]) < 9f * Dpi / Zoom) { FinishPoly(); return; }
                creating.Pts[n - 1] = p;
                creating.Pts.Add(p);
            }
            Invalidate();
        }

        /// <summary>Keys while a typed value can be given. True = the key is used up.</summary>
        bool TypingKey(Keys k)
        {
            if (!CanType) return false;
            if (k == Keys.D0 || k == Keys.NumPad0) return true;          // part of a number, not Fit (the character still arrives)
            if (creating == clickBox && (k == Keys.X || k == Keys.Multiply)) return true;       // width x height, not the Cut-out tool
            string t = Typed;
            if (M2PKey(k, t)) return true;
            if (t.Length == 0) return false;
            if (k == Keys.Escape) SetTyped("");
            else if (k == Keys.Back) SetTyped(t[0] == 'm' ? "" : t.Substring(0, t.Length - 1));      // half of "m2p" would block numbers
            else if (k == Keys.Enter)
            {
                if (TypedRefused()) return true;
                if (creating == clickBox) { BoxFollow(mouseImg, false); EndTwoPoint(creating.Pts[1]); return true; }
                PointF p = WithTyped(TypedAim());
                if (TwoPointTool) EndTwoPoint(p); else PlaceCorner(p);
                typedFor = null;
            }
            else return false;
            return true;
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!CanType) return;
            char c = e.KeyChar;
            if (creating == clickBox && (c == 'x' || c == 'X' || c == '*' || c == '×')) c = 'x';
            else if (!(char.IsDigit(c) || c == '.' || c == ',' || c == '<' || c == '-')) return;
            if (Typed.StartsWith("m") && (Typed != "m" || c != '2')) return;      // on the way to "m2p"
            if (Typed.Length < 20) SetTyped(Typed + c);
            e.Handled = true;
        }

        // ---------- align and space markers ----------
        /// <summary>mode 0 = level (same height), 1 = upright (same column), 2 = space evenly between the two ends.</summary>
        internal void ArrangeMarkers(int mode, Shape reference)
        {
            List<Shape> m = Sel.FindAll(x => x.Kind == ShapeKind.Counter && x.Pts.Count > 0);
            if (m.Count < (mode == 2 ? 3 : 2)) return;
            if (reference == null || !m.Contains(reference)) reference = m[0];
            DocState was = Snapshot();
            PointF at = reference.Pts[0];
            if (mode == 2)
            {
                float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
                foreach (Shape s in m)
                {
                    minX = Math.Min(minX, s.Pts[0].X); maxX = Math.Max(maxX, s.Pts[0].X);
                    minY = Math.Min(minY, s.Pts[0].Y); maxY = Math.Max(maxY, s.Pts[0].Y);
                }
                bool across = maxX - minX >= maxY - minY;       // a row or a column: spread along the longer way
                m.Sort((a, b) => across ? a.Pts[0].X.CompareTo(b.Pts[0].X) : a.Pts[0].Y.CompareTo(b.Pts[0].Y));
                for (int i = 1; i < m.Count - 1; i++)
                {
                    if (m[i].Locked) continue;
                    PointF p = m[i].Pts[0];
                    if (across) m[i].Offset(minX + (maxX - minX) * i / (m.Count - 1) - p.X, 0);
                    else m[i].Offset(0, minY + (maxY - minY) * i / (m.Count - 1) - p.Y);
                }
            }
            else
                foreach (Shape s in m)
                {
                    if (s.Locked) continue;
                    if (mode == 0) s.Offset(0, at.Y - s.Pts[0].Y);
                    else s.Offset(at.X - s.Pts[0].X, 0);
                }
            KeepInside(m.FindAll(x => !x.Locked));
            if (!Moved(was)) return;      // in line already: no empty undo step
            PushUndo(was);
            FireDoc(); Invalidate();
        }

        // ---------- calibration check ----------
        /// <summary>How far the measured length is from the real one, in per cent (+ = reads long).</summary>
        internal static double CalibrationError(double measured, double real) { return (measured - real) / real * 100.0; }

        void CheckCalibration(Shape line)
        {
            if (line.Pts.Count < 2) return;
            double measured = (line.Kind == ShapeKind.Dimension ? Geo.DimLen(line) : Geo.Dist(line.Pts[0], line.Pts[1])) * Scale.Upp;
            string answer = Dialogs.Ask(FindForm(), string.Format(Lang.T("Real length of this line ({0})"), Scale.Unit), "", false);
            if (answer == null) return;
            double real;
            if (!Geo.TryNumber(answer, out real) || real <= 0)
            {
                Dialogs.Report(FindForm(), "Calibration check", new[] { "Enter a positive number, for example 1200" }, null);
                return;
            }
            double err = CalibrationError(measured, real);
            Dialogs.Report(FindForm(), "Calibration check", new[] { "Measured:", "Real:", "Difference:" },
                new[] { Scale.Fmt(measured) + " " + Scale.Unit, Scale.Fmt(real) + " " + Scale.Unit, err.ToString("+0.00;-0.00;0.00", CultureInfo.CurrentCulture) + " %" });
        }
    }
}
