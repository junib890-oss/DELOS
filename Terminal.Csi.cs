using System;
using System.Drawing;
using System.Text;

namespace Delos
{
    public sealed partial class Terminal
    {
        byte _savedFlags;

        void Respond(string s)
        {
            Action<byte[]> h = Response;
            if (h != null) h(Encoding.UTF8.GetBytes(s));
        }

        void ExecuteCsi(char final)
        {
            if (_csiPrefix == '?')
            {
                switch (final)
                {
                    case 'h': SetPrivateModes(true); break;
                    case 'l': SetPrivateModes(false); break;
                    case 'J': EraseInDisplay(P(0, 0)); break;
                    case 'K': EraseInLine(P(0, 0)); break;
                    case 'n':
                        if (P(0, 0) == 6) Respond("\x1b[?" + (_cy + 1) + ";" + (_cx + 1) + "R");
                        break;
                    case 'c': Respond("\x1b[?1;2c"); break;
                    case 'm': SetSgr(); break;
                    case 'r': break;
                }
                return;
            }
            if (_csiPrefix == '>')
            {
                if (final == 'c') Respond("\x1b[>0;276;0c");
                return;
            }
            if (_csiPrefix == '=') return;

            switch (final)
            {
                case '@': InsertCharsInternal(P(0, 1)); _wrapPending = false; break;
                case 'A':
                    {
                        int n = P(0, 1);
                        int top = OriginMode ? _scrollTop : 0;
                        _cy = Math.Max(top, _cy - n); _wrapPending = false;
                    }
                    break;
                case 'B':
                case 'e':
                    {
                        int n = P(0, 1);
                        int bottom = OriginMode ? _scrollBottom : Rows - 1;
                        _cy = Math.Min(bottom, _cy + n); _wrapPending = false;
                    }
                    break;
                case 'C':
                case 'a':
                    _cx = Math.Min(Cols - 1, _cx + P(0, 1)); _wrapPending = false; break;
                case 'D':
                    _cx = Math.Max(0, _cx - P(0, 1)); _wrapPending = false; break;
                case 'E':
                    {
                        int n = P(0, 1);
                        int bottom = OriginMode ? _scrollBottom : Rows - 1;
                        _cy = Math.Min(bottom, _cy + n); _cx = 0; _wrapPending = false;
                    }
                    break;
                case 'F':
                    {
                        int n = P(0, 1);
                        int top = OriginMode ? _scrollTop : 0;
                        _cy = Math.Max(top, _cy - n); _cx = 0; _wrapPending = false;
                    }
                    break;
                case 'G':
                case '`':
                    _cx = Math.Min(Cols - 1, Math.Max(0, P(0, 1) - 1)); _wrapPending = false; break;
                case 'H':
                case 'f': CursorPosition(P(0, 1), P(1, 1)); break;
                case 'I': TabForward(P(0, 1)); break;
                case 'Z': TabBackward(P(0, 1)); break;
                case 'J': EraseInDisplay(P(0, 0)); break;
                case 'K': EraseInLine(P(0, 0)); break;
                case 'L':
                    if (_cy >= _scrollTop && _cy <= _scrollBottom) InsertLines(P(0, 1));
                    break;
                case 'M':
                    if (_cy >= _scrollTop && _cy <= _scrollBottom) DeleteLines(P(0, 1));
                    break;
                case 'P': DeleteChars(P(0, 1)); break;
                case 'S': ScrollRegionUp(_scrollTop, _scrollBottom, P(0, 1)); break;
                case 'T': if (P(1, 0) <= 1) ScrollRegionDown(_scrollTop, _scrollBottom, P(0, 1)); break;
                case 'X': EraseChars(P(0, 1)); break;
                case 'b':
                    if (_lastChar > 0)
                    {
                        int n = Math.Min(P(0, 1), Cols * Rows);
                        for (int i = 0; i < n; i++) Print(_lastChar);
                    }
                    break;
                case 'c': Respond("\x1b[?1;2c"); break;
                case 'd': _cy = Math.Min(Rows - 1, Math.Max(0, P(0, 1) - 1)); _wrapPending = false; break;
                case 'g':
                    {
                        int mode = P(0, 0);
                        if (mode == 0 && _cx >= 0 && _cx < _tabStops.Length) _tabStops[_cx] = false;
                        else if (mode == 3) for (int i = 0; i < _tabStops.Length; i++) _tabStops[i] = false;
                    }
                    break;
                case 'h': SetModes(true); break;
                case 'l': SetModes(false); break;
                case 'm': SetSgr(); break;
                case 'n':
                    {
                        int mode = P(0, 0);
                        if (mode == 5) Respond("\x1b[0n");
                        else if (mode == 6) Respond("\x1b[" + (_cy + 1) + ";" + (_cx + 1) + "R");
                    }
                    break;
                case 'q':
                    if (_inter == ' ') SetCursorStyle(P(0, 0));
                    break;
                case 'r':
                    {
                        int top = P(0, 1) - 1;
                        int bottom = P(1, Rows) - 1;
                        if (bottom >= Rows) bottom = Rows - 1;
                        if (top < 0) top = 0;
                        if (bottom > top)
                        {
                            _scrollTop = top; _scrollBottom = bottom;
                            _cx = 0; _cy = OriginMode ? top : 0; _wrapPending = false;
                        }
                    }
                    break;
                case 's': SaveCursor(); break;
                case 'u': RestoreCursor(); break;
                case 't': WindowOps(); break;
                case 'x': Respond("\x1b[2;1;1;120;120;1;0x"); break;
            }
        }

