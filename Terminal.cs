using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace Delos
{
    [Flags]
    public enum CellFlags : byte
    {
        None = 0, Bold = 1, Faint = 2, Italic = 4, Underline = 8,
        Blink = 16, Reverse = 32, Hidden = 64, Strike = 128
    }

    public struct TermAttr
    {
        public Color Fg;
        public Color Bg;
        public byte Flags;
    }

    public struct TermCell
    {
        public char Ch;
        public byte Width;   // 1 normal, 2 wide lead, 0 continuation / zero width
        public TermAttr Attr;
    }

    public sealed class TermLine
    {
        public TermCell[] Cells;
        public bool Wrapped;
        public TermLine(int cols) { Cells = new TermCell[cols]; }
    }

    public enum CursorShape { Block = 0, Underline = 1, Bar = 2 }
    public enum MouseTracking { None = 0, X10 = 1, Button = 2, Drag = 3, Any = 4, Normal = 5 }

    /// <summary>VT-compatible screen model. The parser lives in Terminal.Parser.cs.</summary>
    public sealed partial class Terminal
    {
        public int Cols { get; private set; }
        public int Rows { get; private set; }
        public Palette Palette { get; private set; }
        public int ScrollbackLimit { get; set; }

        readonly List<TermLine> _scrollback = new List<TermLine>();
        TermLine[] _screen;
        int _cx, _cy;
        long _docStart;

        TermAttr _pen;
        int _penFgIndex = -1;
        Color _savedFg, _savedBg;
        int _savedFgIndex = -1;
        byte _penFlags;

        int _savedX, _savedY;
        int _scrollTop, _scrollBottom;
        bool _wrapPending;
        int _lastChar = -1;
        int _lastWidth = 1;

        bool _altScreen;
        TermLine[] _altSavedScreen;
        int _altSavedX, _altSavedY;
        TermAttr _altSavedPen;
        int _altSavedFgIndex;
        byte _altSavedFlags;
        Color _altSavedFg, _altSavedBg;
        int _altScrollTop, _altScrollBottom;

        public bool CursorVisible { get; private set; }
        public bool CursorBlink { get; private set; }
        public CursorShape CursorShape { get; private set; }
        public bool ApplicationCursorKeys { get; private set; }
        public bool OriginMode { get; private set; }
        public bool AutoWrap { get; private set; }
        public bool InsertMode { get; private set; }
        public bool BracketedPaste { get; private set; }
        public bool FocusEventMode { get; private set; }
        public MouseTracking MouseMode { get; private set; }
        public bool SgrMouse { get; private set; }
        public bool UrxvtMouse { get; private set; }
        public bool AlternateScreen { get { return _altScreen; } }
        public int CellPixelWidth { get; private set; }
        public int CellPixelHeight { get; private set; }
        public string Title { get; private set; }

        public event Action<string> TitleChanged;
        public event Action BellRang;
        public event Action<string> ClipboardWrite;
        public event Action<byte[]> Response;
        public event Action<int> ScrollbackTrimmed;

        public Terminal(int cols, int rows, Palette palette, int scrollbackLimit)
        {
            Palette = palette;
            ScrollbackLimit = scrollbackLimit;
            Title = "";
            CellPixelWidth = 8; CellPixelHeight = 16;
            Cols = Math.Max(1, cols); Rows = Math.Max(1, rows);
            _screen = new TermLine[Rows];
            for (int i = 0; i < Rows; i++) _screen[i] = BlankLine(Cols);
            _scrollTop = 0; _scrollBottom = Rows - 1;
            ResetPen();
            _cx = 0; _cy = 0;
            CursorVisible = true; CursorBlink = true; CursorShape = CursorShape.Bar;
            AutoWrap = true;
        }

        public int CursorX { get { return _cx; } }
        public int CursorY { get { return _cy; } }
        public int CursorDocY
        {
            get { return _altScreen ? _cy : (int)(_docStart + _scrollback.Count + _cy); }
        }
        public long DocStart { get { return _altScreen ? 0 : _docStart; } }
        public long TotalLines { get { return _altScreen ? Rows : _docStart + _scrollback.Count + Rows; } }
        public int ScrollbackCount { get { return _scrollback.Count; } }

        public TermLine GetLine(long doc)
        {
            if (_altScreen)
            {
                if (doc < 0 || doc >= Rows) return null;
                return _screen[(int)doc];
            }
            long rel = doc - _docStart;
            if (rel < 0) return null;
            if (rel < _scrollback.Count) return _scrollback[(int)rel];
            long si = rel - _scrollback.Count;
            if (si < 0 || si >= Rows) return null;
            return _screen[(int)si];
        }

        public void SetCellPixels(int w, int h)
        {
            CellPixelWidth = Math.Max(1, w);
            CellPixelHeight = Math.Max(1, h);
        }

        public void SetTitle(string title)
        {
            if (Title == title) return;
            Title = title ?? "";
            Action<string> h = TitleChanged;
            if (h != null) h(Title);
        }

        // ---------- basic helpers ----------

        TermLine BlankLine(int cols)
        {
            TermLine l = new TermLine(cols);
            TermCell c = new TermCell();
            c.Ch = ' '; c.Width = 1;
            c.Attr = new TermAttr { Fg = Palette.Foreground, Bg = Palette.Background, Flags = 0 };
            for (int i = 0; i < cols; i++) l.Cells[i] = c;
            return l;
        }

        TermCell BlankCell()
        {
            TermCell c = new TermCell();
            c.Ch = ' '; c.Width = 1;
            c.Attr = new TermAttr { Fg = Palette.Foreground, Bg = Palette.Background, Flags = 0 };
            return c;
        }

        void ResetPen()
        {
            _fg = Palette.Foreground;
            _bg = Palette.Background;
            _penFgIndex = -1;
            _penFlags = 0;
            _pen = new TermAttr { Fg = _fg, Bg = _bg, Flags = 0 };
        }

        Color _fg, _bg;

        TermAttr EffectivePen()
        {
            Color fg = _fg;
            if ((_penFlags & (byte)CellFlags.Bold) != 0 && _penFgIndex >= 0 && _penFgIndex < 8)
                fg = Palette.Ansi[_penFgIndex + 8];
            Color bg = _bg;
            if ((_penFlags & (byte)CellFlags.Faint) != 0)
                fg = Theme.Blend(fg, bg, 0.5f);
            if ((_penFlags & (byte)CellFlags.Reverse) != 0)
            {
                Color t = fg; fg = bg; bg = t;
            }
            if ((_penFlags & (byte)CellFlags.Hidden) != 0) fg = bg;
            return new TermAttr { Fg = fg, Bg = bg, Flags = _penFlags };
        }

        TermCell CurrentBlank(Color bg)
        {
            TermCell c = new TermCell();
            c.Ch = ' '; c.Width = 1;
            c.Attr = new TermAttr { Fg = Palette.Foreground, Bg = bg, Flags = 0 };
            return c;
        }

        void ClearRow(int y, int x0, int x1, Color bg)
        {
            if (y < 0 || y >= Rows) return;
            TermLine l = _screen[y];
            if (x0 < 0) x0 = 0; if (x1 > Cols) x1 = Cols;
            TermCell c = CurrentBlank(bg);
            for (int x = x0; x < x1; x++) l.Cells[x] = c;
        }

        public void ClearScrollback()
        {
            if (_scrollback.Count == 0) return;
            _docStart += _scrollback.Count;
            _scrollback.Clear();
            Action<int> h = ScrollbackTrimmed;
            if (h != null) h(int.MaxValue);
        }

        void PushScrollback(TermLine line)
        {
            if (_altScreen) return;
            _scrollback.Add(line);
            while (_scrollback.Count > ScrollbackLimit)
            {
                _scrollback.RemoveAt(0);
                _docStart++;
                Action<int> h = ScrollbackTrimmed;
                if (h != null) h(1);
            }
        }

        public void ScrollUp(int n)
        {
            if (n <= 0) return;
            ScrollRegionUp(_scrollTop, _scrollBottom, n);
        }

        public void ScrollDown(int n)
        {
            if (n <= 0) return;
            ScrollRegionDown(_scrollTop, _scrollBottom, n);
        }

        void ScrollRegionUp(int top, int bottom, int n)
        {
            if (top < 0) top = 0; if (bottom >= Rows) bottom = Rows - 1;
            if (bottom < top) return;
            for (int k = 0; k < n; k++)
            {
                if (top == 0 && bottom == Rows - 1) PushScrollback(_screen[0]);
                for (int y = top; y < bottom; y++) _screen[y] = _screen[y + 1];
                _screen[bottom] = BlankLine(Cols);
            }
        }

        void ScrollRegionDown(int top, int bottom, int n)
        {
            if (top < 0) top = 0; if (bottom >= Rows) bottom = Rows - 1;
            if (bottom < top) return;
            for (int k = 0; k < n; k++)
            {
                for (int y = bottom; y > top; y--) _screen[y] = _screen[y - 1];
                _screen[top] = BlankLine(Cols);
            }
        }

        public void LineFeed()
        {
            _wrapPending = false;
            if (_cy == _scrollBottom) ScrollRegionUp(_scrollTop, _scrollBottom, 1);
            else if (_cy < Rows - 1) _cy++;
        }

        void ReverseIndex()
        {
            _wrapPending = false;
            if (_cy == _scrollTop) ScrollRegionDown(_scrollTop, _scrollBottom, 1);
            else if (_cy > 0) _cy--;
        }

        void CarriageReturn() { _cx = 0; _wrapPending = false; }

        void Backspace()
        {
            _wrapPending = false;
            if (_cx > 0) _cx--;
        }

        void TabForward(int n)
        {
            _wrapPending = false;
            for (int k = 0; k < n; k++)
            {
                int x = _cx + 1;
                while (x < Cols - 1 && !_tabStops[x]) x++;
                _cx = Math.Min(Cols - 1, x);
            }
        }

        void TabBackward(int n)
        {
            _wrapPending = false;
            for (int k = 0; k < n; k++)
            {
                int x = _cx - 1;
                while (x > 0 && !_tabStops[x]) x--;
                _cx = Math.Max(0, x);
            }
        }

        bool[] _tabStops;

        void ResetTabStops()
        {
            _tabStops = new bool[Math.Max(Cols, 1)];
            for (int i = 0; i < _tabStops.Length; i++) _tabStops[i] = (i % 8 == 0);
        }

        public void Reset()
        {
            _scrollback.Clear();
            _docStart = 0;
            _altScreen = false;
            _altSavedScreen = null;
            Cols = Math.Max(1, Cols); Rows = Math.Max(1, Rows);
            _screen = new TermLine[Rows];
            for (int i = 0; i < Rows; i++) _screen[i] = BlankLine(Cols);
            _cx = 0; _cy = 0;
            _scrollTop = 0; _scrollBottom = Rows - 1;
            _wrapPending = false;
            ResetPen();
            ResetTabStops();
            CursorVisible = true; CursorBlink = true; CursorShape = CursorShape.Bar;
            ApplicationCursorKeys = false; OriginMode = false; AutoWrap = true;
            InsertMode = false; BracketedPaste = false; FocusEventMode = false;
            MouseMode = MouseTracking.None; SgrMouse = false; UrxvtMouse = false;
        }

        public void Resize(int newCols, int newRows)
        {
            if (newCols < 1) newCols = 1;
            if (newRows < 1) newRows = 1;
            if (newCols == Cols && newRows == Rows) return;
            int oldRows = Rows;
            int oldCols = Cols;
            List<TermLine> all = new List<TermLine>();
            int extra = newRows - oldRows;
            int skip = 0, pull = 0;

            if (extra > 0)
            {
                if (!_altScreen) pull = Math.Min(extra, _scrollback.Count);
                for (int i = _scrollback.Count - pull; i < _scrollback.Count; i++) all.Add(_scrollback[i]);
                if (pull > 0) _scrollback.RemoveRange(_scrollback.Count - pull, pull);
                _cy += pull;
            }
            else if (extra < 0)
            {
                skip = Math.Min(-extra, oldRows);
                if (!_altScreen)
                    for (int i = 0; i < skip; i++) PushScrollback(_screen[i]);
                _cy -= skip;
            }

            int startY = extra < 0 ? skip : 0;
            for (int y = startY; y < oldRows; y++) all.Add(_screen[y]);
            int need = newRows - all.Count;
            for (int i = 0; i < need; i++) all.Add(BlankLine(newCols));

            _screen = new TermLine[newRows];
            for (int y = 0; y < newRows; y++)
            {
                TermLine src = all[y];
                if (src.Cells.Length == newCols) { _screen[y] = src; continue; }
                TermLine nl = BlankLine(newCols);
                int n = Math.Min(newCols, src.Cells.Length);
                for (int x = 0; x < n; x++) nl.Cells[x] = src.Cells[x];
                nl.Wrapped = src.Wrapped && src.Cells.Length <= newCols;
                // fix a dangling wide lead at the right edge
                if (n > 0 && n == newCols && nl.Cells[n - 1].Width == 2)
                    nl.Cells[n - 1] = BlankCell();
                _screen[y] = nl;
            }

            Cols = newCols; Rows = newRows;
            _scrollTop = 0; _scrollBottom = Rows - 1;
            if (Rows > 0)
            {
                if (_cy < 0) _cy = 0;
                if (_cy >= Rows) _cy = Rows - 1;
                if (_cx < 0) _cx = 0;
                if (_cx >= Cols) _cx = Cols - 1;
            }
            ResetTabStops();
            _wrapPending = false;
        }

        // ---------- printing ----------

        int CharWidth(int cp)
        {
            if (cp == 0) return 0;
            if (cp < 32 || (cp >= 0x7F && cp < 0xA0)) return 0;
            if (cp >= 0x0300 && cp <= 0x036F) return 0;
            if (cp >= 0x1AB0 && cp <= 0x1AFF) return 0;
            if (cp >= 0x1DC0 && cp <= 0x1DFF) return 0;
            if (cp >= 0x20D0 && cp <= 0x20FF) return 0;
            if (cp >= 0xFE00 && cp <= 0xFE0F) return 0;
            if (cp >= 0xFE20 && cp <= 0xFE2F) return 0;
            if (cp == 0x200B || cp == 0x200C || cp == 0x200D) return 0;
            if ((cp >= 0x1100 && cp <= 0x115F) || (cp >= 0x2E80 && cp <= 0x303E) ||
                (cp >= 0x3041 && cp <= 0x33FF) || (cp >= 0x3400 && cp <= 0x4DBF) ||
                (cp >= 0x4E00 && cp <= 0x9FFF) || (cp >= 0xA000 && cp <= 0xA4CF) ||
                (cp >= 0xAC00 && cp <= 0xD7A3) || (cp >= 0xF900 && cp <= 0xFAFF) ||
                (cp >= 0xFE10 && cp <= 0xFE19) || (cp >= 0xFE30 && cp <= 0xFE6F) ||
                (cp >= 0xFF00 && cp <= 0xFF60) || (cp >= 0xFFE0 && cp <= 0xFFE6) ||
                (cp >= 0x1F300 && cp <= 0x1FAFF) || (cp >= 0x20000 && cp <= 0x3FFFD))
                return 2;
            return 1;
        }

        void Print(int cp)
        {
            if (cp < 0) return;
            int width = CharWidth(cp);
            if (width == 0)
            {
                // zero-width mark: place it in a non-advancing cell if possible
                if (_cx > 0 && !_wrapPending)
                {
                    TermLine l0 = _screen[_cy];
                    TermCell prev = l0.Cells[_cx - 1];
                    if (prev.Width == 1)
                    {
                        l0.Cells[_cx - 1] = prev; // keep base glyph; mark rendered via overlay cell
                    }
                }
                return;
            }

            if (_wrapPending && AutoWrap)
            {
                _wrapPending = false;
                _cx = 0;
                LineFeed();
            }

            if (width == 2 && _cx >= Cols - 1)
            {
                if (AutoWrap) { _cx = 0; LineFeed(); }
                else { _cx = Cols - 2; if (_cx < 0) _cx = 0; }
            }
            if (width == 2 && _cx + 2 > Cols) { _cx = 0; LineFeed(); }

            if (InsertMode) InsertCharsInternal(width);

            TermLine line = _screen[_cy];
            TermCell cell = new TermCell();
            cell.Attr = EffectivePen();
            cell.Width = (byte)width;
            cell.Ch = (char)cp;
            if (cp > 0xFFFF)
            {
                string s = char.ConvertFromUtf32(cp);
                line.Cells[_cx].Ch = s[0];
                line.Cells[_cx].Width = 1;
                line.Cells[_cx].Attr = cell.Attr;
                if (_cx + 1 < Cols)
                {
                    line.Cells[_cx + 1].Ch = s[1];
                    line.Cells[_cx + 1].Width = 0;
                    line.Cells[_cx + 1].Attr = cell.Attr;
                }
                _lastChar = cp; _lastWidth = 2;
                _cx += 2;
            }
            else
            {
                line.Cells[_cx] = cell;
                if (width == 2 && _cx + 1 < Cols)
                {
                    TermCell cont = new TermCell();
                    cont.Ch = '\0'; cont.Width = 0; cont.Attr = cell.Attr;
                    line.Cells[_cx + 1] = cont;
                }
                _lastChar = cp; _lastWidth = width;
                _cx += width;
            }

            if (_cx >= Cols)
            {
                _cx = Cols - 1;
                _wrapPending = AutoWrap;
            }
        }

        void InsertCharsInternal(int n)
        {
            if (n <= 0) return;
            TermLine l = _screen[_cy];
            if (n > Cols - _cx) n = Cols - _cx;
            for (int x = Cols - 1; x >= _cx + n; x--) l.Cells[x] = l.Cells[x - n];
            TermCell b = CurrentBlank(_bg);
            for (int x = _cx; x < _cx + n; x++) l.Cells[x] = b;
        }

        void ApplyAltScreen(bool saveCursor)
        {
            if (_altScreen) return;
            _altSavedScreen = _screen;
            _altSavedX = _cx; _altSavedY = _cy;
            _altSavedPen = _pen; _altSavedFgIndex = _penFgIndex; _altSavedFlags = _penFlags;
            _altSavedFg = _fg; _altSavedBg = _bg;
            _altScrollTop = _scrollTop; _altScrollBottom = _scrollBottom;
            _screen = new TermLine[Rows];
            for (int i = 0; i < Rows; i++) _screen[i] = BlankLine(Cols);
            _cx = 0; _cy = 0;
            _scrollTop = 0; _scrollBottom = Rows - 1;
            _altScreen = true;
            _wrapPending = false;
        }

        void LeaveAltScreen(bool restoreCursor)
        {
            if (!_altScreen) return;
            _screen = _altSavedScreen;
            _altScreen = false;
            if (restoreCursor)
            {
                _cx = _altSavedX; _cy = _altSavedY;
                _fg = _altSavedFg; _bg = _altSavedBg;
                _penFlags = _altSavedFlags; _penFgIndex = _altSavedFgIndex;
            }
            if (_cy < 0) _cy = 0; if (_cy >= Rows) _cy = Rows - 1;
            if (_cx < 0) _cx = 0; if (_cx >= Cols) _cx = Cols - 1;
            _scrollTop = 0; _scrollBottom = Rows - 1;
            _wrapPending = false;
        }
    }
}
