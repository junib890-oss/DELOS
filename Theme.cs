using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;

namespace Delos
{
    /// <summary>Galaxy visual language for DELOS: colors, fonts, nebula background, glass shapes.</summary>
    public static class Theme
    {
        public static readonly Color Void        = Color.FromArgb(6, 4, 15);
        public static readonly Color Deep        = Color.FromArgb(11, 7, 24);
        public static readonly Color Panel       = Color.FromArgb(10, 7, 20);
        public static readonly Color PanelSoft   = Color.FromArgb(22, 15, 40);
        public static readonly Color Text        = Color.FromArgb(237, 233, 254);
        public static readonly Color TextDim     = Color.FromArgb(166, 154, 202);
        public static readonly Color TextFaint   = Color.FromArgb(108, 98, 145);
        public static readonly Color Violet      = Color.FromArgb(139, 92, 246);
        public static readonly Color VioletDeep  = Color.FromArgb(76, 29, 149);
        public static readonly Color Cyan        = Color.FromArgb(34, 211, 238);
        public static readonly Color Pink        = Color.FromArgb(244, 114, 182);
        public static readonly Color Gold        = Color.FromArgb(253, 230, 170);
        public static readonly Color Hairline    = Color.FromArgb(48, 255, 255, 255);

        static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();
        static readonly object FontLock = new object();
        static string _ui = "Segoe UI";
        static string _uiDisplay = "Segoe UI";
        static string _mono = "Consolas";
        static bool _resolved;

        static Bitmap _master;
        static readonly Dictionary<string, Bitmap> BgCache = new Dictionary<string, Bitmap>();
        static readonly List<string> BgOrder = new List<string>();
        static readonly object BgLock = new object();

        public static string MonoFamily { get { Resolve(); return _mono; } }

        static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            try
            {
                using (InstalledFontCollection c = new InstalledFontCollection())
                {
                    List<string> names = new List<string>();
                    foreach (FontFamily f in c.Families) names.Add(f.Name);
                    _mono = Pick(names, new string[] { "Cascadia Mono", "Cascadia Code", "Consolas", "Courier New" });
                    _uiDisplay = Pick(names, new string[] { "Segoe UI Variable Display", "Segoe UI Semibold", "Segoe UI" });
                    _ui = Pick(names, new string[] { "Segoe UI Variable Text", "Segoe UI" });
                }
            }
            catch { }
        }

        static string Pick(List<string> have, string[] wanted)
        {
            foreach (string w in wanted)
                foreach (string h in have)
                    if (string.Equals(h, w, StringComparison.OrdinalIgnoreCase)) return h;
            return wanted[wanted.Length - 1];
        }

        public static Font Ui(float size) { return Ui(size, FontStyle.Regular); }

        public static Font Ui(float size, FontStyle style)
        {
            Resolve();
            string key = "u" + size.ToString("0.##") + "_" + (int)style;
            lock (FontLock)
            {
                Font f;
                if (FontCache.TryGetValue(key, out f)) return f;
                f = new Font(style == FontStyle.Regular ? _ui : _uiDisplay, size, style, GraphicsUnit.Point);
                FontCache[key] = f;
                return f;
            }
        }

        public static Font Mono(float size, FontStyle style)
        {
            Resolve();
            string key = "m" + size.ToString("0.##") + "_" + (int)style;
            lock (FontLock)
            {
                Font f;
                if (FontCache.TryGetValue(key, out f)) return f;
                f = new Font(_mono, size, style, GraphicsUnit.Point);
                FontCache[key] = f;
                return f;
            }
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (radius <= 0.1f) { p.AddRectangle(r); return p; }
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color color)
        {
            using (GraphicsPath p = RoundRect(r, radius))
            using (SolidBrush b = new SolidBrush(color)) g.FillPath(b, p);
        }

