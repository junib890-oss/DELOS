using System;
using System.Collections.Generic;
using System.Text;

namespace Delos
{
    public sealed partial class Terminal
    {
        // parser states
        const int StGround = 0, StEsc = 1, StEscInter = 2, StCsi = 3, StCsiInter = 4,
                  StOsc = 5, StOscEsc = 6, StString = 7, StEscHash = 8;

        int _state;
        readonly StringBuilder _osc = new StringBuilder();
        readonly int[] _params = new int[32];
        int _paramCount;
        int _curParam;
        bool _curSet;
        char _csiPrefix;
        char _inter;

        System.Text.Decoder _decoder = Encoding.UTF8.GetDecoder();
        readonly char[] _charBuf = new char[8192];

        public void Feed(byte[] data)
        {
            if (data == null || data.Length == 0) return;
            int n = _decoder.GetChars(data, 0, data.Length, _charBuf, 0, false);
            for (int i = 0; i < n; i++)
            {
                char c = _charBuf[i];
                if (char.IsHighSurrogate(c) && i + 1 < n && char.IsLowSurrogate(_charBuf[i + 1]))
                {
                    ProcessChar(char.ConvertToUtf32(c, _charBuf[i + 1]));
                    i++;
                }
                else if (char.IsSurrogate(c)) { }
                else ProcessChar(c);
            }
        }

        public void Feed(string text)
        {
            Feed(Encoding.UTF8.GetBytes(text ?? ""));
        }

        void ProcessChar(int cp)
        {
            if (cp == 0x18 || cp == 0x1A) { _state = StGround; return; }

            switch (_state)
            {
                case StGround:
                    if (cp == 0x1B) { _state = StEsc; return; }
                    if (cp < 0x20) { ExecuteControl(cp); return; }
                    if (cp == 0x7F) return;
                    Print(cp);
                    return;

                case StEsc:
                    EscChar(cp);
                    return;

                case StEscInter:
                    _state = StGround;
                    return;

                case StEscHash:
                    if (cp == '8')
                    {
                        for (int y = 0; y < Rows; y++)
                        {
                            TermLine l = _screen[y];
                            for (int x = 0; x < Cols; x++)
                            {
                                TermCell cell = new TermCell();
                                cell.Ch = 'E'; cell.Width = 1;
                                cell.Attr = new TermAttr { Fg = Palette.Foreground, Bg = Palette.Background, Flags = 0 };
                                l.Cells[x] = cell;
                            }
                        }
                    }
                    _state = StGround;
                    return;

                case StCsi:
                    CsiChar(cp);
                    return;

                case StCsiInter:
                    if (cp < 0x20) { ExecuteControl(cp); return; }
                    if (cp >= 0x40 && cp <= 0x7E) { ExecuteCsi((char)cp); _state = StGround; return; }
                    if (cp >= 0x20 && cp <= 0x2F) { _inter = (char)cp; return; }
                    _state = StGround;
                    return;

                case StOsc:
                    if (cp == 0x07) { DispatchOsc(); _state = StGround; return; }
                    if (cp == 0x1B) { _state = StOscEsc; return; }
                    if (cp == 0x9C) { DispatchOsc(); _state = StGround; return; }
                    if (_osc.Length < 8192) _osc.Append((char)cp);
                    return;

                case StOscEsc:
                    if (cp == '\\') { DispatchOsc(); _state = StGround; return; }
                    if (cp == '[') { _state = StCsi; BeginCsi(); return; }
                    _state = StGround;
                    return;

                case StString:
                    if (cp == 0x1B) { _state = StOscEsc; return; } // treats ST properly enough
                    if (cp == 0x9C) { _state = StGround; return; }
                    return;
            }
        }

        void EscChar(int cp)
        {
            switch (cp)
            {
                case '[': BeginCsi(); _state = StCsi; return;
                case ']': _osc.Length = 0; _state = StOsc; return;
                case 'P': _state = StString; return;
                case 'X': _state = StString; return;
                case '^': _state = StString; return;
                case '_': _state = StString; return;
                case '(': case ')': case '*': case '+': case '-': case '.': case '/':
                    _state = StEscInter; return;
                case '#': _state = StEscHash; return;
                case '7': SaveCursor(); _state = StGround; return;
                case '8': RestoreCursor(); _state = StGround; return;
                case 'D': LineFeed(); _state = StGround; return;
                case 'E': CarriageReturn(); LineFeed(); _state = StGround; return;
                case 'M': ReverseIndex(); _state = StGround; return;
                case 'H':
                    if (_cx >= 0 && _cx < Cols && _tabStops != null && _cx < _tabStops.Length) _tabStops[_cx] = true;
                    _state = StGround; return;
                case 'c': Reset(); _state = StGround; return;
                case '\\': case '=': case '>': case 'F': case 'G':
                    _state = StGround; return;
                case ' ': _state = StEscInter; return;
                default:
                    _state = StGround;
                    return;
            }
        }

