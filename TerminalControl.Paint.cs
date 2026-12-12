using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text;
using System.Windows.Forms;

namespace Delos
{
    public sealed partial class TerminalControl
    {
        static readonly StringFormat GlyphFormat = CreateGlyphFormat();
        readonly Dictionary<int, SolidBrush> _brushCache = new Dictionary<int, SolidBrush>();
        readonly Dictionary<string, Font> _runFonts = new Dictionary<string, Font>();

        static StringFormat CreateGlyphFormat()
        {
            StringFormat sf = new StringFormat(StringFormat.GenericTypographic);
            sf.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces;
            sf.Trimming = StringTrimming.None;
            return sf;
        }

        SolidBrush BrushFor(Color c)
        {
            int key = c.ToArgb();
            SolidBrush b;
            if (_brushCache.TryGetValue(key, out b)) return b;
            b = new SolidBrush(c);
            _brushCache[key] = b;
            return b;
        }

        Font RunFont(byte flags)
        {
            bool bold = (flags & (byte)CellFlags.Bold) != 0;
            bool italic = (flags & (byte)CellFlags.Italic) != 0;
            string key = (bold ? "b" : "") + (italic ? "i" : "");
            if (key.Length == 0) return TerminalFont;
            Font f;
            if (_runFonts.TryGetValue(key, out f)) return f;
            FontStyle st = FontStyle.Regular;
            if (bold) st |= FontStyle.Bold;
            if (italic) st |= FontStyle.Italic;
            f = Theme.Mono(_fontSize, st);
            _runFonts[key] = f;
            return f;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            g.DrawImage(Theme.GetBackground(Width, Height), new Rectangle(0, 0, Width, Height));

            Rectangle panel = PanelRect;
            Color bg = _term.Palette.Background;

            // soft aurora halo around the glass
            for (int i = 1; i <= 3; i++)
            {
                Rectangle glowRect = panel;
                glowRect.Inflate(i * 3, i * 3);
                using (GraphicsPath glowPath = Theme.RoundRect(glowRect, 11f + i * 2))
                using (Pen glowPen = new Pen(Color.FromArgb(16 - i * 4, i == 2 ? Theme.Cyan : Theme.Violet), 1f))
                    g.DrawPath(glowPen, glowPath);
            }

            using (GraphicsPath path = Theme.RoundRect(panel, 11f))
            {
                using (LinearGradientBrush br = new LinearGradientBrush(
                    new Rectangle(panel.X, panel.Y, panel.Width, panel.Height + 1),
                    Color.FromArgb(214, Theme.Blend(bg, Theme.Violet, 0.085f)),
                    Color.FromArgb(206, bg), 90f))
                {
                    g.FillPath(br, path);
                }
                using (Pen pen = new Pen(Color.FromArgb(92, 145, 110, 255), 1f))
                {
                    pen.Alignment = PenAlignment.Inset;
                    g.DrawPath(pen, path);
                }
                using (Pen pen = new Pen(Color.FromArgb(22, 90, 220, 255), 1f))
                {
                    pen.Alignment = PenAlignment.Inset;
                    g.DrawLine(pen, panel.X + 14, panel.Bottom - 1, panel.Right - 14, panel.Bottom - 1);
                }

                Region clip = g.Clip.Clone();
                g.SetClip(path, CombineMode.Intersect);
                PaintLines(g, panel);
                g.Clip = clip;
                clip.Dispose();
            }

            PaintScrollbar(g, panel);
            PaintSearchChrome(g, panel);
        }

        int VisibleTopDoc()
        {
            long top = _term.TotalLines - _term.Rows - _scrollOffset;
            if (top < _term.DocStart) top = _term.DocStart;
            return (int)top;
        }

