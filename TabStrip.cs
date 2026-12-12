using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Delos
{
    public sealed class TabItem
    {
        public string Title = "Terminal";
        public string Profile = "";
        public bool Exited;
    }

    public sealed class TabStrip : Control
    {
        public readonly List<TabItem> Items = new List<TabItem>();
        public int ActiveIndex = -1;
        public bool IsMaximized;

        public event Action<int> TabSelected;
        public event Action<int> TabClosed;
        public event Action NewTabClicked;
        public event Action ProfileDropClicked;
        public event Action MinimizeClicked;
        public event Action MaximizeClicked;
        public event Action CloseClicked;
        public event Action DragWindowRequested;

        readonly List<Rectangle> _tabRects = new List<Rectangle>();
        readonly List<Rectangle> _closeRects = new List<Rectangle>();
        readonly Timer _pulse;
        float _phase;
        int _scroll;
        int _hoverTab = -1, _hoverClose = -1, _hoverWin = -1;
        bool _hoverNew, _hoverDrop;
        Rectangle _newRect, _dropRect, _logoRect;
        readonly Rectangle[] _winRects = new Rectangle[3];

        const int LogoWidth = 156;
        const int WinWidth = 46;
        const int NewWidth = 32;
        const int DropWidth = 26;

        public TabStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            Height = 54;
            _pulse = new Timer();
            _pulse.Interval = 60;
            _pulse.Tick += (s, e) =>
            {
                _phase += 0.012f;
                if (_phase > 1f) _phase -= 1f;
                Invalidate();
            };
            _pulse.Start();
        }

        public void NotifyChanged()
        {
            Recalc();
            Invalidate();
        }

        void Recalc()
        {
            _tabRects.Clear();
            _closeRects.Clear();
            int rightEdge = Width - WinWidth * 3 - 4;
            _dropRect = new Rectangle(rightEdge - DropWidth, 8, DropWidth, Height - 16);
            _newRect = new Rectangle(_dropRect.X - NewWidth, 8, NewWidth, Height - 16);
            _logoRect = new Rectangle(10, 0, LogoWidth, Height);
            for (int i = 0; i < 3; i++) _winRects[i] = new Rectangle(Width - WinWidth * (3 - i), 0, WinWidth, Height);

            int areaX = LogoWidth;
            int areaW = Math.Max(60, _newRect.X - 8 - areaX);
            int count = Items.Count;
            if (count == 0) return;

            int natural = 220;
            int w = natural;
            if (w * count > areaW) w = Math.Max(96, areaW / count);
            if (w > 260) w = 260;
            int total = w * count;
            if (total > areaW) _scroll = Math.Max(0, Math.Min(_scroll, total - areaW));
            else _scroll = 0;
            int x = areaX - _scroll;
            using (Graphics g = CreateGraphics())
            {
                for (int i = 0; i < count; i++)
                {
                    Rectangle r = new Rectangle(x, 7, w - 6, Height - 15);
                    _tabRects.Add(r);
                    _closeRects.Add(new Rectangle(r.Right - 26, r.Y + (r.Height - 18) / 2, 18, 18));
                    x += w - 6;
                }
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Recalc();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            if (_tabRects.Count != Items.Count) Recalc();

            g.DrawImage(Theme.GetBackground(Width, Math.Max(Height, 1)), new Rectangle(0, 0, Width, Height));
            using (LinearGradientBrush veil = new LinearGradientBrush(
                new Rectangle(0, 0, Width, Height), Color.FromArgb(46, 5, 3, 12), Color.FromArgb(16, 5, 3, 12), 90f))
                g.FillRectangle(veil, 0, 0, Width, Height);
            PaintTwinkles(g);
            PaintNebula(g);

            PaintLogo(g);

            for (int i = 0; i < Items.Count && i < _tabRects.Count; i++)
                PaintTab(g, i, _tabRects[i]);

            PaintNewButton(g);
            PaintWindowButtons(g);
            PaintAurora(g);
        }

        void PaintTwinkles(Graphics g)
        {
            Random r = new Random(4242);
            for (int i = 0; i < 44; i++)
            {
                float x = r.Next(Math.Max(2, Width));
                float y = r.Next(Math.Max(2, Height));
                float baseA = 26 + r.Next(120);
                double tw = Math.Sin(_phase * Math.PI * 2.0 + i * 1.71);
                int a = (int)Math.Max(6, baseA + tw * 70);
                float s = 1f + (i % 4) * 0.4f;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(a, 235, 240, 255)))
                    g.FillEllipse(b, x, y, s, s);
                if (i % 9 == 0)
                {
                    using (SolidBrush gb = new SolidBrush(Color.FromArgb(a / 3, 150, 220, 255)))
                        g.FillEllipse(gb, x - 2, y - 2, s + 4, s + 4);
                }
            }
        }

        void PaintNebula(Graphics g)
        {
            Theme.DrawBlob(g, Width * 0.18f, -Height * 0.9f, Width * 0.42f, Height * 2.6f,
                Color.FromArgb(34, 96, 42, 190));
            Theme.DrawBlob(g, Width * 0.62f, -Height * 0.8f, Width * 0.40f, Height * 2.2f,
                Color.FromArgb(22, 34, 150, 205));
            Random r = new Random(731);
            for (int i = 0; i < 26; i++)
            {
                float x = r.Next(Math.Max(2, Width));
                float y = r.Next(Math.Max(2, Height));
                float s = 0.7f + (float)r.NextDouble() * 1.4f;
                int a = 50 + r.Next(150);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(a, 240, 236, 255)))
                    g.FillEllipse(b, x, y, s, s);
            }
        }

        void PaintLogo(Graphics g)
        {
            int cx = 30, cy = Height / 2;
            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(cx - 12, cy - 12, 24, 24), Color.FromArgb(230, Theme.Violet), Color.FromArgb(230, Theme.Cyan), 30f))
            using (Pen pen = new Pen(br, 1.5f))
            {
                g.DrawEllipse(pen, cx - 10, cy - 7, 20, 14);
                g.DrawEllipse(pen, cx - 5, cy - 9, 10, 18);
            }
            using (SolidBrush b = new SolidBrush(Color.FromArgb(240, Theme.Gold)))
                g.FillEllipse(b, cx + 7, cy - 8, 3.2f, 3.2f);
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(55, Theme.Cyan)))
                g.FillEllipse(glow, cx - 3, cy - 3, 6, 6);

            Font logoFont = Theme.Ui(12.5f, FontStyle.Bold);
            string text = "DELOS";
            float x = 50;
            float y = 10;
            using (LinearGradientBrush br = new LinearGradientBrush(
                new RectangleF(48, 7, 100, 20), Color.FromArgb(235, 202, 178, 255), Theme.Cyan, 0f))
            {
                foreach (char c in text)
                {
                    g.DrawString(c.ToString(), logoFont, br, x, y, StringFormat.GenericTypographic);
                    x += g.MeasureString(c.ToString(), logoFont, PointF.Empty, StringFormat.GenericTypographic).Width + 1.8f;
                }
            }
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(150, Theme.TextFaint)))
                g.DrawString("GALAXY TERMINAL", Theme.Ui(6.5f), sb, 50.5f, 29f, StringFormat.GenericTypographic);
        }

        void PaintTab(Graphics g, int index, Rectangle r)
        {
            bool active = index == ActiveIndex;
            TabItem item = Items[index];
            bool hover = index == _hoverTab;

            if (active)
            {
                using (GraphicsPath glowPath = Theme.RoundRect(new RectangleF(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 5), 12f))
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(26, Theme.Violet)))
                    g.FillPath(glow, glowPath);
                using (GraphicsPath p = Theme.RoundRect(r, 9f))
                {
                    using (LinearGradientBrush br = new LinearGradientBrush(
                        new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height)),
                        Color.FromArgb(242, 43, 27, 78), Color.FromArgb(238, 26, 16, 48), 90f))
                        g.FillPath(br, p);
                    using (Pen pen = new Pen(Color.FromArgb(78, 160, 120, 255), 1f))
                    {
                        pen.Alignment = PenAlignment.Inset;
                        g.DrawPath(pen, p);
                    }
                }
                Rectangle accent = new Rectangle(r.X + 10, r.Bottom - 2, Math.Max(1, r.Width - 20), 2);
                using (LinearGradientBrush br = new LinearGradientBrush(accent, Theme.Violet, Theme.Cyan, 0f))
                using (GraphicsPath p = Theme.RoundRect(accent, 1f))
                    g.FillPath(br, p);
            }
            else if (hover)
            {
                Theme.FillRound(g, r, 9f, Color.FromArgb(16, 255, 255, 255));
                Theme.StrokeRound(g, r, 9f, Color.FromArgb(26, 200, 180, 255), 1f);
            }

            // state dot
            int dotX = r.X + 12;
            int dotY = r.Y + r.Height / 2;
            Color dot = item.Exited ? Color.FromArgb(120, Theme.TextFaint) : (active ? Theme.Cyan : Color.FromArgb(110, Theme.Violet));
            using (SolidBrush gl = new SolidBrush(Color.FromArgb(active ? 60 : 30, dot)))
                g.FillEllipse(gl, dotX - 2, dotY - 2, 8, 8);
            using (SolidBrush db = new SolidBrush(dot))
                g.FillEllipse(db, dotX, dotY, 4, 4);

            Rectangle textRect = new Rectangle(r.X + 24, r.Y + 2, r.Width - 24 - 24, r.Height - 4);
            Color fg = item.Exited ? Theme.TextFaint : (active ? Theme.Text : Theme.TextDim);
            using (SolidBrush tb = new SolidBrush(fg))
            {
                StringFormat sf = new StringFormat(StringFormat.GenericTypographic);
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags |= StringFormatFlags.NoWrap;
                Font font = Theme.Ui(9.75f, active ? FontStyle.Bold : FontStyle.Regular);
                g.DrawString(item.Title, font, tb, textRect, sf);
                sf.Dispose();
            }

            // close button
            Rectangle close = _closeRects[index];
            bool showClose = active || hover;
            if (showClose)
            {
                if (index == _hoverClose)
                    using (SolidBrush hb = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
                        g.FillEllipse(hb, close);
                using (Pen pen = new Pen(Color.FromArgb(active ? 205 : 140, Theme.Text), 1.2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    int inset = 5;
                    g.DrawLine(pen, close.X + inset, close.Y + inset, close.Right - inset, close.Bottom - inset);
                    g.DrawLine(pen, close.Right - inset, close.Y + inset, close.X + inset, close.Bottom - inset);
                }
            }
        }

        void PaintNewButton(Graphics g)
        {
            if (_hoverNew)
                Theme.FillRound(g, _newRect, 7f, Color.FromArgb(20, 255, 255, 255));
            using (Pen pen = new Pen(Color.FromArgb(_hoverNew ? 230 : 150, Theme.TextDim), 1.3f))
            {
                int cx = _newRect.X + _newRect.Width / 2;
                int cy = _newRect.Y + _newRect.Height / 2;
                g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
                g.DrawLine(pen, cx, cy - 5, cx, cy + 5);
            }
            if (_hoverDrop)
                Theme.FillRound(g, _dropRect, 6f, Color.FromArgb(20, 255, 255, 255));
            using (Pen pen = new Pen(Color.FromArgb(150, Theme.TextDim), 1.2f))
            {
                int cx = _dropRect.X + _dropRect.Width / 2;
                int cy = _dropRect.Y + _dropRect.Height / 2;
                g.DrawLines(pen, new Point[] {
                    new Point(cx - 4, cy - 1), new Point(cx, cy + 3), new Point(cx + 4, cy - 1) });
            }
        }

        void PaintWindowButtons(Graphics g)
        {
            for (int i = 0; i < 3; i++)
            {
                Rectangle r = _winRects[i];
                if (_hoverWin == i)
                {
                    Color bg = i == 2 ? Color.FromArgb(210, 196, 43, 61) : Color.FromArgb(26, 255, 255, 255);
                    g.FillRectangle(new SolidBrush(bg), r);
                }
                Color fg = Color.FromArgb(220, Theme.Text);
                using (Pen pen = new Pen(fg, 1.1f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    int cx = r.X + r.Width / 2;
                    int cy = r.Y + r.Height / 2;
                    if (i == 0) g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
                    else if (i == 1)
                    {
                        if (IsMaximized)
                        {
                            g.DrawRectangle(pen, cx - 5, cy - 4, 8, 8);
                            g.DrawLine(pen, cx - 2, cy - 6, cx + 4, cy - 6);
                            g.DrawLine(pen, cx + 4, cy - 6, cx + 4, cy);
                        }
                        else g.DrawRectangle(pen, cx - 4, cy - 4, 8, 8);
                    }
                    else
                    {
                        g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                        g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
                    }
                }
            }
        }

        void PaintAurora(Graphics g)
        {
            int y = Height - 1;
            using (LinearGradientBrush baseBr = new LinearGradientBrush(
                new Rectangle(0, y - 1, Width, 2), Color.FromArgb(0, Theme.Violet), Color.FromArgb(34, Theme.Cyan), 0f))
                g.DrawLine(new Pen(baseBr, 1f), 0, y, Width, y);

            int sweepW = Math.Max(140, Width / 4);
            int sx = (int)((Width + sweepW) * _phase) - sweepW;
            Rectangle sr = new Rectangle(sx, y - 1, sweepW, 3);
            using (LinearGradientBrush br = new LinearGradientBrush(
                sr, Color.FromArgb(0, Theme.Cyan), Color.FromArgb(0, Theme.Pink), 0f))
            {
                ColorBlend cb = new ColorBlend(4);
                cb.Colors = new Color[] { Color.FromArgb(0, Theme.Cyan), Color.FromArgb(170, Theme.Cyan),
                                          Color.FromArgb(170, Theme.Pink), Color.FromArgb(0, Theme.Pink) };
                cb.Positions = new float[] { 0f, 0.4f, 0.6f, 1f };
                br.InterpolationColors = cb;
                g.DrawLine(new Pen(br, 1.5f), sr.X, y, sr.Right, y);
            }
        }

        // ---------------- mouse ----------------

        int HitTab(Point p, out bool close)
        {
            close = false;
            for (int i = 0; i < _tabRects.Count; i++)
            {
                if (_tabRects[i].Contains(p))
                {
                    if (_closeRects[i].Contains(p)) close = true;
                    return i;
                }
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool close;
            int tab = HitTab(e.Location, out close);
            int win = -1;
            for (int i = 0; i < 3; i++) if (_winRects[i].Contains(e.Location)) win = i;
            bool overNew = _newRect.Contains(e.Location);
            bool overDrop = _dropRect.Contains(e.Location);

            if (tab != _hoverTab || close != (_hoverClose >= 0) || win != _hoverWin || overNew != _hoverNew || overDrop != _hoverDrop)
            {
                _hoverTab = tab;
                _hoverClose = close ? tab : -1;
                _hoverWin = win;
                _hoverNew = overNew;
                _hoverDrop = overDrop;
                Cursor = (tab >= 0 || win >= 0 || overNew || overDrop) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverTab = -1; _hoverClose = -1; _hoverWin = -1; _hoverNew = false; _hoverDrop = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Middle)
            {
                bool close;
                int tab = HitTab(e.Location, out close);
                if (tab >= 0 && TabClosed != null) TabClosed(tab);
                return;
            }
            if (e.Button != MouseButtons.Left) return;

            bool c;
            int idx = HitTab(e.Location, out c);
            if (idx >= 0)
            {
                if (c) { if (TabClosed != null) TabClosed(idx); }
                else if (TabSelected != null) TabSelected(idx);
                return;
            }
            if (_newRect.Contains(e.Location)) { if (NewTabClicked != null) NewTabClicked(); return; }
            if (_dropRect.Contains(e.Location)) { if (ProfileDropClicked != null) ProfileDropClicked(); return; }
            for (int i = 0; i < 3; i++)
            {
                if (_winRects[i].Contains(e.Location))
                {
                    if (i == 0 && MinimizeClicked != null) MinimizeClicked();
                    if (i == 1 && MaximizeClicked != null) MaximizeClicked();
                    if (i == 2 && CloseClicked != null) CloseClicked();
                    return;
                }
            }
            if (DragWindowRequested != null) DragWindowRequested();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _scroll += e.Delta > 0 ? -40 : 40;
            Recalc();
            Invalidate();
        }
    }
}