        void BeginCsi()
        {
            _paramCount = 0;
            _curParam = 0;
            _curSet = false;
            _csiPrefix = '\0';
            _inter = '\0';
        }

        void PushParam()
        {
            if (_paramCount < _params.Length - 1)
                _params[_paramCount++] = _curSet ? _curParam : -1;
            _curParam = 0;
            _curSet = false;
        }

        void CsiChar(int cp)
        {
            if (cp < 0x20) { ExecuteControl(cp); return; }
            if (cp >= '0' && cp <= '9')
            {
                if (!_curSet) { _curParam = 0; _curSet = true; }
                if (_curParam < 100000) _curParam = _curParam * 10 + (cp - '0');
                return;
            }
            if (cp == ';' || cp == ':')
            {
                PushParam();
                return;
            }
            if (cp >= 0x3C && cp <= 0x3F && _paramCount == 0 && !_curSet)
            {
                _csiPrefix = (char)cp;
                return;
            }
            if (cp >= 0x20 && cp <= 0x2F)
            {
                _inter = (char)cp;
                PushParam();
                _state = StCsiInter;
                return;
            }
            if (cp >= 0x40 && cp <= 0x7E)
            {
                if (_curSet || _paramCount > 0) PushParam();
                ExecuteCsi((char)cp);
                _state = StGround;
                return;
            }
            _state = StGround;
        }

        int P(int index, int def)
        {
            if (index < 0 || index >= _paramCount) return def;
            int v = _params[index];
            return v < 0 ? def : v;
        }

        int PClamp(int index, int def, int lo, int hi)
        {
            int v = P(index, def);
            if (v < lo) v = lo;
            if (v > hi) v = hi;
            return v;
        }

        void DispatchOsc()
        {
            string s = _osc.ToString();
            _osc.Length = 0;
            if (s.Length == 0) return;
            int semi = s.IndexOf(';');
            string code = semi < 0 ? s : s.Substring(0, semi);
            string rest = semi < 0 ? "" : s.Substring(semi + 1);
            switch (code)
            {
                case "0":
                case "1":
                case "2":
                    SetTitle(rest);
                    break;
                case "52":
                    {
                        int cut = rest.IndexOf(';');
                        if (cut >= 0)
                        {
                            string payload = rest.Substring(cut + 1);
                            try
                            {
                                byte[] raw = Convert.FromBase64String(payload);
                                string text = Encoding.UTF8.GetString(raw);
                                Action<string> h = ClipboardWrite;
                                if (h != null) h(text);
                            }
                            catch { }
                        }
                    }
                    break;
                case "4":
                case "10":
                case "11":
                case "12":
                case "104":
                case "110":
                case "111":
                case "112":
                case "7":
                case "9":
                case "8":
                case "133":
                case "633":
                    break;
            }
        }

        void ExecuteControl(int cp)
        {
            switch (cp)
            {
                case 0x07:
                    {
                        Action h = BellRang;
                        if (h != null) h();
                    }
                    break;
                case 0x08: Backspace(); break;
                case 0x09: TabForward(1); break;
                case 0x0A: case 0x0B: case 0x0C: LineFeed(); break;
                case 0x0D: CarriageReturn(); break;
                default: break;
            }
        }

        void SaveCursor()
        {
            _savedX = _cx; _savedY = _cy;
            _savedFg = _fg; _savedBg = _bg; _savedFgIndex = _penFgIndex;
            _savedFlags = _penFlags;
        }

        void RestoreCursor()
        {
            _cx = _savedX; _cy = _savedY;
            _fg = _savedFg; _bg = _savedBg; _penFgIndex = _savedFgIndex;
            _penFlags = _savedFlags;
            if (_cx < 0) _cx = 0; if (_cx >= Cols) _cx = Cols - 1;
            if (_cy < 0) _cy = 0; if (_cy >= Rows) _cy = Rows - 1;
            _wrapPending = false;
        }
    }
}