        void CursorPosition(int row, int col)
        {
            int y = row - 1;
            int x = col - 1;
            if (OriginMode) y += _scrollTop;
            if (y < 0) y = 0;
            if (y >= Rows) y = Rows - 1;
            if (OriginMode)
            {
                if (y < _scrollTop) y = _scrollTop;
                if (y > _scrollBottom) y = _scrollBottom;
            }
            if (x < 0) x = 0;
            if (x >= Cols) x = Cols - 1;
            _cx = x; _cy = y;
            _wrapPending = false;
        }

        void EraseInDisplay(int mode)
        {
            Color bg = EffectivePen().Bg;
            if (mode == 0)
            {
                ClearRow(_cy, _cx, Cols, bg);
                for (int y = _cy + 1; y < Rows; y++) ClearRow(y, 0, Cols, bg);
            }
            else if (mode == 1)
            {
                for (int y = 0; y < _cy; y++) ClearRow(y, 0, Cols, bg);
                ClearRow(_cy, 0, _cx + 1, bg);
            }
            else if (mode == 2)
            {
                for (int y = 0; y < Rows; y++) ClearRow(y, 0, Cols, bg);
            }
            else if (mode == 3)
            {
                ClearScrollback();
            }
            _wrapPending = false;
        }

        void EraseInLine(int mode)
        {
            Color bg = EffectivePen().Bg;
            if (mode == 0) ClearRow(_cy, _cx, Cols, bg);
            else if (mode == 1) ClearRow(_cy, 0, _cx + 1, bg);
            else if (mode == 2) ClearRow(_cy, 0, Cols, bg);
            _wrapPending = false;
        }

        void InsertLines(int n)
        {
            if (n <= 0) return;
            if (n > _scrollBottom - _cy + 1) n = _scrollBottom - _cy + 1;
            for (int k = 0; k < n; k++)
            {
                for (int y = _scrollBottom; y > _cy; y--) _screen[y] = _screen[y - 1];
                _screen[_cy] = BlankLine(Cols);
            }
            _cx = 0; _wrapPending = false;
        }

        void DeleteLines(int n)
        {
            if (n <= 0) return;
            if (n > _scrollBottom - _cy + 1) n = _scrollBottom - _cy + 1;
            for (int k = 0; k < n; k++)
            {
                for (int y = _cy; y < _scrollBottom; y++) _screen[y] = _screen[y + 1];
                _screen[_scrollBottom] = BlankLine(Cols);
            }
            _cx = 0; _wrapPending = false;
        }

        void DeleteChars(int n)
        {
            if (n <= 0) return;
            if (n > Cols - _cx) n = Cols - _cx;
            TermLine l = _screen[_cy];
            for (int x = _cx; x < Cols - n; x++) l.Cells[x] = l.Cells[x + n];
            TermCell b = CurrentBlank(EffectivePen().Bg);
            for (int x = Cols - n; x < Cols; x++) l.Cells[x] = b;
            _wrapPending = false;
        }

        void EraseChars(int n)
        {
            if (n <= 0) return;
            ClearRow(_cy, _cx, Math.Min(Cols, _cx + n), EffectivePen().Bg);
            _wrapPending = false;
        }

        void SetCursorStyle(int n)
        {
            switch (n)
            {
                case 0: CursorShape = CursorShape.Bar; CursorBlink = true; break;
                case 1: CursorShape = CursorShape.Block; CursorBlink = true; break;
                case 2: CursorShape = CursorShape.Block; CursorBlink = false; break;
                case 3: CursorShape = CursorShape.Underline; CursorBlink = true; break;
                case 4: CursorShape = CursorShape.Underline; CursorBlink = false; break;
                case 5: CursorShape = CursorShape.Bar; CursorBlink = true; break;
                case 6: CursorShape = CursorShape.Bar; CursorBlink = false; break;
            }
        }

        void WindowOps()
        {
            int mode = P(0, 0);
            switch (mode)
            {
                case 14:
                    Respond("\x1b[4;" + (CellPixelHeight * Rows) + ";" + (CellPixelWidth * Cols) + "t");
                    break;
                case 16:
                    Respond("\x1b[6;" + CellPixelHeight + ";" + CellPixelWidth + "t");
                    break;
                case 18:
                    Respond("\x1b[8;" + Rows + ";" + Cols + "t");
                    break;
                case 19:
                    Respond("\x1b[9;" + Rows + ";" + Cols + "t");
                    break;
            }
        }