        void PaintLines(Graphics g, Rectangle panel)
        {
            int topDoc = VisibleTopDoc();
            long d0 = 0, d1 = -1;
            int c0 = 0, c1 = 0;
            if (_hasSelection) NormalizeSelection(out d0, out c0, out d1, out c1);

            for (int row = 0; row < _term.Rows; row++)
            {
                long doc = topDoc + row;
                TermLine line = _term.GetLine(doc);
                if (line == null) continue;
                int y = _gridY + row * _ch;

                // colored backgrounds
                int x = 0;
                while (x < _term.Cols)
                {
                    TermCell cell = line.Cells[x];
                    if (cell.Width == 0 && cell.Ch == '\0') { x++; continue; }
                    Color cb = cell.Attr.Bg;
                    if (cb == _term.Palette.Background) { x++; continue; }
                    int start = x;
                    while (x < _term.Cols)
                    {
                        TermCell cc = line.Cells[x];
                        if (cc.Width == 0 && cc.Ch == '\0') { x++; continue; }
                        if (cc.Attr.Bg != cb) break;
                        x += Math.Max(1, (int)cc.Width);
                    }
                    g.FillRectangle(BrushFor(cb), _gridX + start * _cw, y, (x - start) * _cw, _ch);
                }

                // selection
                if (_hasSelection && doc >= d0 && doc <= d1)
                {
                    int sc = doc == d0 ? c0 : 0;
                    int ec = doc == d1 ? c1 : _term.Cols - 1;
                    if (ec >= sc)
                    {
                        Color sel = Color.FromArgb(112, _term.Palette.Selection);
                        g.FillRectangle(BrushFor(sel), _gridX + sc * _cw, y, (ec - sc + 1) * _cw, _ch);
                    }
                }

                // search highlights
                for (int hi = 0; hi < _hits.Count; hi++)
                {
                    SearchHit hit = _hits[hi];
                    if (hit.Doc != doc) continue;
                    Rectangle r = new Rectangle(_gridX + hit.Col * _cw, y + 1, Math.Max(_cw, hit.Len * _cw), _ch - 2);
                    bool current = hi == _hitIndex;
                    g.FillRectangle(BrushFor(current ? Color.FromArgb(120, 253, 230, 138) : Color.FromArgb(60, 253, 230, 138)), r);
                    if (current)
                        using (Pen pen = new Pen(Color.FromArgb(220, 253, 230, 138), 1f)) g.DrawRectangle(pen, r);
                }

                // glyph runs
                x = 0;
                while (x < _term.Cols)
                {
                    TermCell cell = line.Cells[x];
                    if (cell.Width == 0) { x++; continue; }
                    if (cell.Ch == ' ' || cell.Ch == '\0') { x += Math.Max(1, (int)cell.Width); continue; }
                    if (cell.Width == 2 && x + 1 < _term.Cols) { }

                    TermAttr attr = cell.Attr;
                    int start = x;
                    StringBuilder sb = new StringBuilder(32);
                    while (x < _term.Cols)
                    {
                        TermCell c = line.Cells[x];
                        if (c.Width == 0) { x++; continue; }
                        if (c.Ch == ' ' || c.Ch == '\0') break;
                        if (!SameAttr(c.Attr, attr)) break;
                        sb.Append(c.Ch);
                        if (c.Width == 2)
                        {
                            x += 2;
                            break;
                        }
                        x++;
                    }
                    if (sb.Length == 0) { x++; continue; }
                    DrawRun(g, sb.ToString(), attr, start, y);
                }
            }

            // cursor
            if (_scrollOffset == 0 && _term.CursorVisible && Focused && !ShellExited)
            {
                bool show = !_term.CursorBlink || !_blinkPhase;
                if (show) DrawCursor(g, topDoc);
            }
            else if (_term.CursorVisible && !Focused && !ShellExited && _scrollOffset == 0)
            {
                DrawCursorHollow(g, topDoc);
            }
        }

        static bool SameAttr(TermAttr a, TermAttr b)
        {
            return a.Fg.ToArgb() == b.Fg.ToArgb() && a.Bg.ToArgb() == b.Bg.ToArgb() && a.Flags == b.Flags;
        }

        void DrawRun(Graphics g, string text, TermAttr attr, int col, int y)
        {
            float x = _gridX + col * _cw;
            Font font = RunFont(attr.Flags);
            float ty = y + (_ch - font.GetHeight(g)) * 0.42f;
            g.DrawString(text, font, BrushFor(attr.Fg), x, ty, GlyphFormat);

            if ((attr.Flags & (byte)CellFlags.Underline) != 0)
            {
                int w = Math.Max(1, (int)Math.Ceiling(g.MeasureString(text, font, PointF.Empty, GlyphFormat).Width));
                using (Pen pen = new Pen(Color.FromArgb(210, attr.Fg), 1f))
                    g.DrawLine(pen, x, y + _ch - 3, x + w, y + _ch - 3);
            }
            if ((attr.Flags & (byte)CellFlags.Strike) != 0)
            {
                int w = Math.Max(1, (int)Math.Ceiling(g.MeasureString(text, font, PointF.Empty, GlyphFormat).Width));
                using (Pen pen = new Pen(Color.FromArgb(190, attr.Fg), 1f))
                    g.DrawLine(pen, x, y + _ch / 2, x + w, y + _ch / 2);
            }
        }

