using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace SnapMeasure
{
    internal enum Ornament
    {
        None, Lantern, Powder, Sprouts, Crescent, Egg, Water, Lotus, MoonLamp, FullMoon, OilLamp, Marigold, Candles, Hat,
        Firework, Crown, RicePot, Umbrella, Mask, Shamrock, RiceDumpling, Maypole, Sun, Stars, PaperStrips, FloatingLamp, FlowerCarpet, YellowFlower, Trident, Pumpkin, Turkey,
        Heart, Goblet, Wheat, Leaf, Apple, Pennant
    }

    internal sealed class Festival
    {
        public string Name, Text, Region, Greeting;
        public Ornament Icon;
        public int Days;                        // how long the icon shows (1–3)
        public Func<DateTime, bool> Starts;     // is this its first day?
    }

    /// <summary>Festivals from around the world: on their day the app's own icon gets a small decoration, and Settings → Festivals
    /// says what is celebrated and where. All worked out on this PC; captures, files and the exe's own icon never change.</summary>
    internal static partial class Festivals
    {
        /// <summary>The PC's date (the self-test sets its own).</summary>
        public static Func<DateTime> Today = () => DateTime.Today;

        public static bool Enabled { get { return Settings.GetBool("FestiveIcon", true); } }

        public static readonly Festival[] All =
        {
            F("New Year", Ornament.Firework, 1, d => Is(d, 1, 1), "Around the world", "Happy New Year!",
                "Marks the first day of the calendar year. People welcome midnight with fireworks, music, and good wishes."),
            F("Three Kings Day", Ornament.Crown, 1, d => Is(d, 1, 6), "Spain & Latin America", "Happy Three Kings Day!",
                "Remembers the three wise men who visited the baby Jesus. Children receive gifts, and families share a ring-shaped festive cake."),
            F("Pongal", Ornament.RicePot, 1, d => InTable(d, "2027-01-15 2028-01-15 2029-01-14 2030-01-14"), "South India, Sri Lanka & Malaysia", "Happy Pongal!",
                "A Tamil harvest festival giving thanks to the sun and nature. Families boil freshly harvested rice with milk until it overflows the pot."),
            F("Timkat", Ornament.Umbrella, 1, d => Is(d, 1, DateTime.IsLeapYear(d.Year) ? 20 : 19), "Ethiopia & Eritrea", "Happy Timkat!",
                "Celebrates the baptism of Jesus. Crowds gather in white robes for colourful processions, songs, and the blessing of water."),
            F("Lunar New Year", Ornament.Lantern, 2, d => Lunar(d, 1, 1), "East & Southeast Asia", "Happy Lunar New Year!",
                "Welcomes the new year on the lunar calendar. Families gather for a feast, watch dragon dances, and give children lucky money."),
            F("Valentine's Day", Ornament.Heart, 1, d => Is(d, 2, 14), "Around the world", "Happy Valentine's Day!",
                "A day to celebrate love, kindness, and friendship. People share handwritten cards, flowers, and sweet treats with people they care about."),
            F("Carnival", Ornament.Mask, 1, d => d == EasterDay(d.Year).AddDays(-47), "Brazil, Europe & the Caribbean", "Happy Carnival!",
                "A lively festival held right before the quiet weeks leading to Easter. Streets fill with music, dancing, parades, and colourful costumes."),
            F("Holi", Ornament.Powder, 1, d => InTable(d, "2027-03-22 2028-03-11 2029-03-01 2030-03-20"), "India & Nepal", "Happy Holi!",
                "The festival of colours that welcomes spring. People celebrate in the streets by throwing bright coloured powder and water."),
            F("St Patrick's Day", Ornament.Shamrock, 1, d => Is(d, 3, 17), "Ireland & worldwide", "Happy St Patrick's Day!",
                "Honours Ireland's patron saint and Irish heritage. People wear green and gather for parades filled with traditional Irish music."),
            F("Nowruz", Ornament.Sprouts, 1, d => NowruzDay(d), "Iran, Central Asia & Kurdish regions", "Happy Nowruz!",
                "Marks the new year on the first day of spring. Families grow fresh green sprouts and set a festive table together."),
            F("Eid al-Fitr", Ornament.Crescent, 2, d => Hijri(d, 10, 1), "Around the world", "Eid Mubarak!",
                "Celebrates the end of Ramadan, the month of fasting. Muslims gather for morning prayers, share sweets, and visit family and friends."),
            F("Easter", Ornament.Egg, 1, d => d == EasterDay(d.Year), "Around the world", "Happy Easter!",
                "A Christian festival celebrating the resurrection of Jesus and new life. People gather with family, share a special meal, and paint eggs."),
            F("Passover", Ornament.Goblet, 2, d => Nisan(d, 14), "Around the world", "Happy Passover!",
                "A Jewish spring festival celebrating freedom and family history. Loved ones gather for a special evening meal, tell stories, and share flatbread."),
            F("Songkran", Ornament.Water, 3, d => Is(d, 4, 13), "Thailand", "Happy Songkran!",
                "Marks the traditional Thai new year. People pour water over elders' hands as a blessing and splash each other in the streets."),
            F("Vaisakhi", Ornament.Wheat, 1, d => Is(d, 4, 14), "India, UK & Canada", "Happy Vaisakhi!",
                "The Sikh New Year and spring harvest celebration. Communities come together for colourful parades, music, and free shared meals."),
            F("Earth Day", Ornament.Leaf, 1, d => Is(d, 4, 22), "Around the world", "Happy Earth Day!",
                "A global day dedicated to caring for nature and our planet. People plant trees, clean up parks, and celebrate the outdoors."),
            F("Vesak", Ornament.Lotus, 1, d => InTable(d, "2027-05-20 2028-05-08 2029-05-27 2030-05-17"), "South & Southeast Asia", "Happy Vesak!",
                "Honours the birth, life, and teachings of the Buddha. People light lanterns, visit temples, and share food with those in need."),
            F("Dragon Boat Festival", Ornament.RiceDumpling, 1, d => Lunar(d, 5, 5), "China, Hong Kong & Taiwan", "Happy Dragon Boat Festival!",
                "A traditional summer festival held on the water. Teams race long dragon-headed boats, and people eat sticky rice wrapped in leaves."),
            F("Eid al-Adha", Ornament.MoonLamp, 2, d => Hijri(d, 12, 10), "Around the world", "Eid Mubarak!",
                "The festival of sacrifice, celebrating generosity and sharing. Families gather for prayers and share meals with neighbours and the poor."),
            F("Midsummer", Ornament.Maypole, 2, d => d.Month == 6 && d.Day >= 19 && d.Day <= 25 && d.DayOfWeek == DayOfWeek.Friday, "Sweden & Finland", "Happy Midsummer!",
                "Celebrates the longest, brightest days of the year. People wear flower crowns, dance around flower-covered poles, and light lakeside bonfires."),
            F("Inti Raymi", Ornament.Sun, 1, d => Is(d, 6, 24), "Peru", "Happy Inti Raymi!",
                "The ancient Inca festival of the sun held in Cusco. Performers fill the city with traditional music, dances, and colourful Andean dress."),
            F("Matariki", Ornament.Stars, 1, d => InTable(d, "2027-06-25 2028-07-14 2029-07-06 2030-06-21 2031-07-11 2032-07-02 2033-06-24 2034-07-07 2035-06-29"), "New Zealand", "Happy Matariki!",
                "The Māori new year, marked by the return of the Matariki stars. Communities gather to remember the past, share food, and look ahead."),
            F("Tanabata", Ornament.PaperStrips, 1, d => Is(d, 7, 7), "Japan", "Happy Tanabata!",
                "Japan's summer star festival. People write their wishes on strips of coloured paper and hang them on bamboo branches."),
            F("Obon", Ornament.FloatingLamp, 3, d => Is(d, 8, 13), "Japan", "Peaceful Obon!",
                "A summer holiday welcoming back the spirits of ancestors. Families visit graves, light lanterns, and join traditional Bon dances."),
            F("Onam", Ornament.FlowerCarpet, 1, d => InTable(d, "2027-09-12 2028-09-01 2029-08-22 2030-09-09"), "Kerala, India", "Happy Onam!",
                "Kerala's annual harvest festival welcoming the legendary King Mahabali. Homes display floral carpets, and families share a grand feast on banana leaves."),
            F("Ethiopian New Year", Ornament.YellowFlower, 1, d => Is(d, 9, DateTime.IsLeapYear(d.Year + 1) ? 12 : 11), "Ethiopia", "Happy Enkutatash!",
                "Marks the new year as the rainy season ends and flowers bloom. Children sing songs and hand out bright yellow daisies."),
            F("Rosh Hashanah", Ornament.Apple, 3, d => Hebrew(d.AddDays(1), 1, 1), "Around the world", "Shana Tova!",
                "The Jewish New Year, a time for fresh starts and reflection. Families gather for festive meals and dip apples in honey for a sweet year ahead."),
            F("Oktoberfest", Ornament.Pennant, 2, d => d.Month == 9 && d.Day >= 16 && d.Day <= 22 && d.DayOfWeek == DayOfWeek.Saturday, "Germany & worldwide", "Happy Oktoberfest!",
                "Bavaria's famous autumn folk festival in Munich. Visitors enjoy traditional brass music, parades, pretzels, and colourful folk dress."),
            F("Mid-Autumn Festival / Chuseok", Ornament.FullMoon, 1, d => Lunar(d, 8, 15), "China, Korea & Vietnam", "Happy Mid-Autumn & Chuseok!",
                "A harvest celebration under the autumn full moon. Families reunite to honour their ancestors, light lanterns, and share mooncakes or sweet rice cakes."),
            F("Durga Puja / Navratri", Ornament.Trident, 3, d => InTable(d, "2027-10-07 2028-09-26 2029-10-14 2030-10-04"), "India, Bangladesh & Nepal", "Happy Durga Puja & Navratri!",
                "Honours the goddess Durga and the triumph of good over evil. Cities come alive with decorated shrines, music, and traditional dance."),
            F("Halloween", Ornament.Pumpkin, 1, d => Is(d, 10, 31), "USA, Canada, UK & Ireland", "Happy Halloween!",
                "A playful autumn celebration at the end of October. People carve glowing pumpkin lanterns, and children in costumes collect sweets."),
            F("Day of the Dead", Ornament.Marigold, 2, d => Is(d, 11, 1), "Mexico", "Happy Día de Muertos!",
                "A warm day to remember loved ones who have passed away. Families build altars with photos, candles, favourite foods, and orange marigolds."),
            F("Diwali", Ornament.OilLamp, 1, d => InTable(d, "2027-10-29 2028-10-17 2029-11-05 2030-10-26"), "India, Nepal & worldwide", "Happy Diwali!",
                "The festival of lights, celebrating goodness over darkness. Homes glow with small oil lamps, and families share sweets and fireworks."),
            F("Thanksgiving", Ornament.Turkey, 1, d => d.Month == 11 && d.DayOfWeek == DayOfWeek.Thursday && d.Day >= 22 && d.Day <= 28, "USA", "Happy Thanksgiving!",
                "A harvest holiday focused on gratitude and family. Loved ones gather around the table to share a traditional meal together."),
            F("Hanukkah", Ornament.Candles, 2, d => Hebrew(d, 3, 24), "Around the world", "Happy Hanukkah!",
                "The eight-day Jewish festival of lights. Each evening, families light one more candle and share warm fried treats."),
            F("Christmas", Ornament.Hat, 1, d => Is(d, 12, 25), "Around the world", "Merry Christmas!",
                "Celebrates the birth of Jesus and the winter holiday season. Families decorate trees, share a festive meal, and exchange gifts."),
        };

        static Festival F(string name, Ornament icon, int days, Func<DateTime, bool> starts, string region, string greeting, string text)
        {
            Festival f = new Festival(); f.Name = name; f.Icon = icon; f.Days = days; f.Starts = starts; f.Region = region; f.Greeting = greeting; f.Text = text;
            return f;
        }

        // ---------------- dates ----------------
        static bool Is(DateTime d, int month, int day) { return d.Month == month && d.Day == day; }

        // shortcut: the Indian dates and Vesak are listed to 2030 and Matariki to 2035; after that these stay silent – add years here
        static bool InTable(DateTime d, string days) { return days.Contains(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); }

        static bool Within(Calendar c, DateTime d) { return d >= c.MinSupportedDateTime && d <= c.MaxSupportedDateTime; }

        static readonly EastAsianLunisolarCalendar chinese = new ChineseLunisolarCalendar(), korean = new KoreanLunisolarCalendar();
        static readonly UmAlQuraCalendar hijri = new UmAlQuraCalendar();
        static readonly HebrewCalendar hebrew = new HebrewCalendar();
        static readonly PersianCalendar persian = new PersianCalendar();

        static bool Lunar(DateTime d, int month, int day)
        {
            EastAsianLunisolarCalendar c = Lang.Korean ? korean : chinese;       // Korea's new moon can fall a day later (Lunar New Year 2027, 2028)
            if (!Within(c, d) || c.GetDayOfMonth(d) != day) return false;
            int m = c.GetMonth(d), leap = c.GetLeapMonth(c.GetYear(d), c.GetEra(d));
            if (leap > 0 && m == leap) return false;            // the extra month repeats the one before it
            return (leap > 0 && m > leap ? m - 1 : m) == month;
        }

        static bool Hijri(DateTime d, int month, int day) { return Within(hijri, d) && hijri.GetMonth(d) == month && hijri.GetDayOfMonth(d) == day; }
        // Jewish festivals begin in the evening: each one starts here on the day before its first calendar day
        static bool Hebrew(DateTime d, int month, int day) { return Within(hebrew, d) && hebrew.GetMonth(d) == month && hebrew.GetDayOfMonth(d) == day; }
        static bool Nisan(DateTime d, int day) { return Within(hebrew, d) && Hebrew(d, hebrew.IsLeapYear(hebrew.GetYear(d)) ? 8 : 7, day); }      // a leap year has a month more before it
        static bool NowruzDay(DateTime d) { return Within(persian, d) && persian.GetMonth(d) == 1 && persian.GetDayOfMonth(d) == 1; }

        /// <summary>Easter Sunday of the western churches (the usual Gregorian rule).</summary>
        static DateTime EasterDay(int y)
        {
            int a = y % 19, b = y / 100, c = y % 100, h = (19 * a + b - b / 4 - (b - (b + 8) / 25 + 1) / 3 + 15) % 30,
                l = (32 + 2 * (b % 4) + 2 * (c / 4) - h - c % 4) % 7, m = (a + 11 * h + 22 * l) / 451, n = h + l - 7 * m + 114;
            return new DateTime(y, n / 31, n % 31 + 1);
        }

        /// <summary>What is celebrated on a day. A festival that begins that day comes first: its icon is the one shown.</summary>
        public static List<Festival> On(DateTime day)
        {
            List<Festival> r = new List<Festival>();
            for (int back = 0; back < 3; back++)
                foreach (Festival f in All)
                    if (back < f.Days && f.Starts(day.Date.AddDays(-back))) r.Add(f);
            return r;
        }

        /// <summary>The next day after 'day' on which a festival begins.</summary>
        public static DateTime Next(DateTime day)
        {
            DateTime d = day.Date.AddDays(1);
            while (!Array.Exists(All, f => f.Starts(d))) d = d.AddDays(1);        // New Year ends the search at the latest
            return d;
        }

        /// <summary>Every festival once, in the order of its first day: those of today, then what comes next. One that has no date any more
        /// (see InTable) stands at the end with DateTime.MaxValue.</summary>
        public static List<KeyValuePair<DateTime, Festival>> Round(DateTime day)
        {
            List<KeyValuePair<DateTime, Festival>> r = new List<KeyValuePair<DateTime, Festival>>();
            List<Festival> left = new List<Festival>(All);
            for (int i = -2; i <= 400 && left.Count > 0; i++)
                foreach (Festival f in left.FindAll(x => i + x.Days > 0 && x.Starts(day.Date.AddDays(i)))) { r.Add(new KeyValuePair<DateTime, Festival>(day.Date.AddDays(i), f)); left.Remove(f); }
            foreach (Festival f in left) r.Add(new KeyValuePair<DateTime, Festival>(DateTime.MaxValue, f));
            return r;
        }

        /// <summary>A date in the app's language, without the weekday: "25 December 2026".</summary>
        public static string DateText(DateTime d)
        {
            string c = Lang.Code;
            return c == "ko" ? d.ToString("yyyy'년 'M'월 'd'일'", CultureInfo.InvariantCulture) : c == "ja" || c == "zh" ? d.ToString("yyyy'年'M'月'd'日'", CultureInfo.InvariantCulture)
                : c == "es" ? d.ToString("d 'de' MMMM 'de' yyyy", CultureInfo.GetCultureInfo("es-ES")) : d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        }

        public static string Names(List<Festival> list) { return string.Join(" · ", list.ConvertAll(f => Lang.T(f.Name)).ToArray()); }

        static DateTime seenDay;
        static string seenLang;       // the date can depend on the language, see Lunar
        static List<Festival> seen;
        /// <summary>Today's festivals; none while the festive icon is switched off.</summary>
        public static List<Festival> Now()
        {
            if (!Enabled) return new List<Festival>();
            DateTime t = Today();
            if (seen == null || seenDay != t || seenLang != Lang.Code) { seen = On(t); seenDay = t; seenLang = Lang.Code; }
            return seen;
        }

        public static Ornament NowIcon { get { List<Festival> n = Now(); return n.Count == 0 ? Ornament.None : n[0].Icon; } }

        // ---------------- drawings (the logo's 64 × 64 grid; the arrow leaves two corners free: what hangs, falls or shines
        // goes to the top left, what stands on the ground to the bottom right, the hat and the crown sit on the top left corner, the mask in the middle) ----------------
        static readonly Ornament[] Above = { Ornament.Lantern, Ornament.Powder, Ornament.Crescent, Ornament.MoonLamp, Ornament.FullMoon, Ornament.Firework,
            Ornament.Umbrella, Ornament.Sun, Ornament.Stars, Ornament.Heart, Ornament.Leaf, Ornament.Pennant };
        [ThreadStatic] static bool alone;       // drawn without the logo (FestiveScene.cs): no dark edge round it
        static readonly Color Gap = Color.FromArgb(0x22, 0x22, 0x1F);       // the logo's own dark, keeps the ornament clear of the brackets

        static PointF P(double x, double y) { return new PointF((float)x, (float)y); }
        static Color C(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }
        static void Fill(Graphics g, int rgb, GraphicsPath p) { using (SolidBrush b = new SolidBrush(C(rgb))) g.FillPath(b, p); }
        static void Dot(Graphics g, int rgb, double x, double y, double r) { Oval(g, rgb, x - r, y - r, 2 * r, 2 * r); }
        static void Oval(Graphics g, int rgb, double x, double y, double w, double h) { using (SolidBrush b = new SolidBrush(C(rgb))) g.FillEllipse(b, (float)x, (float)y, (float)w, (float)h); }
        static void Box(Graphics g, int rgb, double x, double y, double w, double h) { using (SolidBrush b = new SolidBrush(C(rgb))) g.FillRectangle(b, (float)x, (float)y, (float)w, (float)h); }

        static void Line(Graphics g, int rgb, double w, double x, double y, double x2, double y2) { using (Pen p = new Pen(C(rgb), (float)w)) { p.StartCap = p.EndCap = LineCap.Round; g.DrawLine(p, P(x, y), P(x2, y2)); } }
        static void HalfOval(Graphics g, int rgb, float x, float y, float w, float h) { using (GraphicsPath p = new GraphicsPath()) { p.AddArc(x, y, w, h, 180, 180); p.CloseFigure(); Fill(g, rgb, p); } }
        static void Poly(Graphics g, int rgb, float gap, params double[] v)
        {
            PointF[] s = new PointF[v.Length / 2];
            for (int i = 0; i < s.Length; i++) s[i] = P(v[2 * i], v[2 * i + 1]);
            using (GraphicsPath p = new GraphicsPath()) { p.AddPolygon(s); if (gap > 0) Cut(g, p, gap); Fill(g, rgb, p); }
        }

        static void Cut(Graphics g, GraphicsPath p, float w)
        {
            if (alone) return;
            using (Pen q = new Pen(Gap, w)) { q.LineJoin = LineJoin.Round; g.DrawPath(q, p); }
            using (SolidBrush b = new SolidBrush(Gap)) g.FillPath(b, p);
        }
        static void CutOval(Graphics g, float x, float y, float w, float h) { using (GraphicsPath p = new GraphicsPath()) { p.AddEllipse(x, y, w, h); Cut(g, p, 3); } }

        static void Star(Graphics g, int rgb, double x, double y, int points, double outer, double inner, float gap)
        {
            PointF[] s = new PointF[points * 2];
            for (int i = 0; i < s.Length; i++)
            {
                double a = -Math.PI / 2 + Math.PI * i / points, r = i % 2 == 0 ? outer : inner;
                s[i] = P(x + Math.Cos(a) * r, y + Math.Sin(a) * r);
            }
            using (GraphicsPath p = new GraphicsPath()) { p.AddPolygon(s); if (gap > 0) Cut(g, p, gap); Fill(g, rgb, p); }
        }

        /// <summary>A crescent: circle (x, y, r) without the circle r2 whose middle lies 'dist' away towards 'dir' degrees.</summary>
        static void Moon(Graphics g, int rgb, double x, double y, double r, double dir, double dist, double r2, float gap)
        {
            double u = dir * Math.PI / 180, bx = x + Math.Cos(u) * dist, by = y + Math.Sin(u) * dist;
            double a = Math.Acos((dist * dist + r * r - r2 * r2) / (2 * dist * r)) * 180 / Math.PI, f = Math.Acos((dist * dist + r2 * r2 - r * r) / (2 * dist * r2)) * 180 / Math.PI;
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddArc((float)(x - r), (float)(y - r), (float)(2 * r), (float)(2 * r), (float)(dir + a), (float)(360 - 2 * a));
                p.AddArc((float)(bx - r2), (float)(by - r2), (float)(2 * r2), (float)(2 * r2), (float)(dir + 180 + f), (float)(-2 * f));
                p.CloseFigure();
                if (gap > 0) Cut(g, p, gap);
                Fill(g, rgb, p);
            }
        }

        static GraphicsPath Curve(params double[] v)        // start point, then three points per curve
        {
            PointF[] p = new PointF[v.Length / 2];
            for (int i = 0; i < p.Length; i++) p[i] = P(v[2 * i], v[2 * i + 1]);
            GraphicsPath g = new GraphicsPath(); g.AddBeziers(p); g.CloseFigure();
            return g;
        }
        static void Shape(Graphics g, int rgb, float gap, params double[] v) { using (GraphicsPath p = Curve(v)) { if (gap > 0) Cut(g, p, gap); Fill(g, rgb, p); } }

        static void Turned(Graphics g, double x, double y, double angle, Action draw)
        {
            GraphicsState z = g.Save();
            g.TranslateTransform((float)x, (float)y); g.RotateTransform((float)angle);
            draw();
            g.Restore(z);
        }

        /// <summary>Draws an ornament over the logo. 'few' = small icon: fewer, bolder parts.</summary>
        public static void Draw(Graphics g, Ornament kind, bool few)
        {
            if (kind == Ornament.None) return;
            GraphicsState all = g.Save();
            if (alone) { }
            else if (kind == Ornament.Crown) { g.TranslateTransform(21.5f, 24); g.RotateTransform(-24); g.ScaleTransform(0.74f, 0.74f); g.TranslateTransform(-45, -56); }
            else if (kind != Ornament.Hat)
            {
                int up = kind == Ornament.Mask ? 12 : kind == Ornament.Water || kind == Ornament.PaperStrips ? 20 : Array.IndexOf(Above, kind) >= 0 ? 24 : 0;     // fours: whole pixels at 16 px
                g.TranslateTransform(-up, -up);
                g.TranslateTransform(4.2f, 4.2f); g.ScaleTransform(0.9f, 0.9f);
            }
            switch (kind)
            {
                case Ornament.Lantern:
                    CutOval(g, 27, 27, 36, 28);
                    Oval(g, 0xE5322D, 28, 28, 34, 26);
                    if (!few) using (Pen p = new Pen(C(0xB3201D), 1.6f)) { g.DrawEllipse(p, 36, 28.5f, 18, 25); g.DrawLine(p, 45, 29, 45, 53); }
                    Box(g, 0xFFCF4A, 37, 25, 16, 5); Box(g, 0xFFCF4A, 37, 52, 16, 5); Box(g, 0xFFCF4A, 43.4, 57, 3.2, 6); Box(g, 0xFFCF4A, 43.8, 20, 2.4, 5);
                    break;
                case Ornament.Powder:
                    CutOval(g, 27, 27, 36, 36);
                    Dot(g, 0xFF3D8B, 38, 38, 10.5); Dot(g, 0xFFC93C, 53, 39, 9.5); Dot(g, 0x35C4F0, 50, 53, 10); Dot(g, 0x5BD66B, 36, 53, 8.5);
                    if (!few) { Dot(g, 0xFF3D8B, 45, 26, 2.6); Dot(g, 0xFFC93C, 62, 48, 2.2); Dot(g, 0x5BD66B, 27, 46, 2.4); Dot(g, 0xA66BFF, 44, 45, 5); Dot(g, 0x35C4F0, 60, 61, 2); }
                    break;
                case Ornament.Sprouts:
                    CutOval(g, 27, 24, 36, 38);
                    for (int i = 0; i < (few ? 3 : 7); i++)
                    {
                        double t = few ? i - 1 : (i - 3) / 3.0;       // -1 … 1 across the bowl
                        int green = few || i % 2 == 0 ? 0x5BD66B : 0x2FA84F;
                        Turned(g, 45 + t * 8, 52, t * 26, () => Shape(g, green, 0, -3.4, 0, -4, -12, -2, -20, 0, few ? -27 : -28, 2, -20, 4, -12, 3.4, 0));
                    }
                    Shape(g, 0xE2592B, 0, 28, 49, 36, 51, 54, 51, 62, 49, 60, 58, 54, 62, 45, 62, 36, 62, 30, 58, 28, 49);
                    break;
                case Ornament.Crescent:
                    Moon(g, 0xFFD966, 43.5, 44.5, 17, -30, 10, 14, 4);
                    if (!few) Star(g, 0xFFF3C4, 53, 39, 5, 7.5, 3.1, 0);        // in a few pixels a star turns into a cross
                    break;
                case Ornament.Egg:
                    using (GraphicsPath e = Curve(45, 24, 54, 24, 60, 37, 60, 46, 60, 56, 53, 63, 45, 63, 37, 63, 30, 56, 30, 46, 30, 37, 36, 24, 45, 24))
                    {
                        Cut(g, e, 5); Fill(g, 0x6EC6FF, e);
                        GraphicsState z = g.Save();
                        g.SetClip(e, CombineMode.Intersect);
                        Box(g, 0xFFD966, 28, few ? 40 : 39, 34, few ? 9 : 7);
                        if (!few)
                        {
                            for (int i = 0; i < 5; i++) Dot(g, 0xFF5A7A, 32 + i * 6.5, 42.5, 2);
                            Box(g, 0xFF5A7A, 28, 51, 34, 3); Box(g, 0xFFFFFF, 28, 32, 34, 2.4);
                        }
                        g.Restore(z);
                    }
                    break;
                case Ornament.Water:
                    Shape(g, 0x35B6F5, 5, 42, 23, 48, 33, 56, 40, 56, 48, 56, 57, 50, 62, 42, 62, 34, 62, 28, 57, 28, 48, 28, 40, 36, 33, 42, 23);
                    Shape(g, 0xD9F3FF, 0, 33.5, 47, 33.5, 53, 37, 57, 42, 57, 39, 55, 37, 52, 37, 47, 37, 45, 33.5, 45, 33.5, 47);
                    if (!few) { Shape(g, 0x8ADBFF, 3, 58, 24, 60, 28, 62.5, 30, 62.5, 33, 62.5, 39, 53.5, 39, 53.5, 33, 53.5, 30, 56, 28, 58, 24); }
                    break;
                case Ornament.Lotus:
                    CutOval(g, 26, 29, 38, 32);
                    if (few)
                    {
                        // three broad petals
                        foreach (int a in new int[] { -52, 52, 0 })
                            Turned(g, 45, 60, a, () => Shape(g, a == 0 ? 0xFFC2DC : 0xF0609F, a == 0 ? 2 : 0, 0, 0, -13, -8, -10, -20, 0, a == 0 ? -31 : -24, 10, -20, 13, -8, 0, 0));
                        break;
                    }
                    foreach (int a in new int[] { -78, 78, -40, 40, 0 })
                    {
                        int pink = Math.Abs(a) > 50 ? 0xE85A9B : a == 0 ? 0xFFC2DC : 0xFF8FBF;
                        Turned(g, 45, 58, a, () => Shape(g, pink, 0, 0, 0, -9, -8, -8, Math.Abs(a) > 50 ? -16 : -20, 0, a == 0 ? -31 : Math.Abs(a) > 50 ? -20 : -25, 8, Math.Abs(a) > 50 ? -16 : -20, 9, -8, 0, 0));
                    }
                    Oval(g, 0x3FB068, 31, 57, 28, 4.5);
                    break;
                case Ornament.MoonLamp:
                    if (!few) Moon(g, 0xFFD966, 34, 33, 9, -30, 5, 7.6, 4);
                    using (GraphicsPath b = new GraphicsPath())
                    {
                        b.AddPolygon(new PointF[] { P(38, 38), P(56, 38), P(61, 48), P(55, 59), P(39, 59), P(33, 48) });
                        Cut(g, b, 5); Fill(g, 0x1FA79B, b);
                    }
                    Shape(g, 0xFFCF4A, 0, 36, 39, 38, 31, 43, 29, 47, 24, 51, 29, 56, 31, 58, 39, 50, 39, 44, 39, 36, 39);
                    Shape(g, 0xFFF1A8, 0, 47, 41, 52, 45, 52, 53, 47, 56, 42, 53, 42, 45, 47, 41);
                    Box(g, 0xFFCF4A, 38, 58, 18, 5);
                    break;
                case Ornament.FullMoon:
                    CutOval(g, 26, 26, 38, 38);
                    Dot(g, 0xFFE9A8, 45, 45, 18);
                    Dot(g, 0xEBCB78, 39, 40, few ? 4.5 : 4); Dot(g, 0xEBCB78, 50, 51, few ? 5 : 4.6);
                    if (!few) { Dot(g, 0xEBCB78, 51, 37, 2.4); Dot(g, 0xEBCB78, 39, 53, 2.2); }
                    break;
                case Ornament.OilLamp:
                    CutOval(g, 27, 25, 36, 38);
                    Shape(g, 0xFF9F1C, 0, 45, 24, 53, 34, 52, 43, 45, 44, 38, 43, 37, 34, 45, 24);
                    Shape(g, 0xFFF1A8, 0, 45, 31, 49, 36, 49, 42, 45, 43, 41, 42, 41, 36, 45, 31);
                    Shape(g, 0xE2592B, 0, 27, 46, 35, 49, 55, 49, 63, 46, 60, 59, 52, 62, 45, 62, 38, 62, 30, 59, 27, 46);
                    if (!few) for (int i = 0; i < 4; i++) Dot(g, 0xFFD166, 37 + i * 5.6, 53, 1.4);
                    break;
                case Ornament.Marigold:
                    CutOval(g, 26, 26, 38, 38);
                    int n = few ? 8 : 12;
                    for (int i = 0; i < n; i++) { double a = Math.PI * 2 * i / n; Dot(g, 0xFF8A1F, 45 + Math.Cos(a) * 13, 45 + Math.Sin(a) * 13, few ? 6 : 4.8); }
                    Dot(g, 0xFF8A1F, 45, 45, 12);
                    if (!few) for (int i = 0; i < 9; i++) { double a = Math.PI * 2 * i / 9; Dot(g, 0xFFB02E, 45 + Math.Cos(a) * 7, 45 + Math.Sin(a) * 7, 3.6); }
                    Dot(g, few ? 0xFFD75A : 0xC9540C, 45, 45, few ? 6 : 3.6);
                    break;
                case Ornament.Candles:
                    CutOval(g, 25, 24, 40, 40);
                    int half = few ? 1 : 4;             // nine candles, the helper in the middle; a small icon has room for three
                    double step = few ? 13.3 : 4.2, wide = few ? 8.8 : 2.4, mid = few ? 44.2 : 45;      // few: whole pixels at 16 px
                    for (int i = -half; i <= half; i++)
                    {
                        double x = mid + i * step, top = i == 0 ? 34 : 39;
                        Box(g, i == 0 ? 0xFFFFFF : 0x8CC8FF, x - wide / 2, top, wide, 57 - top);
                        Oval(g, 0xFFB52E, x - wide * (few ? 0.5 : 0.6), top - (few ? 9 : 5.5), wide * (few ? 1 : 1.2), few ? 8 : 5);
                    }
                    Box(g, 0xFFCF4A, 27, 56, 36, few ? 5.5 : 4);
                    break;
                case Ornament.Firework:
                    CutOval(g, 26, 26, 38, 38);
                    double mx = few ? 46.4 : 45;          // few: the straight rays lie on whole pixels at 16 px
                    for (int i = 0; i < 8; i++)
                    {
                        double a = Math.PI * i / 4, u = Math.Cos(a), v = Math.Sin(a);
                        int c = i % 2 == 0 ? 0xFFC93C : 0xFF4F8B;
                        Line(g, c, few ? 5 : 2.8, mx + u * 6, mx + v * 6, mx + u * (few ? 15 : 13), mx + v * (few ? 15 : 13));
                        if (!few) { Dot(g, c, 45 + u * 18, 45 + v * 18, 2); Dot(g, 0x6EC6FF, 45 + Math.Cos(a + 0.39) * 15, 45 + Math.Sin(a + 0.39) * 15, 1.6); }
                    }
                    break;
                case Ornament.Crown:
                    Poly(g, 0xFFC93C, 5, 28, 35, 37, 44, 45, 27, 53, 44, 62, 35, 59, 61, 31, 61);
                    Dot(g, 0xE5322D, 45, 27, few ? 4 : 3); Dot(g, 0x35B6F5, 28.5, 35, few ? 3.5 : 2.6); Dot(g, 0x35B6F5, 61.5, 35, few ? 3.5 : 2.6);
                    if (!few) { Box(g, 0xE08F14, 31, 53, 28, 5); Dot(g, 0xE5322D, 45, 55.5, 2); Dot(g, 0x3FB068, 37, 55.5, 1.7); Dot(g, 0x3FB068, 53, 55.5, 1.7); }
                    break;
                case Ornament.RicePot:
                    CutOval(g, 26, 25, 38, 38);
                    Oval(g, 0xC0592B, 28, 36, 34, 27);
                    if (!few) { Box(g, 0xFFD166, 31, 50, 28, 2.4); for (int i = 0; i < 4; i++) Dot(g, 0xFFD166, 36 + i * 6, 56, 1.4); }
                    Box(g, 0xE27B45, 31, 36, 28, 5);
                    Dot(g, 0xFFFFFF, 37, 33, 5.5); Dot(g, 0xFFFFFF, 45, 30, 6.5); Dot(g, 0xFFFFFF, 53, 33, 5.5);
                    Line(g, 0xFFFFFF, few ? 5 : 4, 34.5, 35, 34.5, 47);
                    if (!few) Line(g, 0xFFFFFF, 3.4, 54, 35, 54, 43);
                    break;
                case Ornament.Umbrella:
                    CutOval(g, 26, 24, 38, 40);
                    Line(g, 0xFFF1A8, few ? 4.5 : 2.6, 45, 42, 45, 61);
                    HalfOval(g, 0xE5322D, 26, 28, 38, 36);
                    HalfOval(g, 0xFFC93C, 38, 28, 14, 36);
                    if (!few) { HalfOval(g, 0x3FB068, 41.5f, 28, 7, 36); for (int i = 0; i < 9; i++) Dot(g, 0xFFD166, 28 + i * 4.25, 47, 1.7); }
                    Dot(g, 0xFFD166, 45, 27, few ? 3.5 : 2.4);
                    break;
                case Ornament.Mask:
                    CutOval(g, 26, 32, 38, 29);
                    if (!few) { Line(g, 0x35C4F0, 4, 55, 36, 61, 26); Line(g, 0x5BD66B, 4, 45, 36, 45, 25); }
                    Line(g, 0xFFC93C, few ? 6 : 4, 50, 36, 54, few ? 27 : 24);
                    Shape(g, 0xA45CFF, few ? 5 : 3, 45, 40, 40, 33, 30, 33, 27, 37, 26, 47, 30, 57, 37, 57, 41, 57, 43, 52, 45, 50, 47, 52, 49, 57, 53, 57, 60, 57, 64, 47, 63, 37, 60, 33, 50, 33, 45, 40);
                    Oval(g, 0x22221F, 31, 41, 10, few ? 8 : 6.5); Oval(g, 0x22221F, 49, 41, 10, few ? 8 : 6.5);
                    if (!few) { Dot(g, 0xFFC93C, 45, 43.5, 1.8); Dot(g, 0xFFC93C, 36, 37.5, 1.3); Dot(g, 0xFFC93C, 54, 37.5, 1.3); }
                    break;
                case Ornament.Shamrock:
                    CutOval(g, 25, 25, 40, 38);
                    Line(g, 0x2FA84F, few ? 4.5 : 3.2, 45, 46, 49, 61);
                    foreach (int a in new int[] { -105, 105, 0 })
                        Turned(g, 45, 47, a, () => Shape(g, a == 0 ? 0x5BD66B : 0x3FBF5A, 0, 0, 0, -5, -4, -10, -8, -10, -13, -10, -19, -3, -20, 0, -15, 3, -20, 10, -19, 10, -13, 10, -8, 5, -4, 0, 0));
                    break;
                case Ornament.RiceDumpling:
                    Shape(g, 0x3E9E4F, 5, 45, 25, 50, 25, 63, 49, 63, 55, 63, 61, 58, 62, 45, 62, 32, 62, 27, 61, 27, 55, 27, 49, 40, 25, 45, 25);
                    Shape(g, 0x79CC6B, 0, 45, 25, 42, 34, 38, 50, 33, 61, 28, 60, 27, 58, 27, 55, 27, 49, 40, 25, 45, 25);
                    Line(g, 0xFFF1C9, few ? 4.5 : 2.4, 34, 45, 56, 45);
                    if (!few) { Line(g, 0xFFF1C9, 2.4, 45, 45, 51, 61); Dot(g, 0xE5322D, 45, 45, 3); }
                    break;
                case Ornament.Maypole:
                    CutOval(g, 25, 23, 40, 41);
                    Line(g, 0xC98A4B, few ? 4.5 : 3, 45, 26, 45, 62);
                    Line(g, 0x5BD66B, few ? 5 : 4, 31, 34, 59, 34);
                    using (Pen p = new Pen(C(0x5BD66B), few ? 4.5f : 3.4f)) { g.DrawEllipse(p, 28, 38, 11, 12); g.DrawEllipse(p, 51, 38, 11, 12); }
                    Dot(g, 0xFFD43B, 45, 26, few ? 4 : 3);
                    if (!few) foreach (int x in new int[] { 28, 39, 51, 62 }) { Dot(g, 0xFF6FA5, x, 44, 1.8); Dot(g, 0xFFFFFF, x, 34, 1.5); }
                    break;
                case Ornament.Sun:
                    CutOval(g, 25, 25, 40, 40);
                    Star(g, 0xFF8A1F, 45, 45, few ? 8 : 12, 20, 12, 0);
                    Dot(g, 0xFFD43B, 45, 45, few ? 11 : 12);
                    if (!few) { Dot(g, 0x8A4B12, 41, 43, 1.6); Dot(g, 0x8A4B12, 49, 43, 1.6); using (Pen p = new Pen(C(0x8A4B12), 1.6f)) g.DrawArc(p, 40, 42, 10, 9, 25, 130); }
                    break;
                case Ornament.Stars:
                    CutOval(g, 25, 25, 40, 40);
                    double[] st = few ? new double[] { 36, 35, 9, 55, 39, 8.5, 39, 55, 8.5 } : new double[] { 45, 32, 7, 33, 39, 5.5, 57, 39, 6, 45, 46, 5.5, 34, 53, 6, 56, 54, 6.5, 45, 60, 4.5 };
                    for (int i = 0; i < st.Length; i += 3) Star(g, i % 2 == 0 ? 0xE3F4FF : 0x7CC4FF, st[i], st[i + 1], 4, st[i + 2], st[i + 2] * (few ? 0.42 : 0.32), 0);
                    break;
                case Ornament.PaperStrips:
                    using (GraphicsPath b = new GraphicsPath()) { b.AddRectangle(new RectangleF(28, 25, 34, 36)); Cut(g, b, 5); }
                    Line(g, 0x3FBF5A, few ? 5 : 3.4, 29, 28, 61, 28);
                    Box(g, 0xFF6FA5, few ? 27.6 : 30, 34, few ? 8.8 : 7, 19); Box(g, 0xFFD43B, few ? 40.8 : 41.5, 34, few ? 8.8 : 7, 27); Box(g, 0x6EC6FF, few ? 54.2 : 53, 34, few ? 8.8 : 7, 16);
                    if (!few)
                    {
                        foreach (double x in new double[] { 33.5, 45, 56.5 }) Line(g, 0xFFFFFF, 1.2, x, 29, x, 35);
                        Turned(g, 38, 28, -35, () => Shape(g, 0x5BD66B, 0, 0, 0, -4, -3, -3, -8, 0, -11, 3, -8, 4, -3, 0, 0)); Turned(g, 51, 28, 35, () => Shape(g, 0x5BD66B, 0, 0, 0, -4, -3, -3, -8, 0, -11, 3, -8, 4, -3, 0, 0));
                    }
                    break;
                case Ornament.FloatingLamp:
                    using (GraphicsPath b = new GraphicsPath()) { b.AddRectangle(new RectangleF(29, 25, 32, 37)); Cut(g, b, 5); }
                    Box(g, 0xFFB545, 33, 28, 24, 25);
                    Oval(g, 0xFFF1A8, 38, 32, 14, 18);
                    Box(g, 0x9C4A24, 30, 25, 30, 5); Box(g, 0x9C4A24, 30, 50, 30, 5);
                    if (!few) { Box(g, 0x9C4A24, 32, 28, 2, 24); Box(g, 0x9C4A24, 56, 28, 2, 24); }
                    Line(g, 0x35B6F5, few ? 5 : 3.4, 28, 60, 62, 60);
                    break;
                case Ornament.FlowerCarpet:
                    CutOval(g, 25, 25, 40, 40);
                    if (!few) for (int i = 0; i < 14; i++) { double a = Math.PI * i / 7; Dot(g, i % 2 == 0 ? 0xFF8A1F : 0xFFC93C, 45 + Math.Cos(a) * 15.5, 45 + Math.Sin(a) * 15.5, 4); }
                    else Dot(g, 0xFF8A1F, 45, 45, 19);
                    Dot(g, 0xFFFFFF, 45, 45, few ? 14 : 13.5);
                    Dot(g, few ? 0xD6246E : 0x3FB068, 45, 45, few ? 9 : 11);
                    if (!few) { Star(g, 0xD6246E, 45, 45, 8, 10.5, 5.5, 0); Dot(g, 0xFFD43B, 45, 45, 3.6); }
                    break;
                case Ornament.YellowFlower:
                    CutOval(g, 26, 26, 38, 38);
                    if (!few) Turned(g, 45, 45, 158, () => Shape(g, 0x3FB068, 0, 0, 0, -5, -6, -4, -16, 0, -21, 4, -16, 5, -6, 0, 0));
                    int petals = few ? 5 : 8;
                    for (int i = 0; i < petals; i++)
                        Turned(g, 45, 45, i * 360.0 / petals, () => Shape(g, few || i % 2 == 0 ? 0xFFE03B : 0xFFD000, 0, 0, 0, few ? -12 : -7, -8, few ? -9 : -5, -17, 0, -19, few ? 9 : 5, -17, few ? 12 : 7, -8, 0, 0));
                    Dot(g, 0xB5651D, 45, 45, few ? 5.5 : 4.6);
                    break;
                case Ornament.Trident:
                    CutOval(g, 27, 22, 36, 42);
                    Line(g, 0xFFC93C, few ? 5 : 3.4, 45, 28, 45, 62);
                    using (Pen p = new Pen(C(0xFFC93C), few ? 5f : 3.4f)) { p.StartCap = p.EndCap = LineCap.Round; g.DrawBezier(p, 32, 29, 31, 46, 38, 47, 45, 47); g.DrawBezier(p, 58, 29, 59, 46, 52, 47, 45, 47); }
                    if (!few) { Poly(g, 0xFFC93C, 0, 45, 22, 49, 31, 41, 31); Poly(g, 0xFFC93C, 0, 32, 24, 35.5, 32, 28.5, 32); Poly(g, 0xFFC93C, 0, 58, 24, 61.5, 32, 54.5, 32); }
                    Box(g, 0xE5322D, few ? 40 : 41, 50, few ? 10 : 8, few ? 5 : 3.6);
                    break;
                case Ornament.Pumpkin:
                    CutOval(g, 25, 25, 40, 38);
                    Line(g, 0x3FB068, few ? 5 : 4, 45, 34, 47, 27);
                    Oval(g, 0xF08020, 26, 32, 21, 30); Oval(g, 0xF08020, 43, 32, 21, 30); Oval(g, 0xFF9A33, 35, 31, 20, 32);
                    Poly(g, 0x33200E, 0, 33, 46, 38, 38, 42, 46); Poly(g, 0x33200E, 0, 48, 46, 52, 38, 57, 46);
                    if (few) Box(g, 0x33200E, 36, 51, 18, 5);
                    else Poly(g, 0x33200E, 0, 33, 50, 39, 52, 41, 50.5, 43, 52.5, 47, 52.5, 49, 50.5, 51, 52, 57, 50, 52, 57, 45, 59, 38, 57);
                    break;
                case Ornament.Turkey:
                    CutOval(g, 25, 26, 40, 37);
                    int[] tail = { 0xE2592B, 0xFFB02E, 0xC23B22 };
                    int side = few ? 2 : 3;
                    for (int i = -side; i <= side; i++)
                        Turned(g, 45, 51, i * (few ? 40 : 27), () => Shape(g, tail[(i + 3) % 3], 0, 0, 0, few ? -10 : -7, -9, few ? -8 : -6, -20, 0, -20, few ? 8 : 6, -20, few ? 10 : 7, -9, 0, 0));
                    Oval(g, 0x7A4423, 36, 43, 18, 19);
                    Dot(g, 0xA8683C, 45, 42, few ? 6 : 5.5);
                    if (!few) { Dot(g, 0x22221F, 43, 41, 1.1); Dot(g, 0x22221F, 47, 41, 1.1); }
                    Poly(g, 0xFFD43B, 0, few ? 41 : 43, 43, few ? 49 : 47, 43, 45, few ? 50 : 47);
                    break;
                case Ornament.Heart:
                    g.TranslateTransform(7, 7); g.ScaleTransform(0.83f, 0.83f);
                    Shape(g, 0xE5322D, 5, 45, 62, 36, 55, 27, 48, 27, 38, 27, 30, 33, 26, 38, 26, 42, 26, 44, 29, 45, 31, 46, 29, 48, 26, 52, 26, 57, 26, 63, 30, 63, 38, 63, 48, 54, 55, 45, 62);
                    if (!few) Turned(g, 35, 34, -40, () => Oval(g, 0xFF9A96, -4, -2.4, 8, 4.8));
                    break;
                case Ornament.Goblet:
                    Shape(g, 0xFFC93C, 5, 31, 28, 31, 42, 37, 48, 45, 48, 53, 48, 59, 42, 59, 28, 59, 28, 31, 28, 31, 28);
                    using (GraphicsPath b = new GraphicsPath()) { b.AddEllipse(34, 56, 22, 7); Cut(g, b, 4); }
                    Box(g, 0xFFC93C, few ? 42 : 43.2, 46, few ? 6 : 3.6, 13); Oval(g, 0xFFC93C, 34, 56, 22, 7);
                    Oval(g, 0x9B1B3A, 31, few ? 24 : 24.5, 28, few ? 9 : 7);
                    if (!few) { Dot(g, 0xE5322D, 45, 40, 2.4); Dot(g, 0x35B6F5, 37.5, 38.5, 1.7); Dot(g, 0x35B6F5, 52.5, 38.5, 1.7); Oval(g, 0xFFE9A8, 38, 57, 14, 2); }
                    break;
                case Ornament.Wheat:
                    if (!alone) Line(g, 0x22221F, few ? 9 : 7, 40, 62, 46, 42);
                    Line(g, 0xE0A92E, few ? 4.5 : 2.6, 40, 62, 46, 42);
                    for (int i = few ? 1 : 0; i < 4; i++)
                        for (int way = -1; way <= 1; way += 2)
                            Turned(g, 42 + i * 1.7, 55 - i * (few ? 7.6 : 6.6), 16 + way * 38, () => Shape(g, i % 2 == 0 ? 0xFFC93C : 0xFFD75A, 3, 0, 0, few ? -5 : -4, -3, few ? -5 : -4, -9, 0, -13, few ? 5 : 4, -9, few ? 5 : 4, -3, 0, 0));
                    Turned(g, 48.6, 31, 16, () => Shape(g, 0xFFE27A, 3, 0, 1, -4, -2, -4, -7, 0, -11, 4, -7, 4, -2, 0, 1));
                    break;
                case Ornament.Leaf:
                    if (!alone) Line(g, 0x22221F, few ? 9 : 7, 43, 62, 44, 50);
                    Turned(g, 43, 52, 34, () => Shape(g, 0x5BD66B, 5, 0, 2, -11, -4, -10, -18, 0, -29, 10, -18, 11, -4, 0, 2));
                    Turned(g, 43, 55, -58, () => Shape(g, 0x3FBF5A, 4, 0, 1, -7, -3, -7, -12, 0, -18, 7, -12, 7, -3, 0, 1));
                    Line(g, 0x3FBF5A, few ? 4.5 : 3, 43, 62, 43.5, 52);
                    if (!few) Line(g, 0x2FA84F, 1.6, 43.5, 52, 55, 34);
                    break;
                case Ornament.Apple:
                    Shape(g, 0xE5322D, 5, 44, 35, 49, 30, 62, 31, 62, 44, 62, 55, 54, 63, 49, 62, 47, 61, 42, 61, 40, 62, 35, 63, 27, 55, 27, 44, 27, 31, 39, 30, 44, 35);
                    Line(g, 0x8A5230, few ? 4.5 : 2.6, 44, 35, 46, 27);
                    Turned(g, 46, 30, 62, () => Shape(g, 0x5BD66B, 0, 0, 0, -5, -4, -4, -9, 0, -13, 4, -9, 5, -4, 0, 0));
                    if (!few) Oval(g, 0xFF8A80, 31, 39, 5, 8);
                    Shape(g, 0xFFB52E, 3, 56, 41, 59, 47, 64, 50, 64, 56, 64, 61, 60, 64, 56, 64, 52, 64, 48, 61, 48, 56, 48, 50, 53, 47, 56, 41);       // the honey
                    if (!few) Oval(g, 0xFFE9A8, 51, 54, 3, 5);
                    break;
                case Ornament.Pennant:
                    using (GraphicsPath b = new GraphicsPath())
                    {
                        b.AddPolygon(new PointF[] { P(30, 28), P(60, 28), P(60, 51), P(45, 63), P(30, 51) });
                        Cut(g, b, 5); Fill(g, 0xFFFFFF, b);
                        GraphicsState z = g.Save();
                        g.SetClip(b, CombineMode.Intersect);
                        double lx = few ? 10 : 6, ly = few ? 14 : 8.5;       // half a diamond
                        for (int i = -3; i <= 3; i++)
                            for (int j = -3; j <= 3; j++)
                                if (i % 2 == 0 && j % 2 == 0) { double x = 45 + i * lx, y = 43 + j * ly; Poly(g, 0x2A7FDB, 0, x - lx, y, x, y - ly, x + lx, y, x, y + ly); }
                        g.Restore(z);
                    }
                    Line(g, 0xFFC93C, few ? 5 : 3.6, 28, 27, 62, 27);
                    break;
                case Ornament.Hat:
                    g.TranslateTransform(19.5f, 19); g.RotateTransform(-24); g.ScaleTransform(0.86f, 0.86f);
                    using (GraphicsPath f = new GraphicsPath())
                    {
                        f.AddBezier(-15, 6, -12, -9, -2, -16, 8, -14); f.AddBezier(8, -14, 17, -12, 20, -5, 20, 1); f.AddBezier(20, 1, 17, -4, 14, -5, 12, -4);
                        f.AddLine(12, -4, 15, 6); f.CloseFigure();
                        Cut(g, f, 4); Fill(g, 0xE5322D, f);
                    }
                    using (GraphicsPath f = new GraphicsPath()) { f.AddArc(-18, 3, 9, 9, 90, 180); f.AddArc(9, 3, 9, 9, 270, 180); f.CloseFigure(); Cut(g, f, 2.5f); Fill(g, 0xFFFFFF, f); }
                    Oval(g, 0xFFFFFF, 15.5, -2, 9, 9);
                    break;
            }
            g.Restore(all);
        }
    }
}
