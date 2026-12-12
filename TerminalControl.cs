using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Delos
{
    public sealed partial class TerminalControl : Control
    {
        readonly Terminal _term;
        readonly ConPtySession _session;
        readonly ProfileConfig _profile;
        readonly SettingsConfig _settings;
        readonly Timer _pump;
        readonly Timer _blink;
        readonly ConcurrentQueue<byte[]> _queue = new ConcurrentQueue<byte[]>();
        readonly StringBuilder _pendingText = new StringBuilder();

        int _fontSize;
        string _fontFace;
        int _cw = 8, _ch = 18;
        int _gridX = 20, _gridY = 20;
        int _scrollOffset;
        bool _blinkPhase;

        // selection
        bool _selecting;
        long _selAnchorDoc;
        int _selAnchorCol;
        long _selEndDoc;
        int _selEndCol;
        bool _hasSelection;

        // mouse report
        bool _mouseReporting;
        int _mouseButton;
        int _lastMouseCol, _lastMouseRow;
        bool _hoveringScrollbar;
        Rectangle _scrollThumb;

        // search
        TextBox _searchBox;
        bool _searchActive;
        string _searchQuery = "";
        readonly List<SearchHit> _hits = new List<SearchHit>();
        int _hitIndex = -1;

        char _pendingHighSurrogate;

        public event Action<TerminalControl> TitleChanged;
        public event Action<TerminalControl> Exited;
        public event Action<TerminalControl> UserFocused;
        public event Action<TerminalControl, bool> ZoomRequested; // bool: up
        public event Action<TerminalControl> NewTabRequested;

        public Terminal Terminal { get { return _term; } }
        public ProfileConfig Profile { get { return _profile; } }
        public int FontSize { get { return _fontSize; } }
        public string FontFace { get { return _fontFace; } }
        public bool ShellExited { get; private set; }

        public TerminalControl(ProfileConfig profile, SettingsConfig settings, Palette palette)
        {
            _profile = profile;
            _settings = settings;
            _fontSize = profile.FontSize > 0 ? profile.FontSize : settings.FontSize;
            _fontFace = string.IsNullOrEmpty(profile.FontFace) ? settings.FontFace : profile.FontFace;
            if (string.IsNullOrEmpty(_fontFace)) _fontFace = Theme.MonoFamily;

            SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.StandardClick, true);
            BackColor = Theme.Panel;
            TabStop = true;
            ImeMode = ImeMode.NoControl;

            _term = new Terminal(80, 24, palette, settings.Scrollback);
            _term.TitleChanged += t => { Action<TerminalControl> h = TitleChanged; if (h != null) h(this); };
            _term.Response += bytes => { try { _session.Write(bytes); } catch { } };
            _term.BellRang += OnBell;
            _term.ClipboardWrite += text => { try { Clipboard.SetText(text ?? ""); } catch { } };
            _term.ScrollbackTrimmed += n =>
            {
                if (_hasSelection && _selAnchorDoc < _term.DocStart) ClearSelection();
            };

            _searchBox = new TextBox();
            _searchBox.BorderStyle = BorderStyle.None;
            _searchBox.BackColor = Color.FromArgb(26, 18, 46);
            _searchBox.ForeColor = Theme.Text;
            _searchBox.Font = Theme.Ui(9.75f);
            _searchBox.Visible = false;
            _searchBox.TextChanged += (s, e) => { _searchQuery = _searchBox.Text; RecomputeSearch(); };
            _searchBox.KeyDown += SearchBoxKeyDown;
            Controls.Add(_searchBox);

            _pump = new Timer();
            _pump.Interval = 12;
            _pump.Tick += (s, e) => Pump();
            _pump.Start();

            _blink = new Timer();
            _blink.Interval = 530;
            _blink.Tick += (s, e) => { _blinkPhase = !_blinkPhase; InvalidateCursor(); };
            _blink.Start();

            string cmd = SettingsStore.Expand(profile.Commandline);
            string cwd = SettingsStore.Expand(profile.StartingDirectory);
            string sid = Guid.NewGuid().ToString();
            ConPtySession session = null;
            try
            {
                session = ConPtySession.Start(cmd, cwd, 80, 24, sid, profile.Guid);
            }
            catch (Exception ex)
            {
                _term.Feed("\x1b[31mDELOS: failed to start " + profile.Name + "\x1b[0m\r\n" + ex.Message + "\r\n");
            }
            _session = session;
            if (_session != null)
            {
                _session.DataReceived += bytes => _queue.Enqueue(bytes);
                _session.Exited += () => { try { if (IsHandleCreated) BeginInvoke(new Action(OnShellExited)); } catch { } };
            }
        }

        void OnShellExited()
        {
            if (ShellExited) return;
            ShellExited = true;
            Action<TerminalControl> h = Exited;
            if (h != null) h(this);
        }

        void OnBell()
        {
            try
            {
                System.Media.SystemSounds.Exclamation.Play();
                Form f = FindForm();
                if (f != null)
                {
                    Native.FLASHWINFO fi = new Native.FLASHWINFO();
                    fi.cbSize = Marshal.SizeOf(typeof(Native.FLASHWINFO));
                    fi.hwnd = f.Handle;
                    fi.dwFlags = 3; // FLASHW_ALL | FLASHW_TIMERNOFG
                    fi.uCount = 2;
                    Native.FlashWindowEx(ref fi);
                }
            }
            catch { }
        }

        public void StartSession()
        {
            // session already starts in the constructor; kept for API symmetry
        }

        void Pump()
        {
            bool any = false;
            byte[] chunk;
            while (_queue.TryDequeue(out chunk)) { FeedInternal(chunk); any = true; }
            if (any) Invalidate();
        }

        void FeedInternal(byte[] data)
        {
            long before = _term.TotalLines;
            _term.Feed(data);
            long after = _term.TotalLines;
            if (_scrollOffset > 0 && after > before)
            {
                _scrollOffset += (int)(after - before);
                ClampScroll();
            }
            if (_hits.Count > 0 && after != before) { }
        }

        public void WriteText(string s)
        {
            if (_session == null || string.IsNullOrEmpty(s)) return;
            _session.Write(s);
        }

        public void WriteBytes(byte[] b)
        {
            if (_session == null) return;
            _session.Write(b);
        }

        void SendText(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (_scrollOffset != 0) { _scrollOffset = 0; ClampScroll(); }
            WriteText(s);
        }

        // ---------------- layout ----------------

        public Rectangle PanelRect
        {
            get { return new Rectangle(8, 8, Math.Max(1, Width - 16), Math.Max(1, Height - 16)); }
        }

        Font TerminalFont
        {
            get { return Theme.Mono(_fontSize, FontStyle.Regular); }
        }

        void UpdateMetrics()
        {
            using (Graphics g = Graphics.FromHwnd(Handle))
            {
                Font f = TerminalFont;
                SizeF sz = g.MeasureString("MMMMMMMMMMMMMMMMMMMM", f, PointF.Empty, StringFormat.GenericTypographic);
                _cw = Math.Max(1, (int)Math.Round(sz.Width / 20f));
                _ch = Math.Max(1, (int)Math.Round(f.GetHeight(g) * 1.12f));
            }
        }

        public void RelayoutGrid()
        {
            if (Width <= 0 || Height <= 0) return;
            UpdateMetrics();
            Rectangle p = PanelRect;
            int innerW = p.Width - 24;
            int innerH = p.Height - 18;
            int cols = Math.Max(2, innerW / _cw);
            int rows = Math.Max(2, innerH / _ch);
            _gridX = p.X + 12;
            _gridY = p.Y + 9;
            _term.SetCellPixels(_cw, _ch);
            if (cols != _term.Cols || rows != _term.Rows)
            {
                _term.Resize(cols, rows);
                if (_session != null) _session.Resize(cols, rows);
                if (_hasSelection && _selAnchorDoc < _term.DocStart) ClearSelection();
                ClampScroll();
            }
            PositionSearchBox();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (IsHandleCreated) RelayoutGrid();
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RelayoutGrid();
        }

        // ---------------- keyboard ----------------

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_searchActive)
            {
                if (keyData == Keys.Escape) { CloseSearch(); return true; }
                if (keyData == Keys.Enter) { NextHit(1); return true; }
                if (keyData == (Keys.Shift | Keys.Enter)) { NextHit(-1); return true; }
            }

            Keys k = keyData & Keys.KeyCode;
            Keys mods = keyData & Keys.Modifiers;

            if (k == Keys.C && mods == (Keys.Control | Keys.Shift)) { CopySelection(); return true; }
            if (k == Keys.C && mods == Keys.Control && _hasSelection) { CopySelection(); return true; }
            if ((k == Keys.V && mods == (Keys.Control | Keys.Shift)) || (k == Keys.V && mods == Keys.Control) ||
                (k == Keys.Insert && mods == (Keys.Shift)))
            { Paste(); return true; }
            if (k == Keys.A && mods == (Keys.Control | Keys.Shift)) { SelectAll(); return true; }
            if (k == Keys.F && mods == (Keys.Control | Keys.Shift)) { OpenSearch(); return true; }
            if (k == Keys.T && mods == (Keys.Control | Keys.Shift)) { Action<TerminalControl> h = NewTabRequested; if (h != null) h(this); return true; }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0102) // WM_CHAR
            {
                int w = (int)m.WParam & 0xFFFF;
                HandleChar((char)w);
                return;
            }
            if (m.Msg == 0x0100 || m.Msg == 0x0104) // WM_KEYDOWN / WM_SYSKEYDOWN
            {
                if (HandleKeyDown((Keys)((int)m.WParam & 0xFFFF))) return;
            }
            base.WndProc(ref m);
        }

        void HandleChar(char c)
        {
            if (char.IsHighSurrogate(c)) { _pendingHighSurrogate = c; return; }
            string s = null;
            if (char.IsLowSurrogate(c))
            {
                if (_pendingHighSurrogate != 0) { s = new string(new char[] { _pendingHighSurrogate, c }); _pendingHighSurrogate = '\0'; }
                else return;
            }
            else
            {
                if (c < 32 || c == 127) return;
                s = c.ToString();
            }
            if (_scrollOffset != 0) { _scrollOffset = 0; ClampScroll(); }
            WriteText(s);
        }

        bool HandleKeyDown(Keys key)
        {
            bool ctrl = (Control.ModifierKeys & Keys.Control) != 0;
            bool alt = (Control.ModifierKeys & Keys.Alt) != 0;
            bool shift = (Control.ModifierKeys & Keys.Shift) != 0;
            int mod = 1 + (shift ? 1 : 0) + (alt ? 2 : 0) + (ctrl ? 4 : 0);
            bool app = _term.ApplicationCursorKeys;
            string seq = null;

            switch (key)
            {
                case Keys.Up:
                    seq = (mod > 1) ? "\x1b[1;" + mod + "A" : (app ? "\x1bOA" : "\x1b[A");
                    break;
                case Keys.Down:
                    seq = (mod > 1) ? "\x1b[1;" + mod + "B" : (app ? "\x1bOB" : "\x1b[B");
                    break;
                case Keys.Right:
                    seq = (mod > 1) ? "\x1b[1;" + mod + "C" : (app ? "\x1bOC" : "\x1b[C");
                    break;
                case Keys.Left:
                    seq = (mod > 1) ? "\x1b[1;" + mod + "D" : (app ? "\x1bOD" : "\x1b[D");
                    break;
                case Keys.Home:
                    seq = (mod > 1) ? "\x1b[1;" + mod + "H" : (app ? "\x1bOH" : "\x1b[H");
                    break;
                case Keys.End:
                    seq = (mod > 1) ? "\x1b[1;" + mod + "F" : (app ? "\x1bOF" : "\x1b[F");
                    break;
                case Keys.Insert:
                    seq = mod > 1 ? "\x1b[2;" + mod + "~" : "\x1b[2~";
                    break;
                case Keys.Delete:
                    seq = mod > 1 ? "\x1b[3;" + mod + "~" : "\x1b[3~";
                    break;
                case Keys.Prior:
                    seq = mod > 1 ? "\x1b[5;" + mod + "~" : "\x1b[5~";
                    break;
                case Keys.Next:
                    seq = mod > 1 ? "\x1b[6;" + mod + "~" : "\x1b[6~";
                    break;
                case Keys.Tab:
                    seq = shift ? "\x1b[Z" : "\t";
                    break;
                case Keys.Enter:
                    seq = alt ? "\x1b\r" : "\r";
                    break;
                case Keys.Back:
                    seq = ctrl ? "\x08" : "\x7f";
                    break;
                case Keys.Space:
                    if (ctrl) seq = "\0";
                    else if (alt) seq = "\x1b ";
                    break;
                case Keys.Escape:
                    seq = "\x1b";
                    break;
                case Keys.F1: seq = mod > 1 ? "\x1b[1;" + mod + "P" : "\x1bOP"; break;
                case Keys.F2: seq = mod > 1 ? "\x1b[1;" + mod + "Q" : "\x1bOQ"; break;
                case Keys.F3: seq = mod > 1 ? "\x1b[1;" + mod + "R" : "\x1bOR"; break;
                case Keys.F4: seq = mod > 1 ? "\x1b[1;" + mod + "S" : "\x1bOS"; break;
                case Keys.F5: seq = mod > 1 ? "\x1b[15;" + mod + "~" : "\x1b[15~"; break;
                case Keys.F6: seq = mod > 1 ? "\x1b[17;" + mod + "~" : "\x1b[17~"; break;
                case Keys.F7: seq = mod > 1 ? "\x1b[18;" + mod + "~" : "\x1b[18~"; break;
                case Keys.F8: seq = mod > 1 ? "\x1b[19;" + mod + "~" : "\x1b[19~"; break;
                case Keys.F9: seq = mod > 1 ? "\x1b[20;" + mod + "~" : "\x1b[20~"; break;
                case Keys.F10: seq = mod > 1 ? "\x1b[21;" + mod + "~" : "\x1b[21~"; break;
                case Keys.F11: seq = mod > 1 ? "\x1b[23;" + mod + "~" : "\x1b[23~"; break;
                case Keys.F12: seq = mod > 1 ? "\x1b[24;" + mod + "~" : "\x1b[24~"; break;
            }

            if (seq == null && key >= Keys.A && key <= Keys.Z)
            {
                if (ctrl && !alt)
                {
                    seq = ((char)(key - Keys.A + 1)).ToString();
                }
                else if (alt && !ctrl)
                {
                    char c = (char)('a' + (key - Keys.A));
                    if (shift) c = char.ToUpper(c);
                    seq = "\x1b" + c;
                }
            }

            if (seq == null) return false;
            if (_scrollOffset != 0 && seq != "\x1b[5~" && seq != "\x1b[6~") { _scrollOffset = 0; ClampScroll(); }
            WriteText(seq);
            return true;
        }

        // ---------------- mouse ----------------

        void PointToCell(Point p, out int col, out int row)
        {
            col = (p.X - _gridX) / Math.Max(1, _cw);
            row = (p.Y - _gridY) / Math.Max(1, _ch);
            if (col < 0) col = 0; if (col >= _term.Cols) col = _term.Cols - 1;
            if (row < 0) row = 0; if (row >= _term.Rows) row = _term.Rows - 1;
        }

        long ViewTopDoc
        {
            get
            {
                long top = _term.TotalLines - _term.Rows - _scrollOffset;
                if (top < _term.DocStart) top = _term.DocStart;
                return top;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            Action<TerminalControl> f = UserFocused;
            if (f != null) f(this);

            int col, row;
            PointToCell(e.Location, out col, out row);

            bool shift = (Control.ModifierKeys & Keys.Shift) != 0;
            if (_term.MouseMode != MouseTracking.None && !shift)
            {
                _mouseReporting = true;
                _mouseButton = ButtonCode(e.Button);
                _lastMouseCol = col; _lastMouseRow = row;
                SendMouse(_mouseButton, false, col, row, false, true);
                return;
            }

            if (e.Button == MouseButtons.Left)
            {
                _selecting = true;
                Capture = true;
                long doc = ViewTopDoc + row;
                if (e.Clicks == 2)
                {
                    SelectWord(doc, col);
                    _selecting = false;
                }
                else
                {
                    _selAnchorDoc = doc; _selAnchorCol = col;
                    _selEndDoc = doc; _selEndCol = col;
                    _hasSelection = false;
                }
                Invalidate();
            }
            else if (e.Button == MouseButtons.Right)
            {
                if (_hasSelection) CopySelection();
                else Paste();
            }
            else if (e.Button == MouseButtons.Middle)
            {
                Paste();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int col, row;
            PointToCell(e.Location, out col, out row);
            bool overScroll = _scrollThumb.Contains(e.Location);
            if (overScroll != _hoveringScrollbar) { _hoveringScrollbar = overScroll; Invalidate(); }

            if (_mouseReporting)
            {
                if (_term.MouseMode == MouseTracking.Button || _term.MouseMode == MouseTracking.Any)
                {
                    if (_lastMouseCol != col || _lastMouseRow != row)
                    {
                        _lastMouseCol = col; _lastMouseRow = row;
                        SendMouse(_mouseButton + 32, false, col, row, false, true);
                    }
                }
                return;
            }

            if (_selecting)
            {
                long doc = ViewTopDoc + row;
                if (doc != _selEndDoc || col != _selEndCol)
                {
                    _selEndDoc = doc; _selEndCol = col;
                    _hasSelection = true;
                    Invalidate();
                }
            }
            Cursor = Cursors.IBeam;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_mouseReporting)
            {
                int col, row;
                PointToCell(e.Location, out col, out row);
                SendMouse(_mouseButton, true, col, row, false, true);
                _mouseReporting = false;
                return;
            }
            if (_selecting)
            {
                _selecting = false;
                Capture = false;
            }
        }

        int ButtonCode(MouseButtons b)
        {
            if (b == MouseButtons.Left) return 0;
            if (b == MouseButtons.Middle) return 1;
            if (b == MouseButtons.Right) return 2;
            return 0;
        }

        void SendMouse(int button, bool release, int col, int row, bool wheel, bool hasButton)
        {
            if (_session == null) return;
            int mod = 0;
            if ((Control.ModifierKeys & Keys.Shift) != 0) mod |= 4;
            if ((Control.ModifierKeys & Keys.Alt) != 0) mod |= 8;
            if ((Control.ModifierKeys & Keys.Control) != 0) mod |= 16;
            string seq;
            if (_term.SgrMouse)
            {
                seq = "\x1b[<" + (button + mod) + ";" + (col + 1) + ";" + (row + 1) + (release ? "m" : "M");
            }
            else
            {
                if (col > 222) col = 222;
                if (row > 222) row = 222;
                seq = "\x1b[M" + (char)(32 + button + mod) + (char)(33 + col) + (char)(33 + row);
            }
            WriteText(seq);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            bool shift = (Control.ModifierKeys & Keys.Shift) != 0;
            if ((Control.ModifierKeys & Keys.Control) != 0)
            {
                Action<TerminalControl, bool> z = ZoomRequested;
                if (z != null) z(this, e.Delta > 0);
                return;
            }
            if (_term.MouseMode != MouseTracking.None && !shift && !_term.AlternateScreen)
            {
                int col, row;
                PointToCell(e.Location, out col, out row);
                SendMouse(e.Delta > 0 ? 64 : 65, false, col, row, true, true);
                return;
            }
            if (_term.AlternateScreen && _term.MouseMode != MouseTracking.None) return;
            _scrollOffset += (e.Delta > 0 ? 3 : -3);
            ClampScroll();
            Invalidate();
        }

        void ClampScroll()
        {
            long max = _term.TotalLines - _term.Rows;
            if (max < 0) max = 0;
            if (_scrollOffset < 0) _scrollOffset = 0;
            if (_scrollOffset > max) _scrollOffset = (int)Math.Min(int.MaxValue, max);
            if (_scrollOffset < 0) _scrollOffset = 0;
        }

        public void ScrollToBottom()
        {
            _scrollOffset = 0;
            Invalidate();
        }

        public void ScrollToDoc(long doc)
        {
            _scrollOffset = (int)Math.Max(0, _term.TotalLines - _term.Rows - doc);
            ClampScroll();
            Invalidate();
        }

        public void Zoom(int delta)
        {
            _fontSize = Math.Max(6, Math.Min(40, _fontSize + delta));
            RelayoutGrid();
            Invalidate();
        }

        public void ResetZoom()
        {
            _fontSize = _settings.FontSize;
            RelayoutGrid();
            Invalidate();
        }

        // ---------------- selection / clipboard ----------------

        void ClearSelection()
        {
            _hasSelection = false;
            Invalidate();
        }

        public void SelectAll()
        {
            _selAnchorDoc = _term.DocStart;
            _selAnchorCol = 0;
            _selEndDoc = _term.TotalLines - 1;
            _selEndCol = _term.Cols - 1;
            _hasSelection = true;
            Invalidate();
        }

        void SelectWord(long doc, int col)
        {
            TermLine line = _term.GetLine(doc);
            if (line == null) return;
            int a = col, b = col;
            while (a > 0 && IsWordChar(line.Cells[a - 1].Ch)) a--;
            while (b < _term.Cols - 1 && IsWordChar(line.Cells[b].Ch)) b++;
            _selAnchorDoc = doc; _selAnchorCol = a;
            _selEndDoc = doc; _selEndCol = b;
            _hasSelection = a != b;
            Invalidate();
        }

        static bool IsWordChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' || c == '/' || c == '\\' || c == ':' || c == '~';
        }

        void NormalizeSelection(out long d0, out int c0, out long d1, out int c1)
        {
            if (_selAnchorDoc < _selEndDoc || (_selAnchorDoc == _selEndDoc && _selAnchorCol <= _selEndCol))
            { d0 = _selAnchorDoc; c0 = _selAnchorCol; d1 = _selEndDoc; c1 = _selEndCol; }
            else { d0 = _selEndDoc; c0 = _selEndCol; d1 = _selAnchorDoc; c1 = _selAnchorCol; }
        }

        public string GetSelectedText()
        {
            if (!_hasSelection) return "";
            long d0, d1; int c0, c1;
            NormalizeSelection(out d0, out c0, out d1, out c1);
            StringBuilder sb = new StringBuilder();
            for (long doc = d0; doc <= d1; doc++)
            {
                TermLine line = _term.GetLine(doc);
                if (line == null) continue;
                int start = doc == d0 ? c0 : 0;
                int end = doc == d1 ? c1 : _term.Cols - 1;
                if (end < start) end = start;
                StringBuilder row = new StringBuilder();
                for (int x = start; x <= end && x < _term.Cols; x++)
                {
                    TermCell cell = line.Cells[x];
                    if (cell.Width == 0 && cell.Ch == '\0') continue;
                    if (cell.Ch == '\0') continue;
                    row.Append(cell.Ch);
                }
                string text = row.ToString().TrimEnd(' ', '\0');
                sb.Append(text);
                bool wrapped = line.Wrapped && doc != d1;
                if (!wrapped) sb.Append("\r\n");
            }
            return sb.ToString();
        }

        public void CopySelection()
        {
            if (!_hasSelection) return;
            try { Clipboard.SetText(GetSelectedText()); } catch { }
        }

        public void Paste()
        {
            string text = null;
            try { if (Clipboard.ContainsText()) text = Clipboard.GetText(); } catch { }
            if (string.IsNullOrEmpty(text)) return;
            text = text.Replace("\r\n", "\r").Replace("\n", "\r");
            if (_term.BracketedPaste) text = "\x1b[200~" + text + "\x1b[201~";
            SendText(text);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (_term.FocusEventMode) WriteText("\x1b[I");
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            if (_term.FocusEventMode) WriteText("\x1b[O");
            _blinkPhase = false;
            Invalidate();
        }

        // ---------------- search ----------------

        public void OpenSearch()
        {
            if (_term.AlternateScreen) return;
            _searchActive = true;
            _searchBox.Visible = true;
            PositionSearchBox();
            _searchBox.Focus();
            _searchBox.SelectAll();
            Invalidate();
        }

        public void CloseSearch()
        {
            _searchActive = false;
            _searchBox.Visible = false;
            Focus();
            Invalidate();
        }

        void PositionSearchBox()
        {
            if (_searchBox == null) return;
            Rectangle p = PanelRect;
            int w = Math.Min(260, Math.Max(140, p.Width / 3));
            _searchBox.SetBounds(p.Right - w - 14, p.Top + 12, w - 8, 22);
        }

        void SearchBoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { CloseSearch(); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter)
            {
                NextHit((e.Modifiers & Keys.Shift) != 0 ? -1 : 1);
                e.Handled = true; e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.F && (e.Modifiers & Keys.Control) != 0 && (e.Modifiers & Keys.Shift) != 0)
            {
                CloseSearch();
                e.Handled = true; e.SuppressKeyPress = true;
            }
        }

        class SearchHit { public long Doc; public int Col; public int Len; }

        void RecomputeSearch()
        {
            _hits.Clear();
            _hitIndex = -1;
            if (string.IsNullOrEmpty(_searchQuery)) { Invalidate(); return; }
            string q = _searchQuery;
            long total = _term.TotalLines;
            for (long doc = _term.DocStart; doc < total && _hits.Count < 2000; doc++)
            {
                TermLine line = _term.GetLine(doc);
                if (line == null) continue;
                StringBuilder sb = new StringBuilder(_term.Cols);
                for (int x = 0; x < _term.Cols; x++)
                {
                    TermCell c = line.Cells[x];
                    if (c.Width == 0 && c.Ch == '\0') continue;
                    sb.Append(c.Ch == '\0' ? ' ' : c.Ch);
                }
                string s = sb.ToString();
                int idx = 0;
                while (idx < s.Length)
                {
                    int found = s.IndexOf(q, idx, StringComparison.OrdinalIgnoreCase);
                    if (found < 0) break;
                    SearchHit hit = new SearchHit();
                    hit.Doc = doc; hit.Col = found; hit.Len = q.Length;
                    _hits.Add(hit);
                    idx = found + Math.Max(1, q.Length);
                    if (_hits.Count >= 2000) break;
                }
            }
            if (_hits.Count > 0)
            {
                _hitIndex = 0;
                ScrollToDoc(_hits[0].Doc);
            }
            Invalidate();
        }

        void NextHit(int dir)
        {
            if (_hits.Count == 0) return;
            _hitIndex = (_hitIndex + dir + _hits.Count) % _hits.Count;
            SearchHit h = _hits[_hitIndex];
            long doc = h.Doc;
            long top = _term.TotalLines - _term.Rows - _scrollOffset;
            if (doc < top || doc >= top + _term.Rows) ScrollToDoc(doc);
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _pump.Stop(); _pump.Dispose(); } catch { }
                try { _blink.Stop(); _blink.Dispose(); } catch { }
                try { if (_session != null) _session.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }

        void InvalidateCursor()
        {
            Invalidate();
        }
    }
}