        void DrawCursor(Graphics g, int topDoc)
        {
            int col = _term.CursorX;
            int row = _term.CursorY;
            if (row < 0 || row >= _term.Rows) return;
            int x = _gridX + col * _cw;
            int y = _gridY + row * _ch;
            Color cur = _term.Palette.Cursor;

            CursorShape shape = _term.CursorShape;
            if (shape == CursorShape.Block)
            {
                using (GraphicsPath p = Theme.RoundRect(new RectangleF(x, y, _cw, _ch), 2f))
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(205, cur))) g.FillPath(b, p);
                }
                TermLine line = _term.GetLine(topDoc + row);
                if (line != null)
                {
                    TermCell c = line.Cells[Math.Min(col, _term.Cols - 1)];
                    if (c.Ch != ' ' && c.Ch != '\0')
                        g.DrawString(c.Ch.ToString(), TerminalFont, BrushFor(_term.Palette.CursorText), x, y + (_ch - TerminalFont.GetHeight(g)) * 0.42f, GlyphFormat);
                }
            }
            else if (shape == CursorShape.Underline)
            {
                int h = Math.Max(2, _ch / 9);
                DrawCursorGlow(g, new Rectangle(x, y + _ch - h - 1, _cw, h), cur);
            }
            else
            {
                int w = Math.Max(2, _cw / 7);
                DrawCursorGlow(g, new Rectangle(x, y + 1, w, _ch - 2), cur);
            }
        }

        void DrawCursorGlow(Graphics g, Rectangle r, Color cur)
        {
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(40, cur)))
            {
                g.FillRectangle(glow, r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4);
            }
            using (SolidBrush b = new SolidBrush(Color.FromArgb(235, cur)))
                g.FillRectangle(b, r);
        }

        void DrawCursorHollow(Graphics g, int topDoc)
        {
            int x = _gridX + _term.CursorX * _cw;
            int y = _gridY + _term.CursorY * _ch;
            using (Pen pen = new Pen(Color.FromArgb(90, _term.Palette.Cursor), 1f))
                g.DrawRectangle(pen, x, y, _cw - 1, _ch - 1);
        }

        void PaintScrollbar(Graphics g, Rectangle panel)
        {
            long total = _term.TotalLines;
            if (total <= _term.Rows) { _scrollThumb = Rectangle.Empty; return; }
            int trackX = panel.Right - 5;
            int trackTop = panel.Top + 8;
            int trackH = panel.Height - 16;
            if (trackH < 10) return;
            int thumbH = Math.Max(26, (int)((long)trackH * _term.Rows / total));
            if (thumbH > trackH) thumbH = trackH;
            double maxScroll = Math.Max(1, total - _term.Rows);
            double frac = _scrollOffset / maxScroll;
            int thumbTop = trackTop + (int)((trackH - thumbH) * (1.0 - frac));
            _scrollThumb = new Rectangle(trackX - 1, thumbTop, 4, thumbH);
            bool visible = _hoveringScrollbar || _scrollOffset > 0;
            if (!visible) return;
            using (SolidBrush track = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
                g.FillRectangle(track, trackX, trackTop, 2, trackH);
            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(trackX - 1, thumbTop, 4, thumbH), Theme.Violet, Theme.Cyan, 90f))
            {
                using (GraphicsPath p = Theme.RoundRect(new RectangleF(trackX - 1, thumbTop, 4, thumbH), 2f))
                    g.FillPath(br, p);
            }
        }

        void PaintSearchChrome(Graphics g, Rectangle panel)
        {
            if (!_searchActive) return;
            Rectangle b = _searchBox.Bounds;
            Rectangle frame = new Rectangle(b.X - 9, b.Y - 5, b.Width + 18, b.Height + 10);
            using (GraphicsPath p = Theme.RoundRect(frame, 7f))
            {
                using (SolidBrush bb = new SolidBrush(Color.FromArgb(235, 22, 15, 40))) g.FillPath(bb, p);
                using (Pen pen = new Pen(Color.FromArgb(120, Theme.Cyan), 1f)) { pen.Alignment = PenAlignment.Inset; g.DrawPath(pen, p); }
            }
            string count = _hits.Count == 0 ? "0/0" : (_hitIndex + 1) + "/" + _hits.Count;
            using (SolidBrush tb = new SolidBrush(Theme.TextDim))
                g.DrawString(count, Theme.Ui(8.5f), tb, frame.X - 48, frame.Y + 5);
        }
    }
}
