using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SnapMeasure
{
    internal static partial class Festivals
    {
        /// <summary>Three clicks on the festival's picture in Settings: a few seconds of it over the whole screen. The window takes no
        /// clicks and no keys, and goes with its owner. Every frame is worked out from the time alone, so a slow PC shows fewer of them.</summary>
        internal sealed class Scene : Form
        {
            internal const double Length = 10;
            const double Tau = Math.PI * 2;
            readonly Ornament kind;
            readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15 };
            readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();

            LayeredPicture frame;
            readonly GraphicsPath words = new GraphicsPath();       // the greeting, 100 units high, round its middle
            Graphics g;             // of the frame being drawn; the screen is 90 units high and 'w' wide, y = 0 at the top
            double w, t;            // t = seconds since the start

            public Scene(Festival festival, Rectangle area)
            {
                kind = festival.Icon;
                Text = Lang.T(festival.Greeting);
                using (Font font = Native.UiFont(Lang.UiFamily, 20f, 1f, FontStyle.Bold))
                using (StringFormat middle = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    words.AddString(Text, font.FontFamily, (int)font.Style, 100, PointF.Empty, middle);
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
                int high = Math.Min(area.Height, area.Width * 9 / 10);      // an upright screen: a band across the middle, or the sides are cut off
                Bounds = new Rectangle(area.X, area.Y + (area.Height - high) / 2, area.Width, high);
                timer.Tick += (s, e) => { if (clock.Elapsed.TotalSeconds >= Length) Close(); else Next(); };
            }

            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x080800A8; return cp; }     // layered, no activation, not in Alt+Tab, clicks go through, topmost
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_DPICHANGED) { m.Result = IntPtr.Zero; return; }       // the size is in screen pixels already
                base.WndProc(ref m);
            }
            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                frame = new LayeredPicture(Width, Height);
                clock.Start(); Next(); timer.Start();
            }

            void Next()
            {
                double at = clock.Elapsed.TotalSeconds;
                using (Graphics to = Graphics.FromImage(frame.Picture)) DrawAt(to, frame.Picture.Size, at);
                frame.Show(this, Location, (byte)(255 * Ramp(at, 0, 0.7) * (1 - Ramp(at, Length - 1, 1))));
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { timer.Dispose(); words.Dispose(); if (frame != null) frame.Dispose(); }
                base.Dispose(disposing);
            }

            // ---------------- the scenes ----------------
            static readonly int[] Party = { 0xFF4F8B, 0xFFC93C, 0x35C4F0, 0x5BD66B, 0xA66BFF, 0xFF8A1F };
            static readonly int[] Gold = { 0xFFC93C, 0xFFE9A8, 0xFF9F1C };
            static readonly int[] Leaves = { 0xE2592B, 0xFFB02E, 0xC23B22, 0xA8683C };
            static readonly int[] Petals = { 0xFF8A1F, 0xFFB02E, 0xFFD75A };
            static readonly int[] Pink = { 0xFFC2DC, 0xFF8FBF, 0xFFFFFF };

            internal void DrawAt(Graphics to, Size size, double time)
            {
                g = to; t = time; w = 90.0 * size.Width / size.Height;
                g.ResetTransform();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size.Height / 90f, size.Height / 90f);
                alone = true;
                try { Play(); } finally { alone = false; }
                Greet();
            }

            /// <summary>The greeting stands in the middle of the screen, or above or below what the scene shows there.</summary>
            double GreetingAt()
            {
                switch (kind)
                {
                    case Ornament.RicePot: case Ornament.Maypole: return 6.5;
                    case Ornament.Candles: return 15;
                    case Ornament.YellowFlower: case Ornament.Wheat: return 28;
                    case Ornament.RiceDumpling: case Ornament.Crown: case Ornament.Pumpkin: case Ornament.Egg: case Ornament.Leaf: return 38;
                    case Ornament.Lantern: case Ornament.PaperStrips: case Ornament.Shamrock: case Ornament.Pennant: return 66;
                    case Ornament.Crescent: case Ornament.FullMoon: case Ornament.Sun: case Ornament.Apple: return 76;
                    case Ornament.MoonLamp: case Ornament.FlowerCarpet: case Ornament.Trident: case Ornament.Stars: return 83;
                    default: return 48;
                }
            }

            /// <summary>White with a wide dark edge: it reads over snow, sparks and a white window alike.</summary>
            void Greet()
            {
                double on = Ramp(t, 0.6, 0.8);
                if (on <= 0) return;
                RectangleF box = words.GetBounds();
                GraphicsState z = g.Save();
                float k = (float)Math.Min(0.1, w * 0.88 / box.Width);
                g.TranslateTransform((float)w / 2, (float)(GreetingAt() + 3 * (1 - on)));
                g.ScaleTransform(k, k);
                using (Pen edge = new Pen(Color.FromArgb((int)(215 * on), 16, 16, 24), 22) { LineJoin = LineJoin.Round }) g.DrawPath(edge, words);
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(255 * on), Color.White))) g.FillPath(b, words);
                g.Restore(z);
            }

            void Play()
            {
                double mid = w / 2;
                switch (kind)
                {
                    case Ornament.Hat:              // snow, and Santa crosses the screen
                        Sky(0x0B1B3A); Stars(40);
                        Santa(-30 + (w + 95) * Ramp(t, 1, 7.5), 27 + 4 * Math.Sin(t * 1.3));
                        Snow(170);
                        break;
                    case Ornament.RicePot: Pongal(mid); break;
                    case Ornament.OilLamp:          // the lamps light one after another, then the fireworks start
                        Sky(0x120A24);
                        for (int i = 0; i < 7; i++) Lamp(mid + (i - 3) * w / 8, 80, 1.15, t - 0.7 - i * 0.35);
                        Fireworks(3.3, 13);
                        break;
                    case Ornament.Firework: Sky(0x0A1030); Fireworks(0.4, 18); Fall(50, 14, Party, 1.1, false); break;
                    case Ornament.Lantern:
                        Sky(0x2A0810); Fireworks(2, 9); Hang(kind, 7, 15); Fall(60, 13, Gold, 1, false);
                        break;
                    case Ornament.Powder: Powder(26); break;
                    case Ornament.Sprouts:
                        Sky(0x123322); Fall(45, 11, Pink, 1, true);
                        for (int i = 0; i < 7; i++) { double up = Ramp(t, 0.5 + i * 0.25, 1.2); Put(kind, (i + 0.5) * w / 7, 90 + 14 - 24 * up, 20, 3 * Math.Sin(t * 1.6 + i)); }
                        break;
                    case Ornament.Crescent: Sky(0x0B1436); Stars(110); Rise(kind, mid, 38, 40); break;
                    case Ornament.MoonLamp: Sky(0x0A2230); Stars(80); Rise(Ornament.Crescent, mid, 62, 30); Hang(kind, 6, 17); break;
                    case Ornament.FullMoon:
                        Sky(0x0B1436); Stars(70); Glow(mid, 90 - 52 * Ramp(t, 0.3, 3.5), 34, 0xFFE9A8, 90); Rise(kind, mid, 38, 44); Float(Ornament.Lantern, 9, 10);
                        break;
                    case Ornament.Egg: Sky(0x1C4A5A); Fall(45, 11, Pink, 1, true); Hop(6, 14); break;
                    case Ornament.Water:
                        Sky(0x0B3A5C);
                        for (int i = 0; i < 46; i++)
                        {
                            double p = Frac(t * 0.8 + Rnd(i, 1)), x = Rnd(i + (int)(t * 0.8 + Rnd(i, 1)) * 50, 2) * w, s = 4 + 5 * Rnd(i, 3);
                            if (p < 0.8) Put(kind, x, -8 + 92 * p / 0.8, s, 0);
                            else Ring(x, 84, (p - 0.8) * 45, 0x8ADBFF, 220 * (1 - p) / 0.2);
                        }
                        Waves(82, 0x35B6F5);
                        break;
                    case Ornament.Lotus:
                        Sky(0x1A1440); Stars(50); Glow(mid, 24, 20, 0xFFE9A8, 80); Put(Ornament.FullMoon, mid, 24, 22, 0); Afloat(kind, 7, 15, 0xF0609F); Sparks(30);
                        break;
                    case Ornament.FloatingLamp: Sky(0x0B1030); Stars(60); Afloat(kind, 7, 15, 0xFFB545); break;
                    case Ornament.Marigold:
                        Sky(0x24102E);
                        for (int i = 0; i < 9; i++) { double x = (i + 0.5) * w / 9; Box(g, 0xFFF1C9, x - 1.6, 80, 3.2, 10); Flame(x, 80, 0.55, t - 0.4 - i * 0.15); }
                        Fall(70, 12, Petals, 1.3, true); Falling(kind, 12, 9);
                        break;
                    case Ornament.Candles: Hanukkah(mid); break;
                    case Ornament.Crown:            // three kings follow the star
                        Sky(0x0B1436); Stars(90);
                        double on = -30 + (w + 85) * Ramp(t, 0.4, 9);
                        for (int i = 0; i < 14; i++) Glow(on - i * 1.8, 18 + i * 0.5, 3.4 - i * 0.2, 0xFFE9A8, 90 - i * 6);
                        Star(g, 0xFFF3C4, on, 18, 8, 8 + Math.Sin(t * 6), 2.6, 0);
                        for (int i = 0; i < 3; i++) Put(kind, on - 14 - i * 20, 70 - 5 * Math.Abs(Math.Sin(t * 3 + i)), 17, 4 * Math.Sin(t * 3 + i));
                        break;
                    case Ornament.Umbrella: Sky(0x163B2C); Fall(80, 13, Party, 1.1, false); March(5, 24); break;
                    case Ornament.Mask: Sky(0x26104A); Fall(130, 15, Party, 1.3, false); March(4, 22); break;
                    case Ornament.Shamrock:
                        Sky(0x0D3323);
                        for (int i = 0; i < 6; i++)
                            using (Pen p = new Pen(Color.FromArgb(200, C(new int[] { 0xE5322D, 0xFF8A1F, 0xFFD43B, 0x5BD66B, 0x35B6F5, 0xA45CFF }[i])), 3.2f))
                            {
                                float r = 72 - i * 3.1f;
                                if (t > 0.3) g.DrawArc(p, (float)mid - r, 92 - r, 2 * r, 2 * r, 180, (float)(180 * Ramp(t, 0.3, 3)));
                            }
                        Falling(kind, 26, 9);
                        break;
                    case Ornament.RiceDumpling: Sky(0x0F3B4C); Waves(76, 0x2A8FBF); Boat(-45 + (w + 90) * Ramp(t, 0.4, 9)); Waves(82, 0x35B6F5); Falling(kind, 8, 9); break;
                    case Ornament.Maypole:          // the flowers dance round the pole
                        Sky(0x1B4A6B);
                        for (int side = 0; side < 2; side++)
                        {
                            for (int i = 0; i < 10; i++)
                            {
                                double a = t * 1.1 + i * Tau / 10;
                                if (Math.Sin(a) > 0 == (side == 1)) Put(Ornament.YellowFlower, mid + Math.Cos(a) * 44, 76 + Math.Sin(a) * 8 - 2 * Math.Abs(Math.Sin(t * 4 + i)), 9 + 2 * Math.Sin(a), 0);
                            }
                            if (side == 0) Put(kind, mid, 48, 66, 0);
                        }
                        Fall(40, 11, Pink, 1, true);
                        break;
                    case Ornament.Sun:
                        Sky(Mix(0x241238, 0xB5502A, Ramp(t, 0.5, 3.5)));
                        double sy = 105 - 62 * Ramp(t, 0.3, 4);
                        Rays(mid, sy, 130, 0xFFD43B); Glow(mid, sy, 34, 0xFFD43B, 120);
                        Put(kind, mid, sy, 46, 0); Fall(60, 12, Gold, 1, false);
                        break;
                    case Ornament.Stars:            // Matariki: the cluster comes out star by star
                        Sky(0x060C24); Stars(130);
                        for (int i = 0; i < 7; i++)
                        {
                            double x = mid + new double[] { 0, -24, 20, -3, -21, 18, 1 }[i], y = 42 + new double[] { -20, -10, -11, 1, 13, 14, 22 }[i], up = Ramp(t, 0.6 + i * 0.6, 0.9), s = (i == 3 ? 8 : 6) * up * (1 + 0.1 * Math.Sin(t * 3 + i));
                            Glow(x, y, s * 2.2, 0x7CC4FF, 110); Star(g, i % 2 == 0 ? 0xE3F4FF : 0x7CC4FF, x, y, 4, s, s * 0.3, 0);
                        }
                        break;
                    case Ornament.PaperStrips:
                        Sky(0x0B1436); Stars(120);
                        for (int i = 0; i < 6; i++)
                        {
                            double p = Frac(t * 0.45 + i / 6.0) * 3, x = Rnd(i + (int)(t * 0.45 + i / 6.0) * 9, 4) * w, y = 12 + 40 * Rnd(i, 5);
                            if (p < 1) using (Pen q = new Pen(Color.FromArgb((int)(230 * (1 - p)), 255, 255, 255), 0.5f)) g.DrawLine(q, P(x + p * 32, y + p * 14), P(x + p * 32 - 9, y + p * 14 - 4));
                        }
                        Hang(kind, 6, 20);
                        break;
                    case Ornament.FlowerCarpet:     // laid ring by ring
                        Sky(0x3A1430);
                        int[] ring = { 0xFFD43B, 0xD6246E, 0xFFFFFF, 0x3FB068, 0xFF8A1F, 0xFFC93C };
                        for (int r = 5; r >= 0; r--)
                            for (int i = 0; i < 6 + r * 6; i++)
                            {
                                double a = i * Tau / (6 + r * 6) + t * (r % 2 == 0 ? 0.12 : -0.12), up = Ramp(t, 0.4 + r * 0.6 + i * 0.6 / (6 + r * 6), 0.5);
                                if (up > 0) Dot(g, ring[r], mid + Math.Cos(a) * r * 6, 45 + Math.Sin(a) * r * 6, 3.6 * up);
                            }
                        Fall(50, 11, Petals, 1.2, true);
                        break;
                    case Ornament.YellowFlower:
                        Sky(0x17402A);
                        for (int i = 0; i < 9; i++)
                        {
                            double up = Ramp(t, 0.4 + i * 0.2, 1.6), x = (i + 0.5) * w / 9, y = 92 - (26 + 12 * Rnd(i, 6)) * up;
                            Line(g, 0x3FB068, 1.1, x, 92, x, y); Put(kind, x, y, 18 * up, 6 * Math.Sin(t * 1.4 + i));
                        }
                        Fall(40, 11, Petals, 1, true);
                        break;
                    case Ornament.Trident:
                        Sky(0x3A0F18); Rays(mid, 45, 130, 0xFFC93C); Glow(mid, 45, 34, 0xFFC93C, 100); Rise(kind, mid, 46, 58); Fall(70, 12, Petals, 1.3, true);
                        break;
                    case Ornament.Pumpkin:
                        Sky(0x1C0F2B); Glow(w * 0.78, 20, 18, 0xFFE9A8, 90); Put(Ornament.FullMoon, w * 0.78, 20, 20, 0);
                        for (int i = 0; i < 9; i++) Bat(Frac(t * (0.09 + 0.06 * Rnd(i, 1)) + Rnd(i, 2)) * (w + 30) - 15, 10 + 45 * Rnd(i, 3) + 4 * Math.Sin(t * 2 + i), 3 + 3 * Rnd(i, 4), t * 11 + i);
                        Hop(5, 18);
                        break;
                    case Ornament.Heart:
                        Sky(0x3A0F24); Sparks(30);
                        for (int i = 0; i < 30; i++)
                        {
                            double y = 100 + 70 * Rnd(i, 1) - (13 + 9 * Rnd(i, 2)) * t;
                            if (y > -10 && y < 100) Put(kind, Rnd(i, 3) * w + 3 * Math.Sin(t * 1.2 + i), y, 5 + 10 * Rnd(i, 4), 12 * Math.Sin(t * 1.5 + i));
                        }
                        break;
                    case Ornament.Goblet:           // four cups under the full moon of spring
                        Sky(0x2A1A3C); Stars(50); Glow(mid, 22, 24, 0xFFE9A8, 90); Put(Ornament.FullMoon, mid, 22, 22, 0);
                        for (int i = 0; i < 4; i++)
                        {
                            double up = Ramp(t, 0.5 + i * 0.5, 1), x = mid + (i - 1.5) * 26;
                            Glow(x, 74, 18 * up, 0xFFC93C, 100); Put(kind, x, 104 - 28 * up, 22, 0);
                        }
                        Sparks(80);
                        break;
                    case Ornament.Wheat:
                        Sky(0x6B3A12); Glow(mid, 90, 60, 0xFFC93C, 90);
                        for (int i = 0; i < 15; i++) { double up = Ramp(t, 0.2 + 1.2 * Rnd(i, 1), 1.5); Put(kind, (i + 0.5) * w / 15, 108 - (30 + 8 * Rnd(i, 2)) * up, 34, 5 * Math.Sin(t * 1.3 + i * 0.5)); }
                        Fall(70, 12, Petals, 1.2, true);
                        break;
                    case Ornament.Leaf:             // the green Earth below drifting leaves
                        Sky(0x0A2A33); Stars(60); Glow(mid, 104, 62, 0x6EC6FF, 110); Dot(g, 0x2A8FD0, mid, 104, 46);
                        using (GraphicsPath globe = new GraphicsPath())
                        {
                            globe.AddEllipse((float)mid - 46, 58, 92, 92);
                            GraphicsState z = g.Save();
                            g.SetClip(globe, CombineMode.Intersect);
                            for (int i = 0; i < 9; i++) { double x = mid - 70 + (i * 17 + t * 5) % 140, y = 66 + 20 * Rnd(i, 1); Oval(g, 0x5BD66B, x, y, 14 + 8 * Rnd(i, 2), 8 + 6 * Rnd(i, 3)); Oval(g, 0x3FBF5A, x + 5, y + 4, 12, 8); }
                            g.Restore(z);
                        }
                        Falling(kind, 22, 10);
                        break;
                    case Ornament.Apple: Sky(0x3E1E0E); Glow(mid, 38, 44, 0xFFB52E, 120); Rise(kind, mid, 36, 44); Fall(70, 11, Gold, 1.4, true); Sparks(50); break;
                    case Ornament.Pennant:
                        Sky(0x0E2F66); Fall(110, 13, new int[] { 0x35B6F5, 0xFFFFFF, 0x2A7FDB }, 1.2, false); Hang(kind, 7, 16);
                        break;
                    case Ornament.Turkey: Sky(0x3A2413); Fall(80, 12, Leaves, 1.5, true); March(4, 22); break;
                }
            }

            /// <summary>The sun rises, and as it stands over the pot the rice boils up and pours over the rim.</summary>
            void Pongal(double mid)
            {
                double sun = Ramp(t, 0.4, 3.6), boil = Ramp(t, 3.4, 1.6), pour = Ramp(t, 4.4, 2.6);
                Sky(Mix(0x22163E, 0xC76A2C, sun));
                double y = 98 - 72 * sun;
                Rays(mid, y, 130, 0xFFD43B); Glow(mid, y, 26, 0xFFD43B, 130); Dot(g, 0xFFB52E, mid, y, 13); Dot(g, 0xFFE27A, mid, y, 11);
                foreach (double x in new double[] { mid - 44, mid - 38, mid + 38, mid + 44 })       // sugar cane
                {
                    Line(g, 0x7A4A8C, 1.8, x, 84, x, 26);
                    for (int i = 0; i < 6; i++) Line(g, 0xD9C2A0, 0.7, x - 0.8, 34 + i * 9, x + 0.8, 34 + i * 9);
                    for (int i = -2; i <= 2; i++) if (i != 0) Turned(g, x, 27, i * 22 + 2 * Math.Sin(t * 1.5 + x), () => Shape(g, 0x4FB05A, 0, -0.9, 0, -2, -6, -1, -11, 0, -15, 1, -11, 2, -6, 0.9, 0));
                }
                Box(g, 0x5A3420, 0, 83, w, 7);
                for (int i = 0; i < 5; i++) Flame(mid - 12 + i * 6, 84, 0.95, t + i * 0.4);         // the fire under the pot
                Line(g, 0x6B3F22, 2.6, mid - 17, 85, mid + 17, 83); Line(g, 0x80492A, 2.6, mid - 17, 83, mid + 17, 85);
                Oval(g, 0xB04E26, mid - 19, 48, 38, 32); Oval(g, 0xC96238, mid - 17, 49, 27, 27);
                for (int i = -4; i <= 4; i++) Dot(g, 0xFFFFFF, mid + i * 3.8, 69 - i * i * 0.12, 0.7);
                Box(g, 0xFFD166, mid - 17.6, 62, 35.2, 1.4);
                Box(g, 0xE27B45, mid - 15, 46, 30, 4.4);
                if (boil <= 0) return;
                for (int i = 0; i < 9; i++)         // froth over the rim …
                    Dot(g, i % 2 == 0 ? 0xFFFFFF : 0xF4ECDC, mid - 13 + i * 3.25, 47 - boil * (4.5 - Math.Abs(i - 4) * 0.7) + 0.5 * Math.Sin(t * 7 + i * 2), 1.2 + 2.6 * boil);
                for (int i = 0; i < 6; i++)         // … running down the pot …
                {
                    double x = mid + new double[] { -14.5, -10, -3.5, 4.5, 10.5, 14.5 }[i], end = 48 + pour * new double[] { 32, 24, 17, 21, 27, 33 }[i];
                    Line(g, 0xFFFFFF, 3.2, x, 47, x + (i < 3 ? -1.4 : 1.4) * pour, Math.Max(48, end));
                }
                double pool = Ramp(t, 5.8, 2.5);     // … and spreading on the ground
                if (pool > 0) { Oval(g, 0xFFFFFF, mid - 15 - 9 * pool, 81.5, 9 + 9 * pool, 3.4); Oval(g, 0xFFFFFF, mid + 6, 81.5, 9 + 9 * pool, 3.4); }
                for (int i = 0; i < 16; i++)        // drops and steam
                {
                    double p = Frac(t * 0.9 + Rnd(i, 1)), side = Rnd(i, 2) * 2 - 1;
                    Glow(mid + side * (6 + 16 * p), 44 - 60 * p * (1 - p) * (0.5 + 0.5 * Rnd(i, 3)) + 14 * p * p, 1.1, 0xFFFFFF, 255 * pour * (1 - p));
                    Glow(mid + side * 9 + 2 * Math.Sin(t * 2 + i), 40 - 26 * p, 2 + 5 * p, 0xFFFFFF, 26 * boil * (1 - p));
                }
            }

            /// <summary>The helper candle first, then the eight others one by one.</summary>
            void Hanukkah(double mid)
            {
                Sky(0x0B1B3A); Stars(60);
                Box(g, 0xE0A92E, mid - 42, 76, 84, 4); Box(g, 0xE0A92E, mid - 4, 80, 8, 6); Box(g, 0xE0A92E, mid - 16, 86, 32, 4);
                for (int i = -4; i <= 4; i++)
                {
                    double x = mid + i * 9.3, top = i == 0 ? 40 : 50, since = t - (i == 0 ? 0.6 : 1.4 + (i < 0 ? i + 4 : i + 3) * 0.55);
                    Box(g, i == 0 ? 0xFFFFFF : 0x8CC8FF, x - 1.7, top, 3.4, 76 - top);
                    Flame(x, top, 0.75, since);
                }
            }

            void Santa(double x, double y)
            {
                for (int i = 0; i < 26; i++) Glow(x - 12 - i * 2.2, y + 5 + 2.5 * Math.Sin(i * 1.7 + t * 3), 0.8 + 0.8 * Rnd(i + (int)(t * 8), 1), 0xFFE9A8, 230 - i * 8);
                Line(g, 0xC98A4B, 0.4, x + 9, y - 1, x + 48, y - 2.5);        // the reins
                for (int i = 0; i < 3; i++) Reindeer(x + 20 + i * 13, y + 0.8 * Math.Sin(t * 5 + i), t * 9 + i, i == 2);
                Oval(g, 0x7A4423, x - 12, y - 11, 12, 13); Dot(g, 0x5BD66B, x - 8, y - 9.5, 2.3); Dot(g, 0xFFC93C, x - 4, y - 9, 2);         // the sack
                Oval(g, 0xE5322D, x - 3, y - 9, 10, 12);                        // Santa
                Line(g, 0xE5322D, 2.6, x + 3, y - 4, x + 9, y - 3 + Math.Sin(t * 5)); Dot(g, 0xFFFFFF, x + 9.6, y - 3 + Math.Sin(t * 5), 1.3);
                Dot(g, 0xF2C6A0, x + 3, y - 11.5, 3.4); Oval(g, 0xFFFFFF, x + 0.4, y - 11, 6.4, 6); Dot(g, 0xE5322D, x + 5.4, y - 11.4, 0.7); Dot(g, 0x22221F, x + 4, y - 12.8, 0.45);
                Poly(g, 0xE5322D, 0, x - 0.8, y - 13.6, x + 6.2, y - 13.6, x - 3.5, y - 20); Line(g, 0xFFFFFF, 1.6, x - 0.8, y - 13.7, x + 6.2, y - 13.7); Dot(g, 0xFFFFFF, x - 3.8, y - 19.8, 1.3);
                Shape(g, 0xB3201D, 0, x - 15, y - 7, x - 14, y + 2, x - 12, y + 5, x - 6, y + 5, x + 2, y + 5, x + 12, y + 6, x + 13, y - 4, x + 9, y + 1, x - 8, y + 2, x - 15, y - 7);
                Line(g, 0xFFC93C, 0.9, x - 8, y + 4, x - 8, y + 8); Line(g, 0xFFC93C, 0.9, x + 5, y + 4, x + 5, y + 8);
                using (Pen p = new Pen(C(0xFFC93C), 1.1f)) { p.StartCap = p.EndCap = LineCap.Round; g.DrawBezier(p, P(x - 14, y + 8), P(x - 2, y + 8), P(x + 14, y + 9.5), P(x + 15, y + 3)); }
            }

            void Reindeer(double x, double y, double step, bool red)
            {
                const int fur = 0xA8683C;
                for (int i = 0; i < 4; i++) { double s = Math.Sin(step + i * 1.6) * 2.6, lx = x + (i < 2 ? -3 : 3) + (i % 2) * 0.8; Line(g, 0x8A5230, 0.9, lx, y + 1, lx + s, y + 6.5); }
                Oval(g, fur, x - 5, y - 3, 10, 5.6); Line(g, 0xFFFFFF, 1.1, x - 5, y - 2, x - 6.2, y - 3);
                Line(g, fur, 2.2, x + 4, y - 1, x + 6, y - 6);
                Oval(g, fur, x + 4.4, y - 8.4, 5.6, 3.6);
                Dot(g, red ? 0xFF2A2A : 0x33200E, x + 10, y - 6.4, red ? 1 : 0.6); if (red) Glow(x + 10, y - 6.4, 2.6, 0xFF2A2A, 90);
                Dot(g, 0x22221F, x + 7, y - 7.2, 0.4);
                foreach (double a in new double[] { 0, 1.8 }) { Line(g, 0xD9B27C, 0.6, x + 5.4 + a, y - 8.2, x + 3.6 + a, y - 12.4); Line(g, 0xD9B27C, 0.6, x + 4.6 + a, y - 10.2, x + 6.4 + a, y - 12); }
            }

            void Boat(double x)
            {
                double y = 74 + Math.Sin(t * 3);
                Shape(g, 0xC23B22, 0, x - 30, y - 5, x - 20, y + 2, x + 16, y + 2, x + 28, y - 6, x + 26, y + 7, x - 24, y + 8, x - 30, y - 5);
                Line(g, 0xFFC93C, 1, x - 24, y + 1.4, x + 22, y + 1.4);
                Line(g, 0x3E9E4F, 4, x + 27, y - 4, x + 31, y - 12); Oval(g, 0x3E9E4F, x + 28, y - 18, 11, 7); Line(g, 0xE5322D, 1, x + 34, y - 12.5, x + 39, y - 12); Dot(g, 0xFFFFFF, x + 33, y - 15.5, 1.1); Dot(g, 0x22221F, x + 33.4, y - 15.5, 0.5);
                Line(g, 0xFFC93C, 1, x + 30, y - 17, x + 27, y - 21); Line(g, 0xFFC93C, 1, x + 32, y - 18, x + 31, y - 22);
                for (int i = 0; i < 5; i++)
                {
                    double px = x - 18 + i * 8.5, s = Math.Sin(t * 5) * 4;
                    Line(g, 0xC98A4B, 0.8, px + 2 + s * 0.4, y - 7, px + 3 - s, y + 9); Oval(g, Party[i], px - 2, y - 7, 5, 9); Dot(g, 0xF2C6A0, px + 1, y - 9.5, 2.1); Line(g, 0xFFFFFF, 0.8, px - 1, y - 10.4, px + 3, y - 10.4);
                }
            }

            void Bat(double x, double y, double s, double flap)
            {
                double u = Math.Sin(flap) * s * 0.7;
                foreach (int d in new int[] { -1, 1 }) Shape(g, 0x07040C, 0, x, y - s * 0.2, x + d * s * 0.6, y - s * 0.7 - u, x + d * s * 1.4, y - s * 0.6 - u, x + d * s * 2, y - u, x + d * s * 1.3, y - u * 0.5, x + d * s * 0.8, y + s * 0.3, x, y + s * 0.4);
                Oval(g, 0x07040C, x - s * 0.3, y - s * 0.5, s * 0.6, s);
            }

            // ---------------- what several scenes share ----------------
            /// <summary>0 before 'start', 1 'time' seconds later, slow at both ends.</summary>
            static double Ramp(double now, double start, double time) { double p = Math.Max(0, Math.Min(1, (now - start) / time)); return p * p * (3 - 2 * p); }
            static double Frac(double v) { return v - Math.Floor(v); }
            /// <summary>Always the same number from 0 to 1 for the same i and k.</summary>
            static double Rnd(int i, int k) { return Frac(Math.Abs(Math.Sin(i * 12.9898 + k * 78.233)) * 43758.5453); }
            static int Mix(int a, int b, double p)
            {
                Color x = C(a), y = C(b);
                return Color.FromArgb(0, (int)(x.R + (y.R - x.R) * p), (int)(x.G + (y.G - x.G) * p), (int)(x.B + (y.B - x.B) * p)).ToArgb();
            }

            /// <summary>The see-through background: light things need it over a white window.</summary>
            void Sky(int rgb) { g.Clear(Color.FromArgb(225, C(rgb))); }

            void Glow(double x, double y, double r, int rgb, double alpha)
            {
                if (alpha < 1 || r <= 0) return;
                Color c = Color.FromArgb((int)Math.Min(255, alpha), C(rgb));
                if (r < 4) { using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, (float)(x - r), (float)(y - r), (float)(2 * r), (float)(2 * r)); return; }
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddEllipse((float)(x - r), (float)(y - r), (float)(2 * r), (float)(2 * r));
                    using (PathGradientBrush b = new PathGradientBrush(p)) { b.CenterColor = c; b.SurroundColors = new Color[] { Color.FromArgb(0, c) }; g.FillPath(b, p); }
                }
            }

            void Ring(double x, double y, double r, int rgb, double alpha)
            {
                using (Pen p = new Pen(Color.FromArgb((int)Math.Max(0, Math.Min(255, alpha)), C(rgb)), 0.5f)) g.DrawEllipse(p, (float)(x - r), (float)(y - r * 0.3), (float)(2 * r), (float)(0.6 * r));
            }

            void Rays(double x, double y, double r, int rgb)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(34, C(rgb))))
                    for (int i = 0; i < 12; i++) { double a = i * Tau / 12 + t * 0.15; g.FillPolygon(b, new PointF[] { P(x, y), P(x + Math.Cos(a) * r, y + Math.Sin(a) * r), P(x + Math.Cos(a + 0.24) * r, y + Math.Sin(a + 0.24) * r) }); }
            }

            /// <summary>The festival's own picture, 'size' units high.</summary>
            void Put(Ornament o, double x, double y, double size, double angle)
            {
                if (size < 0.5) return;
                Turned(g, x, y, angle, () => { g.ScaleTransform((float)size / 40, (float)size / 40); g.TranslateTransform(-45, -43); Draw(g, o, false); });
            }

            void Stars(int n)
            {
                for (int i = 0; i < n; i++) Glow(Rnd(i, 1) * w, Rnd(i, 2) * 75, 0.2 + 0.35 * Rnd(i, 3), 0xFFFFFF, 130 + 110 * Math.Sin(t * (1 + 2 * Rnd(i, 4)) + i));
            }

            void Snow(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    double r = 0.35 + 0.9 * Rnd(i, 1), y = t * (7 + 9 * r) - 60 * Rnd(i, 2);
                    if (y > -2) Glow(Rnd(i, 3) * w + 3 * Math.Sin(t * 0.9 + i), y % 94 - 2, r, 0xFFFFFF, 235);
                }
                double deep = 7 * Ramp(t, 1.5, 7);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(240, 0xF4, 0xF9, 0xFF))) for (int i = 0; i < 9; i++) g.FillEllipse(b, (float)((i - 1.5) * w / 8), (float)(91 - deep * (0.9 + 0.2 * Rnd(i, 5))), (float)(w * 3 / 8), 40);
            }

            /// <summary>Paper confetti, or petals and leaves (round), tumbling down.</summary>
            void Fall(int n, double speed, int[] colours, double size, bool round)
            {
                for (int i = 0; i < n; i++)
                {
                    double y = t * speed * (0.7 + 0.6 * Rnd(i, 1)) - 95 * Rnd(i, 2), turn = Math.Cos(t * (2 + 3 * Rnd(i, 4)) + i);
                    if (y < -3) continue;
                    Turned(g, Rnd(i, 3) * w + 4 * Math.Sin(t + i), y % 97 - 3, t * 70 * (Rnd(i, 5) - 0.5) + i * 40, () =>
                    {
                        double a = size * 1.3, b = size * (0.25 + 0.65 * Math.Abs(turn));
                        if (round) Oval(g, colours[i % colours.Length], -a, -b, 2 * a, 2 * b); else Box(g, colours[i % colours.Length], -a / 2, -b, a, 2 * b);
                    });
                }
            }

            void Falling(Ornament o, int n, double size)
            {
                for (int i = 0; i < n; i++)
                {
                    double y = t * (11 + 8 * Rnd(i, 1)) - 90 * Rnd(i, 2);
                    if (y > -8) Put(o, Rnd(i, 3) * w + 5 * Math.Sin(t + i), y % 106 - 8, size * (0.7 + 0.6 * Rnd(i, 4)), 40 * Math.Sin(t * 0.9 + i));
                }
            }

            void Rise(Ornament o, double x, double y, double size) { Put(o, x, 90 + size - (90 + size - y) * Ramp(t, 0.3, 3.5), size, 0); }

            void Float(Ornament o, int n, double size)
            {
                for (int i = 0; i < n; i++)
                {
                    double x = (i + 0.5) * w / n + 3 * Math.Sin(t * 0.7 + i), y = 100 + 25 * Rnd(i, 1) - (13 + 6 * Rnd(i, 2)) * t;
                    Glow(x, y, size * 0.8, 0xFF8A1F, 90); Put(o, x, y, size, 5 * Math.Sin(t + i));
                }
            }

            /// <summary>On strings from the top edge, swaying.</summary>
            void Hang(Ornament o, int n, double size)
            {
                for (int i = 0; i < n; i++)
                {
                    double down = (12 + 16 * Rnd(i, 7) + size / 2) * Ramp(t, 0.2 + i * 0.15, 1.6);
                    Turned(g, (i + 0.5) * w / n, -size, 5 * Math.Sin(t * 1.4 + i), () => { Line(g, 0xFFCF4A, 0.4, 0, 0, 0, down + size * 0.6); Put(o, 0, down + size, size, 0); });
                }
            }

            void Hop(int n, double size)
            {
                for (int i = 0; i < n; i++)
                {
                    double p = t * 1.3 + i * 0.37, up = Math.Abs(Math.Sin(p * Math.PI));
                    Put(kind, -size - i * (size * 1.7) + (w + n * size * 1.7 + size) * t / Length, 88 - size / 2 - 17 * up, size, 9 * Math.Sin(p * Math.PI * 2));
                }
            }

            void March(int n, double size)
            {
                for (int i = 0; i < n; i++)
                    Put(kind, -size - i * size * 1.6 + (w + n * size * 1.6 + size) * t / Length, 86 - size / 2 - 2.5 * Math.Abs(Math.Sin(t * 4 + i)), size, 6 * Math.Sin(t * 4 + i));
            }

            void Waves(double y, int rgb)
            {
                using (GraphicsPath p = new GraphicsPath())
                {
                    List<PointF> v = new List<PointF> { P(-2, 95) };
                    for (double x = -2; x <= w + 6; x += 4) v.Add(P(x, y + 1.3 * Math.Sin(x * 0.16 + t * 2 + y)));
                    v.Add(P(w + 6, 95));
                    p.AddPolygon(v.ToArray());
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(190, C(rgb)))) g.FillPath(b, p);
                }
            }

            /// <summary>Lights drifting on dark water.</summary>
            void Afloat(Ornament o, int n, double size, int light)
            {
                Waves(72, 0x123A66);
                for (int i = 0; i < n; i++)
                {
                    double x = Frac((i + 0.5) / n + t * 0.02) * (w + 20) - 10, y = 74 + 6 * (i % 2) + 0.8 * Math.Sin(t * 1.7 + i) + 25 * (1 - Ramp(t, 0.2 + i * 0.2, 1.5));
                    Glow(x, y, size, light, 110); Put(o, x, y - size * 0.3, size, 2 * Math.Sin(t * 1.3 + i)); Glow(x, y + size * 0.45, size * 0.4, light, 60);
                }
                Waves(86, 0x0C2A50);
            }

            void Sparks(int n) { for (int i = 0; i < n; i++) { double p = Frac(t * 0.13 + Rnd(i, 1)); Glow(Rnd(i, 2) * w + 2 * Math.Sin(t + i), 76 - 70 * p, 0.6, 0xFFD966, 220 * (1 - p)); } }

            void Flame(double x, double y, double s, double since)
            {
                double on = Ramp(since, 0, 0.5) * s, f = 1 + 0.09 * Math.Sin(since * 13 + x) + 0.05 * Math.Sin(since * 23);
                if (on <= 0) return;
                Glow(x, y - 5 * on, 13 * on, 0xFFB545, 120);
                Turned(g, x, y, 3 * Math.Sin(since * 5 + x), () =>
                {
                    g.ScaleTransform((float)on, (float)(on * f));
                    Shape(g, 0xFF9F1C, 0, 0, -11, 4.6, -6, 4, 0, 0, 0, -4, 0, -4.6, -6, 0, -11);
                    Shape(g, 0xFFF1A8, 0, 0, -7, 2.2, -4, 2, -0.6, 0, -0.6, -2, -0.6, -2.2, -4, 0, -7);
                });
            }

            void Lamp(double x, double y, double s, double since)
            {
                Flame(x, y, s, since);
                Turned(g, x, y, 0, () =>
                {
                    g.ScaleTransform((float)s, (float)s);
                    Shape(g, 0xE2592B, 0, -9, -1, -5, 0.8, 5, 0.8, 9, -1, 7.5, 5.6, 3.6, 7.5, 0, 7.5, -3.6, 7.5, -7.5, 5.6, -9, -1);
                    for (int i = -2; i <= 2; i++) Dot(g, 0xFFD166, i * 2.6, 3.2, 0.6);
                });
            }

            void Fireworks(double start, int n)
            {
                for (int i = 0; i < n; i++)
                {
                    double q = t - start - i * (Length - 1.8 - start) / n, x = w * (0.1 + 0.8 * Rnd(i, 1)), y = 14 + 28 * Rnd(i, 2), size = 19 + 13 * Rnd(i, 3);
                    if (q < 0 || q > 2.4) continue;
                    if (q < 0.7) { double u = q / 0.7, now = 92 + (y - 92) * u * (2 - u); for (int j = 0; j < 7; j++) Glow(x, now + j * 1.3, 0.6 - j * 0.06, 0xFFE9A8, 240 - j * 30); continue; }
                    double p = (q - 0.7) / 1.7, r = size * (1 - Math.Exp(-4 * p)), fade = 255 * (1 - p * p);
                    if (p < 0.15) Glow(x, y, size * 0.5, 0xFFFFFF, 150 * (1 - p / 0.15));
                    for (int j = 0; j < 40; j++)
                    {
                        bool inner = j % 5 < 2;
                        double a = j * Tau / 40, d = inner ? r * 0.55 : r, dx = Math.Cos(a) * d, dy = Math.Sin(a) * d + 7 * p * p;
                        int c = Party[(i + (inner ? 2 : 0)) % Party.Length];
                        using (Pen q2 = new Pen(Color.FromArgb((int)(fade * 0.6), C(c)), 0.4f)) g.DrawLine(q2, P(x + dx * 0.68, y + dy * 0.72), P(x + dx, y + dy));
                        Glow(x + dx, y + dy, 0.85, c, fade);
                    }
                }
            }

            /// <summary>Holi: clouds of colour thrown into the air.</summary>
            void Powder(int n)
            {
                Sky(0x33243F);
                for (int i = 0; i < n; i++)
                {
                    double q = t - 0.3 - i * 0.27, x = w * (0.06 + 0.88 * Rnd(i, 1)), y = 18 + 52 * Rnd(i, 2);
                    if (q < 0) continue;
                    double p = Math.Min(1, q / 3.6), r = 1 - Math.Exp(-7 * p);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(120 * (1 - p)), C(Party[i % Party.Length]))))
                        for (int j = 0; j < 9; j++)
                        {
                            double a = j * 0.7 + i, far = (3 + 9 * Rnd(j, i + 9)) * r, s = (4 + 5 * Rnd(j, i + 5)) * (0.2 + 0.8 * r);
                            g.FillEllipse(b, (float)(x + Math.Cos(a) * far - s), (float)(y + Math.Sin(a) * far * 0.8 + 8 * p - s), (float)(2 * s), (float)(2 * s));
                        }
                    for (int j = 0; j < 14; j++) { double a = j * 0.45 + i, d = (12 + 14 * Rnd(j, i)) * r; Glow(x + Math.Cos(a) * d, y + Math.Sin(a) * d + 16 * p * p, 0.7, Party[i % Party.Length], 255 * (1 - p)); }
                }
            }
        }
    }

    /// <summary>A picture in Settings that does something after a few clicks (the festival's, and the logo in About): a faint ring under
    /// the pointer, and at each click a small shake and how many are left. Three seconds without a click start the count again.</summary>
    internal sealed class ClickPicture : PictureBox
    {
        const float Room = 0.095f;          // free on each side of the picture, for the ring and the shake
        public Action Reached;
        public int Needed = 3;
        public string Caught;               // said once, when the pointer passes over without a click
        bool clicked;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15 };
        readonly System.Diagnostics.Stopwatch shake = new System.Diagnostics.Stopwatch(), pause = new System.Diagnostics.Stopwatch();
        readonly ToolTip left = new ToolTip();
        int clicks, power;
        bool over;

        public ClickPicture()
        {
            Cursor = Cursors.Hand;
            timer.Tick += (s, e) => { if (shake.ElapsedMilliseconds >= Lasts) timer.Stop(); Invalidate(); };
        }

        int Lasts { get { return power == 1 ? 150 : 260; } }
        internal int Clicks { get { return clicks; } }
        internal string Hint { get { return left.GetToolTip(this); } }
        internal bool Shaking { get { return timer.Enabled; } }
        public int PictureSize { get { return (int)Math.Round(Width * (1 - 2 * Room)); } }

        public void Restart() { clicks = 0; timer.Stop(); left.Hide(this); }

        // MouseDown: Click skips quick second presses
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            clicked = true;
            clicks = clicks > 0 && pause.ElapsedMilliseconds > 3000 ? 1 : clicks + 1;
            pause.Restart();
            if (clicks >= Needed) { Restart(); Invalidate(); if (Reached != null) Reached(); return; }
            power = Math.Min(clicks, 2); shake.Restart(); timer.Start();
            Say(Needed - clicks == 1 ? Lang.T("1 more click") : string.Format(Lang.T("{0} more clicks"), Needed - clicks), e.Location);
        }

        void Say(string text, Point at)
        {
            left.Show(text, this, at.X + SystemInformation.CursorSize.Width / 2, at.Y + SystemInformation.CursorSize.Height / 2, 3000);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; clicked = false; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            over = false; left.Hide(this); Invalidate();
            if (Caught == null || clicked || !Visible) return;
            Say(Lang.T(Caught), PointToClient(Cursor.Position));
            Caught = null;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Image == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float size = PictureSize, at = (Width - size) / 2;
            if (over)
                using (GraphicsPath ring = AppIcon.Squircle(at - Width * 0.03f, size + Width * 0.06f, size * 0.5f))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(28, Theme.Link)))
                using (Pen p = new Pen(Color.FromArgb(120, Theme.Link), Math.Max(1f, Width / 60f))) { g.FillPath(b, ring); g.DrawPath(p, ring); }
            double now = timer.Enabled ? Math.Min(1, shake.ElapsedMilliseconds / (double)Lasts) : 1, wave = Math.Sin(now * Math.PI * (power == 1 ? 2 : 4)) * (1 - now);
            if (now >= 1 && Image.Width == (int)size) { g.DrawImage(Image, (int)at, (int)at, Image.Width, Image.Height); return; }        // still: pixel by pixel
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TranslateTransform(Width / 2f, Height / 2f);
            g.RotateTransform((float)(wave * (power == 1 ? 9 : 16)));
            float s = size * (float)(1 + (power == 1 ? 0.04 : 0.08) * Math.Sin(now * Math.PI));
            g.DrawImage(Image, -s / 2, -s / 2, s, s);
        }

        protected override void Dispose(bool disposing) { if (disposing) { timer.Dispose(); left.Dispose(); } base.Dispose(disposing); }
    }

    /// <summary>One picture in memory that a layered window shows again and again: no copy for every frame.</summary>
    internal sealed class LayeredPicture : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct INFO { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important, Colour; }
        [DllImport("gdi32.dll", SetLastError = true)] static extern IntPtr CreateDIBSection(IntPtr dc, ref INFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        readonly IntPtr handle;
        public readonly Bitmap Picture;

        public LayeredPicture(int w, int h)
        {
            INFO i = new INFO { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };       // minus = top line first
            IntPtr bits;
            handle = CreateDIBSection(IntPtr.Zero, ref i, 0, out bits, IntPtr.Zero, 0);
            if (handle == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            Picture = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
        }

        public void Show(Form f, Point at, byte alpha) { Layered.Apply(f, handle, Picture.Size, at, alpha); }
        public void Dispose() { Picture.Dispose(); Layered.Free(handle); }
    }
}
