using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace SnapMeasure
{
    public class DocState
    {
        public Bitmap Image;
        public List<Shape> Shapes;
        public ScaleInfo Scale;
        public Rectangle? Crop;
        public int[] AddedRoom;
        public float[] HGuides, VGuides;
        public bool Flattened;
        public bool ViewOnly;       // the step only hid or showed shapes: undoing it does not change the drawing
    }

    public partial class Canvas : Control
    {
        public Bitmap Image;
        public List<Shape> Shapes = new List<Shape>();
        public new ScaleInfo Scale = new ScaleInfo();
        public float Zoom = 1f;
        public PointF Pan;
        public float Dpi = 1f;
        public readonly Dictionary<Tool, Shape> Styles = DefaultStyles();

        /// <summary>Selected shapes (in selection order). Selected = the primary (last) one.</summary>
        public readonly List<Shape> Sel = new List<Shape>();
        public Shape Selected
        {
            get { return Sel.Count > 0 ? Sel[Sel.Count - 1] : null; }
            set { Sel.Clear(); if (value != null) Sel.Add(value); }
        }

        /// <summary>Adjustable crop: the part of the image that is shown and exported (null = whole image).</summary>
        public Rectangle? CropRect { get; set; }

        // rulers + guides (view aids; guides are saved in .snapm projects)
        bool showRulers = true;
        public readonly List<float> HGuides = new List<float>(), VGuides = new List<float>();

        public Func<string, string, string> AskText;     // (title, initial) -> text, null = cancelled (used for dimension/area labels)
        public delegate string LabelQuestion(string title, string initial, string tick, ref bool ticked);
        public LabelQuestion AskDimension;              // the same with a tick box under the text
        public Func<string, string, string> AskNote;     // same, several lines (notes, stamps)
        public Func<string, string, string> AskSymbol;   // 1.4.2: one short text with the symbol picker (symbol markers)
        public Func<double, bool> AskCalibration;        // (pixel length) -> true if scale was changed
        public Action<string> Message;                   // short status-bar message
        public Action<Rectangle> OcrArea;                // OCR tool: copy the text inside this image rectangle
        public event EventHandler StateChanged;           // drawing started / point added / finished: the status-bar guide follows
        public Func<Rectangle, List<Rectangle>> FindWords;   // text recognition for snapping text markup (may be null)
        public event EventHandler DocChanged, SelectionChanged, ViewChanged, ToolChanged;
        public Action<PointF> CursorMoved;

        Tool tool = Tool.Select;
        internal Shape creating;
        Handle? dragH;
        Shape dragOrig;
        bool dragBody, changedDuringDrag, panning, spaceDown;
        Shape markerDrag;                 // 1.4.4: the marker being dragged (it snaps to guides)
        PointF dragStart, markerStart;
        Shape pendingSingle;                     // click on a member of a multi-selection without dragging -> select just it
        PointF dragLast, mouseImg;
        Point mouseScr = new Point(-1000, -1000);
        PointF? snapPt;
        Point panLast;
        DocState before;
        readonly List<DocState> undo = new List<DocState>(), redo = new List<DocState>();

        // marquee selection
        bool marquee;
        PointF marqA, marqB;

        // crop editing
        int cropDrag = -1;                       // 0..7 = handle, 8 = move
        Rectangle cropOrig;
        PointF cropStart;

        // guide dragging
        int guideAxis;                           // 0 none, 1 horizontal guide (y), 2 vertical guide (x)
        int guideIdx = -1;
        float guideVal;
        bool guideOverRuler;

        // paste offsets
        string lastPasteXml;
        int pasteCount;

        // inline text editing
        TextBox editBox;
        Shape editShape;
        bool editIsNew;
        DocState editBefore;
        string editOrigText;

        static TextureBrush checker;

        public Canvas()
        {
            HookSideWheel();
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            // dark mode: the drawing area is a deeper well than the bars round it (44), so the two are told apart at a glance
            BackColor = Theme.Dark ? Color.FromArgb(22, 22, 24) : Color.FromArgb(52, 54, 58);
            TabStop = true;
        }

        // ---------- styles ----------
        static Shape St(ShapeKind k, Color stroke, float width, Color fill, int fillOp, float font)
        {
            Shape s = new Shape();
            s.Kind = k; s.Stroke = stroke; s.Width = width; s.Fill = fill; s.FillOpacity = fillOp; s.FontSize = font;
            return s;
        }

        static Dictionary<Tool, Shape> DefaultStyles()
        {
            Color red = Color.FromArgb(230, 30, 30), blue = Color.FromArgb(0, 120, 215), amber = Color.FromArgb(255, 190, 0);
            Dictionary<Tool, Shape> d = new Dictionary<Tool, Shape>();
            d[Tool.Rect] = St(ShapeKind.Rect, red, 2, Color.Yellow, 0, 16);
            d[Tool.Ellipse] = St(ShapeKind.Ellipse, red, 2, Color.Yellow, 0, 16);
            d[Tool.Line] = St(ShapeKind.Line, red, 2, Color.Yellow, 0, 16);
            d[Tool.Line].Heads = 0;
            d[Tool.Arrow] = St(ShapeKind.Arrow, red, 2, Color.Yellow, 0, 16);
            d[Tool.Arrow].HeadStart = (int)HeadStyle.ClosedFilled;      // like an AutoCAD leader: the head sits where you click first
            d[Tool.Arrow].HeadEnd = 0;
            d[Tool.Freehand] = St(ShapeKind.Freehand, red, 2, Color.Yellow, 0, 16);
            d[Tool.Freehand].HeadEnd = 0;                     // plain stroke; arrowheads are optional
            Shape marker = St(ShapeKind.Freehand, Color.FromArgb(255, 225, 0), 14, Color.Yellow, 0, 16);
            marker.Mode = 1;                                  // highlighter pen: thick, see-through yellow
            marker.StrokeOpacity = 45;
            marker.HeadStart = marker.HeadEnd = 0;
            d[Tool.Marker] = marker;
            d[Tool.Text] = St(ShapeKind.Text, red, 0, Color.White, 0, 20);   // line width 0 = no frame
            d[Tool.Leader] = St(ShapeKind.Text, red, 2, Color.White, 0, 20);
            d[Tool.Leader].Leader = d[Tool.Leader].Frame = true;
            d[Tool.Leader].HeadStart = (int)HeadStyle.ClosedFilled;
            d[Tool.Leader].HeadEnd = 0;
            d[Tool.Polygon] = St(ShapeKind.Polygon, amber, 2, Color.Yellow, 35, 16);
            d[Tool.Polygon].HeadEnd = 0;                      // or a hidden head would show up when it is opened
            d[Tool.PolyDraw] = St(ShapeKind.Polygon, red, 2, Color.Yellow, 0, 16);
            d[Tool.PolyDraw].Mode = 1;                        // open polyline; heads optional; tick Closed for a polygon
            d[Tool.PolyDraw].HeadEnd = 0;
            d[Tool.Dimension] = St(ShapeKind.Dimension, red, 2, Color.White, 0, 15);
            d[Tool.Dimension].HeadStart = d[Tool.Dimension].HeadEnd = (int)HeadStyle.ClosedFilled;
            Color purple = Color.FromArgb(130, 60, 200), green = Color.FromArgb(30, 140, 60);
            d[Tool.Polyline] = St(ShapeKind.Polyline, purple, 2, Color.White, 0, 15);
            d[Tool.Perimeter] = St(ShapeKind.Perimeter, green, 2, Color.White, 0, 15);
            d[Tool.Perimeter].Mode = 1;                       // open path by default; tick "Closed" for a perimeter
            d[Tool.Coord] = St(ShapeKind.Coord, Color.FromArgb(20, 90, 170), 2, Color.White, 0, 14);
            d[Tool.Cutout] = St(ShapeKind.Polygon, red, 2, red, 15, 15);
            d[Tool.Cloud] = St(ShapeKind.Cloud, red, 2, Color.Yellow, 0, 22);      // text size = callout size
            d[Tool.Stamp] = St(ShapeKind.Stamp, Stamps.Colors[0], 3, Color.White, 0, 16);
            d[Tool.Note] = St(ShapeKind.Note, Color.FromArgb(150, 110, 0), 1, Color.FromArgb(255, 214, 64), 100, 16);
            d[Tool.Markup] = St(ShapeKind.Markup, red, 2, Color.Yellow, 45, 16);
            d[Tool.Area] = St(ShapeKind.Area, blue, 2, blue, 22, 15);
            d[Tool.Angle] = St(ShapeKind.Angle, blue, 2, Color.White, 0, 15);
            d[Tool.Radius] = St(ShapeKind.Radius, Color.FromArgb(0, 130, 140), 2, Color.White, 0, 15);
            d[Tool.Radius].Mode = 2;      // new radius measurements show the diameter (first entry of Show)
            d[Tool.Arc] = St(ShapeKind.Arc, red, 2, Color.Yellow, 0, 16);
            // markers look like their buttons: numbers white on a violet disc, letters violet in a violet ring
            d[Tool.Counter] = St(ShapeKind.Counter, Color.White, 2.5f, Icons.CountCol, 100, 18);
            Shape letter = St(ShapeKind.Counter, Icons.CountCol, 2.5f, Color.White, 100, 18);
            letter.Mode = 1;
            d[Tool.Letter] = letter;
            // 1.4.2 symbol marker: dark purple character and ring on a light purple tint, like its button
            Shape sym = St(ShapeKind.Counter, Icons.SymbolInk, 2f, Icons.SymbolFill, 100, 18);
            sym.Mode = 2;
            sym.Text = "Ø";
            d[Tool.Symbol] = sym;
            // fill (paint bucket): the fill colour, no outline
            d[Tool.Fill] = St(ShapeKind.Polygon, Color.FromArgb(0, 120, 212), 0, Color.FromArgb(0, 120, 212), 60, 16);
            d[Tool.Fill].Form = 1;                                   // the mark of a fill
            d[Tool.Pixelate] = St(ShapeKind.Pixelate, Color.Gray, 3, Color.Gray, 0, 16);
            // 1.4.2: no border by default; the editor shows a thin magenta line round it that is never printed
            d[Tool.Highlight] = St(ShapeKind.Highlight, red, 0, Color.Yellow, 45, 16);
            d[Tool.Highlight].Mode = (int)HighlightMode.Marker;        // Focus starts as the see-through highlight box
            d[Tool.Highlight].Strength = 2;                              // magnify ×2, pixelate 8 px (Strength slider)
            d[Tool.Pixelate].Strength = 3;
            Shape bub = St(ShapeKind.Bubble, Color.FromArgb(40, 40, 40), 2, Color.White, 100, 16);
            bub.Align = 1;
            d[Tool.Bubble] = bub;
            return d;
        }

        public static Tool ToolFor(Shape s)
        {
            if (s.IsLeader) return Tool.Leader;
            if (s.Kind == ShapeKind.Counter && s.Mode == 1) return Tool.Letter;
            if (s.IsSymbolMarker) return Tool.Symbol;
            if (s.IsMarkerPen) return Tool.Marker;
            if (s.Kind == ShapeKind.Polygon && s.IsOpenPath) return Tool.PolyDraw;
            if (IsFillShape(s)) return Tool.Fill;
            return ToolFor(s.Kind);
        }

        /// <summary>1.4.2: an area made by the Fill tool (a closed polygon with no line).</summary>
        public static bool IsFillShape(Shape s)
        {
            return s.Kind == ShapeKind.Polygon && !s.IsOpenPath && s.Width < 0.5f && s.Form == 1;
        }

        public static Tool ToolFor(ShapeKind k)
        {
            switch (k)
            {
                case ShapeKind.Rect: return Tool.Rect;
                case ShapeKind.Ellipse: return Tool.Ellipse;
                case ShapeKind.Line: return Tool.Line;
                case ShapeKind.Arrow: return Tool.Arrow;
                case ShapeKind.Freehand: return Tool.Freehand;
                case ShapeKind.Text: return Tool.Text;
                case ShapeKind.Polygon: return Tool.Polygon;
                case ShapeKind.Dimension: return Tool.Dimension;
                case ShapeKind.Area: return Tool.Area;
                case ShapeKind.Angle: return Tool.Angle;
                case ShapeKind.Arc: return Tool.Arc;
                case ShapeKind.Radius: return Tool.Radius;
                case ShapeKind.Counter: return Tool.Counter;
                case ShapeKind.Highlight: return Tool.Highlight;
                case ShapeKind.Bubble: return Tool.Bubble;
                case ShapeKind.Cloud: return Tool.Cloud;
                case ShapeKind.Stamp: return Tool.Stamp;
                case ShapeKind.Note: return Tool.Note;
                case ShapeKind.Markup: return Tool.Markup;
                case ShapeKind.Polyline: return Tool.Polyline;
                case ShapeKind.Perimeter: return Tool.Perimeter;
                case ShapeKind.Coord:
                case ShapeKind.Origin: return Tool.Coord;
                default: return Tool.Pixelate;
            }
        }

        public Tool CurrentTool
        {
            get { return tool; }
            set
            {
                // the key or button of the tool in use: the outline being drawn goes on
                if (Outlining(value)) { if (ToolChanged != null) ToolChanged(this, EventArgs.Empty); return; }
                EndTextEdit(true);
                EndMatch();
                ClearMarked();
                m2p = 0; measured = null; ghosts = null;
                if (zoomBox) EndZoomBox();
                if (creating != null && creating.IsPoly && tool != value) FinishPoly();
                creating = null;
                marquee = false;
                perspPts = null;
                EndAlign();
                Tool old = tool;
                if (old != Tool.Select && old != value && !IsBaseTool(old))
                {
                    lastTool = old;
                    if (old == Tool.Highlight) { lastForm = Styles[old].Form; lastMode = Styles[old].Mode; }
                }
                tool = value;
                // the Focus tool always starts as a rectangular highlight box; a shape or mode picked on the style bar lasts while the tool is in use
                if (value == Tool.Highlight && old != Tool.Highlight) ResetFocusStyle();
                // a new drawing tool: let go of the last shape, so the style bar shows the tool's own style
                // (the cut-out keeps its area selected, and crop / text recognition don't draw shapes)
                if (value != old && value != Tool.Select && value != Tool.Cutout && value != Tool.Crop && value != Tool.Ocr && !IsBaseTool(value) && Sel.Count > 0)
                {
                    Sel.Clear();
                    FireSel();
                }
                Cursor = tool == Tool.Select ? Cursors.Default : (tool == Tool.Text ? Cursors.IBeam : Cursors.Cross);
                if (ToolChanged != null) ToolChanged(this, EventArgs.Empty);
                if (CropRect.HasValue && ((old == Tool.Crop) != (value == Tool.Crop))) Fit();   // show the whole image while cropping
                Invalidate();
            }
        }

        /// <summary>An outline is being drawn with this tool, corner by corner.</summary>
        bool Outlining(Tool t) { return tool == t && creating != null && creating.IsPoly; }

        /// <summary>Focus tool defaults: rectangle, highlight box (the colours the user picked stay).</summary>
        void ResetFocusStyle()
        {
            Shape f = Styles[Tool.Highlight];
            f.Form = (int)HighlightForm.Rectangle;
            f.Mode = (int)HighlightMode.Marker;
            if (f.FillOpacity < 20) f.FillOpacity = 45;
        }

        Shape NewShape(Tool t, PointF p)
        {
            Shape s;
            if (Styles.ContainsKey(t)) s = Styles[t].Clone();
            else { s = new Shape(); s.Kind = (t == Tool.Crop || t == Tool.Ocr) ? ShapeKind.Rect : ShapeKind.Line; s.Width = 1; }
            s.Pts.Clear();
            s.Holes = null;
            s.Text = "";
            s.Angle = 0;
            s.Pts.Add(p);
            if (s.Kind == ShapeKind.Stamp) s.Text = StampText(s.Mode, "");
            return s;
        }

        /// <summary>Open lengths made by the Area tool in 1.3.0 (Closed unticked): ticking Closed on them gives the area
        /// back (one undo step). The Area tool itself always draws areas.</summary>
        public bool CloseOldAreas()
        {
            List<Shape> t = Sel.FindAll(x => !x.Locked && x.Kind == ShapeKind.Perimeter && x.FromArea > 0 && x.Pts.Count >= 3);
            if (t.Count == 0) return false;
            PushUndo(Snapshot());
            foreach (Shape x in t) Close(x);
            FireDoc(); FireSel(); Invalidate();
            return true;
        }

        static void Close(Shape x)
        {
            if (x.Pts.Count > 3 && Geo.Dist(x.Pts[0], x.Pts[x.Pts.Count - 1]) < 0.5f) x.Pts.RemoveAt(x.Pts.Count - 1);     // drawn back to its start already
            if (x.FromArea > 0) { x.Kind = ShapeKind.Area; x.Mode = Math.Max(0, Math.Min(3, x.FromArea - 1)); x.FromArea = 0; }
            else { if (x.Kind == ShapeKind.Polyline) x.Kind = ShapeKind.Perimeter; x.Mode = 0; }
            x.ClearCache();
        }

        static bool CanClose(Shape x) { return !x.Locked && x.IsOpenPath && EnclosesArea(x); }

        /// <summary>False for a line of two points or one drawn flat (there and back): closed, it would be nothing, and one of two points would not be read back from a file.</summary>
        internal static bool EnclosesArea(Shape x) { return x.Pts.Count >= 3 && Math.Abs(Geo.SignedArea(x.Pts)) >= 1; }

        /// <summary>1.6: joins the last point of the selected open lines to the first: a polyline becomes a polygon, a length a perimeter.</summary>
        internal void CloseShapes()
        {
            List<Shape> t = Sel.FindAll(CanClose);
            if (t.Count == 0) return;
            PushUndo(Snapshot());
            t.ForEach(Close);
            FireDoc(); FireSel(); Invalidate();
        }

        /// <summary>Stamp text: the stamp word, then the date (and anything the user adds below).</summary>
        public static string StampText(int mode, string custom)
        {
            string main = mode >= 0 && mode < Stamps.Names.Length - 1 ? Stamps.Names[mode] : (string.IsNullOrEmpty(custom) ? "CHECKED" : custom);
            string date = Stamps.FormatDate(DateTime.Now, Settings.GetInt("StampDate", 0));
            return date.Length > 0 ? main + "\n" + date : main;
        }

        // ---------- coordinates & view ----------
        public PointF ToImg(Point p) { return new PointF((p.X - Pan.X) / Zoom, (p.Y - Pan.Y) / Zoom); }
        public PointF ToScr(PointF p) { return new PointF(p.X * Zoom + Pan.X, p.Y * Zoom + Pan.Y); }
        float Tol { get { return 6f * Dpi / Zoom; } }
        float RotDist { get { return 30f * Dpi / Zoom; } }

        public bool ShowRulers
        {
            get { return showRulers; }
            set { showRulers = value; ClampPan(); Invalidate(); }
        }
        public float RulerSize { get { return showRulers ? (float)Math.Round(20f * Dpi) : 0f; } }

        /// <summary>The part of the image the view shows: the crop, or the whole image while the crop tool is active.</summary>
        public RectangleF ViewRect
        {
            get
            {
                if (Image == null) return RectangleF.Empty;
                if (CropRect.HasValue && tool != Tool.Crop) return CropRect.Value;
                return new RectangleF(0, 0, Image.Width, Image.Height);
            }
        }

        void ClampPan()
        {
            if (Image == null) return;
            RectangleF vr = ViewRect;
            float w = vr.Width * Zoom, h = vr.Height * Zoom, m = 60f * Dpi;
            if (LockInside)
            {
                // lock on: the view never scrolls past the picture's edges; a picture smaller than the window stays centred
                float rs = RulerSize, aw = Width - rs, ah = Height - rs;
                float px = w <= aw ? rs + (aw - w) / 2f - vr.X * Zoom : Geo.Clamp(Pan.X, Width - w - vr.X * Zoom, rs - vr.X * Zoom);
                float py = h <= ah ? rs + (ah - h) / 2f - vr.Y * Zoom : Geo.Clamp(Pan.Y, Height - h - vr.Y * Zoom, rs - vr.Y * Zoom);
                Pan = new PointF(px, py);
                return;
            }
            Pan = new PointF(Geo.Clamp(Pan.X, m - w - vr.X * Zoom, Width - m - vr.X * Zoom),
                             Geo.Clamp(Pan.Y, m - h - vr.Y * Zoom, Height - m - vr.Y * Zoom));
        }

        void ViewMoved()
        {
            ClampPan();
            LayoutEditBox();
            Invalidate();
            if (ViewChanged != null) ViewChanged(this, EventArgs.Empty);
        }

        public void ZoomAt(float z, Point at)
        {
            z = Math.Max(0.05f, Math.Min(32f, z));
            PointF ip = ToImg(at);
            Zoom = z;
            Pan = new PointF(at.X - ip.X * Zoom, at.Y - ip.Y * Zoom);
            ViewMoved();
        }

        public void ZoomCenter(float z) { ZoomAt(z, new Point(Width / 2, Height / 2)); }

        public void ZoomStep(int dir)
        {
            float[] steps = { 0.05f, 0.1f, 0.125f, 0.25f, 0.33f, 0.5f, 0.67f, 0.75f, 1f, 1.5f, 2f, 3f, 4f, 6f, 8f, 12f, 16f, 24f, 32f };
            float z = Zoom;
            if (dir > 0) { foreach (float s in steps) if (s > Zoom + 0.001f) { z = s; break; } }
            else { for (int i = steps.Length - 1; i >= 0; i--) if (steps[i] < Zoom - 0.001f) { z = steps[i]; break; } }
            ZoomCenter(z);
        }

        /// <summary>Shift while placing point n of a shape: level or upright, but the angle tool works in 45° steps
        /// (the vertex in 45° directions from the first arm's end, the last arm 45°, 90°, 135° … from the first).</summary>
        PointF ShiftSnap(Shape c, int n, PointF sp)
        {
            if (c.Kind == ShapeKind.Angle)
                return n >= 3 ? AngleArmSnap(c.Pts[1], c.Pts[0], sp) : Geo.SnapAngle(c.Pts[0], sp, 45);
            return Geo.SnapAngle(c.Pts[n - 2], sp, 90);
        }

        /// <summary>Angle arm with Shift: horizontal, vertical or 45° on the page, or a 45° step from the other arm –
        /// whichever is nearest the pointer (so a tilted first arm still allows a level or plumb second arm).</summary>
        internal static PointF AngleArmSnap(PointF vertex, PointF other, PointF p)
        {
            PointF onPage = Geo.SnapAngle(vertex, p, 45);
            PointF fromArm = SnapArm(vertex, other, p, 45);
            return Geo.Dist(onPage, p) <= Geo.Dist(fromArm, p) ? onPage : fromArm;
        }

        /// <summary>p moved round the vertex so the angle between (vertex→other) and (vertex→p) is a multiple of 'step' degrees; its distance stays.</summary>
        internal static PointF SnapArm(PointF vertex, PointF other, PointF p, double step)
        {
            double d = Geo.Dist(vertex, p);
            if (d < 1e-6 || Geo.Dist(vertex, other) < 1e-6) return p;
            double a0 = Math.Atan2(other.Y - vertex.Y, other.X - vertex.X) * 180.0 / Math.PI;
            double a = Math.Atan2(p.Y - vertex.Y, p.X - vertex.X) * 180.0 / Math.PI;
            double rel = Math.Round((a - a0) / step) * step;
            double r = (a0 + rel) * Math.PI / 180.0;
            return new PointF((float)(vertex.X + d * Math.Cos(r)), (float)(vertex.Y + d * Math.Sin(r)));
        }

        /// <summary>Fit the visible image (or crop) in the window and centre it (Home key).</summary>
        public void Fit()
        {
            if (Image == null || Width < 10 || Height < 10) return;
            RectangleF vr = ViewRect;
            float rs = RulerSize, aw = Width - rs, ah = Height - rs;
            float z = Math.Min((aw - 24f) / vr.Width, (ah - 24f) / vr.Height);
            Zoom = Math.Max(0.05f, Math.Min(1f, z));
            Pan = new PointF(rs + (aw - vr.Width * Zoom) / 2f - vr.X * Zoom, rs + (ah - vr.Height * Zoom) / 2f - vr.Y * Zoom);
            ViewMoved();
        }

        // ---------- undo ----------
        public DocState Snapshot()
        {
            DocState s = new DocState();
            s.Image = Image;
            s.Shapes = Shapes.ConvertAll(x => x.Clone());
            s.Scale = Scale.Clone();
            s.Crop = CropRect;
            s.AddedRoom = (int[])AddedRoom.Clone();
            s.Flattened = Flattened;
            s.HGuides = HGuides.ToArray(); s.VGuides = VGuides.ToArray();
            return s;
        }

        /// <summary>1.4.2: room added round the picture (left, top, right, bottom) by Ctrl+Plus or Extend canvas.
        /// Ctrl+Minus only takes this room away again: it never cuts into the picture itself.</summary>
        public int[] AddedRoom = new int[4];
        /// <summary>Correct perspective made this picture: a pixel no longer has the size it had on the PDF page.</summary>
        public bool Flattened;

        public void PushUndo(DocState s)
        {
            EndDrag();      // a key pressed in the middle of a drag: the drag is a step of its own, before this one
            undo.Add(s);
            // hiding or showing shapes changes no drawing: what was undone can still be redone (only hide steps waiting there go)
            int keep = s.ViewOnly ? redo.FindLastIndex(d => !d.ViewOnly) + 1 : 0;
            List<DocState> dropped = redo.GetRange(keep, redo.Count - keep);
            redo.RemoveRange(keep, redo.Count - keep);
            if (undo.Count > 300) { dropped.Add(undo[0]); undo.RemoveAt(0); }
            TrimUndoPictures(dropped);
            foreach (DocState d in dropped) ReleaseImage(d.Image);
            // pasted pictures are shared by steps and copies, so they are not disposed here; Windows memory does not wake the collector by itself
            HashSet<Bitmap> gone = new HashSet<Bitmap>();
            foreach (DocState d in dropped) foreach (Shape x in d.Shapes) if (x.Img != null && (long)x.Img.Width * x.Img.Height > 2000000) gone.Add(x.Img);
            if (gone.Count == 0) return;
            foreach (Shape x in Shapes) gone.Remove(x.Img);
            foreach (List<DocState> steps in new[] { undo, redo }) foreach (DocState d in steps) foreach (Shape x in d.Shapes) gone.Remove(x.Img);
            if (gone.Count > 0) { gone = null; dropped = null; GC.Collect(); }
        }

        /// <summary>Ends a drag of shapes, a handle or the crop; true when it changed something (one undo step).</summary>
        bool EndDrag()
        {
            DocState b = before;
            bool changed = b != null && changedDuringDrag && (!dragBody || Moved(b));
            dragH = null; dragOrig = null; dragBody = false; cropDrag = -1; changedDuringDrag = false; before = null; pendingSingle = null;
            if (changed) PushUndo(b);
            return changed;
        }

        /// <summary>Whether a shape lies elsewhere than in b (locked shapes, and those at the edge of a locked picture, stay).</summary>
        bool Moved(DocState b)
        {
            if (Shapes.Count != b.Shapes.Count) return true;
            for (int i = 0; i < Shapes.Count; i++)
                for (int j = 0; j < Shapes[i].Pts.Count; j++) if (Shapes[i].Pts[j] != b.Shapes[i].Pts[j]) return true;
            return false;
        }

        /// <summary>Old pictures kept for undo may take this much memory; the newest 3 steps are always kept.</summary>
        internal long UndoByteLimit = 1L << 30;
        internal int UndoCount { get { return undo.Count; } }
        internal DocState LastStep { get { return undo.Count > 0 ? undo[undo.Count - 1] : null; } }

        void TrimUndoPictures(List<DocState> dropped)
        {
            HashSet<Bitmap> seen = new HashSet<Bitmap> { null, Image };     // steps that only moved shapes share one picture
            foreach (Shape s in Shapes) seen.Add(s.Img);
            long bytes = 0;
            for (int i = undo.Count - 1; i >= 0; i--)
            {
                long was = bytes;
                if (seen.Add(undo[i].Image)) bytes += 4L * undo[i].Image.Width * undo[i].Image.Height;
                foreach (Shape s in undo[i].Shapes) if (seen.Add(s.Img)) bytes += 4L * s.Img.Width * s.Img.Height;      // pasted pictures too
                if (bytes == was) continue;
                if (bytes > UndoByteLimit && undo.Count - 1 - i >= 3)
                {
                    dropped.AddRange(undo.GetRange(0, i + 1));
                    undo.RemoveRange(0, i + 1);
                    return;
                }
            }
        }

        /// <summary>The picture shown and those of all steps.</summary>
        IEnumerable<Bitmap> Pictures()
        {
            yield return Image;
            if (before != null) yield return before.Image;
            if (editBefore != null) yield return editBefore.Image;
            foreach (DocState d in undo) yield return d.Image;
            foreach (DocState d in redo) yield return d.Image;
        }

        /// <summary>Disposes a bitmap that is no longer the current picture, part of any undo / redo step, or the colours of a gray one of these.</summary>
        void ReleaseImage(Bitmap b)
        {
            GrayOf g;
            if (b == null) return;
            foreach (Bitmap p in Pictures()) if (p != null && (ReferenceEquals(p, b) || (grays.TryGetValue(p, out g) && ReferenceEquals(g.From, b)))) return;
            Renderer.ReleaseCache(b);
            b.Dispose();
            if (grays.TryGetValue(b, out g)) ReleaseImage(g.From);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (layer != null) { layer.Dispose(); layer = null; }
                if (pic != null) { pic.Dispose(); pic = null; }
                if (picTimer != null) { picTimer.Dispose(); picTimer = null; }
                if (restTimer != null) { restTimer.Dispose(); restTimer = null; }
                if (mTimer != null) mTimer.Dispose();
                if (editBox != null)
                {
                    Font ef = editBox.Font;
                    Controls.Remove(editBox);
                    editBox.Dispose();
                    editBox = null;
                    if (ef != null) ef.Dispose();
                }
                // several undo steps share one bitmap when only the shapes changed: dispose each bitmap once
                List<Bitmap> owned = new List<Bitmap>();
                Action<Bitmap> own = b => { if (b != null && !owned.Exists(x => ReferenceEquals(x, b))) owned.Add(b); };
                GrayOf g;
                foreach (Bitmap p in Pictures()) { own(p); if (p != null && grays.TryGetValue(p, out g)) own(g.From); }
                // pasted pictures and render caches: undo steps share a pasted picture with the drawing, so free each once
                List<Shape> all = new List<Shape>(Shapes);
                foreach (DocState d in undo) all.AddRange(d.Shapes);
                foreach (DocState d in redo) all.AddRange(d.Shapes);
                if (before != null) all.AddRange(before.Shapes);
                if (editBefore != null) all.AddRange(editBefore.Shapes);
                foreach (Shape s in all) { s.ClearCache(); if (s.Img != null) own(s.Img); }
                undo.Clear(); redo.Clear(); before = null; editBefore = null;
                Image = null;
                foreach (Bitmap b in owned) { Renderer.ReleaseCache(b); b.Dispose(); }
            }
            base.Dispose(disposing);
        }

        internal bool RestoringView;        // DocChanged comes from undoing a hide or show: nothing new to save

        void Restore(DocState s)
        {
            // keep the same shapes selected (by position) so the style panel shows their restored values
            List<int> idx = new List<int>();
            List<ShapeKind> kinds = new List<ShapeKind>();
            foreach (Shape x in Sel) { idx.Add(Shapes.IndexOf(x)); kinds.Add(x.Kind); }
            bool cropChanged = s.Crop != CropRect;
            Image = s.Image; Shapes = s.Shapes; Scale = s.Scale; CropRect = s.Crop;
            AddedRoom = s.AddedRoom != null ? (int[])s.AddedRoom.Clone() : new int[4];
            Flattened = s.Flattened;
            HGuides.Clear(); HGuides.AddRange(s.HGuides);
            VGuides.Clear(); VGuides.AddRange(s.VGuides);
            guideAxis = 0; guideIdx = -1;
            Sel.Clear();
            for (int i = 0; i < idx.Count; i++)
                if (idx[i] >= 0 && idx[i] < Shapes.Count && Shapes[idx[i]].Kind == kinds[i] && !Shapes[idx[i]].Hidden) Sel.Add(Shapes[idx[i]]);
            if (tool != Tool.CopyBase) creating = null;      // more copies from the same point can follow
            if (cropChanged) Fit();
            RestoringView = s.ViewOnly;
            try { FireDoc(); } finally { RestoringView = false; }
            FireSel(); Invalidate();
        }

        public bool CanUndo { get { return undo.Count > 0; } }
        public bool CanRedo { get { return redo.Count > 0; } }

        public void Undo()
        {
            EndTextEdit(true);
            EndDrag();
            if (m2p > 0) { EndM2P(); return; }
            if (creating != null && (tool != Tool.CopyBase || copies == 0)) { creating = null; Invalidate(); return; }
            if (copies > 0) copies--;
            if (perspPts != null) { perspPts = null; Invalidate(); return; }
            if (alignShape != null) { EndAlign(); return; }
            if (undo.Count == 0) return;
            DocState now = Snapshot(), s = undo[undo.Count - 1];
            now.ViewOnly = s.ViewOnly;
            redo.Add(now); undo.RemoveAt(undo.Count - 1);
            Restore(s);
        }

        public void Redo()
        {
            EndTextEdit(true);
            EndDrag();
            if (redo.Count == 0) return;
            if (tool == Tool.CopyBase) copies++;
            DocState now = Snapshot(), s = redo[redo.Count - 1];
            now.ViewOnly = s.ViewOnly;
            undo.Add(now); redo.RemoveAt(redo.Count - 1);
            Restore(s);
        }

        void FireDoc() { perspPts = null; alignShape = null; m2p = 0; measured = null; ghosts = null; if (DocChanged != null) DocChanged(this, EventArgs.Empty); }
        void FireSel() { if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty); }

        public void NotifyDocChanged() { FireDoc(); Invalidate(); }

        /// <summary>exact: it was worked out from another shape and stays at its place, also where it sticks out of a locked picture.</summary>
        void AddShape(Shape s, bool exact = false)
        {
            ClearMarked();
            PushUndo(Snapshot());
            Shapes.Add(s);
            if (!exact) KeepInside(new List<Shape> { s });
            Selected = s;
            FireDoc(); FireSel(); Invalidate();
        }

        List<Shape> SelInOrder() { return Shapes.FindAll(x => Sel.Contains(x)); }

        /// <summary>The selected shapes that may be removed; none = says why.</summary>
        List<Shape> Removable()
        {
            List<Shape> del = SelInOrder().FindAll(x => !x.Locked);
            if (Sel.Count > 0 && del.Count == 0 && Message != null) Message("Locked shapes cannot be deleted – unlock them first");
            return del;
        }

        public void DeleteSelected()
        {
            List<Shape> del = Removable();
            if (del.Count == 0) return;
            PushUndo(Snapshot());
            foreach (Shape s in del) { Shapes.Remove(s); Sel.Remove(s); }
            FireDoc(); FireSel(); Invalidate();
        }

        /// <summary>1.6: lock the selected shapes (all locked already = unlock them).</summary>
        public void ToggleShapeLock()
        {
            if (Sel.Count == 0) return;
            bool on = !Sel.TrueForAll(x => x.Locked);
            PushUndo(Snapshot());
            foreach (Shape s in Sel) s.Locked = on;
            FireDoc(); FireSel(); Invalidate();
            if (Message != null) Message(on ? "Locked – it cannot be moved, resized or deleted" : "Unlocked");
        }

        /// <summary>1.6: view only – some or all shapes are hidden on the canvas; saving and copying still include them.</summary>
        public bool AnyHidden { get { return Shapes.Exists(x => x.Hidden); } }

        public void ToggleHideAll()
        {
            if (AnyHidden) SetHidden(x => false, "Shapes shown");
            else HideAll();
        }

        public void HideAll() { SetHidden(x => true, "All shapes hidden (view only) – press Ctrl+Shift+H to show them"); }

        /// <summary>1.6: shows only the selected shapes.</summary>
        public void Isolate()
        {
            if (Sel.Count > 0) SetHidden(x => !Sel.Contains(x), "Only the selected shapes are shown (view only) – press Ctrl+Shift+H to show all");
        }

        public void HideSelected()
        {
            if (Sel.Count > 0) SetHidden(x => x.Hidden || Sel.Contains(x), "Selected shapes hidden (view only) – press Ctrl+Shift+H to show all");
        }

        void SetHidden(Predicate<Shape> hide, string said)
        {
            EndTextEdit(true);
            if (!Shapes.Exists(x => x.Hidden != hide(x))) return;
            EndAlign();
            DocState before = Snapshot();
            before.ViewOnly = true;
            PushUndo(before);
            foreach (Shape s in Shapes) s.Hidden = hide(s);
            Sel.RemoveAll(x => x.Hidden);
            FireSel(); FireState(); Invalidate();      // not FireDoc: the drawing itself has not changed
            if (Message != null) Message(said);
        }

        public void SelectShape(Shape s)
        {
            if (s != null) s.Hidden = false;       // picked in the list or by Find: this one shows again
            Selected = s;
            FireSel(); Invalidate();
        }

        public void SelectAll()
        {
            EndTextEdit(true);
            if (tool != Tool.Select) CurrentTool = Tool.Select;
            Sel.Clear();
            foreach (Shape s in Shapes) if (!NotShown(s)) Sel.Add(s);
            FireSel(); Invalidate();
        }

        /// <summary>Selects every shape of the same type as 'like' (Ctrl+click takes one out again).</summary>
        public void SelectSimilar(Shape like)
        {
            EndTextEdit(true);
            if (tool != Tool.Select) CurrentTool = Tool.Select;
            Sel.Clear();
            foreach (Shape s in Shapes) if (!NotShown(s) && Similar(s, like)) Sel.Add(s);
            FireSel(); Invalidate();
        }

        static bool Similar(Shape a, Shape b)
        {
            if (a.Kind != b.Kind || IsFillShape(a) != IsFillShape(b) || a.IsLeader != b.IsLeader || a.IsMarkerPen != b.IsMarkerPen) return false;
            // numbers, letters and each symbol are their own series; so is each focus effect and text mark
            if ((a.Kind == ShapeKind.Counter || a.Kind == ShapeKind.Highlight || a.Kind == ShapeKind.Markup) && a.Mode != b.Mode) return false;
            return !a.IsSymbolMarker || a.Text == b.Text;
        }

        // ---------- clipboard & order ----------
        public static bool ClipboardHasShapes
        {
            get { try { return Clipboard.ContainsData(ProjectFile.ClipFormat); } catch { return false; } }
        }

        public bool CopySelection() { return CopyShapes(SelInOrder()); }

        static bool CopyShapes(List<Shape> list)
        {
            if (list.Count == 0) return false;
            try
            {
                DataObject d = new DataObject();
                d.SetData(ProjectFile.ClipFormat, ProjectFile.ShapesToXml(list));
                Clipboard.SetDataObject(d, true);
                return true;
            }
            catch { return false; }
        }

        public void CutSelection() { if (CopyShapes(Removable())) DeleteSelected(); }      // a locked shape stays, so it is not copied either

        /// <summary>Pastes shapes from the clipboard. at = put the group's centre there; null = offset from the original.</summary>
        public bool PasteShapes(PointF? at)
        {
            string xml;
            try { xml = Clipboard.GetData(ProjectFile.ClipFormat) as string; } catch { return false; }
            List<Shape> list;
            try { list = ProjectFile.ShapesFromXml(xml); } catch { return false; }
            if (list.Count == 0) return false;
            EndTextEdit(true);
            float dx, dy;
            if (at.HasValue)
            {
                RectangleF b = GroupBounds(list);
                PointF c = Geo.Center(b);
                dx = at.Value.X - c.X; dy = at.Value.Y - c.Y;
            }
            else
            {
                pasteCount = xml == lastPasteXml ? pasteCount + 1 : 1;
                lastPasteXml = xml;
                dx = dy = 12f * pasteCount;
            }
            PushUndo(Snapshot());
            Sel.Clear();
            foreach (Shape s in list) { s.Locked = false; CopiedOrigin(s); s.Offset(dx, dy); Shapes.Add(s); Sel.Add(s); }
            KeepInside(list);
            if (tool != Tool.Select) CurrentTool = Tool.Select;
            FireDoc(); FireSel(); Invalidate();
            return true;
        }

        /// <summary>Point i dragged to p with Shift: moved so one edge to a neighbour is exactly horizontal or vertical,
        /// whichever needs the smallest move.</summary>
        internal static PointF LevelWithNeighbour(List<PointF> pts, int i, bool closed, PointF p)
        {
            PointF best = p;
            float least = float.MaxValue;
            foreach (int step in new int[] { -1, 1 })
            {
                int j = i + step;
                if (closed) j = (j + pts.Count) % pts.Count;
                if (j < 0 || j >= pts.Count || j == i) continue;
                float dx = Math.Abs(p.X - pts[j].X), dy = Math.Abs(p.Y - pts[j].Y);
                if (dy < least) { least = dy; best = new PointF(p.X, pts[j].Y); }
                if (dx < least) { least = dx; best = new PointF(pts[j].X, p.Y); }
            }
            return best;
        }

        /// <summary>Some browsers put a picture's web address beside the picture: then the picture is what was meant.</summary>
        internal static bool IsPictureAddress(string text, bool hasPicture)
        {
            if (!hasPicture || text == null) return false;
            text = text.Trim();
            return text.IndexOfAny(new char[] { ' ', '\t', '\n' }) < 0 &&
                (text.StartsWith("http", StringComparison.OrdinalIgnoreCase) && text.Contains("://") || text.StartsWith("data:image", StringComparison.OrdinalIgnoreCase));
        }

        public static string ClipboardText
        {
            get { try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; } catch { return null; } }
        }

        /// <summary>The clipboard's text, unless it is only the web address beside a copied picture.</summary>
        public static string ClipboardWords
        {
            get { string t = ClipboardText; return IsPictureAddress(t, ClipboardHasImage) ? null : t; }
        }

        /// <summary>Pastes text from another program as a text box in the Text tool's style, centred on 'at' or the view;
        /// text wider than the view wraps. False if there is nothing to show.</summary>
        public bool PasteText(string text, PointF? at)
        {
            if (text == null || Image == null) return false;
            if (text.Length > 32767) text = text.Substring(0, 32767);       // what the text box itself holds
            text = ProjectFile.CleanText(text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ")).TrimEnd();
            if (text.Length == 0) return false;
            EndTextEdit(true);
            RectangleF vis = RectangleF.Intersect(ViewRect, Geo.Rect(ToImg(new Point((int)RulerSize, (int)RulerSize)), ToImg(new Point(Width, Height))));
            if (vis.Width < 4 || vis.Height < 4) vis = ViewRect;
            Shape s = NewShape(Tool.Text, vis.Location);
            s.Text = text;
            List<Shape> one = new List<Shape> { s };
            if (GroupBounds(one).Width > vis.Width * 0.9f) s.Pts.Add(new PointF(s.Pts[0].X + vis.Width * 0.9f, s.Pts[0].Y));
            PointF c = Geo.Center(GroupBounds(one)), to = at.HasValue ? at.Value : Geo.Center(vis);
            s.Offset(to.X - c.X, to.Y - c.Y);
            if (tool != Tool.Select) CurrentTool = Tool.Select;
            AddShape(s);
            return true;
        }

        public static bool ClipboardHasImage
        {
            get { try { return Clipboard.ContainsImage() || Clipboard.ContainsData("PNG") || Clipboard.ContainsFileDropList(); } catch { return false; } }
        }

        /// <summary>Pastes a picture from the clipboard (image or copied image file) as a movable, scalable image shape.</summary>
        public bool PasteImage(PointF? at)
        {
            Bitmap b = null;
            try
            {
                using (Bitmap im = App.ClipboardPicture())      // prefers the PNG form, which keeps transparency
                    if (im != null) { ProjectFile.CheckImageSize(im.Width, im.Height); b = Effects.To32(im); }
                if (b == null && Clipboard.ContainsFileDropList())
                    foreach (string f in Clipboard.GetFileDropList())
                    {
                        b = LoadImageFile(f);
                        if (b != null) break;
                    }
            }
            catch (Exception) { if (b != null) b.Dispose(); return false; }
            if (b == null) return false;
            InsertImage(b, at);
            return true;
        }

        /// <summary>Loads a picture file for inserting; null if it isn't a readable image.</summary>
        public static Bitmap LoadImageFile(string path)
        {
            try
            {
                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (Array.IndexOf(new string[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" }, ext) < 0) return null;
                using (System.IO.FileStream fs = System.IO.File.OpenRead(Output.LongPath(path)))
                using (System.Drawing.Image im = System.Drawing.Image.FromStream(fs, false, true))
                {
                    ProjectFile.CheckImageSize(im.Width, im.Height);
                    Upright(im);
                    return Effects.To32(im);
                }
            }
            catch (Exception) { return null; }
        }

        /// <summary>Turns a photo the way its camera says it was held (the JPG "orientation" tag).</summary>
        public static void Upright(System.Drawing.Image im)
        {
            if (Array.IndexOf(im.PropertyIdList, 0x112) < 0) return;
            byte[] v = im.GetPropertyItem(0x112).Value;
            RotateFlipType[] turn = { RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX,
                RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };
            if (v != null && v.Length > 0 && v[0] >= 2 && v[0] <= 8) im.RotateFlip(turn[v[0] - 2]);
        }

        /// <summary>Adds a picture on top of the canvas at its real size (1 picture pixel = 1 pixel here), centred on 'at' or
        /// the view; only a picture bigger than the whole picture being edited is made smaller to fit it (never enlarged).
        /// Right-click → Reset picture brings back the real size.</summary>
        public void InsertImage(Bitmap b, PointF? at)
        {
            EndTextEdit(true);
            RectangleF vis = RectangleF.Intersect(ViewRect, Geo.Rect(ToImg(new Point((int)RulerSize, (int)RulerSize)), ToImg(new Point(Width, Height))));
            if (vis.Width < 4 || vis.Height < 4) vis = ViewRect;
            RectangleF room = Image != null ? KeepArea : vis;
            if (room.Width < 4 || room.Height < 4) room = vis;
            float sc = Math.Min(1f, Math.Min(room.Width / b.Width, room.Height / b.Height));
            float w = Math.Max(4f, b.Width * sc), h = Math.Max(4f, b.Height * sc);
            PointF c = at.HasValue ? at.Value : Geo.Center(vis);
            Shape s = new Shape();
            s.Kind = ShapeKind.Image;
            s.Img = b;
            s.FillOpacity = 100;
            s.Width = 0;
            s.Stroke = Color.FromArgb(60, 60, 60);
            s.Pts.Add(new PointF(c.X - w / 2f, c.Y - h / 2f));
            s.Pts.Add(new PointF(c.X + w / 2f, c.Y + h / 2f));
            if (tool != Tool.Select) CurrentTool = Tool.Select;
            AddShape(s);
        }

        /// <summary>A picture back to its real size (1 picture pixel = 1 pixel) and upright, around its middle.</summary>
        public void ResetPicture(Shape s)
        {
            if (s == null || s.Locked || s.Kind != ShapeKind.Image || s.Img == null || s.Pts.Count < 2) return;
            EndTextEdit(true);
            PointF c = ShapeOps.Center(s);
            float w = s.Img.Width, h = s.Img.Height;
            PointF a = new PointF(c.X - w / 2f, c.Y - h / 2f), b = new PointF(c.X + w / 2f, c.Y + h / 2f);
            if (s.Angle == 0 && Geo.Dist(s.Pts[0], a) < 0.01 && Geo.Dist(s.Pts[1], b) < 0.01) return;      // real size already: no empty undo step
            PushUndo(Snapshot());
            s.Pts[0] = a;
            s.Pts[1] = b;
            s.Angle = 0;
            s.ClearCache();
            FireDoc(); FireSel(); Invalidate();
        }

        /// <summary>How see-through a picture is (100 = solid); the same as the Fill opacity slider for a picture.</summary>
        public void SetPictureOpacity(Shape s, int percent)
        {
            if (s == null || s.Kind != ShapeKind.Image || s.FillOpacity == percent) return;
            PushUndo(Snapshot());
            s.FillOpacity = Math.Max(0, Math.Min(100, percent));
            s.ClearCache();
            FireDoc(); FireSel(); Invalidate();
        }

        public void DuplicateSelection()
        {
            if (Sel.Count == 0) return;
            EndTextEdit(true);
            PushUndo(Snapshot());
            List<Shape> src = SelInOrder();
            Sel.Clear();
            foreach (Shape s in src) { Shape c = Copied(s, 12, 12); Shapes.Add(c); Sel.Add(c); }
            KeepInside(new List<Shape>(Sel));
            FireDoc(); FireSel(); Invalidate();
        }

        /// <summary>A drawing has one origin: a copy of it becomes an ordinary coordinate point.</summary>
        void CopiedOrigin(Shape s)
        {
            if (s.Kind != ShapeKind.Origin || !HasOrigin) return;
            s.Kind = ShapeKind.Coord; s.Mode = 0; s.Text = "";
            s.Pts.Add(new PointF(s.Pts[0].X + 40f * Dpi / Zoom, s.Pts[0].Y - 34f * Dpi / Zoom));     // its label
        }

        // ---------- lock: keep everything inside the picture ----------
        /// <summary>On: drawing, moving, pasting and resizing stay inside the picture (or its crop).</summary>
        public bool LockInside;

        RectangleF KeepArea { get { return CropRect.HasValue ? (RectangleF)CropRect.Value : new RectangleF(0, 0, Image.Width, Image.Height); } }

        /// <summary>A point held inside the picture while the lock is on.</summary>
        PointF Keep(PointF p)
        {
            if (!LockInside || Image == null) return p;
            RectangleF a = KeepArea;
            return new PointF(Geo.Clamp(p.X, a.X, a.Right), Geo.Clamp(p.Y, a.Y, a.Bottom));
        }

        /// <summary>Slides shapes back inside the picture as a group (lock on). Bigger than the picture = top-left aligned.</summary>
        internal void KeepInside(List<Shape> list)
        {
            if (!LockInside || Image == null || list == null) return;
            list = list.FindAll(s => !s.Locked);
            if (list.Count == 0) return;
            SizeF back = Pull(list, 0, 0);
            if (!back.IsEmpty) { MoveShapes(list, back.Width, back.Height); foreach (Shape s in list) s.ClearCache(); }
        }

        /// <summary>How far the shapes, moved by mx, my, have to come back to be inside the picture.</summary>
        SizeF Pull(List<Shape> list, float mx, float my, bool whole = false)
        {
            // a leader on its own: only its text, the tip stays where it is (not when it is moved whole)
            RectangleF a = KeepArea, b = !whole && list.Count == 1 && list[0].IsLeader ? ShapeOps.LocalRect(list[0]) : KeepBounds(list[0]);
            for (int i = 1; i < list.Count; i++) b = RectangleF.Union(b, KeepBounds(list[i]));
            b.Offset(mx, my);
            float dx = 0, dy = 0;
            if (b.Right > a.Right) dx = a.Right - b.Right;
            if (b.X + dx < a.X) dx = a.X - b.X;
            if (b.Bottom > a.Bottom) dy = a.Bottom - b.Bottom;
            if (b.Y + dy < a.Y) dy = a.Y - b.Y;
            return new SizeF(dx, dy);
        }

        /// <summary>Moves the shapes that are not locked. A leader on its own keeps its tip on its point.</summary>
        static void MoveShapes(List<Shape> list, float dx, float dy)
        {
            foreach (Shape s in list)
            {
                if (s.Locked) continue;
                PointF tip = s.Pts[s.Pts.Count - 1];
                s.Offset(dx, dy);
                if (s.IsLeader && list.Count == 1) s.Pts[s.Pts.Count - 1] = tip;
            }
        }

        /// <summary>What has to stay inside: a measurement's points (its value box may overhang a little, and moving it
        /// would put it off the lines it measures); a pasted picture's middle (the lock cuts it at the edge, so it may
        /// stick out; pulling it all in made it jump when dragged); for everything else the whole drawn shape.</summary>
        static RectangleF KeepBounds(Shape s)
        {
            if (s.Kind == ShapeKind.Image && s.Pts.Count >= 2) return new RectangleF(ShapeOps.Center(s), SizeF.Empty);
            if ((s.IsMeasure || s.IsPoly || s.Kind == ShapeKind.Line || s.Kind == ShapeKind.Arrow || s.Kind == ShapeKind.Arc) && s.Pts.Count > 0)
            {
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                foreach (PointF p in s.Pts) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); }
                return RectangleF.FromLTRB(x0, y0, x1, y1);
            }
            return ShapeOps.Bounds(s);
        }

        /// <summary>Lock on: a shape lying wholly outside the picture is hidden (not drawn, not picked) until the lock is off.
        /// Nothing is moved; a shape that sticks out is only cut at the picture's edge. Also true for one hidden by Hide all or Isolate.</summary>
        public bool NotShown(Shape s)
        {
            if (s.Hidden) return true;
            if (!LockInside || Image == null) return false;
            return !KeepArea.IntersectsWith(ShapeOps.Bounds(s));
        }

        /// <summary>Switch the lock: shapes stay where they are; outside parts are hidden and the view stays on the picture.</summary>
        public void SetLock(bool on)
        {
            LockInside = on;
            if (on)
            {
                Sel.RemoveAll(NotShown);
                FireSel();
            }
            ClampPan();
            Invalidate();
            if (ViewChanged != null) ViewChanged(this, EventArgs.Empty);
        }

        static RectangleF GroupBounds(List<Shape> list)
        {
            RectangleF r = RectangleF.Empty;
            bool first = true;
            foreach (Shape s in list)
            {
                RectangleF b = ShapeOps.Bounds(s);
                r = first ? b : RectangleF.Union(r, b);
                first = false;
            }
            return r;
        }

        /// <summary>Draw order: 0 = bring to front, 1 = bring forward, 2 = send backward, 3 = send to back.</summary>
        public void Order(int op)
        {
            if (Sel.Count == 0) return;
            List<Shape> sel = SelInOrder();
            List<Shape> now = new List<Shape>(Shapes);
            int n = now.Count;
            switch (op)
            {
                case 0: foreach (Shape s in sel) now.Remove(s); now.AddRange(sel); break;
                case 3: foreach (Shape s in sel) now.Remove(s); now.InsertRange(0, sel); break;
                case 1:
                    for (int i = n - 2; i >= 0; i--)
                        if (Sel.Contains(now[i]) && !Sel.Contains(now[i + 1])) { Shape t = now[i]; now[i] = now[i + 1]; now[i + 1] = t; }
                    break;
                case 2:
                    for (int i = 1; i < n; i++)
                        if (Sel.Contains(now[i]) && !Sel.Contains(now[i - 1])) { Shape t = now[i]; now[i] = now[i - 1]; now[i - 1] = t; }
                    break;
            }
            bool same = true;
            for (int i = 0; i < n; i++) if (Shapes[i] != now[i]) { same = false; break; }
            if (same) return;      // nothing moved: no undo step, and Redo stays
            PushUndo(Snapshot());
            Shapes = now;
            FireDoc(); Invalidate();
        }

        // ---------- crop ----------
        void DoCrop(RectangleF rf)
        {
            Rectangle r = Rectangle.Round(rf);
            r.Intersect(new Rectangle(0, 0, Image.Width, Image.Height));
            if (r.Width < 2 || r.Height < 2 || CropRect == r) return;
            PushUndo(Snapshot());
            CropRect = r;
            Sel.Clear();
            FireDoc(); FireSel(); Invalidate();
        }


        public void RemoveCrop()
        {
            if (!CropRect.HasValue) return;
            PushUndo(Snapshot());
            CropRect = null;
            Fit(); FireDoc();
        }

        /// <summary>Makes the crop permanent (used before effects that work on the image edge). Caller pushes undo.</summary>
        void BakeCrop()
        {
            if (!CropRect.HasValue) return;
            Rectangle r = CropRect.Value;
            // added room that the crop cut away is gone too
            AddedRoom = RoomAfterCrop(r);
            Image = CutOut(Image, r);
            List<Shape> moved = new List<Shape>();
            foreach (Shape s in Shapes) { Shape c = s.Clone(); c.Offset(-r.X, -r.Y); c.ClearCache(); moved.Add(c); }
            Shapes = moved;
            for (int i = 0; i < HGuides.Count; i++) HGuides[i] -= r.Y;
            for (int i = 0; i < VGuides.Count; i++) VGuides[i] -= r.X;
            CropRect = null;
        }

        static Bitmap CutOut(Bitmap img, Rectangle r)
        {
            Bitmap b = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
                g.DrawImage(img, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
            return b;
        }

        /// <summary>The added room left on each side once cropped to 'r' – never more than the crop itself is wide or tall.</summary>
        int[] RoomAfterCrop(Rectangle r)
        {
            int[] m = AddedRoom;
            return new int[] { Math.Min(r.Width, Math.Max(0, m[0] - r.X)), Math.Min(r.Height, Math.Max(0, m[1] - r.Y)),
                               Math.Min(r.Width, Math.Max(0, m[2] - (Image.Width - r.Right))), Math.Min(r.Height, Math.Max(0, m[3] - (Image.Height - r.Bottom))) };
        }

        static PointF[] BoxPts(RectangleF r)
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            return new PointF[] { new PointF(r.X, r.Y), new PointF(cx, r.Y), new PointF(r.Right, r.Y), new PointF(r.Right, cy),
                                  new PointF(r.Right, r.Bottom), new PointF(cx, r.Bottom), new PointF(r.X, r.Bottom), new PointF(r.X, cy) };
        }

        int CropHandleAt(Point sp)
        {
            if (!CropRect.HasValue) return -1;
            PointF[] hp = BoxPts(CropRect.Value);
            float r = 7f * Dpi;
            for (int i = 0; i < 8; i++)
            {
                PointF q = ToScr(hp[i]);
                if (Math.Abs(q.X - sp.X) <= r && Math.Abs(q.Y - sp.Y) <= r) return i;
            }
            return -1;
        }

        /// <summary>What a gray picture was made from, and what was done to it since: the colours can come back.</summary>
        class GrayOf
        {
            public Bitmap From;
            public Func<Bitmap, Bitmap> Since;      // null = nothing
            public Bitmap Colour() { return Since == null ? From : Since(From); }
            public GrayOf Then(Func<Bitmap, Bitmap> next)
            {
                Func<Bitmap, Bitmap> first = Since;
                return new GrayOf { From = From, Since = first == null ? next : b => { using (Bitmap t = first(b)) return next(t); } };
            }
        }
        // an entry goes with its gray picture
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<Bitmap, GrayOf> grays = new System.Runtime.CompilerServices.ConditionalWeakTable<Bitmap, GrayOf>();

        /// <summary>fx done to the picture; 'was' is the picture before the crop was made permanent.</summary>
        Bitmap Changed(Bitmap was, Rectangle? crop, Func<Bitmap, Bitmap> fx)
        {
            Bitmap nb = fx(Image);
            GrayOf g;
            if (!grays.TryGetValue(was, out g)) return nb;
            if (!ReferenceEquals(was, Image)) g = g.Then(b => CutOut(b, crop.Value));
            grays.Add(nb, g.Then(fx));
            return nb;
        }

        /// <summary>True while the picture is the grayscale one made by Adjust → Grayscale; the same command then switches it off.</summary>
        public bool IsGray
        {
            get
            {
                List<Shape> pics = SelectedPictures();
                GrayOf g;
                return pics.Count > 0 ? pics.TrueForAll(IsGrayPicture) : Image != null && grays.TryGetValue(Image, out g);
            }
        }
        const int BorderWidth = 4;

        /// <summary>Whole-image operations: effects, rotate and mirror. Annotations follow the image. With only pasted pictures
        /// selected it changes those instead. False = nothing was changed.</summary>
        public bool ImageOp(string op)
        {
            if (Image == null) return false;
            EndTextEdit(true);
            List<Shape> pics = SelectedPictures();
            if (pics.Count > 0) { creating = null; return PictureOp(pics, op); }
            int more = op == "border" ? 2 * BorderWidth : op == "shadow" ? Effects.ShadowOffset + Effects.ShadowBlur : 0;
            Size seen = CropRect.HasValue ? CropRect.Value.Size : Image.Size;
            // a project with a bigger picture could be saved but not opened again
            if (more > 0) try { ProjectFile.CheckImageSize(seen.Width + more, seen.Height + more); } catch (System.IO.InvalidDataException ex) { if (Message != null) Message(ex.Message); return false; }
            creating = null;
            PushUndo(Snapshot());
            // edge effects work on what you see: make the crop permanent first (same undo step)
            Bitmap preBake = Image;
            Rectangle? crop = CropRect;
            if (op == "border" || op == "shadow" || op == "torn") BakeCrop();
            Bitmap baked = ReferenceEquals(preBake, Image) ? null : Image;   // temporary cropped copy, replaced below
            int W = Image.Width, H = Image.Height;
            Bitmap nb = null;
            Func<Bitmap, Bitmap> fx = Effects.Turn(op);
            Func<PointF, PointF> map = null;
            float ad = 0;
            bool flip = false;
            switch (op)
            {
                case "border":
                    fx = b => Effects.Border(b, BorderWidth, Color.FromArgb(70, 70, 70));
                    map = p => new PointF(p.X + BorderWidth, p.Y + BorderWidth);
                    break;
                case "shadow": fx = Effects.DropShadow; break;
                case "torn": fx = b => Effects.TornEdge(b); break;
                case "gray":
                    GrayOf made;
                    if (IsGray && grays.TryGetValue(Image, out made)) nb = made.Colour();     // a switch: the colour picture comes back (undo of this step is gray again)
                    else { nb = Effects.Grayscale(Image); grays.Add(nb, new GrayOf { From = Image }); }
                    break;
                case "invert": break;
                case "rotcw": map = p => new PointF(H - p.Y, p.X); ad = 90; break;
                case "rotccw": map = p => new PointF(p.Y, W - p.X); ad = -90; break;
                case "fliph": map = p => new PointF(W - p.X, p.Y); flip = true; break;
                case "flipv": map = p => new PointF(p.X, H - p.Y); flip = true; break;
                default: undo.RemoveAt(undo.Count - 1); return false;
            }
            if (fx != null) nb = Changed(preBake, crop, fx);
            List<Shape> ns = new List<Shape>();
            foreach (Shape s in Shapes)
            {
                Shape c = s.Clone();
                c.ClearCache();
                if (map != null) ShapeOps.Transform(c, map, ad, flip);
                ns.Add(c);
            }
            if (map != null && CropRect.HasValue)
            {
                Rectangle r = CropRect.Value;
                PointF a = map(new PointF(r.X, r.Y)), b = map(new PointF(r.Right, r.Bottom));
                CropRect = Rectangle.Round(Geo.Rect(a, b));
            }
            if (op == "border")
            {
                for (int i = 0; i < HGuides.Count; i++) HGuides[i] += BorderWidth;
                for (int i = 0; i < VGuides.Count; i++) VGuides[i] += BorderWidth;
            }
            else if (map != null) { HGuides.Clear(); VGuides.Clear(); }
            Image = nb;
            if (baked != null) ReleaseImage(baked);
            Shapes = ns;
            // the added room turns with the picture; a border, shadow or torn edge makes it part of the picture
            int[] m = AddedRoom;
            if (op == "rotcw") AddedRoom = new int[] { m[3], m[0], m[1], m[2] };
            else if (op == "rotccw") AddedRoom = new int[] { m[1], m[2], m[3], m[0] };
            else if (op == "fliph") AddedRoom = new int[] { m[2], m[1], m[0], m[3] };
            else if (op == "flipv") AddedRoom = new int[] { m[0], m[3], m[2], m[1] };
            else if (op != "gray" && op != "invert") AddedRoom = new int[4];
            Sel.Clear();
            Fit(); FireDoc(); FireSel();
            return true;
        }

        /// <summary>Adjust → Extend canvas: more room round the picture (pixels per side, in 'back'). The shapes, guides and
        /// scale stay on the same spots of the picture. A crop is made permanent first (same undo step).</summary>
        public void ExtendCanvas(int left, int top, int right, int bottom, Color back)
        {
            if (Image == null) return;
            left = Math.Max(0, left); top = Math.Max(0, top); right = Math.Max(0, right); bottom = Math.Max(0, bottom);
            if (left + top + right + bottom == 0) return;
            int baseW = CropRect.HasValue ? CropRect.Value.Width : Image.Width, baseH = CropRect.HasValue ? CropRect.Value.Height : Image.Height;
            ProjectFile.CheckImageSize(baseW + left + right, baseH + top + bottom);       // too big: throws before anything changes
            EndTextEdit(true);
            creating = null;
            PushUndo(Snapshot());
            Bitmap preBake = Image;
            Rectangle? crop = CropRect;
            BakeCrop();
            Bitmap baked = ReferenceEquals(preBake, Image) ? null : Image;
            Bitmap nb = Changed(preBake, crop, img =>
            {
                Bitmap big = new Bitmap(img.Width + left + right, img.Height + top + bottom, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(big))
                {
                    g.Clear(back);
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(img, new Rectangle(left, top, img.Width, img.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel);
                }
                return big;
            });
            List<Shape> ns = new List<Shape>();
            foreach (Shape s in Shapes)
            {
                Shape c = s.Clone();
                c.ClearCache();
                c.Offset(left, top);
                ns.Add(c);
            }
            for (int i = 0; i < HGuides.Count; i++) HGuides[i] += top;
            for (int i = 0; i < VGuides.Count; i++) VGuides[i] += left;
            AddedRoom = new int[] { AddedRoom[0] + left, AddedRoom[1] + top, AddedRoom[2] + right, AddedRoom[3] + bottom };
            Image = nb;
            if (baked != null) ReleaseImage(baked);
            Shapes = ns;
            Sel.Clear();
            Fit(); FireDoc(); FireSel();
        }

        /// <summary>Ctrl+Minus: takes up to 'px' of the added room off each side (the opposite of ExtendCanvas). 1.4.2: it
        /// stops at the original picture edge, so the picture itself is never cut. Shapes, guides and scale stay on the
        /// same spots of the picture. Returns false when there is no added room left to take away.</summary>
        public bool ShrinkCanvas(int px) { return ShrinkCanvas(px, px, px, px); }

        /// <summary>The same for each side on its own (left, top, right, bottom).</summary>
        public bool ShrinkCanvas(int pl, int pt, int pr, int pb)
        {
            if (Image == null || pl + pt + pr + pb <= 0) return false;
            // what is left of the added room once a crop is made permanent
            int[] m = CropRect.HasValue ? RoomAfterCrop(CropRect.Value) : AddedRoom;
            int l = Math.Min(pl, m[0]), t = Math.Min(pt, m[1]), r = Math.Min(pr, m[2]), b = Math.Min(pb, m[3]);
            // never below 16 px: a crop can lie wholly inside the added room
            int vw = CropRect.HasValue ? CropRect.Value.Width : Image.Width, vh = CropRect.HasValue ? CropRect.Value.Height : Image.Height;
            int over = l + r - Math.Max(0, vw - 16);
            if (over > 0) { int cut = Math.Min(over, r); r -= cut; l = Math.Max(0, l - (over - cut)); }
            over = t + b - Math.Max(0, vh - 16);
            if (over > 0) { int cut = Math.Min(over, b); b -= cut; t = Math.Max(0, t - (over - cut)); }
            if (l + t + r + b == 0) return false;
            EndTextEdit(true);
            creating = null;
            PushUndo(Snapshot());
            Bitmap preBake = Image;
            Rectangle? crop = CropRect;
            BakeCrop();
            Bitmap baked = ReferenceEquals(preBake, Image) ? null : Image;
            Bitmap nb = Changed(preBake, crop, img =>
            {
                Bitmap small = new Bitmap(img.Width - l - r, img.Height - t - b, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(small))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(img, new Rectangle(0, 0, small.Width, small.Height), l, t, small.Width, small.Height, GraphicsUnit.Pixel);
                }
                return small;
            });
            List<Shape> ns = new List<Shape>();
            foreach (Shape s in Shapes)
            {
                Shape c = s.Clone();
                c.ClearCache();
                c.Offset(-l, -t);
                ns.Add(c);
            }
            for (int i = 0; i < HGuides.Count; i++) HGuides[i] -= t;
            for (int i = 0; i < VGuides.Count; i++) VGuides[i] -= l;
            AddedRoom = new int[] { AddedRoom[0] - l, AddedRoom[1] - t, AddedRoom[2] - r, AddedRoom[3] - b };
            Image = nb;
            if (baked != null) ReleaseImage(baked);
            Shapes = ns;
            Sel.Clear();
            Fit(); FireDoc(); FireSel();
            return true;
        }

        // ---------- snapping ----------
        bool SnapTool
        {
            get
            {
                return IsHelper(tool) || tool == Tool.Dimension || tool == Tool.Area || tool == Tool.Polygon || tool == Tool.PolyDraw || tool == Tool.Calibrate || tool == Tool.Line || tool == Tool.Arrow || tool == Tool.Leader ||
                       tool == Tool.Select || tool == Tool.Angle || tool == Tool.Polyline || tool == Tool.Perimeter || tool == Tool.Cutout || tool == Tool.Coord || PolyAs != tool ||
                       tool == Tool.Arc || tool == Tool.Radius || tool == Tool.Freehand ||     // 1.4.2: freehand ends snap too
                       tool == Tool.Counter || tool == Tool.Letter || tool == Tool.Symbol || tool == Tool.Rect || tool == Tool.Ellipse || tool == Tool.Cloud;
            }
        }

        Shape outlinesFor;                              // the stroke being drawn
        Dictionary<Shape, List<PointF>> outlines;       // the other shapes' lines: they don't change while it is drawn

        List<PointF> StrokeOutline(Shape s)
        {
            if (creating == null) { outlines = null; outlinesFor = null; return SnapOutline(s); }
            if (outlinesFor != creating) { outlines = new Dictionary<Shape, List<PointF>>(); outlinesFor = creating; }
            List<PointF> e;
            if (!outlines.TryGetValue(s, out e)) outlines[s] = e = SnapOutline(s);
            return e;
        }

        /// <summary>The lines of a shape that a freehand end can snap onto (closed outlines end where they start), or null.</summary>
        static List<PointF> SnapOutline(Shape s)
        {
            if (s.Pts.Count < 2) return null;
            List<PointF> cloud = Renderer.CloudOutline(s);       // scallops are followed, not the box under them
            if (cloud != null) return cloud;
            switch (s.Kind)
            {
                case ShapeKind.Arc: case ShapeKind.Radius:
                    return s.Pts.Count >= 3 ? Geo.ArcPoints(s.Pts[0], s.Pts[1], s.Pts[2], 96) : new List<PointF>(s.Pts);
                case ShapeKind.Line: case ShapeKind.Arrow: case ShapeKind.Dimension: case ShapeKind.Freehand: case ShapeKind.Angle:
                    return s.IsMarkerPen ? null : new List<PointF>(s.Pts);
                case ShapeKind.Polygon: case ShapeKind.Area: case ShapeKind.Perimeter: case ShapeKind.Polyline:
                    {
                        List<PointF> e = new List<PointF>(s.Pts);
                        if (!s.IsOpenPath && s.Pts.Count >= 3) e.Add(s.Pts[0]);
                        return e;
                    }
                case ShapeKind.Rect: case ShapeKind.Cloud:
                    {
                        RectangleF r = Geo.Rect(s.Pts[0], s.Pts[1]);
                        return Turned(new List<PointF> { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom), new PointF(r.Left, r.Top) }, s.Angle, r);
                    }
                case ShapeKind.Ellipse:
                    {
                        RectangleF r = Geo.Rect(s.Pts[0], s.Pts[1]);
                        List<PointF> e = new List<PointF>();
                        for (int i = 0; i <= 120; i++)
                        {
                            double a = i * Math.PI * 2 / 120;
                            e.Add(new PointF(r.X + r.Width / 2f + (float)Math.Cos(a) * r.Width / 2f, r.Y + r.Height / 2f + (float)Math.Sin(a) * r.Height / 2f));
                        }
                        return Turned(e, s.Angle, r);
                    }
                default: return null;
            }
        }

        /// <summary>The outline turned by the shape's angle about the middle of its box, as it is drawn.</summary>
        static List<PointF> Turned(List<PointF> pts, float angle, RectangleF r)
        {
            if (Math.Abs(angle) <= 0.01f) return pts;
            PointF[] a = pts.ToArray();
            using (Matrix m = new Matrix()) { m.RotateAt(angle, Geo.Center(r)); m.TransformPoints(a); }
            return new List<PointF>(a);
        }

        /// <summary>The tool as far as clicking goes: a Focus with the Perimeter form is drawn corner by corner, like an area.</summary>
        Tool PolyAs
        {
            get
            {
                if (tool != Tool.Highlight) return tool;
                bool perim = creating != null ? creating.IsFocusPoly : Styles[Tool.Highlight].Form == (int)HighlightForm.Perimeter;
                return perim ? Tool.Polygon : tool;
            }
        }

        PointF Snap(PointF ip)
        {
            snapPt = null;
            snapKind = SnapKind.None;
            guideHit = false;
            held.Clear();
            if (forced.HasValue) { snapPt = forced; snapKind = SnapKind.End; return forced.Value; }
            // the shape's own start comes first even with snapping off or held: a click there closes the shape
            if ((ModifierKeys & Keys.Alt) != 0 || ShiftHolds) { RestOn(null); return OwnStart(ip) ?? ip; }
            if (!SnapOn) { RestOn(null); return OwnStart(ip) ?? SnapToGuides(ip); }          // SNAP off: guides still work
            float best = 9f * Dpi / Zoom;
            PointF? found = null, centre = null;
            float bestCentre = best;
            if (SnapTool)
            {
                foreach (Shape s in Shapes)
                {
                    if (s.Hidden || s == creating || (Sel.Contains(s) && (dragH.HasValue || dragBody))) continue;
                    if (MarkerSnap && !Geometry(s.Kind)) continue;
                    bool stroke = s.Kind == ShapeKind.Freehand && !s.IsMarkerPen && LineSnapOn;     // only its two ends are points
                    // a rectangle's four corners as drawn (turned with it), not just the two it is stored by
                    List<PointF> corners = LineSnapOn && s.Kind == ShapeKind.Rect && s.Pts.Count >= 2 && Renderer.CloudOutline(s) == null ? SnapOutline(s) : null;
                    for (int i = 0; corners != null && i < 4; i++)
                    {
                        float d = Geo.Dist(corners[i], ip);
                        if (d < best) { best = d; found = corners[i]; snapKind = SnapKind.End; }
                    }
                    for (int i = 0; corners == null && i < s.Pts.Count; i++)
                    {
                        if (s.Kind == ShapeKind.Dimension && i > 1) break;      // only says where its line is: nothing is drawn there
                        if (stroke && i > 0 && i < s.Pts.Count - 1) continue;
                        float d = Geo.Dist(s.Pts[i], ip);
                        bool end = stroke || LineSnapShape(s.Kind) || ((s.Kind == ShapeKind.Arc || s.Kind == ShapeKind.Radius) && i != 1);
                        if (d < best) { best = d; found = s.Pts[i]; snapKind = LineSnapOn && end ? SnapKind.End : SnapKind.None; }
                    }
                    if (s.Holes != null && LineSnapOn)
                        foreach (List<PointF> h in s.Holes)
                            foreach (PointF p in h)
                            {
                                float d = Geo.Dist(p, ip);
                                if (d < best) { best = d; found = p; snapKind = SnapKind.End; }
                            }
                    if (LineSnapOn)
                        foreach (PointF q in Quadrants(s))
                        {
                            float d = Geo.Dist(q, ip);
                            if (d < best) { best = d; found = q; snapKind = SnapKind.Quad; }
                        }
                    PointF? mid = CentreOf(s);
                    if (mid.HasValue && Geo.Dist(mid.Value, ip) < bestCentre) { bestCentre = Geo.Dist(mid.Value, ip); centre = mid; }
                }
                if (creating != null && creating.IsPoly && !creating.IsOpenPath && creating.Pts.Count > 3)
                {
                    float d = Geo.Dist(creating.Pts[0], ip);
                    if (d < best) { best = d; found = creating.Pts[0]; snapKind = SnapKind.None; }
                }
                if (tool == Tool.Freehand)
                {
                    // 1.4.2: a freehand stroke closes onto its own start, and its ends snap onto other shapes' lines
                    if (creating != null && creating.Pts.Count > 8)
                    {
                        float d = Geo.Dist(creating.Pts[0], ip);
                        if (d < best) { best = d; found = creating.Pts[0]; }
                    }
                }
            }
            // 1.4.4: after the end points: intersection, midpoint, perpendicular; after the guides: nearest
            PointF? nearest = null;
            if (!found.HasValue && LineSnapOn)
            {
                // where the line comes from: the point placed before, or the neighbours of the end being dragged
                List<PointF> anchors = DragAnchors();
                if (creating != null && creating.Pts.Count >= 2 && tool != Tool.Freehand && tool != Tool.Arc && tool != Tool.Radius && tool != Tool.Rect &&
                    tool != Tool.Ellipse && tool != Tool.Cloud) anchors.Add(TwoPointTool ? creating.Pts[0] : creating.Pts[creating.Pts.Count - 2]);
                PointF? anchor = anchors.Count > 0 ? anchors[0] : (PointF?)null;
                SnapKind k;
                found = FindLineSnap(DrawnSegments(), ip, anchor, 9f * Dpi / Zoom, out k, out nearest, DrawnCurves());
                if (found.HasValue) snapKind = k;
                else
                {
                    float reach = 18f * Dpi / Zoom;      // wider than the other snaps: the touching spot is hard to judge by eye
                    foreach (Shape s in Shapes)
                    {
                        if (s.Hidden || s == creating || (Sel.Contains(s) && dragH.HasValue)) continue;
                        foreach (PointF from in anchors)
                            foreach (PointF q in Tangents(s, from))
                                if (Geo.Dist(q, ip) < reach) { reach = Geo.Dist(q, ip); found = q; snapKind = SnapKind.Tan; }
                    }
                }
            }
            if (centre.HasValue && (!found.HasValue || bestCentre < Geo.Dist(found.Value, ip))) { found = centre; snapKind = LineSnapOn ? SnapKind.Center : SnapKind.None; }
            RestOn(found);
            if (found.HasValue) { snapPt = found; return found.Value; }
            PointF onGuide = SnapToGuides(ip);
            PointF? inLine = InLine(ip, onGuide, nearest);
            if (inLine.HasValue) { guideHit = true; snapPt = inLine; return inLine.Value; }
            if (snapPt.HasValue) return onGuide;
            if (nearest.HasValue) { snapPt = nearest; snapKind = SnapKind.Nearest; return nearest.Value; }
            return ip;
        }

        /// <summary>The first corner of the closed shape being drawn, when the pointer is on it (snapPt is set); else null.</summary>
        PointF? OwnStart(PointF ip)
        {
            if (creating == null || !creating.IsPoly || creating.IsOpenPath || creating.Pts.Count <= 3 || Geo.Dist(creating.Pts[0], ip) >= 9f * Dpi / Zoom) return null;
            snapPt = creating.Pts[0];
            return snapPt;
        }

        bool guideHit;          // snapPt came from a guide: it holds one direction only, so ORTHO still applies

        /// <summary>Guides: each axis snaps on its own (snapPt is set when one did).</summary>
        PointF SnapToGuides(PointF ip)
        {
            float gtol = 7f * Dpi / Zoom;
            float x = ip.X, y = ip.Y;
            bool g = false;
            float bx = gtol, by = gtol;
            if (showRulers)
            {
                foreach (float v in VGuides) if (Math.Abs(v - ip.X) < bx) { bx = Math.Abs(v - ip.X); x = v; g = true; }
                foreach (float v in HGuides) if (Math.Abs(v - ip.Y) < by) { by = Math.Abs(v - ip.Y); y = v; g = true; }
            }
            if (g) { guideHit = true; snapPt = new PointF(x, y); return snapPt.Value; }
            return ip;
        }

        // ---------- in line with other shapes (AutoCAD: object snap tracking and extension) ----------
        /// <summary>A straight path the pointer can be held on: through From in direction Dir. Drawn: shown as a dashed line (a ruler guide is there already).</summary>
        struct TrackPath
        {
            public PointF From, Dir;
            public bool Drawn;
            public TrackPath(PointF from, float dx, float dy, bool drawn) { float l = (float)Math.Sqrt(dx * dx + dy * dy); From = from; Dir = new PointF(dx / l, dy / l); Drawn = drawn; }
            public PointF Nearest(PointF p) { float t = (p.X - From.X) * Dir.X + (p.Y - From.Y) * Dir.Y; return new PointF(From.X + t * Dir.X, From.Y + t * Dir.Y); }
            /// <summary>Where the path meets the endless line through a and b; null when they are parallel.</summary>
            public PointF? Meets(PointF a, PointF b)
            {
                double ex = b.X - a.X, ey = b.Y - a.Y, d = Dir.X * ey - Dir.Y * ex;
                if (Math.Abs(d) < 1e-3 * Math.Sqrt(ex * ex + ey * ey) || (ex == 0 && ey == 0)) return null;
                double t = ((a.X - From.X) * ey - (a.Y - From.Y) * ex) / d;
                return new PointF((float)(From.X + t * Dir.X), (float)(From.Y + t * Dir.Y));
            }
        }

        readonly List<TrackPath> held = new List<TrackPath>();            // the paths the pointer is held on now
        internal readonly List<PointF> Marked = new List<PointF>();       // points the pointer rested on: "+", until the shape is finished
        PointF? restAt;                                                   // the point it snaps to now
        System.Windows.Forms.Timer restTimer;

        bool InLineTool
        {
            get
            {
                Tool t = PolyAs;
                return BoxTool || TwoPointTool || t == Tool.Polygon || t == Tool.PolyDraw || t == Tool.Area || t == Tool.Polyline || t == Tool.Perimeter || t == Tool.Cutout || t == Tool.Angle;
            }
        }
        bool BoxTool { get { return tool == Tool.Rect || tool == Tool.Ellipse || tool == Tool.Cloud; } }
        PointF? FirstPoint { get { return creating == null ? (PointF?)null : creating == clickBox ? boxStart : creating.Pts[0]; } }

        /// <summary>The pointer snapped to a point (null = left it): after a short rest there the point is marked.</summary>
        void RestOn(PointF? p)
        {
            if (!InLineTool || snapKind == SnapKind.Perp || snapKind == SnapKind.Tan) p = null;
            if (Nullable.Equals(p, restAt)) return;
            restAt = p;
            if (restTimer != null) restTimer.Stop();
            if (!p.HasValue || Nullable.Equals(p, FirstPoint) || Placed(p.Value)) return;
            if (restTimer == null) { restTimer = new System.Windows.Forms.Timer { Interval = 350 }; restTimer.Tick += (s, e) => Rested(); }
            restTimer.Start();
        }

        /// <summary>A point the shape being drawn already has (its last one still follows the pointer).</summary>
        bool Placed(PointF p) { int i = creating == null ? -1 : creating.Pts.IndexOf(p); return i >= 0 && i < creating.Pts.Count - 1; }

        /// <summary>Marks the point the pointer rests on; resting on it again takes the mark away.</summary>
        internal void Rested()
        {
            if (restTimer != null) restTimer.Stop();
            if (!restAt.HasValue) return;
            if (!Marked.Remove(restAt.Value)) Marked.Add(restAt.Value);
            if (Marked.Count > 7) Marked.RemoveAt(0);
            InvalidateLight();
        }

        void ClearMarked()
        {
            if (restTimer != null) restTimer.Stop();
            restAt = null;
            if (Marked.Count == 0) return;
            Marked.Clear();
            InvalidateLight();
        }

        /// <summary>1.6: holds the pointer in line with other shapes. The second corner of a box, or the end of a line, holds straight in line
        /// with every point in view: a rectangle under a line gets the length of the line. The first point holds only in line with marked points.
        /// Marked points also hold along the direction of their own lines. p = ip on the ruler guides, onLine = the nearest spot of a drawn line.</summary>
        PointF? InLine(PointF ip, PointF p, PointF? onLine)
        {
            if (!InLineTool) return null;
            float near = 5f * Dpi / Zoom, reach = 7f * Dpi / Zoom, meet = 12f * Dpi / Zoom;
            PointF? first = FirstPoint;
            List<TrackPath> all = new List<TrackPath>();
            Action<PointF, float, float, float> offer = (from, dx, dy, tol) =>
            {
                // never in line with its own first corner: that box would be flat
                if (BoxTool && first.HasValue && ((dx == 0 && Math.Abs(from.X - first.Value.X) < 0.5f) || (dy == 0 && Math.Abs(from.Y - first.Value.Y) < 0.5f))) return;
                TrackPath t = new TrackPath(from, dx, dy, true);
                if (Geo.Dist(t.Nearest(ip), ip) < tol) all.Add(t);
            };
            List<PointF[]> segs = Marked.Count > 0 || (creating != null && onLine.HasValue) ? DrawnSegments() : new List<PointF[]>();
            foreach (PointF m in Marked)
            {
                offer(m, 1, 0, reach); offer(m, 0, 1, reach);
                foreach (PointF[] s in segs)
                {
                    float dx = s[1].X - s[0].X, dy = s[1].Y - s[0].Y;
                    if (dx != 0 && dy != 0 && Geo.SegDist(m, s[0], s[1]) < 0.05f) offer(m, dx, dy, reach);
                }
            }
            if (creating != null)
            {
                RectangleF view = new RectangleF(0, 0, Width, Height);
                List<Shape> from = new List<Shape>(Shapes);
                if (creating.IsPoly && creating.Pts.Count > 2) from.Add(creating);
                foreach (Shape s in from)
                {
                    if (s.Hidden || IsFillShape(s) || !(s.IsBox || Geometry(s.Kind))) continue;
                    List<PointF> pts;
                    if (s == creating) pts = s.Pts.GetRange(0, s.Pts.Count - 2);      // its own corners, to end level with the first one
                    else if (s.IsBox)
                    {
                        pts = s.Kind == ShapeKind.Ellipse && s.Angle != 0 ? new List<PointF>() : new List<PointF>(ShapeOps.Outline(s));      // a turned oval does not reach the corners of its box
                    }
                    else if (s.Kind == ShapeKind.Freehand) pts = s.Pts.Count == 0 ? s.Pts : new List<PointF> { s.Pts[0], s.Pts[s.Pts.Count - 1] };
                    else if (s.Kind == ShapeKind.Dimension && s.Pts.Count > 1)
                    {
                        PointF a, b, n; float d;
                        Geo.Dim(s, out a, out b, out n, out d);
                        pts = new List<PointF> { s.Pts[0], s.Pts[1], a, b };      // its line as well: the next one goes in the same row
                    }
                    else pts = s.Pts;
                    foreach (PointF q in pts)
                    {
                        if ((Math.Abs(q.X - ip.X) >= near && Math.Abs(q.Y - ip.Y) >= near) || !view.Contains(ToScr(q))) continue;
                        offer(q, 0, 1, near); offer(q, 1, 0, near);
                    }
                }
            }
            if (all.Count == 0) return null;
            all.Sort((a, b) => Geo.Dist(a.Nearest(ip), ip).CompareTo(Geo.Dist(b.Nearest(ip), ip)));
            // a ruler guide comes first
            if (p.X != ip.X) all.Insert(0, new TrackPath(p, 0, 1, false));
            if (p.Y != ip.Y) all.Insert(0, new TrackPath(p, 1, 0, false));
            TrackPath one = all[0];
            PointF r = one.Nearest(ip);
            held.Add(one);
            // two paths: hold where they meet
            for (int i = 1; i < all.Count; i++)
            {
                PointF? x = all[i].From == one.From ? null : one.Meets(all[i].From, new PointF(all[i].From.X + all[i].Dir.X, all[i].From.Y + all[i].Dir.Y));
                if (!x.HasValue || Geo.Dist(x.Value, ip) > meet) continue;
                r = x.Value; held.Add(all[i]);
                break;
            }
            if (onLine.HasValue)
            {
                // on a drawn line as well: hold where the path meets it, else the line wins
                PointF spot = r;
                if (!segs.Exists(s => Geo.SegDist(spot, s[0], s[1]) < 0.05f))
                {
                    PointF? best = null;
                    TrackPath by = one;
                    foreach (TrackPath t in held)
                        foreach (PointF[] s in segs)
                        {
                            PointF? x = t.Meets(s[0], s[1]);
                            if (!x.HasValue || Geo.SegDist(x.Value, s[0], s[1]) > 0.05f || Geo.Dist(x.Value, ip) > (best.HasValue ? Geo.Dist(best.Value, ip) : meet)) continue;
                            best = x; by = t;
                        }
                    held.Clear();
                    if (!best.HasValue) return null;
                    r = best.Value; held.Add(by);
                }
            }
            return r;
        }

        /// <summary>The marks, and a dashed line from each point it is in line with.</summary>
        void DrawInLine(Graphics g)
        {
            using (Pen p = new Pen(Renderer.GuideMagenta, 1.5f * Dpi)) using (Pen under = new Pen(Color.White, 3.5f * Dpi))
            {
                float r = 5f * Dpi;
                foreach (Pen pen in new[] { under, p })
                    foreach (PointF m in Marked)
                    {
                        PointF q = ToScr(m);
                        g.DrawLine(pen, q.X - r, q.Y, q.X + r, q.Y); g.DrawLine(pen, q.X, q.Y - r, q.X, q.Y + r);
                    }
                p.DashStyle = DashStyle.Dash;
                if (snapPt.HasValue)
                    foreach (TrackPath t in held)      // ORTHO may have moved the point off again
                        if (t.Drawn && Geo.Dist(t.Nearest(snapPt.Value), snapPt.Value) < 0.05f) g.DrawLine(p, ToScr(t.From), ToScr(snapPt.Value));
            }
        }

        // ---------- Space: the last tool, then back to Select ----------
        Tool lastTool = Tool.Select;
        int lastForm, lastMode;      // the Focus tool starts afresh each time; Space brings back what it was (pixelate, a perimeter ...)
        int spaceAt;
        bool spaceTap;               // Space went down and nothing else happened since

        internal void SpaceTapped()
        {
            if (m2p > 0) { EndM2P(); return; }
            if (creating == null && (tool != Tool.Select || perspPts != null || zoomBox || matchSource != null || alignShape != null)) { OnKeyDown(new KeyEventArgs(Keys.Escape)); return; }
            if (tool != Tool.Select) { CurrentTool = Tool.Select; return; }      // an outline being drawn is finished, not lost
            if (lastTool == Tool.Select) return;
            CurrentTool = lastTool;
            if (tool != Tool.Highlight) return;
            Styles[tool].Form = lastForm; Styles[tool].Mode = lastMode;
            if (ToolChanged != null) ToolChanged(this, EventArgs.Empty);
        }

        /// <summary>The pointer over a handle shows which way it stretches: ↔ ↕ ⤡ ⤢ for box edges and corners
        /// (following the shape's rotation), a four-way arrow for points, a hand for the rotate knob.</summary>
        static Cursor HandleCursor(Handle h, Shape s)
        {
            switch (h.Kind)
            {
                case HKind.Rotate: return Cursors.Hand;
                case HKind.LabelSize: return Cursors.SizeNWSE;
                case HKind.Landing: return Cursors.SizeWE;
                case HKind.Scale: return (h.Index & 1) == 0 ? Cursors.SizeNWSE : Cursors.SizeNESW;
                case HKind.Box:
                    {
                        // from which handle it is (0 = top-left, clockwise), not from the centre: on a wide box such as a
                        // stamp the corners lie only ~20° off the middle line and would get a side-to-side arrow
                        double ang = h.Index * 45.0 - 135.0 + (s.Rotatable ? s.Angle : 0f);
                        ang %= 180.0;
                        if (ang < 0) ang += 180.0;                    // a stretch goes both ways: 0–180° is enough
                        if (ang < 22.5 || ang >= 157.5) return Cursors.SizeWE;
                        if (ang < 67.5) return Cursors.SizeNWSE;      // down-right / up-left
                        if (ang < 112.5) return Cursors.SizeNS;
                        return Cursors.SizeNESW;
                    }
                default: return Cursors.SizeAll;                    // points, tails, offsets, centre: move them
            }
        }

        Handle? HandleAt(Point sp)
        {
            if (Sel.Count != 1) return null;
            List<Handle> hs = ShapeOps.Handles(Selected, RotDist);
            float r = 6.5f * Dpi;
            // rotate/centre/tail knobs take priority over box handles they may overlap; the corners that scale a whole shape come last
            for (int pass = 0; pass < 3; pass++)
                for (int i = hs.Count - 1; i >= 0; i--)
                {
                    int rank = hs[i].Kind == HKind.Scale ? 2 : hs[i].Kind == HKind.Box || hs[i].Kind == HKind.Point ? 1 : 0;
                    if (pass != rank) continue;
                    PointF h = ToScr(hs[i].Pos);
                    if (Math.Abs(h.X - sp.X) <= r && Math.Abs(h.Y - sp.Y) <= r) return hs[i];
                }
            return null;
        }

        Shape HitShape(PointF ip)
        {
            // lock on: what lies outside the picture is hidden, so it cannot be picked either
            if (LockInside && Image != null && !KeepArea.Contains(ip)) return null;
            Shape body = Selected;
            if (body != null && !ShapeOps.Hit(body, ip, Tol)) body = null;
            if (body != null && (body == picked || !ShapeOps.OnlyInside(body, ip, Tol))) return body;
            for (int i = Shapes.Count - 1; i >= 0; i--)
            {
                Shape s = Shapes[i];
                if (s.Hidden || !ShapeOps.Hit(s, ip, Tol)) continue;
                if (!ShapeOps.OnlyInside(s, ip, Tol)) return s;
                if (body == null) body = s;
                // a line seen through a fill wins over it; what a picture or a solid fill covers does not
                bool fill = s.Kind == ShapeKind.Rect || s.Kind == ShapeKind.Ellipse || s.Kind == ShapeKind.Cloud || s.Kind == ShapeKind.Polygon || s.Kind == ShapeKind.Area;
                if (!fill || s.FillOpacity >= 100) break;
            }
            return body;
        }

        /// <summary>Every shape under the point, the top one first.</summary>
        internal List<Shape> ShapesAt(PointF ip)
        {
            if (LockInside && Image != null && !KeepArea.Contains(ip)) return new List<Shape>();
            List<Shape> r = Shapes.FindAll(s => !s.Hidden && ShapeOps.Hit(s, ip, Tol));
            r.Reverse();
            return r;
        }

        Shape picked;             // chosen with Alt+click or from the menu: a click on it keeps it, also under a line of another shape
        PointF? altAt;            // Alt was held when the button went down here
        PointF pickAt;
        internal string PickHint; // "Ellipse, 2 of 4" at the pointer until it moves on
        Shape lit;                // the shape pointed at in the menu

        internal void Pick(Shape s) { Selected = picked = s; FireSel(); Invalidate(); }

        /// <summary>Alt+click: the next shape below the selected one, after the last the top one again.</summary>
        internal void PickBelow(PointF ip)
        {
            List<Shape> all = ShapesAt(ip);
            if (all.Count == 0) return;
            int i = (all.IndexOf(Selected) + 1) % all.Count;
            Pick(all[i]);
            pickAt = ip;
            PickHint = string.Format(Lang.T("{0}, {1} of {2}"), Lang.T(EditorForm.KindName(all[i])), i + 1, all.Count);
        }

        void Light(Shape s) { if (lit != s) { lit = s; InvalidateLight(); } }

        /// <summary>The shape pointed at in the menu: its line, thick, over everything.</summary>
        void DrawLit(Graphics g)
        {
            List<PointF> o = lit.Kind == ShapeKind.Dimension || lit.Kind == ShapeKind.Angle ? null : SnapOutline(lit);
            if (o == null)
            {
                RectangleF b = ShapeOps.Bounds(lit);
                o = new List<PointF>(lit.Kind == ShapeKind.Text || lit.IsBox ? ShapeOps.Outline(lit) :
                    new[] { b.Location, new PointF(b.Right, b.Top), new PointF(b.Right, b.Bottom), new PointF(b.Left, b.Bottom) });
                o.Add(o[0]);
            }
            PointF[] line = o.ConvertAll(q => ToScr(q)).ToArray();
            using (Pen under = new Pen(Color.White, 7f * Dpi)) using (Pen p = new Pen(Color.FromArgb(0, 150, 255), 4f * Dpi))
            {
                under.LineJoin = p.LineJoin = LineJoin.Round;
                g.DrawLines(under, line); g.DrawLines(p, line);
            }
        }

        /// <summary>Guide under the screen point: axis 1 = horizontal, 2 = vertical.</summary>
        bool GuideAt(Point sp, out int axis, out int idx)
        {
            if (!showRulers) { axis = 0; idx = -1; return false; }
            axis = 0; idx = -1;
            float r = 4f * Dpi;
            for (int i = 0; i < HGuides.Count; i++)
                if (Math.Abs(HGuides[i] * Zoom + Pan.Y - sp.Y) <= r) { axis = 1; idx = i; return true; }
            for (int i = 0; i < VGuides.Count; i++)
                if (Math.Abs(VGuides[i] * Zoom + Pan.X - sp.X) <= r) { axis = 2; idx = i; return true; }
            return false;
        }

        bool InTopRuler(Point p) { return showRulers && p.Y < RulerSize && p.X >= RulerSize; }
        bool InLeftRuler(Point p) { return showRulers && p.X < RulerSize && p.Y >= RulerSize; }

        // ---------- polygon creation ----------
        public void FinishPoly()
        {
            if (creating == null || !creating.IsPoly) return;
            ClearMarked();
            Shape c = creating;
            creating = null;
            List<PointF> pts = c.Pts;
            if (pts.Count > 0) pts.RemoveAt(pts.Count - 1);        // rubber-band point
            while (pts.Count >= 2 && Geo.Dist(pts[pts.Count - 1], pts[pts.Count - 2]) < 0.5f) pts.RemoveAt(pts.Count - 1);
            if (c.IsOpenPath)
            {
                if (pts.Count >= 2) AddShape(c); else Invalidate();
                return;
            }
            if (pts.Count >= 2 && Geo.Dist(pts[pts.Count - 1], pts[0]) < 0.5f) pts.RemoveAt(pts.Count - 1);
            if (pts.Count < 3) { Invalidate(); return; }
            if (tool == Tool.Cutout) { AttachCutout(pts); return; }
            AddShape(c);
        }

        /// <summary>Cut-out tool: the outline becomes an opening in the area it was drawn in.</summary>
        void AttachCutout(List<PointF> pts)
        {
            PointF c = Geo.Centroid(pts);
            Shape target = null;
            if (OpenToCutouts(Selected) && HoleTargetContains(Selected, c)) target = Selected;
            for (int i = Shapes.Count - 1; i >= 0 && target == null; i--)
                if (!Shapes[i].Hidden && OpenToCutouts(Shapes[i]) && HoleTargetContains(Shapes[i], c)) target = Shapes[i];
            if (target == null)
            {
                if (Message != null) Message("Draw the cut-out inside an area (M), a polygon (P) or a focus (H)");
                Invalidate();
                return;
            }
            // 1.4.4: in an area an opening that sticks out or overlaps would be subtracted too much
            string wrong = target.Kind == ShapeKind.Area ? Measure.CutoutProblem(target.Pts, target.Holes ?? new List<List<PointF>>(), pts) : null;
            if (wrong != null)
            {
                if (Message != null) Message(wrong);
                Invalidate();
                return;
            }
            PushUndo(Snapshot());
            if (target.Holes == null) target.Holes = new List<List<PointF>>();
            target.Holes.Add(new List<PointF>(pts));
            Selected = target;
            FireDoc(); FireSel(); Invalidate();
            if (Message != null)
                Message(target.Kind == ShapeKind.Highlight ? "Cut out of the focus (right-click → Remove cut-outs to undo all)"
                    : target.Kind == ShapeKind.Area ? Lang.T("Cut-out subtracted: net area") + " " + Scale.Area(Measure.NetArea(target))
                                                      : "Hollow cut out of the polygon (right-click → Remove cut-outs to undo all)");
        }

        /// <summary>Shapes a cut-out can go into: an area (an opening, subtracted) or a closed polygon (a hollow section).</summary>
        public static bool CanHaveHoles(Shape s)
        {
            if (s == null) return false;
            if (s.Kind == ShapeKind.Highlight) return s.Pts.Count >= (s.IsFocusPoly ? 3 : 2);   // a focus (any form)
            return s.Pts.Count >= 3 && (s.Kind == ShapeKind.Area || (s.Kind == ShapeKind.Polygon && !s.IsOpenPath));
        }

        // 1.6: a locked shape takes no new or removed openings
        static bool OpenToCutouts(Shape s) { return CanHaveHoles(s) && !s.Locked; }

        /// <summary>Whether a cut-out drawn around p belongs to s: inside its outline (a focus: inside its form).</summary>
        static bool HoleTargetContains(Shape s, PointF p)
        {
            if (s.Kind != ShapeKind.Highlight) return Geo.InPolygon(p, s.Pts);
            using (GraphicsPath gp = Renderer.HighlightPath(s))
            {
                gp.FillMode = FillMode.Winding;                          // a point inside an earlier cut-out still counts
                return gp.IsVisible(p);
            }
        }

        /// <summary>Moves the origin onto a coordinate point; every other point is then measured from there.</summary>
        public void MakeOrigin(Shape point)
        {
            Shape o = Renderer.Origin(Shapes);
            if (o == null || point == null) return;
            if (o.Locked) { if (Message != null) Message("Locked – it cannot be moved, resized or deleted"); return; }
            if (o.Pts[0] == point.Pts[0]) return;
            PushUndo(Snapshot());
            o.Pts[0] = point.Pts[0];
            FireDoc(); Invalidate();
            if (Message != null) Message("Origin moved – all coordinates now count from this point");
        }

        /// <summary>1.4.2 Fill tool: fills the closed area round 'ip' with the Fill tool's colour, like a paint bucket. The area is
        /// bounded by annotation lines only; gaps of a few pixels are closed. The fill is a
        /// polygon (holes kept) placed under the annotations, but over a pasted picture that it touches. Returns false (with a message) when nothing was filled.</summary>
        public bool FillAt(PointF ip)
        {
            if (Image == null) return false;
            List<KeyValuePair<List<PointF>, float>> lines = new List<KeyValuePair<List<PointF>, float>>();
            foreach (Shape s in Shapes)
            {
                if (s.Hidden || IsFillShape(s)) continue;     // earlier fills are colour, not boundaries
                List<PointF> e = SnapOutline(s);
                if (e == null) continue;
                lines.Add(new KeyValuePair<List<PointF>, float>(e, s.Width));
                // cut-outs are outlines too: the fill stops at them
                if (s.Holes != null && CanHaveHoles(s))
                    foreach (List<PointF> h in s.Holes)
                        if (h.Count >= 3) lines.Add(new KeyValuePair<List<PointF>, float>(new List<PointF>(h) { h[0] }, s.Width));
            }
            string why;
            List<List<PointF>> loops;
            Cursor wasCursor = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;     // for the odd slow one
            try { loops = Regions.FillOutline(lines, ip, FillGap, out why); }
            catch (Exception ex) { loops = null; why = Lang.T("Could not fill:") + " " + ex.Message; }
            finally { Cursor.Current = wasCursor; }
            if (loops == null) { if (Message != null) Message(why ?? "Nothing to fill there"); return false; }
            Shape f = NewShape(Tool.Fill, ip);
            f.Kind = ShapeKind.Polygon;
            f.Mode = 0;
            f.Form = 1;         // marked as a fill: its style bar offers no line or Closed
            f.Pts = loops[0];
            f.Holes = loops.Count > 1 ? loops.GetRange(1, loops.Count - 1) : null;
            f.ClearCache();
            // already filled there: the same area takes the new colour; a part of it gets its own fill on top
            int old = -1;
            for (int i = Shapes.Count - 1; i >= 0 && old < 0; i--)
                if (!Shapes[i].Hidden && IsFillShape(Shapes[i]) && InFill(Shapes[i], ip)) old = i;
            // the pictures under the lines that bound it count, one pasted on top of them does not
            Predicate<Shape> under = x => !x.Hidden && x.Kind == ShapeKind.Image && x.Pts.Count >= 2 && ShapeOps.Bounds(x).IntersectsWith(ShapeOps.Bounds(f));
            PointF[] pts = f.Pts.ToArray();
            float[] xs = Array.ConvertAll(pts, p => p.X);
            Array.Sort(xs, pts);        // from left to right: each piece of a line meets only the points beside it
            int line = !Shapes.Exists(under) ? -1 : Shapes.FindLastIndex(x =>
            {
                List<PointF> e = x.Hidden || x.Kind == ShapeKind.Image || IsFillShape(x) ? null : SnapOutline(x);
                if (e == null) return false;
                float near = x.Width + 2;
                for (int i = 1; i < e.Count; i++)
                {
                    int j = Array.BinarySearch(xs, Math.Min(e[i - 1].X, e[i].X) - near);
                    if (j < 0) j = ~j; else while (j > 0 && xs[j - 1] == xs[j]) j--;
                    for (; j < xs.Length && xs[j] <= Math.Max(e[i - 1].X, e[i].X) + near; j++) if (Geo.SegDist(pts[j], e[i - 1], e[i]) <= near) return true;
                }
                return false;
            });
            int picture = line < 0 ? -1 : Shapes.FindLastIndex(line, under);
            if (old > picture)
            {
                double was = Math.Abs(Geo.SignedArea(Shapes[old].Pts)), now = Math.Abs(Geo.SignedArea(f.Pts));
                if (Math.Abs(was - now) <= was * 0.05)
                {
                    Shape o = Shapes[old];
                    if (o.Fill.ToArgb() == f.Fill.ToArgb() && o.FillOpacity == f.FillOpacity) return true;      // that colour already: no empty undo step
                    PushUndo(Snapshot());
                    o.Fill = f.Fill; o.FillOpacity = f.FillOpacity; o.ClearCache();
                    Selected = null; Sel.Clear();
                    FireDoc(); FireSel(); Invalidate();
                    if (Message != null) Message("Fill colour changed – Ctrl+Z to undo");
                    return true;
                }
            }
            PushUndo(Snapshot());
            Shapes.Insert(Math.Max(old, picture) + 1, f);      // under the lines that bound it, above an older fill and a pasted picture
            Selected = null; Sel.Clear();
            FireDoc(); FireSel(); Invalidate();
            if (Message != null) Message("Filled – change its colour with Fill, or Ctrl+Z to undo");
            return true;
        }

        static bool InFill(Shape s, PointF p)
        {
            if (s.Pts.Count < 3) return false;
            using (GraphicsPath gp = new GraphicsPath(FillMode.Alternate))
            {
                gp.AddPolygon(s.Pts.ToArray());
                if (s.Holes != null) foreach (List<PointF> h in s.Holes) if (h.Count >= 3) gp.AddPolygon(h.ToArray());
                return gp.IsVisible(p);
            }
        }

        /// <summary>Fill tool: gaps up to about twice this many pixels in a line are closed.</summary>
        public int FillGap = 2;

        /// <summary>Elevation drawing: points show Z (height from the origin) instead of X and Y.</summary>
        public bool Elevation { get { Shape o = Renderer.Origin(Shapes); return o != null && o.Mode == 1; } }

        public void ToggleElevation()
        {
            Shape o = Renderer.Origin(Shapes);
            if (o == null) return;
            PushUndo(Snapshot());
            o = Renderer.Origin(Shapes);
            o.Mode = o.Mode == 1 ? 0 : 1;
            FireDoc(); Invalidate();
            if (Message != null) Message(o.Mode == 1 ? "Elevation: points show Z only. Double-click the origin to set its Z value." : "Points show X and Y again");
        }

        /// <summary>1.4.2: the origin's own coordinates (default 0 ; 0), e.g. 1250 ; 300 to match the drawing's grid.</summary>
        public void SetOriginValue()
        {
            if (!HasOrigin) return;
            if (Elevation) { SetOriginLevel(); return; }
            // no thousands separators and no rounding: OK on an unchanged box must change nothing
            string cur = Scale.OriginX.ToString("R", CultureInfo.CurrentCulture) + " ; " + Scale.OriginY.ToString("R", CultureInfo.CurrentCulture);
            string t = AskText != null ? AskText(Lang.T("Origin coordinates X ; Y in") + " " + Scale.Unit + " (e.g. 1250 ; 300)", cur) : null;
            if (t == null) return;
            double x, y;
            if (!ParseXY(t, out x, out y)) { if (Message != null) Message("Type two numbers: X ; Y"); return; }
            if (x == Scale.OriginX && y == Scale.OriginY) return;
            PushUndo(Snapshot());
            Scale.OriginX = x; Scale.OriginY = y;
            FireDoc(); Invalidate();
            if (Message != null) Message(Lang.T("Origin is now X") + " " + Scale.Fmt(x) + " ; Y " + Scale.Fmt(y));
        }

        void SetOriginLevel()
        {
            string t = AskText != null ? AskText(Lang.T("Z value of the origin in") + " " + Scale.Unit, Scale.OriginY.ToString("R", CultureInfo.CurrentCulture)) : null;
            if (t == null) return;
            double z;
            if (!Geo.TryNumber(t, out z)) { if (Message != null) Message("Type one number"); return; }
            if (z == Scale.OriginY) return;
            PushUndo(Snapshot());
            Scale.OriginY = z;
            FireDoc(); Invalidate();
            if (Message != null) Message(Lang.T("Level is now Z") + " " + Scale.Fmt(z));
        }

        /// <summary>"1250 ; 300", "1250 300" or "1250, 300" (the current culture's numbers, or invariant ones).</summary>
        public static bool ParseXY(string t, out double x, out double y)
        {
            x = y = 0;
            if (t == null) return false;
            t = t.Trim();
            if (t.Length == 0 || t == "0") return t.Length > 0;
            string[] p = t.Split(';');
            bool commaDecimals = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == ",";
            if (p.Length != 2)
            {
                p = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (!commaDecimals) for (int i = 0; i < p.Length; i++) p[i] = p[i].Trim(',');     // "1250, 300"
            }
            if (p.Length != 2 && !commaDecimals) p = t.Split(',');
            if (p.Length != 2) return false;
            return Geo.TryNumber(p[0], out x) && Geo.TryNumber(p[1], out y);
        }

        /// <summary>Removes the cut-outs of the selected area.</summary>
        public void ClearCutouts()
        {
            Shape s = Selected;
            if (s == null || s.Locked || s.Holes == null) return;
            PushUndo(Snapshot());
            s.Holes = null;
            FireDoc(); Invalidate();
        }

        /// <summary>Line ends of the selected lines / arrows / dimensions. start: true = first point.</summary>
        public void SetHeads(bool start, int style)
        {
            List<Shape> t = Sel.FindAll(x => x.HasHeads);
            if (t.Count == 0) return;
            Shape tmpl;
            foreach (Shape s in t) if (Styles.TryGetValue(ToolFor(s), out tmpl)) { if (start) tmpl.HeadStart = style; else tmpl.HeadEnd = style; }
            if (t.TrueForAll(x => (start ? x.HeadStart : x.HeadEnd) == style)) return;      // no empty undo step
            PushUndo(Snapshot());
            foreach (Shape s in t) { if (start) s.HeadStart = style; else s.HeadEnd = style; }
            FireDoc(); FireSel(); Invalidate();
        }

        public void SwapHeads()
        {
            List<Shape> t = Sel.FindAll(x => x.HasHeads && x.HeadStart != x.HeadEnd);
            if (t.Count == 0) return;
            PushUndo(Snapshot());
            foreach (Shape s in t) { int h = s.HeadStart; s.HeadStart = s.HeadEnd; s.HeadEnd = h; }
            FireDoc(); FireSel(); Invalidate();
        }

        /// <summary>Asks for a label (measurements, notes, stamps) or the marker series name.</summary>
        public void EditLabel(Shape s)
        {
            if (s == null) return;
            if (s.IsSymbolMarker)
            {
                string cur = s.Text ?? "";
                string t = AskSymbol != null ? AskSymbol(Lang.T("Symbol marker: a symbol or short text"), cur) : null;
                if (t != null && t.Length > 0 && t != cur) { PushUndo(Snapshot()); s.Text = t; s.ClearCache(); Styles[Tool.Symbol].Text = t; FireDoc(); Invalidate(); }
                return;
            }
            if (s.Kind == ShapeKind.Counter)
            {
                bool letters = s.IsLetterMarker;
                string cur = letters ? Scale.LetterLabel : Scale.NumberLabel;
                string t = AskText != null ? AskText(Lang.T(letters ? "Letter markers count… (e.g. Blind panel)" : "Number markers count… (e.g. Blind panel)"), cur) : null;
                if (t != null && t != cur) { PushUndo(Snapshot()); if (letters) Scale.LetterLabel = t; else Scale.NumberLabel = t; FireDoc(); Invalidate(); }
                return;
            }
            if (s.Kind == ShapeKind.Stamp || (s.Kind == ShapeKind.Cloud && s.Mode != 0 && s.Pts.Count > 2)) { BeginTextEdit(s, false); return; }   // typed in place
            string title;
            bool multi = false;
            switch (s.Kind)
            {
                case ShapeKind.Coord: title = "Point label (e.g. Bracket B3)"; break;
                case ShapeKind.Dimension: title = "Dimension label"; break;
                case ShapeKind.Area: title = "Area label (e.g. Spandrel L01)"; break;
                case ShapeKind.Polyline: title = "Length label (e.g. Sealant run)"; break;
                case ShapeKind.Perimeter: title = "Perimeter label (e.g. Gasket W12)"; break;
                case ShapeKind.Angle: title = "Angle label (e.g. Roof pitch)"; break;
                case ShapeKind.Radius: title = "Radius label (e.g. Curved mullion)"; break;
                case ShapeKind.Note: title = "Note – not printed"; multi = true; break;
                default: return;
            }
            Func<string, string, string> ask = multi ? AskNote : AskText;
            bool only = s.LabelShow == 2, was = only;
            List<MeasureRow> measured = s.IsMeasure && s.Kind != ShapeKind.Coord ? Measure.Rows(new List<Shape> { s }, Scale, false) : null;
            string v = AskDimension != null && measured != null && measured.Count > 0
                ? AskDimension(Lang.T(title), s.Text, string.Format(Lang.T("Show only this text (measured: {0})"), measured[0].Display), ref only)
                : ask != null ? ask(Lang.T(title), s.Text) : null;
            if (v == null || (v == (s.Text ?? "") && only == was)) return;
            if (s.Kind == ShapeKind.Note && v.Trim().Length == 0) return;
            PushUndo(Snapshot());
            s.Text = v;
            if (only != was) s.LabelShow = only ? 2 : 0;
            if (only) EditorForm.ClearOldNone(s);
            FireDoc(); FireSel(); Invalidate();
        }

        /// <summary>The captured mouse pointer as a picture on top of the capture (part of the capture: no undo step).
        /// Select it to move it, or press Delete to remove it.</summary>
        public void AddPointerPicture(Bitmap pointer, Point at)
        {
            Shape s = new Shape();
            s.Kind = ShapeKind.Image;
            s.Img = pointer;
            s.FillOpacity = 100;
            s.Width = 0;
            s.Stroke = Color.FromArgb(60, 60, 60);
            s.Text = "Mouse pointer";
            s.Pts.Add(new PointF(at.X, at.Y));
            s.Pts.Add(new PointF(at.X + pointer.Width, at.Y + pointer.Height));
            Shapes.Add(s);
            Invalidate();
        }

        /// <summary>Changes a shape's text from outside the canvas (the editor's text list), as one undo step.</summary>
        public void SetShapeText(Shape s, string text)
        {
            if (s == null || !Shapes.Contains(s) || (s.Text ?? "") == text) return;
            EndTextEdit(true);
            PushUndo(Snapshot());
            RectangleF was = ShapeOps.LocalRect(s);
            s.Text = text;
            ShapeOps.HoldLeader(s, was);
            s.ClearCache();
            KeepInside(new List<Shape> { s });
            FireDoc(); Invalidate();
        }



        /// <summary>Text markup: tighten the dragged box to the words found under it (Windows text recognition).</summary>
        RectangleF SnapToText(RectangleF r)
        {
            if (FindWords == null || Image == null) return r;
            Rectangle look = Rectangle.Round(RectangleF.Inflate(r, r.Height * 0.8f + 8f, r.Height * 0.8f + 8f));
            look.Intersect(new Rectangle(0, 0, Image.Width, Image.Height));
            if (look.Width < 4 || look.Height < 4) return r;
            List<Rectangle> words;
            try { words = FindWords(look); } catch (Exception) { return r; }
            if (words == null || words.Count == 0) return r;
            float y0 = r.Y - r.Height * 0.5f, y1 = r.Bottom + r.Height * 0.5f;
            RectangleF u = RectangleF.Empty;
            bool any = false;
            foreach (Rectangle w in words)
            {
                float cy = w.Y + w.Height / 2f;
                if (cy < y0 || cy > y1 || w.Right <= r.X || w.X >= r.Right) continue;
                u = any ? RectangleF.Union(u, w) : w;
                any = true;
            }
            if (!any) return r;
            u.Inflate(1.5f, 1.5f);
            return u;
        }

        // ---------- inline text editing ----------
        public bool IsEditingText { get { return editBox != null; } }

        static HorizontalAlignment TbAlign(int a) { return a == 1 ? HorizontalAlignment.Center : (a == 2 ? HorizontalAlignment.Right : HorizontalAlignment.Left); }

        public void BeginTextEdit(Shape s, bool isNew)
        {
            EndTextEdit(true);
            editShape = s;
            editIsNew = isNew;
            editBefore = isNew ? null : Snapshot();
            editOrigText = s.Text ?? "";
            Selected = isNew ? null : s;
            FireSel();

            bool boxed = s.Kind == ShapeKind.Bubble || s.Kind == ShapeKind.Stamp || s.Kind == ShapeKind.Cloud;
            TextBox tb = new TextBox();
            tb.Multiline = true;
            tb.AcceptsReturn = true;
            tb.WordWrap = boxed || Renderer.WrapWidth(s) > 0;
            tb.ScrollBars = ScrollBars.None;
            tb.BorderStyle = BorderStyle.FixedSingle;
            float fsz = s.Kind == ShapeKind.Stamp ? 16f : s.FontSize;
            Font oldTbFont = tb.Font;
            tb.Font = new Font(s.HasTextStyle ? s.FontFamilyName : Renderer.DefaultFont, Math.Max(6f, fsz * Zoom), s.Kind == ShapeKind.Stamp ? FontStyle.Bold : s.Style, GraphicsUnit.Pixel);
            if (!ReferenceEquals(oldTbFont, tb.Font) && !ReferenceEquals(oldTbFont, Font) && !ReferenceEquals(oldTbFont, Control.DefaultFont)) oldTbFont.Dispose();
            tb.ForeColor = Color.FromArgb(255, s.Stroke);
            tb.BackColor = s.FillOpacity > 0 && s.Kind != ShapeKind.Cloud ? Color.FromArgb(255, s.Fill) : Color.White;
            if (tb.BackColor.GetBrightness() < 0.25f && tb.ForeColor.GetBrightness() < 0.25f) tb.BackColor = Color.White;
            tb.TextAlign = s.Kind == ShapeKind.Stamp || s.Kind == ShapeKind.Cloud ? HorizontalAlignment.Center : TbAlign(s.Align);
            tb.Text = editOrigText.Replace("\r\n", "\n").Replace("\n", "\r\n");
            if (boxed) s.Text = "";     // the body stays visible behind the editor without its old text
            editBox = tb;
            tb.TextChanged += (o, e) => LayoutEditBox();
            tb.KeyDown += (o, e) =>
            {
                // Esc and Ctrl+Enter both keep what you typed (Esc used to throw it away)
                if (e.KeyCode == Keys.Escape || (e.KeyCode == Keys.Enter && e.Control)) { e.SuppressKeyPress = true; BeginInvoke((Action)(() => EndTextEdit(true))); }
            };
            tb.Leave += (o, e) => EndTextEdit(true);
            tb.ContextMenuStrip = EditMenu(tb);       // 1.4.2: right-click = cut / copy / paste and the symbol picker
            LayoutEditBox();
            Controls.Add(tb);
            tb.Focus();
            if (s.Kind == ShapeKind.Stamp && isNew) tb.SelectionStart = 0;          // type the stamp word on the first line
            else if (s.Kind == ShapeKind.Stamp) { int nl = tb.Text.IndexOf('\r'); tb.SelectionStart = 0; tb.SelectionLength = nl >= 0 ? nl : tb.TextLength; }
            else tb.SelectionStart = tb.TextLength;
            Invalidate();
            FireState();
        }

        /// <summary>1.4.2: types 's' at the caret of the text being edited. Returns false when no text is being edited.</summary>
        public bool InsertText(string s)
        {
            if (editBox == null || string.IsNullOrEmpty(s)) return false;
            editBox.SelectedText = s;
            editBox.Focus();
            return true;
        }

        /// <summary>The symbols as a menu; clicking one types it into the text being edited.</summary>
        public void AddSymbolItems(ToolStripItemCollection items)
        {
            ToolStripMenuItem more = null;
            for (int i = 0; i < Dialogs.Symbols.Length; i++)
            {
                string sy = Dialogs.Symbols[i];
                ToolStripMenuItem it = new ToolStripMenuItem(sy);
                it.Click += (o, e) => InsertText(sy);
                // the first row on the menu itself, the rest one level down so the menu stays short
                if (i < 11) items.Add(it);
                else
                {
                    if (more == null) { more = new ToolStripMenuItem(Lang.T("More symbols")); items.Add(more); }
                    more.DropDownItems.Add(it);
                }
            }
        }

        ContextMenuStrip EditMenu(TextBox tb)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Items.Add(Lang.T("Cut"), null, (o, e) => tb.Cut());
            m.Items.Add(Lang.T("Copy"), null, (o, e) => tb.Copy());
            m.Items.Add(Lang.T("Paste"), null, (o, e) => tb.Paste());
            m.Items.Add(Lang.T("Select all"), null, (o, e) => tb.SelectAll());
            m.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem sym = new ToolStripMenuItem(Lang.T("Insert symbol"));
            AddSymbolItems(sym.DropDownItems);
            m.Items.Add(sym);
            tb.Disposed += (o, e) => m.Dispose();
            return m;
        }

        /// <summary>Style panel changed bold/italic/alignment/size while typing: update the edit box.</summary>
        public void RefreshEditStyle()
        {
            if (editBox == null) return;
            SetEditFont(new Font(editShape.HasTextStyle ? editShape.FontFamilyName : Renderer.DefaultFont, Math.Max(6f, editShape.FontSize * Zoom), editShape.Style, GraphicsUnit.Pixel));
            editBox.TextAlign = TbAlign(editShape.Align);
            editBox.ForeColor = Color.FromArgb(255, editShape.Stroke);
            LayoutEditBox();
            Invalidate();
        }

        /// <summary>Gives the edit box a new font and disposes the one it replaces.</summary>
        void SetEditFont(Font f)
        {
            Font old = editBox.Font;
            editBox.Font = f;
            if (old != null && !ReferenceEquals(old, f)) old.Dispose();
        }

        public Shape EditingShape { get { return editShape; } }

        void LayoutEditBox()
        {
            if (editBox == null) return;
            Shape s = editShape;
            float newSize = Math.Max(6f, (s.Kind == ShapeKind.Stamp ? 16f : s.FontSize) * Zoom);
            FontStyle fst = s.Kind == ShapeKind.Stamp ? FontStyle.Bold : s.Style;
            string fam = s.HasTextStyle ? Renderer.GetFont(12f, FontStyle.Regular, s.FontFamilyName).FontFamily.Name : Renderer.DefaultFont;   // (a missing family falls back)
            if (Math.Abs(editBox.Font.Size - newSize) > 0.1f || editBox.Font.Style != fst || editBox.Font.FontFamily.Name != fam)
                SetEditFont(new Font(fam, newSize, fst, GraphicsUnit.Pixel));
            if (s.Kind == ShapeKind.Stamp || s.Kind == ShapeKind.Cloud)
            {
                RectangleF r = s.Kind == ShapeKind.Stamp ? Geo.Rect(s.Pts[0], s.Pts[1]) : Renderer.CalloutRect(s);
                PointF a = ToScr(r.Location);
                int w = Math.Max((int)(r.Width * Zoom - 8), (int)(90 * Dpi));
                Size need = TextRenderer.MeasureText(editBox.Text + "W", editBox.Font, new Size(w, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
                int h = Math.Max((int)(r.Height * Zoom - 8), need.Height + 8);
                editBox.Bounds = new Rectangle((int)(a.X + 4), (int)(a.Y + 4), w, h);
                return;
            }
            if (s.Kind == ShapeKind.Text && Renderer.WrapWidth(s) > 0)
            {
                PointF a = ToScr(s.Pts[0]);
                int w = Math.Max((int)(Renderer.WrapWidth(s) * Zoom) + 8, (int)(60 * Dpi));
                Size need = TextRenderer.MeasureText(editBox.Text + "W", editBox.Font, new Size(w - 8, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
                int boxH = (int)((s.Pts[1].Y - s.Pts[0].Y) * Zoom) + 6;     // a box dragged taller keeps its height while typing
                editBox.Bounds = new Rectangle((int)a.X - 3, (int)a.Y - 3, w, Math.Max(need.Height + 10, boxH));
                return;
            }
            if (s.Kind == ShapeKind.Bubble)
            {
                RectangleF r = Geo.Rect(s.Pts[0], s.Pts[1]);
                PointF a = ToScr(r.Location);
                float pad = Math.Max(4f, s.Width + 4f) * Zoom;
                int w = Math.Max((int)(r.Width * Zoom - 2 * pad), (int)(70 * Dpi));
                int h = Math.Max((int)(r.Height * Zoom - 2 * pad), editBox.Font.Height + 8);
                editBox.Bounds = new Rectangle((int)(a.X + pad), (int)(a.Y + pad), w, h);
            }
            else
            {
                PointF a = ToScr(s.Pts[0]);
                Size sz = TextRenderer.MeasureText(editBox.Text + "W", editBox.Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.TextBoxControl);
                Rectangle at = new Rectangle((int)a.X - 3, (int)a.Y - 3, Math.Max(sz.Width + 14, (int)(90 * Dpi)), sz.Height + 8);
                if (s.IsLeader)
                {
                    // the box grows away from the line: its side and its middle stay at the line's end
                    PointF end = ToScr(Renderer.LeaderPath(s)[2]);
                    at.Y = (int)end.Y - at.Height / 2;
                    if (s.Pts[2].X >= ShapeOps.Center(s).X) at.X = (int)end.X - at.Width;
                }
                editBox.Bounds = at;
            }
        }

        public void EndTextEdit(bool commit)
        {
            if (editBox == null) return;
            TextBox tb = editBox;
            editBox = null;
            Shape s = editShape;
            editShape = null;
            RectangleF textWas = s.Kind == ShapeKind.Text ? ShapeOps.LocalRect(s) : RectangleF.Empty;
            string text = ProjectFile.CleanText(tb.Text.Replace("\r\n", "\n"));
            Font tbFont = tb.Font;
            Controls.Remove(tb);
            tb.Dispose();
            if (tbFont != null) tbFont.Dispose();

            if (!commit)
            {
                if (!editIsNew) s.Text = editOrigText;
            }
            else if (editIsNew)
            {
                if (text.Trim().Length > 0 || s.Kind == ShapeKind.Bubble || s.Kind == ShapeKind.Cloud) { s.Text = text; ShapeOps.HoldLeader(s, textWas); AddShape(s); }
            }
            else if (s.Locked && s.Kind == ShapeKind.Text && text.Trim().Length == 0)
            {
                s.Text = editOrigText;       // emptying a text deletes it
                if (Message != null) Message("Locked – it cannot be moved, resized or deleted");
            }
            else if (text != editOrigText)
            {
                s.Text = editOrigText;
                PushUndo(editBefore);
                if (s.Kind == ShapeKind.Text && text.Trim().Length == 0) { Shapes.Remove(s); Sel.Remove(s); FireSel(); }
                else { s.Text = text; ShapeOps.HoldLeader(s, textWas); KeepInside(new List<Shape> { s }); }     // lock: longer text stays on the picture
                FireDoc();
            }
            else s.Text = editOrigText;
            editBefore = null;
            Invalidate();
            if (Visible) Focus();
            FireState();
        }

        // ---------- nodes: the corners of areas, polygons, chains and cut-outs ----------
        /// <summary>The corner (or, with 'edge', the side) nearest ip within tol; hole -1 = the shape's own outline.</summary>
        internal static bool NodeAt(Shape s, PointF ip, float tol, bool edge, out int hole, out int index)
        {
            hole = -1; index = -1;
            float best = tol;
            for (int k = -1; k < (s.Holes == null ? 0 : s.Holes.Count); k++)
            {
                List<PointF> pts = k >= 0 ? s.Holes[k] : s.IsPoly ? s.Pts : null;
                if (pts == null) continue;
                bool open = k < 0 && s.IsOpenPath;
                int n = edge && open ? pts.Count - 1 : pts.Count;
                for (int i = 0; i < n; i++)
                {
                    float d = edge ? Geo.SegDist(ip, pts[i], pts[(i + 1) % pts.Count]) : Geo.Dist(ip, pts[i]);
                    if (d <= best) { best = d; hole = k; index = i; }
                }
            }
            return index >= 0;
        }

        /// <summary>An outline keeps three corners (an open chain two); a cut-out with three goes altogether.</summary>
        static bool CanRemoveNode(Shape s, int hole) { return hole >= 0 || s.Pts.Count > (s.IsOpenPath ? 2 : 3); }

        internal void AddNode(Shape s, int hole, int edge, PointF ip)
        {
            if (s.Locked) return;
            PushUndo(Snapshot());
            List<PointF> pts = hole < 0 ? s.Pts : s.Holes[hole];
            pts.Insert(edge + 1, Geo.Project(ip, pts[edge], pts[(edge + 1) % pts.Count]));
            s.ClearCache();
            FireDoc(); Invalidate();
        }

        internal void RemoveNode(Shape s, int hole, int index)
        {
            if (s.Locked || !CanRemoveNode(s, hole)) return;
            PushUndo(Snapshot());
            if (hole < 0) s.Pts.RemoveAt(index);
            else if (s.Holes[hole].Count > 3) s.Holes[hole].RemoveAt(index);
            else s.Holes.RemoveAt(hole);
            if (s.Holes != null && s.Holes.Count == 0) s.Holes = null;
            s.ClearCache();
            FireDoc(); Invalidate();
        }

        // ---------- context menu ----------
        void ShowContextMenu(Point at, PointF ip)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Font = Native.UiFont("Segoe UI", 9f, Dpi);
            int icPx = (int)(16 * Dpi);
            m.ImageScalingSize = new Size(icPx, icPx);
            bool any = Sel.Count > 0;
            Func<string, string, bool, Action, ToolStripMenuItem> add = (text, keys, enabled, a) =>
            {
                ToolStripMenuItem it = new ToolStripMenuItem(text);
                it.ShortcutKeyDisplayString = Lang.T(keys);      // "double-click"
                it.Enabled = enabled;
                it.Click += (s, e) => a();
                object icon;
                if (MenuIcons.TryGetValue(text, out icon)) it.Image = icon is Tool ? Icons.Make((Tool)icon, icPx) : Icons.Cmd((string)icon, icPx);
                m.Items.Add(it);
                return it;
            };
            List<Shape> here = ShapesAt(ip);
            ToolStripMenuItem which = here.Count < 2 ? null : add("Select", "", true, () => { });
            if (which != null)
            {
                which.DropDown.Font = m.Font;
                which.DropDown.ImageScalingSize = m.ImageScalingSize;
                foreach (Shape x in here)
                {
                    Shape s = x;
                    ToolStripMenuItem it = new ToolStripMenuItem(EditorForm.KindName(s));
                    it.Image = s.Kind == ShapeKind.Image ? Icons.Cmd("picture", icPx) : Icons.Make(ToolFor(s), icPx);
                    it.Click += (o, e) => Pick(s);
                    it.Paint += (o, e) => { if (it.Selected) Light(s); };       // pointed at with the mouse or the arrow keys
                    which.DropDownItems.Add(it);
                }
                which.DropDownClosed += (s, e) => Light(null);
            }
            if (which != null) m.Items.Add(new ToolStripSeparator());
            add("Cut", "Ctrl+X", any, CutSelection);
            add("Copy", "Ctrl+C", any, () => CopySelection());
            add("Paste here", "Ctrl+V", ClipboardHasShapes || ClipboardText != null,
                () => { if (!(ClipboardHasShapes && PasteShapes(ip)) && !PasteText(ClipboardWords, ip) && ClipboardHasImage) PasteImage(ip); });
            add("Paste picture here", ClipboardHasShapes || ClipboardText != null ? "" : "Ctrl+V", ClipboardHasImage, () => PasteImage(ip));
            add("Duplicate", "Ctrl+D", any, DuplicateSelection);
            add("Delete", "Del", any, DeleteSelected);
            add(any && Sel.TrueForAll(x => x.Locked) ? "Unlock shape" : "Lock shape", "", any, ToggleShapeLock);
            bool hidden = AnyHidden, shown = Shapes.Exists(x => !x.Hidden);
            ToolStripMenuItem iso = add("Isolate", "", Shapes.Count > 0, () => { });
            iso.DropDown.Font = m.Font;
            iso.DropDown.ImageScalingSize = m.ImageScalingSize;
            iso.DropDownItems.AddRange(new ToolStripItem[]      // each moves from the menu into the submenu
            {
                add("Isolate shapes", "", any && Shapes.Exists(x => !x.Hidden && !Sel.Contains(x)), Isolate),
                add("Hide shapes", "", any, HideSelected),
                add("Hide all shapes", hidden ? "" : "Ctrl+Shift+H", shown, HideAll),
                add("Show all shapes", hidden ? "Ctrl+Shift+H" : "", hidden, ToggleHideAll)
            });
            Shape one = Sel.Count == 1 ? Selected : null;
            if (tool == Tool.Dimension) add("Chain dimensions (each starts where the last ended)", "", true, () => { ChainDims = !ChainDims; if (Message != null) Message(ChainDims ? "Chain on – each dimension starts where the last one ended (Esc ends the chain)" : "Chain off"); }).Checked = ChainDims;
            if (one != null && one.Kind != ShapeKind.Origin) add("Select similar", "", true, () => SelectSimilar(one));
            if (Sel.Exists(x => !x.Locked && x.Pts.Count >= 2)) add("Scale…", "", true, ScaleDialog);
            if (CanOffset(one)) add("Offset…", "", true, () => OffsetDialog(one));
            if (Sel.Exists(x => !x.Locked)) add("Move from base point", "", true, () => BeginBase(false));
            if (any) add("Copy from base point", "", true, () => BeginBase(true));
            if (CanAlign(one)) add("Align parallel to…", "", true, () => BeginAlign(one, ip));
            if (CanSubtract) add("Subtract inner shapes", "", true, SubtractSelection);
            if (Sel.Exists(CanClose)) add("Close shape", "", true, CloseShapes);
            if (one != null && !one.Locked && (one.IsPoly || one.Holes != null))
            {
                int hole, index;
                if (NodeAt(one, ip, Tol + one.Width, false, out hole, out index))
                {
                    int k = hole, i = index;
                    m.Items.Add(new ToolStripSeparator());
                    add("Remove node", "Ctrl+click", CanRemoveNode(one, k), () => RemoveNode(one, k, i));
                }
                else if (NodeAt(one, ip, Tol + one.Width, true, out hole, out index))
                {
                    int k = hole, i = index;
                    m.Items.Add(new ToolStripSeparator());
                    add("Add node here", "", true, () => AddNode(one, k, i, ip));
                }
            }
            int markers = Sel.FindAll(x => x.Kind == ShapeKind.Counter).Count;
            if (markers >= 2)
            {
                // 1.4.4: the marker under the pointer (else the first selected) is the one the others line up with
                Shape under = Sel.FindLast(x => x.Kind == ShapeKind.Counter && ShapeOps.Hit(x, ip, Tol));
                m.Items.Add(new ToolStripSeparator());
                add("Align markers level", "", true, () => ArrangeMarkers(0, under));
                add("Align markers upright", "", true, () => ArrangeMarkers(1, under));
                add("Space markers evenly", "", markers >= 3, () => ArrangeMarkers(2, under));
            }
            if (one != null && Scale.Calibrated && (one.Kind == ShapeKind.Dimension || one.Kind == ShapeKind.Line))
            {
                m.Items.Add(new ToolStripSeparator());
                add("Check calibration…", "", true, () => CheckCalibration(one));
            }
            if (Sel.Exists(x => x.HasHeads))
            {
                m.Items.Add(new ToolStripSeparator());
                int curS = Sel.Find(x => x.HasHeads).HeadStart, curE = Sel.Find(x => x.HasHeads).HeadEnd;
                for (int end = 0; end < 2; end++)
                {
                    bool start = end == 0;
                    ToolStripMenuItem sub = new ToolStripMenuItem(start ? "Start head" : "End head");
                    sub.Image = Icons.HeadPreview(start ? curS : curE, !start, (int)(16 * Dpi));
                    sub.DropDown.Font = m.Font;
                    for (int hi = 0; hi < Icons.HeadMenu.Length; hi++)
                    {
                        int st = Icons.HeadMenu[hi];
                        ToolStripMenuItem it = new ToolStripMenuItem(Icons.HeadNames[hi]);
                        it.Image = Icons.HeadPreview(st, !start, (int)(16 * Dpi));
                        it.Checked = (start ? curS : curE) == st;
                        it.Click += (s, e) => SetHeads(start, st);
                        sub.DropDownItems.Add(it);
                    }
                    m.Items.Add(sub);
                }
                add("Flip", "", true, SwapHeads);
            }
            if (one != null && (one.IsMeasure || one.Kind == ShapeKind.Counter || one.Kind == ShapeKind.Note || one.Kind == ShapeKind.Stamp))
            {
                m.Items.Add(new ToolStripSeparator());
                string what = one.IsSymbolMarker ? "Change the symbol…" : one.Kind == ShapeKind.Counter ? (one.IsLetterMarker ? "Label the letter series…" : "Label the number series…")
                            : one.Kind == ShapeKind.Note ? "Edit note…" : one.Kind == ShapeKind.Stamp ? "Edit stamp text…" : "Label…";
                add(what, "double-click", true, () => EditLabel(one));
                if (one.Kind == ShapeKind.Coord) add("Make this point the origin (0,0)", "", HasOrigin, () => MakeOrigin(one));
                if (one.Kind == ShapeKind.Coord) add(Elevation ? "Z value of the origin…" : "Origin coordinates…", "", HasOrigin, SetOriginValue);
                if (one.Kind == ShapeKind.Coord) add(Elevation ? "Show X and Y" : "Show Z only (elevation)", "", HasOrigin, ToggleElevation);
            }
            if (one != null && one.Kind == ShapeKind.Origin)
            {
                m.Items.Add(new ToolStripSeparator());
                add(Elevation ? "Z value of the origin…" : "Origin coordinates…", "double-click", true, SetOriginValue);
                add(Elevation ? "Show X and Y" : "Show Z only (elevation)", "", true, ToggleElevation);
            }
            if (OpenToCutouts(one))
            {
                if (one.Kind != ShapeKind.Area) m.Items.Add(new ToolStripSeparator());
                add(one.Kind == ShapeKind.Area ? "Add a cut-out (opening)" : one.Kind == ShapeKind.Highlight ? "Add a cut-out" : "Add a cut-out (hollow section)", "X", true, () => CurrentTool = Tool.Cutout);
                if (one.Holes != null) add("Remove cut-outs", "", true, ClearCutouts);
            }
            if (one != null && one.HasTextStyle)
            {
                // strike-out lives here (the text bar keeps just font, B, I, U and alignment)
                m.Items.Add(new ToolStripSeparator());
                ToolStripMenuItem so = add("Strike out", "", true, () =>
                {
                    PushUndo(Snapshot());
                    one.Strikeout = !one.Strikeout;
                    one.ClearCache();
                    FireDoc(); FireSel(); Invalidate();
                });
                so.Checked = one.Strikeout;
            }
            if (one != null && one.Kind == ShapeKind.Image && one.Img != null)
            {
                // a pasted or inserted picture: back to its real size, and how see-through it is
                m.Items.Add(new ToolStripSeparator());
                add("Reset picture (real size, not rotated)", "", true, () => ResetPicture(one));
                ToolStripMenuItem op = new ToolStripMenuItem("Picture opacity", Icons.Cmd("opacity", icPx));
                op.DropDown.Font = m.Font;
                foreach (int v in new[] { 100, 75, 50, 25 })
                {
                    int vv = v;
                    ToolStripMenuItem it = new ToolStripMenuItem(v + " %");
                    it.Checked = one.FillOpacity == v;
                    it.Click += (s, e) => SetPictureOpacity(one, vv);
                    op.DropDownItems.Add(it);
                }
                m.Items.Add(op);
            }
            m.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem arr = add("Arrange", "", any, () => { });
            arr.DropDown.Font = m.Font;
            arr.DropDown.ImageScalingSize = m.ImageScalingSize;
            arr.DropDownItems.AddRange(new ToolStripItem[]
            {
                add("Bring to front", "Ctrl+Shift+]", any, () => Order(0)),
                add("Bring forward", "Ctrl+]", any, () => Order(1)),
                add("Send backward", "Ctrl+[", any, () => Order(2)),
                add("Send to back", "Ctrl+Shift+[", any, () => Order(3))
            });
            m.Items.Add(new ToolStripSeparator());
            add("Select all", "Ctrl+A", shown, SelectAll);
            if (CropRect.HasValue) add("Remove crop", "", true, RemoveCrop);
            if (showRulers && HGuides.Count + VGuides.Count > 0) add("Clear guides", "", true, ClearGuides);
            m.Closed += (s, e) => Light(null);
            m.Closed += (s, e) => BeginInvoke((Action)(() =>
            {
                // line-end previews are bitmaps made for this menu only
                List<Image> icons = new List<Image>();
                foreach (ToolStripItem top in m.Items)
                {
                    ToolStripMenuItem mi = top as ToolStripMenuItem;
                    if (mi == null) continue;
                    if (mi.Image != null) icons.Add(mi.Image);
                    foreach (ToolStripItem sub in mi.DropDownItems) if (sub.Image != null) icons.Add(sub.Image);
                }
                Font mf = m.Font;
                m.Dispose();
                foreach (Image ic in icons) ic.Dispose();
                mf.Dispose();
            }));
            // each menu has its own set of letters
            List<ToolStrip> menus = new List<ToolStrip> { m, iso.DropDown, arr.DropDown };
            if (which != null) menus.Add(which.DropDown);
            List<ToolStripMenuItem>[] rows = Array.ConvertAll(menus.ToArray(), x => { List<ToolStripMenuItem> r = new List<ToolStripMenuItem>(); foreach (ToolStripItem i in x.Items) if (i is ToolStripMenuItem) r.Add((ToolStripMenuItem)i); return r; });
            string[][] english = Array.ConvertAll(rows, r => r.ConvertAll(x => x.Text).ToArray());
            Lang.Apply(m.Items);
            for (int k = 0; k < menus.Count; k++)
            {
                string[] keyed = MenuLetters(english[k], rows[k].ConvertAll(x => x.Text).ToArray(), Lang.Code == "en" || Lang.OwnLetters, Lang.OwnLetters, k == 3);
                for (int i = 0; i < keyed.Length; i++) rows[k][i].Text = keyed[i];
                // the letters stay underlined: Windows would hide them until Alt is pressed
                menus[k].Renderer = Theme.Dark ? (ToolStripRenderer)new DarkKeysRenderer() : new KeysRenderer();
            }
            LastMenu = m;
            m.Show(this, at);
        }

        internal ContextMenuStrip LastMenu;      // for the self-test

        /// <summary>The icon of each right-click command: a drawing name for Icons.Cmd, or the tool it belongs to.
        /// Commands that carry a tick (Chain, Strike out) have none, so the tick shows.</summary>
        internal static readonly Dictionary<string, object> MenuIcons = new Dictionary<string, object>
        {
            { "Cut", "cut" }, { "Copy", "copy" }, { "Paste here", "clipboard" }, { "Paste picture here", "picture" }, { "Duplicate", "duplicate" }, { "Delete", "delete" },
            { "Lock shape", "lock" }, { "Unlock shape", "unlock" }, { "Hide all shapes", "hide" }, { "Show all shapes", "show" }, { "Isolate", "isolate" }, { "Isolate shapes", "isolate" }, { "Hide shapes", "hide" }, { "Close shape", Tool.Polygon },
            { "Select", Tool.Select }, { "Select similar", "similar" }, { "Scale…", "resize" }, { "Offset…", "offset" }, { "Move from base point", Tool.MoveBase }, { "Copy from base point", Tool.CopyBase }, { "Subtract inner shapes", "subtract" }, { "Align parallel to…", "parallel" },
            { "Remove node", "nodedel" }, { "Add node here", "nodeadd" },
            { "Align markers level", "alignm" }, { "Align markers upright", "alignc" }, { "Space markers evenly", "spread" },
            { "Check calibration…", Tool.Calibrate }, { "Flip", "fliph" },
            { "Change the symbol…", Tool.Symbol }, { "Label the letter series…", "edit" }, { "Label the number series…", "edit" }, { "Edit note…", "edit" },
            { "Edit stamp text…", "edit" }, { "Label…", "edit" },
            { "Make this point the origin (0,0)", Tool.Coord }, { "Z value of the origin…", Tool.Coord }, { "Origin coordinates…", Tool.Coord },
            { "Show X and Y", Tool.Coord }, { "Show Z only (elevation)", Tool.Coord },
            { "Add a cut-out (opening)", Tool.Cutout }, { "Add a cut-out", Tool.Cutout }, { "Add a cut-out (hollow section)", Tool.Cutout }, { "Remove cut-outs", "nodedel" },
            { "Reset picture (real size, not rotated)", "actual" },
            { "Arrange", "front" }, { "Bring to front", "front" }, { "Bring forward", "forward" }, { "Send backward", "backward" }, { "Send to back", "back" },
            { "Select all", "selectall" }, { "Remove crop", Tool.Crop }, { "Clear guides", "rulers" }
        };

        /// <summary>The letter key of each right-click command: one of its own name, the first where possible. Commands that show a
        /// Ctrl key have none. Where two share a letter they are not normally in one menu; if they are, the upper one has it.</summary>
        internal static readonly Dictionary<string, char> Letters = new Dictionary<string, char>
        {
            { "Paste picture here", 'P' }, { "Delete", 'D' }, { "Lock shape", 'L' }, { "Unlock shape", 'L' }, { "Isolate", 'I' }, { "Arrange", 'G' },
            { "Isolate shapes", 'I' }, { "Hide shapes", 'H' }, { "Hide all shapes", 'A' }, { "Show all shapes", 'S' },
            { "Bring to front", 'F' }, { "Bring forward", 'W' }, { "Send backward", 'B' }, { "Send to back", 'K' },
            { "Select", 'T' }, { "Select similar", 'M' }, { "Scale…", 'S' }, { "Offset…", 'O' }, { "Copy from base point", 'Y' }, { "Align parallel to…", 'A' }, { "Subtract inner shapes", 'B' }, { "Close shape", 'C' },
            { "Add node here", 'N' }, { "Remove node", 'N' },
            { "Add a cut-out (opening)", 'C' }, { "Add a cut-out", 'C' }, { "Add a cut-out (hollow section)", 'C' }, { "Remove cut-outs", 'R' },
            { "Label…", 'E' }, { "Label the letter series…", 'E' }, { "Label the number series…", 'E' }, { "Change the symbol…", 'E' }, { "Edit note…", 'E' }, { "Edit stamp text…", 'E' },
            { "Chain dimensions (each starts where the last ended)", 'C' }, { "Check calibration…", 'K' }, { "Start head", 'R' }, { "End head", 'H' }, { "Flip", 'F' },
            { "Align markers level", 'V' }, { "Align markers upright", 'U' }, { "Space markers evenly", 'E' },
            { "Make this point the origin (0,0)", 'O' }, { "Origin coordinates…", 'C' }, { "Z value of the origin…", 'Z' }, { "Show Z only (elevation)", 'Z' }, { "Show X and Y", 'X' },
            { "Strike out", 'K' }, { "Reset picture (real size, not rotated)", 'R' }, { "Picture opacity", 'O' }, { "Remove crop", 'V' }
        };

        /// <summary>The menu texts with their letter key (&amp;). Other languages show it in brackets after the words, as Windows does.
        /// own (Spanish): a letter of the shown words, or none. any: rows outside the list (shape names) get a free letter of their name.</summary>
        internal static string[] MenuLetters(string[] english, string[] shown, bool inline, bool own = false, bool any = false)
        {
            char[] key = new char[english.Length];
            string used = "";
            for (int i = 0; i < english.Length; i++)
            {
                char c;
                if (Letters.TryGetValue(english[i], out c) && used.IndexOf(c) < 0 &&
                    (!own || shown[i].IndexOf(c.ToString(), StringComparison.OrdinalIgnoreCase) >= 0)) { key[i] = c; used += c; }
            }
            for (int i = 0; (own || any) && i < english.Length; i++)
            {
                if (key[i] != 0 || !any && (!Letters.ContainsKey(english[i]) || english[i] == "Delete")) continue;      // Delete: no letter that changes from menu to menu
                // the first letter of a word, else any letter of the text
                string initials = "", name = own ? shown[i] : english[i];
                foreach (string w in name.Split(' ')) if (w.Length > 0) initials += w[0];
                foreach (char raw in initials + name)
                {
                    char c = char.ToUpperInvariant(raw);
                    if (c < 'A' || c > 'Z' || used.IndexOf(c) >= 0) continue;
                    key[i] = c; used += c;
                    break;
                }
            }
            string[] r = new string[shown.Length];
            for (int i = 0; i < shown.Length; i++)
            {
                string t = shown[i].Replace("&", "&&");
                if (key[i] != 0)
                {
                    int at = inline ? t.IndexOf(key[i].ToString(), StringComparison.OrdinalIgnoreCase) : -1;
                    if (at >= 0) t = t.Insert(at, "&");
                    else if (!own)
                    {
                        int dots = t.EndsWith("…") ? t.Length - 1 : t.Length;
                        t = t.Insert(dots, " (&" + key[i] + ")");
                    }
                }
                r[i] = t;
            }
            return r;
        }

        internal void ClearGuides()
        {
            if (HGuides.Count + VGuides.Count == 0) return;
            PushUndo(Snapshot());
            HGuides.Clear(); VGuides.Clear();
            FireDoc(); Invalidate();
        }

        /// <summary>A guide drag ends: moved, added (index -1) or, dropped on the ruler, removed. One undo step.</summary>
        internal void DropGuide(int axis, int index, float value, bool onRuler)
        {
            List<float> list = axis == 1 ? HGuides : VGuides;
            if (onRuler ? index < 0 : index >= 0 && list[index] == value) return;      // nothing changed
            PushUndo(Snapshot());
            if (onRuler) list.RemoveAt(index);
            else if (index >= 0) list[index] = value;
            else list.Add(value);
            FireDoc();
        }

        void ShowRulerMenu(Point at)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Font = Native.UiFont("Segoe UI", 9f, Dpi);
            ToolStripMenuItem clr = new ToolStripMenuItem("Clear all guides");
            clr.Enabled = HGuides.Count + VGuides.Count > 0;
            clr.Click += (s, e) => ClearGuides();
            m.Items.Add(clr);
            ToolStripMenuItem hide = new ToolStripMenuItem("Hide rulers");
            hide.ShortcutKeyDisplayString = "Ctrl+R";
            hide.Click += (s, e) => { ShowRulers = false; if (ViewChanged != null) ViewChanged(this, EventArgs.Empty); };
            m.Items.Add(hide);
            m.Closed += (s, e) => BeginInvoke((Action)(() => { Font mf = m.Font; m.Dispose(); mf.Dispose(); }));
            Lang.Apply(m.Items);
            m.Show(this, at);
        }

        // ---------- mouse ----------
        /// <summary>For the status-bar guide: -1 = not drawing, otherwise how many points the shape being drawn has.</summary>
        public int CreatingPoints { get { return creating == null ? -1 : creating.Pts.Count; } }
        internal Shape CreatingShape { get { return creating; } }      // self-test
        public bool HasOrigin { get { return Renderer.Origin(Shapes) != null; } }

        void FireState() { if (StateChanged != null) StateChanged(this, EventArgs.Empty); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            skipUp = false;
            if (ZoomBoxMouse(e, 0)) return;
            if (MatchMouse(e)) { Focus(); return; }
            MouseDownCore(e);
            FireState();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (ZoomBoxMouse(e, 2)) return;
            if (matchSource != null) return;
            if (skipUp) { skipUp = false; return; }
            MouseUpCore();
            FireState();
        }

        void MouseDownCore(MouseEventArgs e)
        {
            if (editBox != null)
            {
                EndTextEdit(true);
                if (e.Button == MouseButtons.Left) return;    // this click just finishes typing
            }
            Focus();
            PickHint = null; altAt = null; spaceTap = false;
            PointF ip = forced ?? ToImg(e.Location);
            if (perspPts != null && e.Button != MouseButtons.Middle && !(e.Button == MouseButtons.Left && spaceDown)) { PerspectiveClick(ip, e.Button == MouseButtons.Left); return; }
            if (e.Clicks >= 2 && clickTaken && e.Button == MouseButtons.Left) { skipUp = true; return; }
            clickTaken = false;
            if (alignShape != null && e.Button != MouseButtons.Middle && !(e.Button == MouseButtons.Left && spaceDown))
            {
                if (e.Button == MouseButtons.Left) AlignClick(ip, (ModifierKeys & Keys.Shift) != 0); else EndAlign();
                return;
            }
            if (tool != Tool.Select && tool != Tool.Crop) ip = Keep(ip);     // lock: new shapes start inside the picture
            bool shift = (ModifierKeys & Keys.Shift) != 0, ctrl = (ModifierKeys & Keys.Control) != 0;

            if (e.Button == MouseButtons.Middle && e.Clicks == 2) { Fit(); return; }
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && spaceDown))
            {
                panning = true; panLast = e.Location; Cursor = Cursors.SizeAll;
                return;
            }
            // rulers: drag out a new guide, right-click for the ruler menu
            if (InTopRuler(e.Location) || InLeftRuler(e.Location) || (showRulers && e.X < RulerSize && e.Y < RulerSize))
            {
                if (e.Button == MouseButtons.Right) { ShowRulerMenu(e.Location); return; }
                if (e.Button == MouseButtons.Left && Image != null)
                {
                    if (InTopRuler(e.Location)) { guideAxis = 1; guideIdx = -1; guideVal = GuideRound(ip.Y); guideOverRuler = true; }
                    else if (InLeftRuler(e.Location)) { guideAxis = 2; guideIdx = -1; guideVal = GuideRound(ip.X); guideOverRuler = true; }
                }
                return;
            }
            if (e.Button == MouseButtons.Left && Typed == "m2p") BeginM2P();      // clicked without Enter
            if (m2p > 0) { M2PClick(e, ip); return; }
            if (e.Button == MouseButtons.Right && shift && TakesPoint) { skipUp = true; ShowSnapMenu(e.Location); return; }
            if (e.Button == MouseButtons.Right)
            {
                if (IsBaseTool(tool)) { CurrentTool = Tool.Select; return; }
                if (creating != null && creating.IsPoly) { FinishPoly(); return; }
                if (creating != null) { creating = null; ClearMarked(); Invalidate(); return; }
                if (Image == null) return;
                Shape hit = HitShape(ip);
                if (hit != null && !Sel.Contains(hit)) { Selected = hit; FireSel(); Invalidate(); }
                ShowContextMenu(e.Location, ip);
                return;
            }
            if (e.Button != MouseButtons.Left || Image == null) return;

            if (Typed == "m") MWaited();       // M and a quick click: this click belongs to the Area tool
            PointF sp = Snap(ip);
            if (restTimer != null) restTimer.Stop();
            Marked.Remove(sp);          // it is a point of the shape now; the other marks stay until the shape is finished
            if (creating != null && TypedRefused()) return;
            if (creating != null && creating == clickBox)
            {
                BoxFollow(sp, shift);       // 1.5.0: the second click of a rectangle or oval
                EndTwoPoint(creating.Pts[1]);
                return;
            }
            if (creating != null && TwoPointTool)
            {
                if (PlacingDim)      // the third click: where the dimension line goes
                {
                    Shape d = creating;
                    PlaceDim(sp);
                    creating = null;
                    AddShape(d); ChainNext(d);
                    return;
                }
                // 1.4.4: the second click of a click – move – click line
                PointF end = WithTyped(Held(creating.Pts[0], sp, shift));
                skipUp = IsHelper(tool);
                if (skipUp && Geo.Dist(creating.Pts[0], end) <= 0.01f) return;
                EndTwoPoint(end);
                return;
            }
            switch (PolyAs)
            {
                case Tool.Select:
                    {
                        Handle? h = HandleAt(e.Location);
                        if (!h.HasValue && LockIcon().Contains(e.Location)) { if (e.Clicks < 2) ToggleShapeLock(); return; }      // a double-click is one click; a handle under the padlock can still be dragged
                        if ((ModifierKeys & Keys.Alt) != 0 && !shift && !ctrl) altAt = ip;      // picks the next one below when the button goes up without a drag
                        else if (e.Clicks == 2) { DoubleClickSelect(ip); return; }
                        if (h.HasValue)
                        {
                            if (ctrl && h.Value.Kind == HKind.Point && Selected.IsPoly && CanRemoveNode(Selected, -1))
                            {
                                RemoveNode(Selected, -1, h.Value.Index);
                                return;
                            }
                            if (ctrl && h.Value.Kind == HKind.HolePoint && Selected.Holes != null)
                            {
                                // Ctrl+click a cut-out corner: remove that corner (a three-corner cut-out goes altogether)
                                int hi = h.Value.Index / ShapeOps.HoleStride, pi = h.Value.Index % ShapeOps.HoleStride;
                                if (hi < Selected.Holes.Count) RemoveNode(Selected, hi, pi);
                                return;
                            }
                            before = Snapshot(); changedDuringDrag = false;
                            dragH = h; dragOrig = Selected.Clone();
                            return;
                        }
                        Shape hit = HitShape(ip);
                        if (hit != picked) picked = null;
                        pendingSingle = null;
                        if (hit != null)
                        {
                            if (shift || ctrl)
                            {
                                if (Sel.Contains(hit)) Sel.Remove(hit); else Sel.Add(hit);
                                FireSel(); Invalidate();
                                if (!Sel.Contains(hit)) return;
                            }
                            else if (!Sel.Contains(hit)) { Selected = hit; FireSel(); }
                            else if (Sel.Count > 1) pendingSingle = hit;
                            before = Snapshot(); changedDuringDrag = false; dragBody = true; dragLast = ip;
                            markerDrag = hit.Kind == ShapeKind.Counter && hit.Pts.Count > 0 && !hit.Locked ? hit : null;     // a locked one stays: nothing to measure the drag by
                            dragStart = ip; markerStart = markerDrag != null ? hit.Pts[0] : PointF.Empty;
                            Invalidate();
                            return;
                        }
                        int ga, gi;
                        if (GuideAt(e.Location, out ga, out gi))
                        {
                            guideAxis = ga; guideIdx = gi; guideOverRuler = false;
                            guideVal = ga == 1 ? HGuides[gi] : VGuides[gi];
                            return;
                        }
                        if (!shift && !ctrl && Sel.Count > 0) { Sel.Clear(); FireSel(); }
                        marquee = true; marqA = marqB = ip;
                        Invalidate();
                        break;
                    }
                case Tool.Text:
                    {
                        Shape hit = HitShape(ip);
                        if (hit != null && (hit.Kind == ShapeKind.Text || hit.Kind == ShapeKind.Stamp)) { BeginTextEdit(hit, false); break; }
                        // click = text that grows as you type; drag = a text box of that width (the text wraps inside)
                        Sel.Clear(); FireSel();
                        creating = NewShape(Tool.Text, ip);
                        creating.Pts.Add(ip);
                        break;
                    }
                case Tool.Coord:
                    {
                        if (!HasOrigin)
                        {
                            Shape o = NewShape(Tool.Coord, sp);
                            o.Kind = ShapeKind.Origin;
                            o.Mode = 0;                 // the point label style must not turn it into an elevation origin
                            AddShape(o);
                            if (Message != null) Message("Origin 0,0 placed – now click the points you want coordinates for (Y counts upwards, like CAD)");
                        }
                        else
                        {
                            Shape c = NewShape(Tool.Coord, sp);
                            c.Pts.Add(new PointF(sp.X + 40f * Dpi / Zoom, sp.Y - 34f * Dpi / Zoom));
                            AddShape(c);
                        }
                        break;
                    }
                case Tool.Counter:
                case Tool.Letter:
                    {
                        Shape mk = NewShape(tool, sp);
                        // a new marker looks like the rest of its series (size, colours, shadow …)
                        Shape sib = Shapes.Find(x => x.Kind == ShapeKind.Counter && x.Mode == mk.Mode);
                        if (sib != null) MatchProps(sib, mk);
                        AddShape(mk);
                        bool letters = tool == Tool.Letter;
                        int count = Measure.Count(Shapes, letters);
                        if (!letters && Scale.MarkerReverse && count > Scale.MarkerStart)
                        {
                            // a countdown never goes below 1: raise the start so every number stays unique
                            Scale.MarkerStart = count;
                            NotifyDocChanged();
                            if (Message != null) Message(string.Format(Lang.T("Countdown reached 1 – the start number was raised to {0}"), count));
                        }
                        else if (letters && Scale.LetterReverse && count == Math.Max(1, Scale.LetterStart) + 1 && Message != null)
                            Message("Letters ran past A – starting again at Z");
                    }
                    break;
                case Tool.Symbol:
                    {
                        // 1.4.2: any character; it never counts. The last one typed is offered again.
                        string last = Styles[Tool.Symbol].Text;
                        string t = AskSymbol != null ? AskSymbol("Symbol marker: a symbol or short text", string.IsNullOrEmpty(last) ? "Ø" : last) : last;
                        if (string.IsNullOrEmpty(t)) break;
                        Shape mk = NewShape(tool, sp);
                        mk.Text = t;
                        Styles[Tool.Symbol].Text = t;
                        AddShape(mk);
                    }
                    break;
                case Tool.Fill:
                    FillAt(ip);
                    break;
                case Tool.Note:
                    {
                        Shape hit = HitShape(ip);
                        if (hit != null && hit.Kind == ShapeKind.Note) { Selected = hit; FireSel(); EditLabel(hit); break; }
                        string t = AskNote != null ? AskNote("Note – not printed", "") : null;
                        if (t == null || t.Trim().Length == 0) break;
                        Shape n = NewShape(Tool.Note, ip);
                        n.Text = t;
                        AddShape(n);
                        break;
                    }
                case Tool.Crop:
                    {
                        int hi = CropHandleAt(e.Location);
                        if (hi >= 0 || (CropRect.HasValue && CropRect.Value.Contains(Point.Round(ip))))
                        {
                            before = Snapshot(); changedDuringDrag = false;
                            cropDrag = hi >= 0 ? hi : 8;
                            cropOrig = CropRect.Value;
                            cropStart = ip;
                            return;
                        }
                        Sel.Clear(); FireSel();
                        creating = NewShape(tool, ip);
                        creating.Pts.Add(ip);
                        break;
                    }
                case Tool.Angle:
                case Tool.Arc:
                case Tool.Radius:
                    {
                        // three clicks: angle = arm, vertex, arm · arc / radius = start, a point on the curve, end
                        if (creating == null)
                        {
                            Sel.Clear(); FireSel();
                            creating = NewShape(tool, sp);
                            creating.Pts.Add(sp);
                        }
                        else
                        {
                            int n = creating.Pts.Count;
                            PointF p = sp;
                            p = HeldCorner(creating, n, sp, shift);
                            if (tool == Tool.Angle) { PlaceCorner(WithTyped(p)); break; }
                            creating.Pts[n - 1] = CloseArc(creating, p);
                            if (n >= 3)
                            {
                                Shape c = creating;
                                creating = null;
                                if (Geo.Dist(c.Pts[0], c.Pts[1]) > 1f && Geo.Dist(c.Pts[2], c.Pts[1]) > 1f) AddShape(c);
                            }
                            else creating.Pts.Add(p);
                        }
                        Invalidate();
                        break;
                    }
                case Tool.Polygon:
                case Tool.PolyDraw:
                case Tool.Area:
                case Tool.Polyline:
                case Tool.Perimeter:
                case Tool.Cutout:
                    {
                        if (creating == null)
                        {
                            // the cut-out tool keeps the area selected, so the opening goes into that one
                            if (tool != Tool.Cutout) { Sel.Clear(); FireSel(); }
                            creating = NewShape(tool, sp);
                            creating.Pts.Add(sp);
                        }
                        else if (e.Clicks >= 2) FinishPoly();
                        else
                        {
                            int n = creating.Pts.Count;
                            PointF p = sp;
                            p = HeldCorner(creating, n, sp, shift);
                            PlaceCorner(WithTyped(p));
                            if (creating == null) return;
                        }
                        Invalidate();
                        break;
                    }
                case Tool.Freehand:
                case Tool.Marker:
                    Sel.Clear(); FireSel();
                    creating = NewShape(tool, tool == Tool.Freehand ? Snap(ip) : ip);     // 1.4.2: the stroke starts on a nearby shape
                    break;
                default:
                    if (tool == Tool.Dimension)
                    {
                        if (e.Clicks >= 2 && dimPicked) return;      // a double-click on a line measures it once
                        dimPicked = false;
                        dimOf = PickToMeasure() ? DimensionFor(snapPt ?? ip) : null;
                    }
                    if (IsHelper(tool)) { clickTaken = true; measured = null; }
                    if (!IsBaseTool(tool)) { Sel.Clear(); FireSel(); }
                    creating = NewShape(tool, sp);
                    creating.Pts.Add(sp);
                    if (tool == Tool.Dimension) creating.Pts.Add(sp);
                    break;
            }
        }

        /// <summary>The third point of an arc dropped on its start closes it into a circle.</summary>
        PointF CloseArc(Shape c, PointF p)
        {
            return (c.Kind == ShapeKind.Arc || c.Kind == ShapeKind.Radius) && c.Pts.Count >= 3 && Geo.Dist(p, c.Pts[0]) < 9f * Dpi / Zoom ? c.Pts[0] : p;
        }

        /// <summary>An end of an arc is dragged to p. Onto the other end: the full circle it was part of.
        /// On a circle, both ends stay together (it resizes about the opposite point).</summary>
        internal void DragArcEnd(Shape s, Shape orig, int index, PointF p)
        {
            if (s.Kind == ShapeKind.Radius) { DragRadius(s, orig, index, p); return; }
            if (s.Kind != ShapeKind.Arc || s.Pts.Count < 3 || (index != 0 && index != 2)) return;
            if (Geo.Dist(orig.Pts[0], orig.Pts[2]) < 0.01f) s.Pts[0] = s.Pts[2] = p;
            else
            {
                PointF other = orig.Pts[2 - index], o;
                float rad;
                if (Geo.Dist(p, other) < 9f * Dpi / Zoom && Geo.Circle3(orig.Pts[0], orig.Pts[1], orig.Pts[2], out o, out rad))
                {
                    s.Pts[0] = s.Pts[2] = other;
                    s.Pts[1] = new PointF(2 * o.X - other.X, 2 * o.Y - other.Y);
                }
                else { s.Pts[1] = orig.Pts[1]; s.Pts[2 - index] = other; }       // dragged away again before letting go
            }
            s.ClearCache();
        }

        /// <summary>A point of a radius shape is dragged to p: the centre stays and the radius follows. The other points keep
        /// their directions. One end onto the other closes the circle; a closed circle stays closed.</summary>
        void DragRadius(Shape s, Shape orig, int index, PointF p)
        {
            PointF o; float rad;
            if (s.Pts.Count < 3 || index > 2 || !Geo.Circle3(orig.Pts[0], orig.Pts[1], orig.Pts[2], out o, out rad)) return;
            if (Geo.Dist(o, p) < 1f) { for (int i = 0; i < 3; i++) s.Pts[i] = orig.Pts[i]; s.ClearCache(); return; }     // on the centre: no circle
            bool closed = Geo.Dist(orig.Pts[0], orig.Pts[2]) < 0.01f;
            if (!closed && index != 1 && Geo.Dist(p, orig.Pts[2 - index]) < 9f * Dpi / Zoom)
            {
                // onto the other end: the circle it was part of, at its own size
                PointF end = orig.Pts[2 - index];
                s.Pts[0] = s.Pts[2] = end; s.Pts[1] = new PointF(2 * o.X - end.X, 2 * o.Y - end.Y);
                s.ClearCache();
                return;
            }
            float k = Geo.Dist(o, p) / rad;
            for (int i = 0; i < 3; i++) s.Pts[i] = i == index ? p : new PointF(o.X + (orig.Pts[i].X - o.X) * k, o.Y + (orig.Pts[i].Y - o.Y) * k);
            if (closed)
            {
                PointF opposite = new PointF(2 * o.X - p.X, 2 * o.Y - p.Y);
                s.Pts[0] = s.Pts[2] = index == 1 ? opposite : p;
                s.Pts[1] = index == 1 ? p : opposite;
            }
            s.ClearCache();
        }

        internal void DoubleClickSelect(PointF ip)
        {
            Shape s = HitShape(ip);
            if (s == null) return;
            Selected = s; FireSel();
            if (s.Kind == ShapeKind.Text || s.Kind == ShapeKind.Bubble || s.Kind == ShapeKind.Stamp ||
                (s.Kind == ShapeKind.Cloud && s.Mode != (int)CloudCallout.None && s.Pts.Count > 2)) { BeginTextEdit(s, false); return; }
            if (s.IsPoly || s.Holes != null)
            {
                // the value box edits the label; a side (of the outline or of a cut-out) gets a new node
                bool box = (s.Kind == ShapeKind.Area || s.Kind == ShapeKind.Perimeter || s.Kind == ShapeKind.Polyline) && !s.LabelRect.IsEmpty && s.LabelRect.Contains(ip);
                if (box) { EditLabel(s); return; }
                int hole, index;
                if (NodeAt(s, ip, Tol + s.Width, false, out hole, out index)) return;      // on a corner already
                if (NodeAt(s, ip, Tol + s.Width, true, out hole, out index)) AddNode(s, hole, index, ip);
                return;
            }
            if (s.Kind == ShapeKind.Origin) { SetOriginValue(); return; }
            if (s.IsMeasure || s.Kind == ShapeKind.Note || s.Kind == ShapeKind.Stamp || s.Kind == ShapeKind.Counter) EditLabel(s);
        }

        void InvalidateRulers()
        {
            if (!showRulers) return;
            int rs = (int)RulerSize + 1;
            // the rulers are drawn on top of the cached layer: no need to redraw the picture and shapes
            lightInvalidate = true;
            try
            {
                Invalidate(new Rectangle(0, 0, Width, rs));
                Invalidate(new Rectangle(0, 0, rs, Height));
            }
            finally { lightInvalidate = false; }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (ZoomBoxMouse(e, 1)) return;
            if (matchSource != null) { Cursor = Cursors.Hand; return; }
            PointF ip = ToImg(e.Location);
            mouseImg = ip;
            mouseScr = e.Location;
            if (PickHint != null && Geo.Dist(ip, pickAt) * Zoom > 6f * Dpi) { PickHint = null; InvalidateLight(); }
            InvalidateRulers();
            if (LoupeOn && (LoupeTool(tool) || perspPts != null)) InvalidateLight();     // the magnifier follows the pointer (drawn on top of the cached layer)
            if (CursorMoved != null) CursorMoved(ip);
            if (panning)
            {
                Pan = new PointF(Pan.X + e.X - panLast.X, Pan.Y + e.Y - panLast.Y);
                panLast = e.Location;
                ViewMoved();
                return;
            }
            if (guideAxis != 0)
            {
                guideVal = GuideRound(guideAxis == 1 ? ip.Y : ip.X);
                guideOverRuler = guideAxis == 1 ? e.Y < RulerSize : e.X < RulerSize;
                Cursor = guideAxis == 1 ? Cursors.HSplit : Cursors.VSplit;
                Invalidate();
                return;
            }
            if (alignShape != null)
            {
                PointF[] was = alignTo;
                alignTo = SideAt(ip);
                Cursor = alignTo != null ? Cursors.Hand : Cursors.Cross;
                if (was != null || alignTo != null) InvalidateLight();
                return;
            }
            if (m2p > 0) { Snap(Keep(ip)); InvalidateLight(); return; }
            bool shift = (ModifierKeys & Keys.Shift) != 0;
            PointF? oldSnap = snapPt;

            if (cropDrag >= 0)
            {
                Rectangle r = cropOrig;
                float l = r.X, t = r.Y, rt = r.Right, bt = r.Bottom;
                if (cropDrag == 8)
                {
                    float dx = ip.X - cropStart.X, dy = ip.Y - cropStart.Y;
                    dx = Geo.Clamp(dx, -r.X, Image.Width - r.Right);
                    dy = Geo.Clamp(dy, -r.Y, Image.Height - r.Bottom);
                    l += dx; rt += dx; t += dy; bt += dy;
                }
                else
                {
                    int i = cropDrag;
                    float x = Geo.Clamp(ip.X, 0, Image.Width), y = Geo.Clamp(ip.Y, 0, Image.Height);
                    if (i == 0 || i == 6 || i == 7) l = x;
                    if (i == 2 || i == 3 || i == 4) rt = x;
                    if (i == 0 || i == 1 || i == 2) t = y;
                    if (i == 4 || i == 5 || i == 6) bt = y;
                }
                Rectangle nr = Rectangle.Round(RectangleF.FromLTRB(Math.Min(l, rt), Math.Min(t, bt), Math.Max(l, rt), Math.Max(t, bt)));
                if (nr.Width >= 2 && nr.Height >= 2) { CropRect = nr; changedDuringDrag = true; }
                Invalidate();
                return;
            }

            if (marquee)
            {
                int way = BoxSelect;
                marqB = ip;
                if (BoxSelect != way) FireState();
                Invalidate();
                return;
            }

            if (creating != null)
            {
                if (tool != Tool.Crop) ip = Keep(ip);
                PointF sp = tool == Tool.Freehand || tool == Tool.Marker || tool == Tool.Crop || tool == Tool.Ocr || tool == Tool.Markup ? ip : Snap(ip);
                int n = creating.Pts.Count;
                PointF p0 = creating.Pts[0];
                switch (PolyAs)
                {
                    case Tool.Marker:
                        // Shift = a straight stroke (e.g. along a line of text)
                        if (shift) { creating.Pts.Clear(); creating.Pts.Add(p0); creating.Pts.Add(ip); }
                        else if (Geo.Dist(creating.Pts[n - 1], ip) > 1.2f / Zoom) creating.Pts.Add(ip);
                        break;
                    case Tool.Freehand:
                        if (Geo.Dist(creating.Pts[n - 1], ip) > 1.2f / Zoom) creating.Pts.Add(ip);
                        Snap(ip);       // shows where the end will snap when the button is let go
                        break;
                    case Tool.Polygon:
                    case Tool.PolyDraw:
                    case Tool.Area:
                    case Tool.Angle:
                    case Tool.Arc:
                    case Tool.Radius:
                    case Tool.Polyline:
                    case Tool.Perimeter:
                    case Tool.Cutout:
                        creating.Pts[n - 1] = CloseArc(creating, WithTyped(HeldCorner(creating, n, sp, shift)));
                        break;
                    case Tool.Text:
                        if (creating.Pts.Count >= 2) creating.Pts[1] = ip;
                        break;
                    case Tool.Rect:
                    case Tool.Ellipse:
                    case Tool.Pixelate:
                    case Tool.Crop:
                    case Tool.Highlight:
                    case Tool.Bubble:
                    case Tool.Cloud:
                    case Tool.Stamp:
                    case Tool.Markup:
                    case Tool.Ocr:
                        {
                            if (creating == clickBox) { BoxFollow(sp, shift); break; }
                            PointF p = sp;
                            if (shift)
                            {
                                float dx = p.X - p0.X, dy = p.Y - p0.Y, d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                                p = new PointF(p0.X + (dx < 0 ? -d : d), p0.Y + (dy < 0 ? -d : d));
                            }
                            creating.Pts[1] = p;
                            break;
                        }
                    default: // line, arrow, dimension, calibrate
                        {
                            if (PlacingDim) { PlaceDim(sp); break; }
                            PointF p = tool == Tool.Calibrate || TwoPointTool ? Held(p0, sp, shift) : shift && !snapPt.HasValue ? Geo.SnapAngle(p0, sp, 90) : sp;
                            creating.Pts[1] = TwoPointTool ? WithTyped(p) : p;
                            break;
                        }
                }
                InvalidateLight();     // the shape being drawn is not in the cached layer
                return;
            }

            if (dragH.HasValue && Selected != null)
            {
                Handle h = dragH.Value;
                PointF p = h.Kind == HKind.Rotate ? ip : h.Kind == HKind.Box && !LineSnapOn ? Keep(ip) : Keep(Snap(ip));
                double step = AngleStep(OrthoOn, shift);
                if (h.Kind == HKind.Point && h.Index < 2 &&
                    (Selected.Kind == ShapeKind.Line || Selected.Kind == ShapeKind.Arrow || Selected.Kind == ShapeKind.Dimension))
                    p = Held(Selected.Pts[1 - h.Index], p, shift);
                // angle: an arm end snaps the angle to 45° steps from the other arm; the vertex snaps its first arm to 45° directions
                if (step > 0 && !PointSnapped && h.Kind == HKind.Point && Selected.Kind == ShapeKind.Angle && Selected.Pts.Count >= 3)
                {
                    List<PointF> q = Selected.Pts;
                    if (OrthoOn) p = Held(q[h.Index == 1 ? 0 : 1], p, shift);
                    else if (h.Index == 0) p = AngleArmSnap(q[1], q[2], p);
                    else if (h.Index == 2) p = AngleArmSnap(q[1], q[0], p);
                    else if (h.Index == 1) p = Geo.SnapAngle(q[0], p, 45);
                }
                // corners of a polygon, area, line chain or cut-out: the nearer edge stays exactly level or upright
                bool level = step > 0 && !(OrthoOn && PointSnapped);
                if (level && h.Kind == HKind.Point && Selected.IsPoly && h.Index < Selected.Pts.Count)
                    p = LevelWithNeighbour(Selected.Pts, h.Index, !Selected.IsOpenPath, p);
                if (level && h.Kind == HKind.HolePoint && Selected.Holes != null)
                    p = LevelWithNeighbour(Selected.Holes[h.Index / ShapeOps.HoleStride], h.Index % ShapeOps.HoleStride, true, p);
                ShapeOps.DragHandle(Selected, dragOrig, h, p, shift);
                if (h.Kind == HKind.Point) DragArcEnd(Selected, dragOrig, h.Index, p);
                if (Selected.Kind == ShapeKind.Counter && h.Kind == HKind.Box) MatchMarkerSeries(Selected);
                changedDuringDrag = true;
                Invalidate();
                return;
            }
            if (dragBody && Sel.Count > 0)
            {
                float dx = ip.X - dragLast.X, dy = ip.Y - dragLast.Y;
                if (markerDrag != null && Sel.Contains(markerDrag) && (changedDuringDrag || ip != dragStart))
                {
                    // 1.4.4: the dragged marker snaps to guides, from where it started (stepping from the last spot would stick)
                    PointF to = new PointF(markerStart.X + ip.X - dragStart.X, markerStart.Y + ip.Y - dragStart.Y);
                    to = Snap(to);
                    dx = to.X - markerDrag.Pts[0].X; dy = to.Y - markerDrag.Pts[0].Y;
                }
                if (dx != 0 || dy != 0)
                {
                    MoveShapes(Sel, dx, dy);
                    KeepInside(new List<Shape>(Sel));      // lock: the selection stops at the picture edge
                    dragLast = ip;
                    changedDuringDrag = true;
                    pendingSingle = null;
                    Invalidate();
                }
                return;
            }

            if (InTopRuler(e.Location)) Cursor = Cursors.HSplit;
            else if (InLeftRuler(e.Location)) Cursor = Cursors.VSplit;
            else if (tool == Tool.Select)
            {
                snapPt = null;
                Handle? h = HandleAt(e.Location);
                int ga, gi;
                if (h.HasValue) Cursor = HandleCursor(h.Value, Selected);
                else if (LockIcon().Contains(e.Location)) Cursor = Cursors.Hand;
                else if (HitShape(ip) != null) Cursor = Cursors.SizeAll;
                else if (GuideAt(e.Location, out ga, out gi)) Cursor = ga == 1 ? Cursors.HSplit : Cursors.VSplit;
                else Cursor = Cursors.Default;
            }
            else if (tool == Tool.Crop)
            {
                int hi = CropHandleAt(e.Location);
                if (hi >= 0) Cursor = (hi == 1 || hi == 5) ? Cursors.SizeNS : (hi == 3 || hi == 7) ? Cursors.SizeWE : (hi == 0 || hi == 4) ? Cursors.SizeNWSE : Cursors.SizeNESW;
                else if (CropRect.HasValue && CropRect.Value.Contains(Point.Round(ip))) Cursor = Cursors.SizeAll;
                else Cursor = Cursors.Cross;
            }
            else
            {
                Cursor = tool == Tool.Text ? Cursors.IBeam : Cursors.Cross;
                Snap(ip);
            }
            if (!Nullable.Equals(oldSnap, snapPt) || tool != Tool.Select) InvalidateLight();
        }

        void MouseUpCore()
        {
            if (panning)
            {
                panning = false;
                Cursor = tool == Tool.Select ? Cursors.Default : Cursors.Cross;
                return;
            }
            if (guideAxis != 0)
            {
                DropGuide(guideAxis, guideIdx, guideVal, guideOverRuler);
                guideAxis = 0; guideIdx = -1;
                Invalidate();
                return;
            }
            if (cropDrag >= 0)
            {
                if (EndDrag()) FireDoc();
                Invalidate();
                return;
            }
            if (marquee)
            {
                marquee = false;
                RectangleF r = Geo.Rect(marqA, marqB);
                if (r.Width * Zoom > 3 || r.Height * Zoom > 3)
                {
                    foreach (Shape s in Shapes)
                        if (!Sel.Contains(s) && !NotShown(s) && !s.Locked && BoxTakes(s, marqA, marqB)) Sel.Add(s);
                    FireSel();
                }
                Invalidate();
                return;
            }
            if (creating != null && (creating.Kind == ShapeKind.Angle || creating.Kind == ShapeKind.Arc || creating.Kind == ShapeKind.Radius))
            {
                // press-drag-release draws the first arm in one go
                if (creating.Pts.Count == 2 && Geo.Dist(creating.Pts[0], creating.Pts[1]) * Zoom > 6f * Dpi)
                {
                    creating.Pts.Add(creating.Pts[1]);
                    Invalidate();
                }
                return;
            }
            if (creating != null && !creating.IsPoly)
            {
                Shape c = creating;
                creating = null;
                switch (tool)
                {
                    case Tool.Crop:
                        if (c.Pts.Count >= 2) DoCrop(Geo.Rect(c.Pts[0], c.Pts[1]));
                        break;
                    case Tool.Ocr:
                        {
                            Rectangle r = c.Pts.Count >= 2 ? Rectangle.Round(Geo.Rect(c.Pts[0], c.Pts[1])) : Rectangle.Empty;
                            if (r.Width * Zoom < 6 || r.Height * Zoom < 6) r = Rectangle.Round(ViewRect);     // a click reads the whole picture
                            r.Intersect(new Rectangle(0, 0, Image.Width, Image.Height));
                            Invalidate();
                            if (r.Width > 2 && r.Height > 2 && OcrArea != null) OcrArea(r);
                            return;
                        }
                    case Tool.Text:
                        {
                            RectangleF r = Geo.Rect(c.Pts[0], c.Pts[1]);
                            if (r.Width * Zoom < 24 * Dpi) { c.Pts.Clear(); c.Pts.Add(new PointF(r.X, r.Y)); }   // a click: text grows as you type
                            else { c.Pts[0] = r.Location; c.Pts[1] = new PointF(r.Right, r.Y); }            // a drag: fixed-width text box
                            Invalidate();
                            BeginTextEdit(c, true);
                            return;
                        }
                    case Tool.Stamp:
                        {
                            RectangleF r = Geo.Rect(c.Pts[0], c.Pts[1]);
                            if (r.Width * Zoom < 12 || r.Height * Zoom < 12)
                                r = new RectangleF(c.Pts[0].X, c.Pts[0].Y, 230f * Dpi / Zoom, 84f * Dpi / Zoom);   // a click makes a default-size stamp
                            c.Pts[0] = r.Location;
                            c.Pts[1] = new PointF(r.Right, r.Bottom);
                            if (c.Mode == Stamps.Custom)
                            {
                                // your own stamp: type straight onto it
                                string dt = Stamps.FormatDate(DateTime.Now, Settings.GetInt("StampDate", 0));
                                c.Text = dt.Length > 0 ? "\n" + dt : "";
                                Invalidate();
                                BeginTextEdit(c, true);
                                return;
                            }
                            AddShape(c);
                            break;
                        }
                    case Tool.Cloud:
                        {
                            RectangleF r = Geo.Rect(c.Pts[0], c.Pts[1]);
                            if (r.Width * Zoom < 6 || r.Height * Zoom < 6) break;
                            if (c.Mode != (int)CloudCallout.None)
                            {
                                // the callout sits down-right of the cloud, on the leader
                                RectangleF vr = ViewRect;
                                float dx = 70f * Dpi / Zoom, dy = 46f * Dpi / Zoom;
                                PointF tag = new PointF(r.Right + dx, r.Bottom + dy);
                                if (tag.X > vr.Right - dx * 0.5f) tag.X = r.X - dx;
                                if (tag.Y > vr.Bottom - dy * 0.5f) tag.Y = r.Y - dy;
                                c.Pts.Add(tag);
                                if (c.Mode == (int)CloudCallout.Triangle)
                                {
                                    int n = 1;
                                    foreach (Shape x in Shapes) if (x.Kind == ShapeKind.Cloud && x.Mode == (int)CloudCallout.Triangle) n++;
                                    c.Text = n.ToString(CultureInfo.InvariantCulture);
                                }
                                else
                                {
                                    Invalidate();
                                    BeginTextEdit(c, true);
                                    return;
                                }
                            }
                            AddShape(c);
                            break;
                        }
                    case Tool.Markup:
                        {
                            RectangleF r = Geo.Rect(c.Pts[0], c.Pts[1]);
                            if (r.Width * Zoom < 4) break;
                            if (r.Height * Zoom < 4) r = new RectangleF(r.X, r.Y - 8f / Zoom, r.Width, 16f / Zoom);   // a flat drag: look around the line
                            RectangleF snapped = SnapToText(r);
                            c.Pts[0] = snapped.Location;
                            c.Pts[1] = new PointF(snapped.Right, snapped.Bottom);
                            AddShape(c);
                            break;
                        }
                    case Tool.Calibrate:
                        {
                            float L = c.Pts.Count >= 2 ? Geo.Dist(c.Pts[0], c.Pts[1]) : 0;
                            if (L >= 2 && AskCalibration != null)
                            {
                                DocState b = Snapshot();
                                if (AskCalibration(L)) { PushUndo(b); FireDoc(); CurrentTool = Tool.Select; }
                            }
                            break;
                        }
                    case Tool.Freehand:
                    case Tool.Marker:
                        if (tool == Tool.Freehand && c.Pts.Count >= 2)
                        {
                            // 1.4.2: the end snaps onto a nearby point or line (or closes onto the start)
                            creating = c;       // Snap needs the stroke to find its own start
                            PointF end = Snap(c.Pts[c.Pts.Count - 1]);
                            creating = null;
                            if (snapPt.HasValue) c.Pts.Add(end);
                            snapPt = null;
                        }
                        if (c.Pts.Count >= 2) AddShape(c);
                        break;
                    case Tool.Bubble:
                        {
                            RectangleF r = Geo.Rect(c.Pts[0], c.Pts[1]);
                            if (r.Width < 12 / Zoom || r.Height < 12 / Zoom)
                                r = new RectangleF(c.Pts[0].X, c.Pts[0].Y, 170, 70);   // a click makes a default-size bubble
                            // outside the picture is allowed (with the lock on, what lies outside is hidden)
                            PointF tail = new PointF(r.X + r.Width * 0.22f, r.Bottom + Math.Max(28f, r.Height * 0.55f));
                            c.Pts[0] = r.Location;
                            c.Pts[1] = new PointF(r.Right, r.Bottom);
                            c.Pts.Add(tail);
                            Invalidate();
                            BeginTextEdit(c, true);
                            return;
                        }
                    default:
                        creating = c;      // Typed is only known while the line is still being drawn
                        if (PlacingDim || (TwoPointTool && TypedRefused())) break;
                        creating = null;
                        if (c.Pts.Count >= 2 && Geo.Dist(c.Pts[0], c.Pts[1]) >= 3f / Zoom) FinishTwoPoint(c);
                        else if (tool == Tool.Dimension && dimOf != null) { AddShape(dimOf, true); dimOf = null; dimPicked = true; }     // 1.6: a click on a line or circle
                        else if (TwoPointTool) creating = c;      // 1.4.4: a click, not a drag: the next click ends the line
                        else if (tool == Tool.Rect || tool == Tool.Ellipse) { creating = clickBox = c; boxStart = c.Pts[0]; }   // 1.5.0: the same for a rectangle or oval
                        break;
                }
                Invalidate();
                return;
            }
            if (dragH.HasValue || dragBody)
            {
                if (changedDuringDrag && Sel.Count > 0) KeepInside(new List<Shape>(Sel));   // lock: e.g. a shape turned over the edge
                Shape single = pendingSingle;
                PointF? alt = altAt;
                altAt = null;
                if (EndDrag()) FireDoc();
                else
                {
                    if (single != null) { Selected = single; FireSel(); }
                    if (alt.HasValue) PickBelow(alt.Value);
                }
                snapPt = null;
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) != 0)
            {
                ZoomAt(Zoom * (e.Delta > 0 ? 1.25f : 0.8f), e.Location);
                return;
            }
            float step = e.Delta / 120f * 60f * Dpi;
            if ((ModifierKeys & Keys.Shift) != 0) Pan = new PointF(Pan.X + step, Pan.Y);
            else Pan = new PointF(Pan.X, Pan.Y + step);
            ViewMoved();
        }

        // when a bar above or beside the canvas grows or shrinks (the style bar changes with the selection), the canvas
        // moves inside the window: move the view the other way so the picture stays put on the screen
        Point placedAt = new Point(int.MinValue, 0);
        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (placedAt.X != int.MinValue && Image != null && (Left != placedAt.X || Top != placedAt.Y))
            {
                Pan = new PointF(Pan.X - (Left - placedAt.X), Pan.Y - (Top - placedAt.Y));
                ViewMoved();
            }
            placedAt = Location;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            // lock on: a bigger or smaller window still shows only the picture (centred when it fits)
            if (LockInside && Image != null && Width > 10 && Height > 10) ViewMoved();
        }

        /// <summary>Moves the view by screen pixels (the limits still apply).</summary>
        public void PanBy(float dx, float dy)
        {
            Pan = new PointF(Pan.X + dx, Pan.Y + dy);
            ViewMoved();
        }

        /// <summary>Side scrolling (tilt wheel, MX thumb wheel, touchpad): WM_MOUSEHWHEEL pans left / right.</summary>
        public void ScrollSideways(int delta)
        {
            Pan = new PointF(Pan.X - delta / 120f * 60f * Dpi, Pan.Y);
            ViewMoved();
        }

        /// <summary>Side scrolling is sent to the focused control (maybe a toolbar box); send it to the canvas under the pointer instead.</summary>
        sealed class SideWheelFilter : IMessageFilter
        {
            [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != 0x020E) return false;
                Canvas cv = Control.FromHandle(WindowFromPoint(Cursor.Position)) as Canvas;
                if (cv == null) return false;
                cv.ScrollSideways((short)((m.WParam.ToInt64() >> 16) & 0xFFFF));
                return true;
            }
        }
        static bool sideWheelHooked;
        static void HookSideWheel()
        {
            if (sideWheelHooked) return;
            sideWheelHooked = true;
            Application.AddMessageFilter(new SideWheelFilter());
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_MOUSEHWHEEL = 0x020E;
            if (m.Msg == WM_MOUSEHWHEEL)
            {
                ScrollSideways((short)((m.WParam.ToInt64() >> 16) & 0xFFFF));
                m.Result = (IntPtr)1;     // tell the mouse driver it was handled, or some stop sending it
                return;
            }
            base.WndProc(ref m);
        }

        /// <summary>If another window takes the mouse in the middle of a drag, cancel it cleanly
        /// (otherwise a guide or selection box could be left hanging and dropped on the next click).</summary>
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture) return;
            bool changed = false;
            if (guideAxis != 0) { guideAxis = 0; guideIdx = -1; changed = true; }
            if (marquee) { marquee = false; changed = true; }
            // the button is let go elsewhere: a drag, a pen stroke or panning ends here, as if let go now
            if (panning || dragH.HasValue || dragBody || cropDrag >= 0 || (creating != null && (tool == Tool.Freehand || tool == Tool.Marker))) { MouseUpCore(); FireState(); }
            if (changed) { FireState(); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            snapPt = null;
            RestOn(null);
            PickHint = null;
            mouseScr = new Point(-1000, -1000);
            Invalidate();
        }

        // ---------- keyboard ----------
        protected override bool IsInputKey(Keys k)
        {
            Keys code = k & Keys.KeyCode;
            if (code == Keys.Left || code == Keys.Right || code == Keys.Up || code == Keys.Down || code == Keys.Space || code == Keys.Enter || code == Keys.Escape || code == Keys.Home) return true;
            return base.IsInputKey(k);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Space) spaceTap = false;
            if (e.KeyCode == Keys.Menu && tool != Tool.Select) { snapPt = null; held.Clear(); InvalidateLight(); }      // Alt: the magnifier and the snap mark go at once
            if (e.KeyCode == Keys.Space) { if (!spaceDown) { spaceDown = true; spaceTap = e.Modifiers == Keys.None && !Capture; spaceAt = Environment.TickCount; Cursor = Cursors.Hand; } e.Handled = true; return; }
            if (e.Control || e.Alt) return;
            if (TypingKey(e.KeyCode)) { e.Handled = true; return; }
            int step = e.Shift ? 10 : 1;
            if (tool == Tool.Crop)
            {
                if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Escape) { CurrentTool = Tool.Select; e.Handled = true; return; }
                if (e.KeyCode == Keys.Delete) { RemoveCrop(); e.Handled = true; return; }
            }
            switch (e.KeyCode)
            {
                case Keys.Escape:
                    ClearMarked();
                    if (m2p > 0) { EndM2P(); break; }
                    if (IsBaseTool(tool)) { CurrentTool = Tool.Select; break; }
                    if (perspPts != null) { perspPts = null; Invalidate(); if (Message != null) Message("Perspective correction cancelled"); }
                    else if (zoomBox) EndZoomBox();
                    else if (matchSource != null) EndMatch();
                    else if (alignShape != null) EndAlign();
                    else if (creating != null) creating = null;
                    else
                    {
                        // one Esc: drop the selection and go back to the Select tool together
                        if (Sel.Count > 0) { Sel.Clear(); FireSel(); }
                        if (tool != Tool.Select) CurrentTool = Tool.Select;
                    }
                    Invalidate(); break;
                case Keys.Enter: if (creating == null && Sel.Count > 0) ZoomToSelection(); else FinishPoly(); break;
                case Keys.Back:
                    if (creating != null && creating.IsPoly && creating.Pts.Count > 2) { creating.Pts.RemoveAt(creating.Pts.Count - 2); Invalidate(); }
                    break;
                case Keys.Delete: DeleteSelected(); break;
                case Keys.Home:
                case Keys.D0:
                case Keys.NumPad0: Fit(); break;
                case Keys.Left: Nudge(-step, 0); break;
                case Keys.Right: Nudge(step, 0); break;
                case Keys.Up: Nudge(0, -step); break;
                case Keys.Down: Nudge(0, step); break;
                case Keys.V: CurrentTool = Tool.Select; break;
                case Keys.R: CurrentTool = e.Shift ? Tool.Radius : Tool.Rect; break;      // Shift+R = radius / diameter
                case Keys.E: CurrentTool = Tool.Ellipse; break;
                case Keys.L: CurrentTool = e.Shift ? Tool.Arc : Tool.Line; break;         // Shift+L = arc
                case Keys.A: CurrentTool = e.Shift ? Tool.Leader : Tool.Arrow; break;      // Shift+A = leader
                case Keys.F: CurrentTool = e.Shift ? Tool.Fill : Tool.Freehand; break;     // 1.4.2: Shift+F = fill
                case Keys.T: CurrentTool = e.Shift ? Tool.Ocr : Tool.Text; break;
                case Keys.W: Styles[Tool.Perimeter].Mode = 1; CurrentTool = Tool.Perimeter; break;   // open path length
                case Keys.I: CurrentTool = Tool.Coord; break;
                case Keys.Q: if (!Outlining(Tool.Area)) Styles[Tool.Area].Mode = 2; CurrentTool = Tool.Area; break;   // closed perimeter = area tool showing the perimeter only
                case Keys.X: CurrentTool = Tool.Cutout; break;
                case Keys.U: CurrentTool = Tool.Cloud; break;
                case Keys.Z: if (e.Shift) CurrentTool = Tool.Stamp; else StartZoomBox(); break;   // 1.4.2: Z = zoom to area, Shift+Z = stamp
                case Keys.O: CurrentTool = Tool.Note; break;
                case Keys.P: CurrentTool = e.Shift ? Tool.PolyDraw : Tool.Polygon; break;   // Shift+P = polyline
                case Keys.D: CurrentTool = e.Shift ? Tool.Dist : Tool.Dimension; break;      // Shift+D = quick distance
                case Keys.M:
                    if (e.Shift) { CurrentTool = Tool.Symbol; break; }      // 1.4.2: Shift+M = symbol marker
                    if (Styles[Tool.Area].Mode == 2 && !Outlining(Tool.Area)) Styles[Tool.Area].Mode = 0; CurrentTool = Tool.Area; break;
                case Keys.G: CurrentTool = Tool.Angle; break;
                case Keys.K: CurrentTool = Tool.Calibrate; break;
                case Keys.N: CurrentTool = e.Shift ? Tool.Letter : Tool.Counter; break;
                case Keys.B:
                    if (Outlining(Tool.Highlight)) break;
                    // pixelate = a Focus mode: pick the tool (rectangle), then switch it to pixelate
                    CurrentTool = Tool.Highlight;
                    Styles[Tool.Highlight].Mode = (int)HighlightMode.Pixelate;
                    if (ToolChanged != null) ToolChanged(this, EventArgs.Empty);
                    break;
                case Keys.C: CurrentTool = Tool.Crop; break;
                case Keys.H:
                    // H = Focus, always back to a rectangular highlight box; Shift+H = highlighter pen
                    if (e.Shift) { CurrentTool = Tool.Marker; break; }
                    if (Outlining(Tool.Highlight)) break;
                    if (CurrentTool == Tool.Highlight) { ResetFocusStyle(); if (ToolChanged != null) ToolChanged(this, EventArgs.Empty); }
                    else CurrentTool = Tool.Highlight;
                    break;
                case Keys.S: CurrentTool = Tool.Bubble; break;
                default: return;
            }
            e.Handled = true;
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            // handled: letting go of Alt must not take the keyboard to the window menu in the middle of a drawing
            if (e.KeyCode == Keys.Menu && tool != Tool.Select) { e.Handled = true; InvalidateLight(); }
            if (e.KeyCode == Keys.Space)
            {
                spaceDown = false;
                Cursor = tool == Tool.Select ? Cursors.Default : Cursors.Cross;
                // held longer: it was for panning
                if (spaceTap && Environment.TickCount - spaceAt < 400) SpaceTapped();
                spaceTap = false;
            }
        }

        internal void Nudge(int dx, int dy)
        {
            if (Sel.Count == 0 || Sel.TrueForAll(x => x.Locked)) return;
            DocState was = Snapshot();
            MoveShapes(Sel, dx, dy);
            KeepInside(new List<Shape>(Sel));
            if (!Moved(was)) return;
            PushUndo(was);
            FireDoc(); Invalidate();
        }

        // ---------- painting ----------
        static TextureBrush Checker
        {
            get
            {
                if (checker == null)
                {
                    using (Bitmap b = new Bitmap(16, 16))      // the brush keeps its own copy of the pattern
                    {
                        using (Graphics g = Graphics.FromImage(b))
                        {
                            g.Clear(Color.White);
                            using (SolidBrush br = new SolidBrush(Color.FromArgb(225, 225, 225)))
                            {
                                g.FillRectangle(br, 0, 0, 8, 8);
                                g.FillRectangle(br, 8, 8, 8, 8);
                            }
                        }
                        checker = new TextureBrush(b);
                    }
                }
                return checker;
            }
        }

        // does the picture have see-through pixels? (only then is the checkerboard drawn under it; asked once per picture)
        object alphaImg; bool alphaSeen;
        bool PictureHasAlpha()
        {
            if (alphaImg == Image) return alphaSeen;
            alphaImg = Image;
            alphaSeen = false;
            if (!System.Drawing.Image.IsAlphaPixelFormat(Image.PixelFormat)) return false;
            if (Image.PixelFormat != PixelFormat.Format32bppArgb && Image.PixelFormat != PixelFormat.Format32bppPArgb) return alphaSeen = true;
            BitmapData d = Image.LockBits(new Rectangle(0, 0, Image.Width, Image.Height), ImageLockMode.ReadOnly, Image.PixelFormat);
            try
            {
                int[] row = new int[Image.Width];
                for (int y = 0; y < Image.Height && !alphaSeen; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), row, 0, row.Length);
                    for (int x = 0; x < row.Length; x++) if ((uint)row[x] < 0xFF000000u) { alphaSeen = true; break; }
                }
            }
            finally { Image.UnlockBits(d); }
            return alphaSeen;
        }

        bool paintErrorLogged;

        protected override void OnPaint(PaintEventArgs e)
        {
            // a drawing error must never turn into an endless row of error boxes (each box repaints the canvas):
            // log it once, show a short note on the canvas, and keep the editor usable so the work can be saved
            try { PaintCore(e); }
            catch (Exception ex)
            {
                if (!paintErrorLogged) { paintErrorLogged = true; ErrorLog.Write("paint", ex); }
                layerDirty = true;
                try
                {
                    e.Graphics.ResetTransform(); e.Graphics.ResetClip();
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(200, 40, 40)))
                        e.Graphics.DrawString("Could not draw everything: " + ex.Message + "  (Ctrl+Z undoes the last change)", Font, b, 8, 8);
                }
                catch { }
                return;
            }
            if (zoomBox && zbStart.HasValue)
                using (Pen p = new Pen(Color.FromArgb(0, 120, 215), 1.5f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(30, 0, 120, 215)))
                {
                    p.DashStyle = DashStyle.Dash;
                    Rectangle r = ZoomBoxRect();
                    e.Graphics.FillRectangle(b, r);
                    e.Graphics.DrawRectangle(p, r);
                }
            if (FindMark.HasValue)
            {
                // 1.4.2 Find: the match in the picture (editor only, never saved)
                RectangleF fr = FindMark.Value;
                PointF a = ToScr(fr.Location), c = ToScr(new PointF(fr.Right, fr.Bottom));
                RectangleF sr = RectangleF.FromLTRB(a.X - 3, a.Y - 3, c.X + 3, c.Y + 3);
                using (Pen p = new Pen(Renderer.GuideMagenta, 2f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(40, Renderer.GuideMagenta)))
                {
                    e.Graphics.ResetTransform();
                    e.Graphics.FillRectangle(b, sr);
                    e.Graphics.DrawRectangle(p, sr.X, sr.Y, sr.Width, sr.Height);
                }
            }
        }

        /// <summary>1.4.2 Find: a box round the current match (picture coordinates), shown until the next search.</summary>
        public RectangleF? FindMark;

        // ---------- zoom to area (Shift+Z or the button next to Fit): drag a box, the view zooms to it ----------
        bool zoomBox;
        Point? zbStart;
        Point zbEnd;
        public bool ZoomBoxActive { get { return zoomBox; } }
        public void StartZoomBox()
        {
            if (Image == null) return;
            zoomBox = true; zbStart = null;
            Cursor = Cursors.Cross;
            Invalidate();
            FireState();
        }
        void EndZoomBox()
        {
            zoomBox = false; zbStart = null;
            Cursor = Cursors.Default;
            Invalidate();
            FireState();
        }
        Rectangle ZoomBoxRect()
        {
            Point a = zbStart.Value;
            return Rectangle.FromLTRB(Math.Min(a.X, zbEnd.X), Math.Min(a.Y, zbEnd.Y), Math.Max(a.X, zbEnd.X), Math.Max(a.Y, zbEnd.Y));
        }
        /// <summary>1.4.2: zoom to z with picture point ip in the middle of the window.</summary>
        public void ZoomCenterOn(PointF ip, float z)
        {
            if (Image == null) return;
            float rs = RulerSize, aw = Width - rs, ah = Height - rs;
            Zoom = Math.Max(0.05f, Math.Min(32f, z));
            Pan = new PointF(rs + aw / 2f - ip.X * Zoom, rs + ah / 2f - ip.Y * Zoom);
            ViewMoved();
        }

        /// <summary>Enter: zoom to the selected shapes, with some room round them (Home shows the whole picture again).</summary>
        public void ZoomToSelection()
        {
            if (Image == null || Sel.Count == 0) return;
            RectangleF u = RectangleF.Empty;
            bool any = false;
            foreach (Shape s in Sel)
            {
                RectangleF b = ShapeOps.Bounds(s);
                if (b.Width <= 0 && b.Height <= 0) continue;
                u = any ? RectangleF.Union(u, b) : b; any = true;
            }
            if (!any) return;
            float m = Math.Max(40f, Math.Max(u.Width, u.Height) * 0.25f);
            u.Inflate(m, m);
            ZoomToRect(u);
        }

        /// <summary>Zoom so that this part of the picture (image pixels) fills the window.</summary>
        public void ZoomToRect(RectangleF ir)
        {
            if (Image == null || ir.Width < 1 || ir.Height < 1) return;
            float rs = RulerSize, aw = Width - rs, ah = Height - rs;
            Zoom = Math.Max(0.05f, Math.Min(32f, Math.Min((aw - 24f) / ir.Width, (ah - 24f) / ir.Height)));
            Pan = new PointF(rs + aw / 2f - (ir.X + ir.Width / 2f) * Zoom, rs + ah / 2f - (ir.Y + ir.Height / 2f) * Zoom);
            ViewMoved();
        }
        /// <summary>Mouse handling while zoom-to-area is on (what: 0 down, 1 move, 2 up); true = the event was used.</summary>
        bool ZoomBoxMouse(MouseEventArgs e, int what)
        {
            if (!zoomBox) return false;
            if (what == 0)
            {
                if (e.Button == MouseButtons.Right) { EndZoomBox(); return true; }
                if (e.Button == MouseButtons.Left) { zbStart = e.Location; zbEnd = e.Location; }
                return e.Button == MouseButtons.Left;
            }
            if (what == 1) { if (zbStart.HasValue) { zbEnd = e.Location; InvalidateLight(); return true; } return false; }
            if (e.Button != MouseButtons.Left || !zbStart.HasValue) return false;
            zbEnd = e.Location;
            Rectangle r = ZoomBoxRect();
            EndZoomBox();
            if (r.Width >= 6 && r.Height >= 6)
            {
                PointF a = ToImg(new Point(r.Left, r.Top)), b = ToImg(new Point(r.Right, r.Bottom));
                ZoomToRect(RectangleF.FromLTRB(a.X, a.Y, b.X, b.Y));
            }
            else ZoomAt(Zoom * 2f, r.Location);     // a click zooms in twice around that point
            return true;
        }

        // ---------- match properties (Ctrl+Shift+M): copy the selected shape's look onto the shapes you click ----------
        Shape matchSource;
        public bool MatchActive { get { return matchSource != null; } }
        public event EventHandler MatchChanged;
        public void StartMatch()
        {
            Shape s = Selected;
            if (s == null || Sel.Count != 1) return;
            EndTextEdit(true);
            perspPts = null; EndAlign();       // one kind of clicking at a time
            matchSource = s.Clone();
            Cursor = Cursors.Hand;
            if (MatchChanged != null) MatchChanged(this, EventArgs.Empty);
        }
        public void EndMatch()
        {
            if (matchSource == null) return;
            matchSource = null;
            Cursor = Cursors.Default;
            Invalidate();
            if (MatchChanged != null) MatchChanged(this, EventArgs.Empty);
        }

        /// <summary>Copy colours, opacity, line width / style, text size and style, line ends and shadow – never the text, points or labels.</summary>
        public static void MatchProps(Shape src, Shape t)
        {
            RectangleF was = t.IsLeader && t.Pts.Count > 2 ? ShapeOps.LocalRect(t) : RectangleF.Empty;
            t.Stroke = src.Stroke; t.StrokeOpacity = src.StrokeOpacity;
            t.Fill = src.Fill; t.FillOpacity = src.FillOpacity;
            if (src.Kind == ShapeKind.Text && t.Kind == ShapeKind.Text)
            {
                // a leader's width is also its line's, so its frame is a choice of its own
                t.Frame = src.Leader ? src.Frame : src.Width > 0;
                if (!t.Leader) t.Width = t.Frame ? src.Width : 0f; else if (src.Width > 0) t.Width = src.Width;
            }
            else t.Width = src.Width;
            if (t.HasOutlineStyle && (src.Dash != (int)LineStyle.Cloud || t.CanBeCloud)) t.Dash = src.Dash;
            t.FontSize = src.FontSize;
            t.Bold = src.Bold; t.Italic = src.Italic; t.Underline = src.Underline; t.Strikeout = src.Strikeout; t.FontName = src.FontName;
            if (t.HasHeads && src.HasHeads) { t.HeadStart = src.HeadStart; t.HeadEnd = src.HeadEnd; }
            if (t.CanShadow) t.Shadow = src.Shadow;
            if (src.Kind == t.Kind) t.Strength = src.Strength;
            ShapeOps.HoldLeader(t, was);      // bigger letters grow away from the arrow
            t.ClearCache();
        }

        /// <summary>Markers: every marker of the same series (numbers or letters) takes the look of 'src' – size,
        /// colours, line, text style and shadow – and so do the next ones placed (the tool's default).</summary>
        public void MatchMarkerSeries(Shape src)
        {
            if (src == null || !src.IsCountingMarker) return;      // a symbol marker has no series: only itself changes
            foreach (Shape m in Shapes)
                if (m != src && !m.Locked && m.Kind == ShapeKind.Counter && m.Mode == src.Mode) MatchProps(src, m);
            Shape tmpl;
            if (Styles.TryGetValue(src.IsLetterMarker ? Tool.Letter : Tool.Counter, out tmpl) && tmpl != src) MatchProps(src, tmpl);
            layerDirty = true;
        }

        /// <summary>Mouse handling while the brush is on; true = the event was used.</summary>
        bool MatchMouse(MouseEventArgs e)
        {
            if (matchSource == null) return false;
            if (e.Button == MouseButtons.Right) { EndMatch(); return true; }
            if (e.Button != MouseButtons.Left) return true;
            Shape t = HitShape(ToImg(e.Location));
            if (t == null) return true;
            List<Shape> hit = t.Kind == ShapeKind.Counter ? Shapes.FindAll(x => x.Kind == ShapeKind.Counter) : new List<Shape> { t };
            Func<string> looks = () => ProjectFile.ShapesToXml(hit.ConvertAll(x => { Shape c = x.Clone(); c.Img = null; return c; }));      // without the picture itself: turning it into text is slow
            string look = looks();
            DocState was = Snapshot();
            MatchProps(matchSource, t);
            if (t.Kind == ShapeKind.Counter) MatchMarkerSeries(t);
            if (looks() == look) return true;      // the same look already: no empty undo step
            PushUndo(was);
            if (t.Kind == ShapeKind.Text) KeepInside(hit);      // the letters may be bigger now
            FireDoc(); Invalidate();
            return true;
        }

        // ---------- cached layer: background, picture and finished shapes ----------
        Bitmap layer;
        bool layerDirty = true, lightInvalidate;
        object layerImg; float layerZoom; PointF layerPan; RectangleF layerVr; bool layerClip; Shape layerSkip;

        /// <summary>Repaint for a pointer move only: the picture and the finished shapes have not changed.</summary>
        void InvalidateLight()
        {
            lightInvalidate = true;
            try { Invalidate(); } finally { lightInvalidate = false; }
        }

        protected override void OnInvalidated(InvalidateEventArgs e)
        {
            if (!lightInvalidate) layerDirty = true;     // something may have changed: redraw the layer next time
            base.OnInvalidated(e);
        }

        // ---------- the picture scaled down to the current zoom, kept so panning only copies it ----------
        // (the picture is never changed in place – edits give a new bitmap – so the bitmap itself is the key)
        Bitmap pic;
        object picImg; float picZoom;
        float zoomSeen; PointF panSeen; int viewSeenAt;
        bool quickPic, quickUsed;
        Timer picTimer;
        const long PicCacheMax = 16000000L;       // pixels (64 MB); bigger views are drawn straight

        /// <summary>Picture and checkerboard, in picture coordinates (g is already scaled by Zoom).
        /// While the view keeps moving (wheel zoom, panning) a quicker filter is used; the sharp picture follows once it rests.</summary>
        void DrawPicture(Graphics g)
        {
            int w = Image.Width, h = Image.Height;
            int now = Environment.TickCount;
            bool changed = Zoom != zoomSeen || Pan != panSeen;
            if (changed)
            {
                if (unchecked(now - viewSeenAt) < 300)       // the second change in a row: the view is moving
                {
                    quickPic = true;
                    if (picTimer == null)
                    {
                        picTimer = new Timer { Interval = 200 };
                        picTimer.Tick += (s, e) => { picTimer.Stop(); quickPic = false; if (quickUsed) { quickUsed = false; Invalidate(); } };
                    }
                    picTimer.Stop(); picTimer.Start();
                }
                zoomSeen = Zoom; panSeen = Pan; viewSeenAt = now;
            }
            if (Zoom < 1f)
            {
                int cw = Math.Max(1, (int)Math.Ceiling(w * Zoom)), ch = Math.Max(1, (int)Math.Ceiling(h * Zoom));
                bool fresh = pic != null && picImg == Image && picZoom == Zoom;
                if (!fresh && (long)cw * ch <= PicCacheMax)
                {
                    // zooming with the wheel: a quick picture now, the sharp one once the wheel rests
                    if (quickPic)
                    {
                        if (PictureHasAlpha()) g.FillRectangle(Checker, 0, 0, w, h);
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(Image, new RectangleF(0, 0, w, h), new RectangleF(0, 0, w, h), GraphicsUnit.Pixel);
                        quickUsed = true;
                        return;
                    }
                    if (pic == null || pic.Width != cw || pic.Height != ch)
                    {
                        if (pic != null) pic.Dispose();
                        pic = new Bitmap(cw, ch, PixelFormat.Format32bppPArgb);
                    }
                    using (Graphics pg = Graphics.FromImage(pic))
                    {
                        pg.Clear(Color.Transparent);
                        pg.ScaleTransform(Zoom, Zoom);
                        if (PictureHasAlpha()) pg.FillRectangle(Checker, 0, 0, w, h);
                        pg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        pg.PixelOffsetMode = PixelOffsetMode.Half;
                        pg.DrawImage(Image, new RectangleF(0, 0, w, h), new RectangleF(0, 0, w, h), GraphicsUnit.Pixel);
                    }
                    picImg = Image; picZoom = Zoom;
                    fresh = true;
                }
                if (fresh)
                {
                    // one picture pixel per screen pixel: a plain copy
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(pic, new RectangleF(0, 0, cw / Zoom, ch / Zoom), new RectangleF(0, 0, cw, ch), GraphicsUnit.Pixel);
                    return;
                }
            }
            else if (pic != null && picImg != Image) { pic.Dispose(); pic = null; picImg = null; }    // a new picture: let the old copy go

            // zoomed in (or a huge view): only the part of the picture in the window
            RectangleF src = new RectangleF(0, 0, w, h);
            if (Zoom >= 1f)
            {
                PointF a = ToImg(new Point(0, 0)), b = ToImg(new Point(Width, Height));
                RectangleF vis = RectangleF.FromLTRB((float)Math.Floor(a.X) - 2, (float)Math.Floor(a.Y) - 2, (float)Math.Ceiling(b.X) + 2, (float)Math.Ceiling(b.Y) + 2);
                src.Intersect(vis);
                if (src.Width <= 0 || src.Height <= 0) return;
            }
            if (PictureHasAlpha()) g.FillRectangle(Checker, src);
            InterpolationMode im;
            if (Zoom >= 1.99f || Math.Abs(Zoom - 1f) < 0.001f) im = InterpolationMode.NearestNeighbor;     // 1:1 is a plain copy
            else if (quickPic) { im = InterpolationMode.NearestNeighbor; quickUsed = true; }
            else im = Zoom < 1f ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
            g.InterpolationMode = im;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(Image, src, src, GraphicsUnit.Pixel);
        }

        void PaintStatic(Graphics g, RectangleF vr, bool clip, Shape skip)
        {
            g.Clear(BackColor);
            GraphicsState st = g.Save();
            g.TranslateTransform(Pan.X, Pan.Y);
            g.ScaleTransform(Zoom, Zoom);
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
                g.FillRectangle(sh, vr.X + 4f / Zoom, vr.Y + 4f / Zoom, vr.Width, vr.Height);
            if (clip) g.SetClip(vr);
            DrawPicture(g);
            g.PixelOffsetMode = PixelOffsetMode.Default;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            Renderer.DrawAll(g, Shapes, Image, Scale, skip);
            g.Restore(st);
        }

        void PaintCore(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            if (Image == null) return;

            RectangleF vr = ViewRect;
            // lock on: whatever lies outside the picture is hidden until the lock is off
            bool clip = (CropRect.HasValue && tool != Tool.Crop) || LockInside;
            Shape skip = (editShape != null && editShape.Kind == ShapeKind.Text) ? editShape : null;
            // the picture and the finished shapes come from a cached layer while only the pointer moves
            // (drawing a shape, the magnifier, snapping); any other change redraws the layer
            if (layer == null || layerDirty || layer.Width != Width || layer.Height != Height || layerImg != Image || layerZoom != Zoom ||
                layerPan != Pan || layerVr != vr || layerClip != clip || layerSkip != skip)
            {
                if (layer == null || layer.Width != Width || layer.Height != Height)
                {
                    if (layer != null) layer.Dispose();
                    layer = new Bitmap(Math.Max(1, Width), Math.Max(1, Height), PixelFormat.Format32bppPArgb);
                }
                using (Graphics lg = Graphics.FromImage(layer)) PaintStatic(lg, vr, clip, skip);
                layerDirty = false; layerImg = Image; layerZoom = Zoom; layerPan = Pan; layerVr = vr; layerClip = clip; layerSkip = skip;
            }
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImageUnscaled(layer, 0, 0);
            g.CompositingMode = CompositingMode.SourceOver;
            GraphicsState st = g.Save();
            g.TranslateTransform(Pan.X, Pan.Y);
            g.ScaleTransform(Zoom, Zoom);
            if (clip) g.SetClip(vr);
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            if (editShape != null && editIsNew && (editShape.Kind == ShapeKind.Bubble || editShape.Kind == ShapeKind.Stamp || editShape.Kind == ShapeKind.Cloud))
            {
                if (editShape.Shadow) Renderer.DrawShadow(g, editShape, Image, Scale, null);
                Renderer.Draw(g, editShape, Image, Scale, null);
            }
            if (editShape != null && editShape.IsLeader) Renderer.Draw(g, Renderer.LeaderLine(editShape), Image, Scale, null);
            if (creating != null && creating.IsLeader) Renderer.Draw(g, Renderer.LeaderLine(creating), Image, Scale, null);
            else if (creating != null && tool != Tool.Crop)
            {
                if (IsHelper(tool)) { if (IsBaseTool(tool)) DrawGhosts(g); }
                else if (tool == Tool.Calibrate)
                {
                    using (Pen p = new Pen(Color.Lime, 1.5f / Zoom)) { p.DashStyle = DashStyle.Dash; g.DrawLine(p, creating.Pts[0], creating.Pts[1]); }
                }
                else
                {
                    if (creating.Shadow && creating.CanShadow) Renderer.DrawShadow(g, creating, Image, Scale, null);
                    string nm = creating.Kind == ShapeKind.Area ? (creating.ShowsArea ? "A" : "P") + (CountLabels(creating.ShowsArea ? "A" : "P") + 1)
                              : creating.Kind == ShapeKind.Polyline ? "L" + (CountKind(ShapeKind.Polyline) + 1)
                              : creating.Kind == ShapeKind.Perimeter ? "P" + (CountKind(ShapeKind.Perimeter) + 1) : null;
                    if (tool == Tool.Text)
                    {
                        if (creating.Pts.Count >= 2)
                            using (Pen p = new Pen(Color.FromArgb(0, 120, 215), 1.2f / Zoom))
                            {
                                p.DashStyle = DashStyle.Dash;
                                RectangleF r = Geo.Rect(creating.Pts[0], creating.Pts[1]);
                                float h = Math.Max(r.Height, creating.FontSize * 1.3f);
                                g.DrawRectangle(p, r.X, r.Y, Math.Max(1f, r.Width), h);
                            }
                    }
                    else if (tool == Tool.Cutout || tool == Tool.Ocr)
                        using (Pen p = new Pen(tool == Tool.Ocr ? Color.FromArgb(0, 120, 215) : Color.FromArgb(220, 30, 30), 1.5f / Zoom))
                        using (SolidBrush b = new SolidBrush(tool == Tool.Ocr ? Color.FromArgb(30, 0, 120, 215) : Color.FromArgb(40, 220, 30, 30)))
                        {
                            p.DashStyle = DashStyle.Dash;
                            if (tool == Tool.Ocr && creating.Pts.Count >= 2)
                            {
                                RectangleF r = Geo.Rect(creating.Pts[0], creating.Pts[1]);
                                g.FillRectangle(b, r); g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                            }
                            else if (creating.Pts.Count >= 3) { g.FillPolygon(b, creating.Pts.ToArray()); g.DrawPolygon(p, creating.Pts.ToArray()); }
                            else if (creating.Pts.Count == 2) g.DrawLines(p, creating.Pts.ToArray());
                        }
                    else if (creating.IsFocusPoly)
                    {
                        // a focus perimeter being clicked: its effect, plus a dashed outline so every edge shows
                        Renderer.Draw(g, creating, Image, Scale, nm);
                        using (Pen p = new Pen(Color.FromArgb(0, 120, 215), 1.5f / Zoom))
                        {
                            p.DashStyle = DashStyle.Dash;
                            if (creating.Pts.Count >= 3) g.DrawPolygon(p, creating.Pts.ToArray());
                            else if (creating.Pts.Count == 2) g.DrawLines(p, creating.Pts.ToArray());
                        }
                    }
                    else Renderer.Draw(g, creating, Image, Scale, nm);
                }
            }
            g.Restore(st);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (tool == Tool.Crop) DrawCropOverlay(g);
            DrawGuides(g);

            if (creating != null && (creating.Kind == ShapeKind.Ellipse || creating.Kind == ShapeKind.Rect) && creating.Pts.Count >= 2 && tool != Tool.Crop)
                DrawCenterMark(g, ToScr(Geo.Center(Geo.Rect(creating.Pts[0], creating.Pts[1]))));
            if (Sel.Count > 0 && editBox == null)
            {
                // lock on: the selection frame and handles stop at the picture too (a handle on the edge still shows)
                GraphicsState ss = g.Save();
                if (LockInside)
                {
                    PointF a = ToScr(new PointF(vr.X, vr.Y)), b = ToScr(new PointF(vr.Right, vr.Bottom));
                    float m = 7f * Dpi;
                    g.SetClip(RectangleF.FromLTRB(a.X - m, a.Y - m, b.X + m, b.Y + m));
                }
                DrawSelection(g);
                g.Restore(ss);
                DrawLockIcon(g);
            }
            if (Sel.Count == 1 && Selected.Kind == ShapeKind.Note && editBox == null) DrawNotePopup(g, Selected);
            if (lit != null) DrawLit(g);
            if (marquee)
                DrawBoxSelect(g);
            if (perspPts != null) DrawPerspective(g);
            if (alignShape != null) DrawAlign(g);
            DrawHelpers(g);
            DrawInLine(g);
            if (snapPt.HasValue) DrawSnapMark(g);
            if (m2p > 0) ReadoutBox(g, Lang.T(m2p == 1 ? "M2P: click first point (Esc cancels)" : "M2P: click second point"));
            else if (creating != null) DrawReadout(g);
            else if (DynInput && (ModifierKeys & Keys.Alt) == 0 && dragH.HasValue && dragH.Value.Kind == HKind.Rotate && Selected != null) DrawRotateReadout(g);
            else if (cropDrag >= 0 && CropRect.HasValue) ReadoutBox(g, CropRect.Value.Width + " × " + CropRect.Value.Height + " px");
            else if (PickHint != null && Sel.Count == 1 && Selected == picked) ReadoutBox(g, PickHint);
            else if (guideAxis != 0) ReadoutBox(g, guideOverRuler ? "Release on the ruler to delete" : (guideAxis == 1 ? "Y = " : "X = ") + LenOrPx(guideVal));
            DrawLoupe(g);
            DrawRulers(g);
        }

        /// <summary>Tools that place exact points (measuring and drawing): they get the magnifier at the pointer, if the button is on.</summary>
        static bool LoupeTool(Tool t)
        {
            return IsHelper(t) || t == Tool.Calibrate || t == Tool.Dimension || t == Tool.Area || t == Tool.Polyline || t == Tool.Perimeter ||
                   t == Tool.Coord || t == Tool.Angle || t == Tool.Cutout || t == Tool.Radius ||
                   t == Tool.Polygon || t == Tool.Rect || t == Tool.Ellipse || t == Tool.Line || t == Tool.Arrow || t == Tool.Leader || t == Tool.Freehand || t == Tool.PolyDraw || t == Tool.Cloud || t == Tool.Arc;
        }

        /// <summary>Magnifier for the measuring tools: the picture around the pointer (or the point it snaps to) at 4× the
        /// current zoom, with a cross-hair on the exact spot and the segment being drawn.</summary>
        void DrawLoupe(Graphics g)
        {
            RectangleF? at = LoupeRect();
            if (!at.HasValue) return;
            RectangleF dst = at.Value;
            int size = (int)dst.Width;
            const float mag = 4f;
            float srcW = size / (Zoom * mag);                    // picture pixels shown across the loupe
            PointF? snap = perspPts != null ? null : snapPt;     // the corners of Correct perspective do not snap
            PointF c = snap.HasValue ? snap.Value : perspPts != null ? Keep(mouseImg) : mouseImg;
            RectangleF src = new RectangleF(c.X - srcW / 2f, c.Y - srcW / 2f, srcW, srcW);
            Func<PointF, PointF> map = q => new PointF(dst.X + (q.X - src.X) / srcW * size, dst.Y + (q.Y - src.Y) / srcW * size);

            GraphicsState st = g.Save();
            g.SetClip(dst);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(60, 60, 60))) g.FillRectangle(bg, dst);
            // only the part that lies on the picture (no smeared edge pixels)
            RectangleF onImg = RectangleF.Intersect(src, new RectangleF(0, 0, Image.Width, Image.Height));
            if (onImg.Width > 0 && onImg.Height > 0)
            {
                PointF a = map(onImg.Location), b = map(new PointF(onImg.Right, onImg.Bottom));
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(Image, RectangleF.FromLTRB(a.X, a.Y, b.X, b.Y), onImg, GraphicsUnit.Pixel);
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // the segment being drawn, so you can see where it will land
            if (creating != null && creating.Pts.Count >= 2)
                using (Pen sp = new Pen(Color.FromArgb(220, 255, 0, 200), 1.5f))
                    g.DrawLine(sp, map(creating.Pts[creating.Pts.Count - 2]), map(creating.Pts[creating.Pts.Count - 1]));
            PointF m = map(c);
            using (Pen ch = new Pen(Color.FromArgb(230, 255, 40, 40), 1f))
            {
                g.DrawLine(ch, dst.X, m.Y, m.X - 5, m.Y); g.DrawLine(ch, m.X + 5, m.Y, dst.Right, m.Y);
                g.DrawLine(ch, m.X, dst.Y, m.X, m.Y - 5); g.DrawLine(ch, m.X, m.Y + 5, m.X, dst.Bottom);
            }
            if (snap.HasValue) using (Pen sq = new Pen(Color.Lime, 2f)) g.DrawRectangle(sq, m.X - 6, m.Y - 6, 12, 12);
            g.Restore(st);
            using (Pen border = new Pen(Color.White, 2f)) g.DrawRectangle(border, dst.X, dst.Y, dst.Width, dst.Height);
            using (Pen outer = new Pen(Color.FromArgb(90, 90, 90), 1f)) g.DrawRectangle(outer, dst.X - 1.5f, dst.Y - 1.5f, dst.Width + 3, dst.Height + 3);
        }

        /// <summary>Where the magnifier is drawn right now; null = not shown.</summary>
        internal RectangleF? LoupeRect()
        {
            // also while dragging a point of a dimension, area, length, angle, coordinate … to put it somewhere exact
            bool draggingPoint = dragH.HasValue && dragH.Value.Kind == HKind.Point && Selected != null && (Selected.IsMeasure || Selected.IsPoly);
            if ((ModifierKeys & Keys.Alt) != 0) return null;      // Alt = no help at all while it is held: no snapping, no magnifier
            if (!LoupeOn || (!LoupeTool(tool) && !draggingPoint && perspPts == null) || Image == null || panning || editBox != null) return null;
            float rs = RulerSize;
            if (mouseScr.X < rs || mouseScr.Y < rs || mouseScr.X >= Width || mouseScr.Y >= Height) return null;
            int size = (int)(132 * Dpi);
            float gap = 26 * Dpi;
            float x = mouseScr.X + gap, y = mouseScr.Y + gap;
            if (x + size > Width - 4) x = mouseScr.X - gap - size;
            if (y + size > Height - 4) y = mouseScr.Y - gap - size;
            x = Math.Max(rs + 2, x); y = Math.Max(rs + 2, y);
            return new RectangleF(x, y, size, size);
        }

        string LenOrPx(float v) { return Scale.Calibrated ? Scale.Len(v) : v.ToString(v == Math.Floor(v) ? "N0" : "N1") + " px"; }

        /// <summary>Guides land on whole picture pixels, or on half pixels once zoomed in to 200% or more.</summary>
        internal float GuideRound(float v)
        {
            float step = Zoom >= 2f ? 0.5f : 1f;
            return (float)(Math.Round(v / step) * step);
        }

        void DrawCropOverlay(Graphics g)
        {
            RectangleF? r = null;
            if (creating != null && creating.Pts.Count >= 2) r = Geo.Rect(creating.Pts[0], creating.Pts[1]);
            else if (CropRect.HasValue) r = CropRect.Value;
            if (!r.HasValue) return;
            PointF a = ToScr(r.Value.Location), b = ToScr(new PointF(r.Value.Right, r.Value.Bottom));
            RectangleF sr = RectangleF.FromLTRB(a.X, a.Y, b.X, b.Y);
            // dim everything outside the crop – image and any shapes drawn past its edges
            using (Region rg = new Region(new RectangleF(0, 0, Width, Height)))
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
            {
                rg.Exclude(sr);
                g.FillRegion(dim, rg);
            }
            using (Pen p = new Pen(Color.White, 1.5f)) { p.DashStyle = DashStyle.Dash; g.DrawRectangle(p, sr.X, sr.Y, sr.Width, sr.Height); }
            if (creating == null)
            {
                float hr = 4.5f * Dpi;
                foreach (PointF q0 in BoxPts(r.Value))
                {
                    PointF q = ToScr(q0);
                    g.FillRectangle(Brushes.White, q.X - hr, q.Y - hr, 2 * hr, 2 * hr);
                    using (Pen pp = new Pen(Color.FromArgb(0, 120, 215), 1.5f)) g.DrawRectangle(pp, q.X - hr, q.Y - hr, 2 * hr, 2 * hr);
                }
            }
        }

        /// <summary>Guide lines (and their marks on the rulers) are magenta, so they stand out from blue / cyan drawings.</summary>
        public static readonly Color GuideColor = Color.FromArgb(255, 0, 200);

        void DrawGuides(Graphics g)
        {
            if (!showRulers || (HGuides.Count + VGuides.Count == 0 && guideAxis == 0)) return;     // hidden with the rulers
            float rs = RulerSize;       // whole pixels below: between two of them a line is drawn pale and twice as wide
            using (Pen p = new Pen(Color.FromArgb(230, GuideColor), 1f))
            {
                for (int i = 0; i < HGuides.Count; i++)
                {
                    if (guideAxis == 1 && guideIdx == i) continue;
                    float y = (float)Math.Round(HGuides[i] * Zoom + Pan.Y);
                    g.DrawLine(p, rs, y, Width, y);
                }
                for (int i = 0; i < VGuides.Count; i++)
                {
                    if (guideAxis == 2 && guideIdx == i) continue;
                    float x = (float)Math.Round(VGuides[i] * Zoom + Pan.X);
                    g.DrawLine(p, x, rs, x, Height);
                }
            }
            if (guideAxis != 0 && !guideOverRuler)
                using (Pen p = new Pen(GuideColor, 1f))
                {
                    p.DashStyle = DashStyle.Dash;
                    if (guideAxis == 1) { float y = (float)Math.Round(guideVal * Zoom + Pan.Y); g.DrawLine(p, rs, y, Width, y); }
                    else { float x = (float)Math.Round(guideVal * Zoom + Pan.X); g.DrawLine(p, x, rs, x, Height); }
                }
        }

        static double Nice(double v)
        {
            if (v <= 0 || double.IsNaN(v) || double.IsInfinity(v)) return 1;
            double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double m = v / p;
            return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * p;
        }

        void DrawRulers(Graphics g)
        {
            if (!showRulers || Image == null) return;
            float rs = RulerSize;
            double upp = Scale.Calibrated ? Scale.Upp : 1.0;
            string unit = Scale.Calibrated ? Scale.Unit : "px";
            double uPerScr = upp / Zoom;
            double major = Nice(70.0 * Dpi * uPerScr);
            int sub = 10;
            if (major / sub / uPerScr < 6 * Dpi) sub = 5;
            if (major / sub / uPerScr < 6 * Dpi) sub = 2;
            double minor = major / sub;
            int dec = major >= 1 ? 0 : (int)Math.Ceiling(-Math.Log10(major) - 1e-9);
            Color bgc = Theme.Dark ? Theme.Elevated : Color.FromArgb(244, 244, 244), ink = Theme.Dark ? Theme.Label2 : Color.FromArgb(80, 80, 80);
            Font f = Renderer.GetFont(10f * Dpi, false);
            SmoothingMode sm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (SolidBrush bg = new SolidBrush(bgc))
            using (SolidBrush tb = new SolidBrush(ink))
            using (Pen tp = new Pen(ink, 1f))
            using (Pen edge = new Pen(Theme.Dark ? Theme.Border : Color.FromArgb(170, 170, 170), 1f))
            using (Pen red = new Pen(Color.FromArgb(230, 30, 30), 2f))
            using (Pen blue = new Pen(GuideColor, 2f))           // guide marks on the rulers
            {
                // top ruler
                g.FillRectangle(bg, rs, 0, Width - rs, rs);
                g.DrawLine(edge, rs, rs - 1, Width, rs - 1);
                GraphicsState st = g.Save();
                g.SetClip(new RectangleF(rs, 0, Width - rs, rs));
                double u0 = ToImg(new Point((int)rs, 0)).X * upp, u1 = ToImg(new Point(Width, 0)).X * upp;
                long k0 = (long)Math.Floor(u0 / minor) - 1, k1 = (long)Math.Ceiling(u1 / minor) + 1;
                if (k1 - k0 < 4000)
                    for (long k = k0; k <= k1; k++)
                    {
                        double u = k * minor;
                        float x = (float)(u / upp * Zoom + Pan.X);
                        bool mj = k % sub == 0, half = sub % 2 == 0 && k % (sub / 2) == 0;
                        float len = mj ? rs * 0.62f : (half ? rs * 0.4f : rs * 0.22f);
                        g.DrawLine(tp, x, rs - len, x, rs);
                        if (mj) g.DrawString((Math.Abs(u) < minor * 1e-3 ? 0 : u).ToString("F" + dec, CultureInfo.CurrentCulture), f, tb, x + 1, -1);
                    }
                foreach (float v in VGuides) { float x = v * Zoom + Pan.X; g.DrawLine(blue, x, 0, x, rs); }
                if (mouseScr.X >= rs) g.DrawLine(red, mouseScr.X, 0, mouseScr.X, rs);
                g.Restore(st);

                // left ruler (labels rotated)
                g.FillRectangle(bg, 0, rs, rs, Height - rs);
                g.DrawLine(edge, rs - 1, rs, rs - 1, Height);
                st = g.Save();
                g.SetClip(new RectangleF(0, rs, rs, Height - rs));
                u0 = ToImg(new Point(0, (int)rs)).Y * upp; u1 = ToImg(new Point(0, Height)).Y * upp;
                k0 = (long)Math.Floor(u0 / minor) - 1; k1 = (long)Math.Ceiling(u1 / minor) + 1;
                if (k1 - k0 < 4000)
                    for (long k = k0; k <= k1; k++)
                    {
                        double u = k * minor;
                        float y = (float)(u / upp * Zoom + Pan.Y);
                        bool mj = k % sub == 0, half = sub % 2 == 0 && k % (sub / 2) == 0;
                        float len = mj ? rs * 0.62f : (half ? rs * 0.4f : rs * 0.22f);
                        g.DrawLine(tp, rs - len, y, rs, y);
                        if (mj)
                        {
                            GraphicsState s2 = g.Save();
                            g.TranslateTransform(-1, y - 1);
                            g.RotateTransform(-90);
                            g.DrawString((Math.Abs(u) < minor * 1e-3 ? 0 : u).ToString("F" + dec, CultureInfo.CurrentCulture), f, tb, 0, 0);
                            g.Restore(s2);
                        }
                    }
                foreach (float v in HGuides) { float y = v * Zoom + Pan.Y; g.DrawLine(blue, 0, y, rs, y); }
                if (mouseScr.Y >= rs) g.DrawLine(red, 0, mouseScr.Y, rs, mouseScr.Y);
                g.Restore(st);

                // corner: unit
                g.FillRectangle(bg, 0, 0, rs, rs);
                g.DrawRectangle(edge, 0, 0, rs - 1, rs - 1);
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(unit, Renderer.GetFont(9f * Dpi, false), tb, new RectangleF(0, 0, rs, rs), sf);
                }
            }
            g.SmoothingMode = sm;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
        }

        int CountLabels(string prefix)
        {
            int n = 0;
            foreach (string v in Renderer.Labels(Shapes, Scale).Values) if (v.StartsWith(prefix, StringComparison.Ordinal)) n++;
            return n;
        }

        int CountKind(ShapeKind k)
        {
            int n = 0;
            foreach (Shape s in Shapes) if (s.Kind == k) n++;
            return n;
        }

        void DrawCenterMark(Graphics g, PointF c)
        {
            float r = 5f * Dpi;
            using (Pen p = new Pen(Color.FromArgb(0, 150, 255), 1.5f))
            {
                g.DrawEllipse(p, c.X - r, c.Y - r, 2 * r, 2 * r);
                g.DrawLine(p, c.X - r * 1.8f, c.Y, c.X + r * 1.8f, c.Y);
                g.DrawLine(p, c.X, c.Y - r * 1.8f, c.X, c.Y + r * 1.8f);
            }
        }

        void DrawSelection(Graphics g)
        {
            if (Sel.Count > 1)
            {
                using (Pen p = new Pen(Color.FromArgb(0, 150, 255), 1f))
                {
                    p.DashStyle = DashStyle.Dash;
                    foreach (Shape x in Sel)
                    {
                        RectangleF b = ShapeOps.Bounds(x);
                        PointF a = ToScr(b.Location), c = ToScr(new PointF(b.Right, b.Bottom));
                        g.DrawRectangle(p, a.X - 3, a.Y - 3, c.X - a.X + 6, c.Y - a.Y + 6);
                    }
                }
                return;
            }
            Shape s = Selected;
            using (Pen p = new Pen(Color.FromArgb(0, 150, 255), 1f))
            {
                p.DashStyle = DashStyle.Dash;
                if (s.Kind == ShapeKind.Text || s.IsBox)
                {
                    PointF[] o = ShapeOps.Outline(s);
                    for (int i = 0; i < o.Length; i++) o[i] = ToScr(o[i]);
                    g.DrawPolygon(p, o);
                }
                else if (!(s.Kind == ShapeKind.Line || s.Kind == ShapeKind.Arrow || s.Kind == ShapeKind.Angle))
                {
                    RectangleF b = ShapeOps.Bounds(s);
                    PointF a = ToScr(b.Location), c = ToScr(new PointF(b.Right, b.Bottom));
                    g.DrawRectangle(p, a.X - 3, a.Y - 3, c.X - a.X + 6, c.Y - a.Y + 6);
                }
            }
            List<Handle> hs = ShapeOps.Handles(s, RotDist);
            float r = 4.5f * Dpi;
            PointF center = ToScr(ShapeOps.Center(s));
            foreach (Handle h in hs)
            {
                PointF q = ToScr(h.Pos);
                RectangleF rr = new RectangleF(q.X - r, q.Y - r, 2 * r, 2 * r);
                switch (h.Kind)
                {
                    case HKind.Rotate:
                        using (Pen dp = new Pen(Color.FromArgb(160, 0, 150, 255), 1f)) { dp.DashStyle = DashStyle.Dot; g.DrawLine(dp, center, q); }
                        rr.Inflate(1.5f, 1.5f);
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(40, 190, 70))) g.FillEllipse(b, rr);
                        using (Pen pp = new Pen(Color.White, 1.5f)) g.DrawEllipse(pp, rr);
                        break;
                    case HKind.Center:
                        DrawCenterMark(g, q);
                        break;
                    case HKind.HolePoint:
                        // a corner of a cut-out: round, so it is told apart from the outline's square corners
                        g.FillEllipse(Brushes.White, rr);
                        using (Pen pp = new Pen(Color.FromArgb(230, 120, 0), 1.5f)) g.DrawEllipse(pp, rr);
                        break;
                    case HKind.DimOffset:
                    case HKind.Tail:
                    case HKind.Landing:
                    case HKind.Label:
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 200, 0))) g.FillEllipse(b, rr);
                        using (Pen pp = new Pen(Color.FromArgb(0, 120, 215), 1.5f)) g.DrawEllipse(pp, rr);
                        break;
                    default:
                        g.FillRectangle(Brushes.White, rr);
                        using (Pen pp = new Pen(Color.FromArgb(0, 120, 215), 1.5f)) g.DrawRectangle(pp, rr.X, rr.Y, rr.Width, rr.Height);
                        break;
                }
            }
        }

        /// <summary>The text of the selected non-printing note, shown next to its icon (screen only).</summary>
        void DrawNotePopup(Graphics g, Shape s)
        {
            RectangleF nr = Renderer.NoteRect(s);
            PointF a = ToScr(new PointF(nr.Right, nr.Y));
            Font f = Renderer.GetFont(12f * Dpi, false);
            string t = string.IsNullOrEmpty(s.Text) ? "(empty note)" : s.Text;
            SizeF sz = g.MeasureString(t, f, (int)(320 * Dpi));
            float x = a.X + 8 * Dpi, y = a.Y;
            if (x + sz.Width + 16 > Width) x = ToScr(nr.Location).X - sz.Width - 24 * Dpi;
            if (y + sz.Height + 30 > Height) y = Math.Max(0, Height - sz.Height - 30 * Dpi);
            RectangleF box = new RectangleF(x, y, sz.Width + 14, sz.Height + 26 * Dpi);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(250, 255, 247, 200))) g.FillRectangle(b, box);
            using (Pen p = new Pen(Color.FromArgb(200, 160, 30), 1f)) g.DrawRectangle(p, box.X, box.Y, box.Width, box.Height);
            using (SolidBrush ink = new SolidBrush(Color.FromArgb(60, 50, 10)))
            {
                g.DrawString(t, f, ink, new RectangleF(x + 7, y + 5, sz.Width + 2, sz.Height + 2));
                g.DrawString(Lang.T("Not printed"), Renderer.GetFont(9.5f * Dpi, false), Brushes.Gray, x + 7, y + sz.Height + 8);
            }
        }

        void ReadoutBox(Graphics g, string t, PointF? at = null)
        {
            Font f = Renderer.GetFont(12f * Dpi, false);
            RectangleF box = ReadoutRect(g.MeasureString(t, f), at);
            float x = box.X, y = box.Y;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(225, 25, 25, 25))) g.FillRectangle(b, box);
            g.DrawString(t, f, Brushes.White, x + 5, y + 3);
        }

        /// <summary>Where the value box goes: below right of the pointer, moved out from under the magnifier.</summary>
        internal RectangleF ReadoutRect(SizeF sz, PointF? at = null)
        {
            PointF sp = ToScr(at ?? mouseImg);
            float x = sp.X + 18 * Dpi, y = sp.Y + 18 * Dpi;
            if (x + sz.Width + 10 > Width) x = Math.Max(0, sp.X - sz.Width - 18 * Dpi);
            if (y + sz.Height + 8 > Height) y = sp.Y - sz.Height - 18 * Dpi;
            RectangleF box = new RectangleF(x, y, sz.Width + 10, sz.Height + 6);
            RectangleF? lens = LoupeRect();
            if (lens.HasValue && box.IntersectsWith(lens.Value))
            {
                box.Y = sp.Y - box.Height - 18 * Dpi;                  // above the pointer
                if (box.Y < 0 || box.IntersectsWith(lens.Value)) box.Y = lens.Value.Bottom + 6;
            }
            return box;
        }

        void DrawRotateReadout(Graphics g)
        {
            float a;
            if (Selected.Rotatable) a = Selected.Angle;
            else
            {
                PointF c = ShapeOps.Center(dragOrig);
                a = Geo.NormAngle((float)(Math.Atan2(mouseImg.Y - c.Y, mouseImg.X - c.X) * 180.0 / Math.PI) + 90f);
            }
            ReadoutBox(g, a.ToString("N1") + "°   " + Lang.T("(Shift = 15° steps)"));
        }

        const string FinishHint = "Double-click / Enter = finish · Backspace = undo point";

        void DrawReadout(Graphics g)
        {
            if ((!DynInput && tool != Tool.Dist) || (ModifierKeys & Keys.Alt) != 0)
            {
                // off, or hidden with Alt: only what is being typed
                if (Typed.Length > 0) ReadoutBox(g, "⌨ " + Typed + "   (Enter)");
                return;
            }
            string t = null;
            List<PointF> p = creating.Pts;
            switch (PolyAs)
            {
                case Tool.Dist:
                    if (p.Count >= 2) t = DistText(p[0], p[1]);
                    break;
                case Tool.MoveBase:
                case Tool.CopyBase:
                case Tool.Dimension:
                case Tool.Line:
                case Tool.Arrow:
                case Tool.Leader:
                case Tool.Calibrate:
                    if (p.Count >= 2)
                    {
                        if (PlacingDim) { t = Scale.Len(Geo.DimLen(creating)) + "\n" + Lang.T("Click where the line goes"); break; }
                        float L = tool == Tool.Dimension ? Geo.DimLen(creating) : Geo.Dist(p[0], p[1]);
                        t = (tool == Tool.Calibrate ? L.ToString("N1") + " px" : Scale.Len(L)) + "   ∠ " + Geo.AngleDeg(p[0], p[1]).ToString("N1") + "°";
                    }
                    break;
                case Tool.Arc:
                case Tool.Radius:
                    if (p.Count == 2) t = Lang.T("Click a point on the curve, then its end");
                    else if (p.Count >= 3)
                    {
                        PointF o; float rad;
                        t = Geo.Circle3(p[0], p[1], p[2], out o, out rad)
                            ? "R = " + Scale.Len(rad) + "   Ø = " + Scale.Len(2 * rad) + "\n" + string.Format(Lang.T("Arc {0} · click the end to finish"), Scale.Len((float)Geo.ArcLength(p[0], p[1], p[2])))
                            : Lang.T("Points in a straight line – move the middle point");
                    }
                    break;
                case Tool.Angle:
                    if (p.Count == 2) t = Lang.T("Arm") + " " + Scale.Len(Geo.Dist(p[0], p[1])) + "\n" + Lang.T("Click the vertex, then the end of the second arm");
                    else if (p.Count >= 3) t = "∠ " + Scale.Angle(Geo.AngleAt(p[0], p[1], p[2])) + "\n" + Lang.T("Click to finish · Shift = 45° steps");
                    break;
                case Tool.Rect:
                case Tool.Ellipse:
                case Tool.Pixelate:
                case Tool.Crop:
                case Tool.Highlight:
                case Tool.Bubble:
                    if (p.Count >= 2)
                    {
                        RectangleF r = Geo.Rect(p[0], p[1]);
                        t = Scale.Calibrated ? Scale.Len(r.Width) + " × " + Scale.Len(r.Height) : Math.Round(r.Width) + " × " + Math.Round(r.Height) + " px";
                    }
                    break;
                case Tool.Polygon:
                case Tool.Area:
                case Tool.Cutout:
                    if (p.Count >= 2)
                    {
                        t = Lang.T("Segment") + " " + Scale.Len(Geo.Dist(p[p.Count - 2], p[p.Count - 1]));
                        if (p.Count >= 3) t += "\n" + Lang.T(tool == Tool.Cutout ? "Cut-out" : "Area") + " " + Scale.Area(Math.Abs(Geo.SignedArea(p)));
                        t += "\n" + Lang.T(FinishHint);
                    }
                    break;
                case Tool.Polyline:
                case Tool.PolyDraw:
                    if (p.Count >= 2)
                        t = Lang.T("Segment") + " " + Scale.Len(Geo.Dist(p[p.Count - 2], p[p.Count - 1])) + "\n" + Lang.T("Total") + " " + Scale.Len(Geo.Perimeter(p, false)) +
                            "\n" + Lang.T(FinishHint);
                    break;
                case Tool.Perimeter:
                    if (p.Count >= 2)
                        t = Lang.T("Segment") + " " + Scale.Len(Geo.Dist(p[p.Count - 2], p[p.Count - 1])) +
                            "\n" + Lang.T(creating.IsOpenPath ? "Total" : "Perimeter") + " " + Scale.Len(Geo.Perimeter(p, !creating.IsOpenPath)) +
                            "\n" + Lang.T(FinishHint);
                    break;
                case Tool.Cloud:
                case Tool.Stamp:
                case Tool.Markup:
                case Tool.Ocr:
                    if (p.Count >= 2)
                    {
                        RectangleF r = Geo.Rect(p[0], p[1]);
                        t = tool == Tool.Ocr ? Lang.T("Release to copy the text inside") : Math.Round(r.Width) + " × " + Math.Round(r.Height) + " px";
                    }
                    break;
            }
            if (t != null && !PlacingDim && tool != Tool.Leader && !IsHelper(tool) && (TwoPointTool || PolyAs == Tool.Area || PolyAs == Tool.Polyline || PolyAs == Tool.Perimeter) && p.Count >= 2)
            {
                // 1.4.4: the angle to a drawn line that either end of the new piece touches
                PointF a = TwoPointTool ? p[0] : p[p.Count - 2], b = TwoPointTool ? p[1] : p[p.Count - 1];
                List<PointF[]> segs = DrawnSegments();
                double? ang = TouchAngle(segs, b, a) ?? TouchAngle(segs, a, b);
                if (ang.HasValue) t += "\n" + Lang.T("To the line:") + " " + Scale.Angle(ang.Value);
            }
            if (t != null && Typed.Length > 0) t += "\n⌨ " + Typed + "   (Enter)";
            if (t != null) ReadoutBox(g, t);
        }

        public Bitmap Flatten(Color? background) { return Renderer.Flatten(Image, Shapes, Scale, background, CropRect); }

        /// <summary>A plain canvas to draw on.</summary>
        public static Bitmap BlankImage(int w, int h, Color background)
        {
            Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b)) g.Clear(background);
            return b;
        }
    }
}