        void SetModes(bool enable)
        {
            for (int i = 0; i < _paramCount; i++)
            {
                int m = P(i, 0);
                if (m == 4) InsertMode = enable;
            }
        }

        void SetPrivateModes(bool enable)
        {
            for (int i = 0; i < _paramCount; i++)
            {
                int m = P(i, 0);
                switch (m)
                {
                    case 1: ApplicationCursorKeys = enable; break;
                    case 6:
                        OriginMode = enable;
                        _cx = 0; _cy = enable ? _scrollTop : 0; _wrapPending = false;
                        break;
                    case 7: AutoWrap = enable; if (!enable) _wrapPending = false; break;
                    case 12: CursorBlink = enable; break;
                    case 25: CursorVisible = enable; break;
                    case 47:
                        if (enable) ApplyAltScreen(false);
                        else LeaveAltScreen(false);
                        break;
                    case 1047:
                        if (enable) ApplyAltScreen(false);
                        else LeaveAltScreen(false);
                        break;
                    case 1048:
                        if (enable) SaveCursor(); else RestoreCursor();
                        break;
                    case 1049:
                        if (enable) { SaveCursor(); ApplyAltScreen(true); }
                        else { LeaveAltScreen(true); RestoreCursor(); }
                        break;
                    case 1000: MouseMode = enable ? MouseTracking.Normal : MouseTracking.None; break;
                    case 1002: MouseMode = enable ? MouseTracking.Button : MouseTracking.None; break;
                    case 1003: MouseMode = enable ? MouseTracking.Any : MouseTracking.None; break;
                    case 1006: SgrMouse = enable; break;
                    case 1015: UrxvtMouse = enable; break;
                    case 2004: BracketedPaste = enable; break;
                    case 1004: FocusEventMode = enable; break;
                }
            }
        }

        void SetSgr()
        {
            if (_paramCount == 0) { ResetPen(); return; }
            for (int i = 0; i < _paramCount; i++)
            {
                int n = P(i, 0);
                switch (n)
                {
                    case 0: ResetPen(); break;
                    case 1: _penFlags |= (byte)CellFlags.Bold; break;
                    case 2: _penFlags |= (byte)CellFlags.Faint; break;
                    case 3: _penFlags |= (byte)CellFlags.Italic; break;
                    case 4: case 21: _penFlags |= (byte)CellFlags.Underline; break;
                    case 5: case 6: _penFlags |= (byte)CellFlags.Blink; break;
                    case 7: _penFlags |= (byte)CellFlags.Reverse; break;
                    case 8: _penFlags |= (byte)CellFlags.Hidden; break;
                    case 9: _penFlags |= (byte)CellFlags.Strike; break;
                    case 22: _penFlags &= (byte)~(CellFlags.Bold | CellFlags.Faint); break;
                    case 23: _penFlags &= (byte)~CellFlags.Italic; break;
                    case 24: _penFlags &= (byte)~CellFlags.Underline; break;
                    case 25: _penFlags &= (byte)~CellFlags.Blink; break;
                    case 27: _penFlags &= (byte)~CellFlags.Reverse; break;
                    case 28: _penFlags &= (byte)~CellFlags.Hidden; break;
                    case 29: _penFlags &= (byte)~CellFlags.Strike; break;
                    case 39: _fg = Palette.Foreground; _penFgIndex = -1; break;
                    case 49: _bg = Palette.Background; break;
                    case 38:
                    case 48:
                        i = ApplyExtendedColor(i, n == 38);
                        break;
                    default:
                        if (n >= 30 && n <= 37)
                        {
                            _fg = Palette.Ansi[n - 30]; _penFgIndex = n - 30;
                        }
                        else if (n >= 40 && n <= 47)
                        {
                            _bg = Palette.Ansi[n - 40];
                        }
                        else if (n >= 90 && n <= 97)
                        {
                            _fg = Palette.Ansi[n - 90 + 8]; _penFgIndex = n - 90 + 8;
                        }
                        else if (n >= 100 && n <= 107)
                        {
                            _bg = Palette.Ansi[n - 100 + 8];
                        }
                        break;
                }
            }
        }

        int ApplyExtendedColor(int i, bool foreground)
        {
            int mode = P(i + 1, 0);
            if (mode == 5)
            {
                int idx = P(i + 2, 0);
                Color c = Palette.Indexed(idx);
                if (foreground) { _fg = c; _penFgIndex = idx < 16 ? idx : -1; }
                else _bg = c;
                return i + 2;
            }
            if (mode == 2)
            {
                int j = i + 2;
                while (j < _paramCount && _params[j] < 0) j++;
                int r = Math.Max(0, Math.Min(255, P(j, 0)));
                int g = Math.Max(0, Math.Min(255, P(j + 1, 0)));
                int b = Math.Max(0, Math.Min(255, P(j + 2, 0)));
                Color c = Color.FromArgb(r, g, b);
                if (foreground) { _fg = c; _penFgIndex = -1; }
                else _bg = c;
                return j + 2;
            }
            return i;
        }
    }
}