        public static void StrokeRound(Graphics g, RectangleF r, float radius, Color color, float width)
        {
            using (GraphicsPath p = RoundRect(r, radius))
            using (Pen pen = new Pen(color, width)) { pen.Alignment = PenAlignment.Inset; g.DrawPath(pen, p); }
        }

        public static LinearGradientBrush AccentBrush(RectangleF r, float angle)
        {
            return new LinearGradientBrush(r, Violet, Cyan, angle);
        }

        public static Color Blend(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static void DrawBlob(Graphics g, float cx, float cy, float rx, float ry, Color color)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(cx - rx, cy - ry, rx * 2f, ry * 2f);
                using (PathGradientBrush b = new PathGradientBrush(p))
                {
                    b.CenterColor = color;
                    b.SurroundColors = new Color[] { Color.FromArgb(0, color.R, color.G, color.B) };
                    b.FocusScales = new PointF(0.15f, 0.15f);
                    g.FillPath(b, p);
                }
            }
        }

        public static void DrawGlowText(Graphics g, string text, Font font, RectangleF r, Color a, Color b)
        {
            using (LinearGradientBrush br = new LinearGradientBrush(r, a, b, 0f))
                g.DrawString(text, font, br, r, StringFormat.GenericTypographic);
        }

        /// <summary>Master star field, generated once, then nearest per-size crops cached.</summary>
        public static Bitmap GetBackground(int width, int height)
        {
            if (width < 4) width = 4;
            if (height < 4) height = 4;
            string key = width + "x" + height;
            lock (BgLock)
            {
                Bitmap b;
                if (BgCache.TryGetValue(key, out b)) return b;
                if (_master == null) _master = CreateMaster(2400, 1500);
                b = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(_master, new Rectangle(0, 0, width, height));
                }
                BgCache[key] = b;
                BgOrder.Add(key);
                while (BgOrder.Count > 6)
                {
                    string old = BgOrder[0];
                    BgOrder.RemoveAt(0);
                    Bitmap ob;
                    if (BgCache.TryGetValue(old, out ob)) { BgCache.Remove(old); ob.Dispose(); }
                }
                return b;
            }
        }

        static Bitmap CreateMaster(int w, int h)
        {
            Bitmap bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Random rnd = new Random(20261210);

                using (LinearGradientBrush baseBr = new LinearGradientBrush(
                    new Rectangle(0, 0, w, h), Color.FromArgb(14, 9, 30), Color.FromArgb(4, 3, 11), 90f))
                    g.FillRectangle(baseBr, 0, 0, w, h);

                // nebula clouds
                DrawBlob(g, w * 0.26f, h * 0.06f, w * 0.50f, h * 0.26f, Color.FromArgb(92, 78, 32, 165));
                DrawBlob(g, w * 0.80f, h * 0.18f, w * 0.34f, h * 0.22f, Color.FromArgb(62, 28, 100, 150));
                DrawBlob(g, w * 0.58f, h * 0.86f, w * 0.50f, h * 0.30f, Color.FromArgb(48, 130, 46, 118));
                DrawBlob(g, w * 0.10f, h * 0.62f, w * 0.28f, h * 0.24f, Color.FromArgb(38, 170, 74, 130));

                // milky way band
                GraphicsState bandState = g.Save();
                g.TranslateTransform(w * 0.50f, h * 0.42f);
                g.RotateTransform(-17f);
                RectangleF band = new RectangleF(-w * 0.75f, -h * 0.16f, w * 1.5f, h * 0.32f);
                using (LinearGradientBrush lg = new LinearGradientBrush(band, Color.Black, Color.White, 90f))
                {
                    ColorBlend cb = new ColorBlend(5);
                    cb.Colors = new Color[] {
                        Color.FromArgb(0, 150, 120, 255), Color.FromArgb(18, 170, 150, 255),
                        Color.FromArgb(30, 205, 190, 255), Color.FromArgb(18, 170, 150, 255),
                        Color.FromArgb(0, 150, 120, 255) };
                    cb.Positions = new float[] { 0f, 0.28f, 0.5f, 0.72f, 1f };
                    lg.InterpolationColors = cb;
                    g.FillRectangle(lg, band);
                }
                for (int i = 0; i < 900; i++)
                {
                    double gauss = (rnd.NextDouble() + rnd.NextDouble() + rnd.NextDouble() - 1.5) / 1.5;
                    float x = (float)((rnd.NextDouble() * 2.0 - 1.0) * w * 0.78f);
                    float y = (float)(gauss * h * 0.105f);
                    float sz = (float)(0.5 + rnd.NextDouble() * 1.5);
                    int a = 40 + rnd.Next(190);
                    Color c = rnd.Next(6) == 0 ? Color.FromArgb(a, 255, 205, 235)
                             : rnd.Next(4) == 0 ? Color.FromArgb(a, 170, 225, 255)
                             : Color.FromArgb(a, 240, 240, 255);
                    g.FillEllipse(new SolidBrush(c), x, y, sz, sz);
                }
                g.Restore(bandState);

                // star field
                for (int i = 0; i < 880; i++)
                {
                    float x = rnd.Next(w);
                    float y = rnd.Next(h);
                    float sz = (float)(0.4 + rnd.NextDouble() * 1.9);
                    int a = 40 + rnd.Next(205);
                    int pick = rnd.Next(8);
                    Color c = pick == 0 ? Color.FromArgb(a, 255, 214, 240)
                             : pick == 1 ? Color.FromArgb(a, 180, 230, 255)
                             : pick == 2 ? Color.FromArgb(a, 210, 195, 255)
                             : Color.FromArgb(a, 238, 240, 255);
                    using (SolidBrush sb = new SolidBrush(c)) g.FillEllipse(sb, x, y, sz, sz);
                }

                // bright stars with cross flare
                for (int i = 0; i < 22; i++)
                {
                    float x = rnd.Next(w), y = rnd.Next(h);
                    float r = (float)(1.2 + rnd.NextDouble() * 1.8);
                    DrawBlob(g, x, y, r * 10f, r * 10f, Color.FromArgb(55, 200, 220, 255));
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(235, 245, 248, 255)))
                        g.FillEllipse(sb, x - r * 0.5f, y - r * 0.5f, r, r);
                    using (Pen pen = new Pen(Color.FromArgb(70, 210, 230, 255), 0.7f))
                    {
                        g.DrawLine(pen, x - r * 4f, y, x + r * 4f, y);
                        g.DrawLine(pen, x, y - r * 4f, x, y + r * 4f);
                    }
                }

                // distant spiral galaxy, lower right
                GraphicsState spiralState = g.Save();
                g.TranslateTransform(w * 0.86f, h * 0.78f);
                g.RotateTransform(28f);
                using (GraphicsPath gp = new GraphicsPath())
                {
                    gp.AddEllipse(-w * 0.09f, -h * 0.028f, w * 0.18f, h * 0.056f);
                    using (PathGradientBrush pb = new PathGradientBrush(gp))
                    {
                        pb.CenterColor = Color.FromArgb(95, 200, 190, 255);
                        pb.SurroundColors = new Color[] { Color.FromArgb(0, 120, 120, 200) };
                        pb.FocusScales = new PointF(0.4f, 0.4f);
                        g.FillPath(pb, gp);
                    }
                }
                g.Restore(spiralState);

                // vignette for text contrast
                using (GraphicsPath vp = new GraphicsPath())
                {
                    vp.AddRectangle(new Rectangle(0, 0, w, h));
                    using (PathGradientBrush vb = new PathGradientBrush(vp))
                    {
                        vb.CenterPoint = new PointF(w * 0.5f, h * 0.42f);
                        vb.CenterColor = Color.FromArgb(0, 0, 0, 0);
                        vb.SurroundColors = new Color[] { Color.FromArgb(120, 2, 1, 7) };
                        g.FillPath(vb, vp);
                    }
                }
            }
            return bmp;
        }
    }
}
