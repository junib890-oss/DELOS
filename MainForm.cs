using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Delos
{
    public sealed class MainForm : Form
    {
        const int WM_NCCALCSIZE = 0x0083;
        const int WM_NCHITTEST = 0x0084;
        const int WM_GETMINMAXINFO = 0x0024;
        const int HTCLIENT = 1, HTCAPTION = 2, HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13,
                  HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

        sealed class TabEntry
        {
            public TabItem Item;
            public PaneHost Host;
        }

        readonly SettingsConfig _settings;
        readonly Palette _palette;
        readonly TabStrip _tabs;
        readonly Panel _stage;
        readonly List<TabEntry> _entries = new List<TabEntry>();
        int _activeIndex = -1;
        bool _fullscreen;
        FormWindowState _prevState;
        Rectangle _prevBounds;

        public MainForm(SettingsConfig settings)
        {
            _settings = settings;
            _palette = Palette.FromConfig(settings.ColorScheme);

            Text = "DELOS";
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Theme.Void;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = false;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(620, 400);
            Size = new Size(1180, 760);
            Padding = new Padding(10);
            try { Opacity = settings.Opacity; } catch { }

            _tabs = new TabStrip();
            _tabs.Dock = DockStyle.Top;
            _tabs.TabSelected += SelectTab;
            _tabs.TabClosed += CloseTab;
            _tabs.NewTabClicked += () => NewTab(DefaultProfile());
            _tabs.ProfileDropClicked += ShowProfileMenu;
            _tabs.MinimizeClicked += () => WindowState = FormWindowState.Minimized;
            _tabs.MaximizeClicked += ToggleMaximize;
            _tabs.CloseClicked += Close;
            _tabs.DragWindowRequested += DragWindow;
            _tabs.IsMaximized = false;

            _stage = new Panel();
            _stage.Dock = DockStyle.Fill;
            _stage.BackColor = Theme.Void;

            Controls.Add(_stage);
            Controls.Add(_tabs);
        }

        ProfileConfig DefaultProfile()
        {
            foreach (ProfileConfig p in _settings.Profiles)
                if (string.Equals(p.Guid, _settings.DefaultProfile, StringComparison.OrdinalIgnoreCase)) return p;
            foreach (ProfileConfig p in _settings.Profiles)
                if (p.Name.IndexOf("PowerShell", StringComparison.OrdinalIgnoreCase) >= 0) return p;
            return _settings.Profiles[0];
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= 0x00C00000; // WS_CAPTION
                cp.Style |= 0x00040000; // WS_THICKFRAME (shadow + system resize semantics)
                cp.Style |= 0x00020000 | 0x00010000; // min / max box
                cp.Style |= 0x00080000; // WS_SYSMENU
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, 4);
                int round = 2;
                DwmSetWindowAttribute(Handle, 33, ref round, 4);
                int none = unchecked((int)0xFFFFFFFE);
                DwmSetWindowAttribute(Handle, 34, ref none, 4);
            }
            catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_entries.Count == 0) NewTab(DefaultProfile());
        }

        void DragWindow()
        {
            Native.ReleaseCapture();
            Native.SendMessage(Handle, 0x00A1, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        void ToggleMaximize()
        {
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_tabs != null)
            {
                _tabs.IsMaximized = WindowState == FormWindowState.Maximized;
                _tabs.Invalidate();
            }
            Padding = _fullscreen ? new Padding(0) : (WindowState == FormWindowState.Maximized ? new Padding(0) : new Padding(10));
            if (_stage != null) _stage.Invalidate();
        }

        // ---------------- tabs ----------------

        void NewTab(ProfileConfig profile)
        {
            NewTab(profile, true);
        }

        void NewTab(ProfileConfig profile, bool activate)
        {
            if (profile == null) return;
            PaneHost host = new PaneHost(_settings, _palette);
            host.Dock = DockStyle.Fill;
            host.Visible = false;
            _stage.Controls.Add(host);
            host.LeafExited += OnLeafExited;
            host.ActiveTitleChanged += h => { UpdateTitles(); };
            host.ZoomRequested += (h, term, up) => { h.ZoomAll(up ? 1 : -1); };
            host.NewTabRequested += (h, term) => NewTab(DefaultProfile());
            host.Empty += OnHostEmpty;

            TabItem item = new TabItem();
            item.Title = profile.Name;
            item.Profile = profile.Name;
            TabEntry entry = new TabEntry();
            entry.Item = item;
            entry.Host = host;
            _entries.Add(entry);
            _tabs.Items.Add(item);
            host.Start(profile);
            if (activate) SelectTab(_entries.Count - 1);
            else UpdateTitles();
        }

        void SelectTab(int index)
        {
            if (index < 0 || index >= _entries.Count) return;
            _activeIndex = index;
            for (int i = 0; i < _entries.Count; i++)
                _entries[i].Host.Visible = (i == index);
            _tabs.ActiveIndex = index;
            UpdateTitles();
            TabEntry entry = _entries[index];
            entry.Host.BringToFront();
            entry.Host.LayoutPanes();
            if (entry.Host.Active != null) entry.Host.Active.Focus();
        }

        void CloseTab(int index)
        {
            if (index < 0 || index >= _entries.Count) return;
            TabEntry entry = _entries[index];
            _entries.RemoveAt(index);
            _tabs.Items.RemoveAt(index);
            _stage.Controls.Remove(entry.Host);
            try { entry.Host.Dispose(); } catch { }
            if (_entries.Count == 0)
            {
                _tabs.ActiveIndex = -1;
                _tabs.NotifyChanged();
                Close();
                return;
            }
            int next = Math.Min(index, _entries.Count - 1);
            _activeIndex = -1;
            SelectTab(next);
            _tabs.NotifyChanged();
        }

        void OnLeafExited(PaneHost host, TerminalControl term)
        {
            BeginInvoke(new Action(() =>
            {
                TabEntry entry = null;
                foreach (TabEntry e in _entries) if (e.Host == host) { entry = e; break; }
                if (entry == null) return;
                if (host.Root != null) host.CloseLeaf(term);
            }));
        }

        void OnHostEmpty(PaneHost host)
        {
            try
            {
                BeginInvoke(new Action(() =>
                {
                    int idx = -1;
                    for (int i = 0; i < _entries.Count; i++) if (_entries[i].Host == host) { idx = i; break; }
                    if (idx >= 0) CloseTab(idx);
                }));
            }
            catch { }
        }

        void UpdateTitles()
        {
            for (int i = 0; i < _entries.Count && i < _tabs.Items.Count; i++)
            {
                TabEntry e = _entries[i];
                string title = e.Host.Active != null ? e.Host.Active.Terminal.Title : "";
                if (string.IsNullOrEmpty(title) || LooksLikeExePath(title)) title = e.Item.Profile;
                e.Item.Exited = e.Host.Active != null && e.Host.Active.ShellExited;
                if (title.Length > 60) title = title.Substring(0, 57) + "...";
                e.Item.Title = title;
            }
            _tabs.NotifyChanged();
            if (_activeIndex >= 0 && _activeIndex < _entries.Count)
            {
                TabEntry e = _entries[_activeIndex];
                Text = "DELOS  -  " + e.Item.Title;
            }
        }

        static bool LooksLikeExePath(string title)
        {
            string t = title.Trim();
            if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return true;
            if (t.StartsWith("C:\\WINDOWS\\System32\\", StringComparison.OrdinalIgnoreCase)) return true;
            if (t.StartsWith("C:\\Windows\\System32\\", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        void ShowProfileMenu()
        {
            ContextMenuStrip menu = MakeMenu();
            foreach (ProfileConfig p in _settings.Profiles)
            {
                ProfileConfig captured = p;
                menu.Items.Add(p.Name, null, (s, e) => NewTab(captured));
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Split right", null, (s, e) => SplitActive(true));
            menu.Items.Add("Split down", null, (s, e) => SplitActive(false));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Settings", null, (s, e) => OpenSettings());
            menu.Items.Add("Close tab", null, (s, e) => { if (_activeIndex >= 0) CloseTab(_activeIndex); });
            menu.Show(_tabs, new Point(_tabs.Width - 160, _tabs.Height + 2));
        }

        static ContextMenuStrip MakeMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new CosmicMenuRenderer();
            menu.BackColor = Color.FromArgb(20, 14, 36);
            menu.ForeColor = Theme.Text;
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = false;
            menu.Font = Theme.Ui(9.5f);
            menu.Padding = new Padding(4, 6, 4, 6);
            return menu;
        }

        void OpenSettings()
        {
            try
            {
                if (!File.Exists(SettingsStore.FilePath)) SettingsStore.Save(_settings);
                System.Diagnostics.Process.Start("notepad.exe", "\"" + SettingsStore.FilePath + "\"");
            }
            catch { }
        }

        void SplitActive(bool vertical)
        {
            if (_activeIndex < 0) return;
            TabEntry e = _entries[_activeIndex];
            e.Host.Split(vertical);
            UpdateTitles();
        }

        // ---------------- shortcuts ----------------

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            Keys m = keyData & Keys.Modifiers;

            if (k == Keys.T && m == (Keys.Control | Keys.Shift)) { NewTab(DefaultProfile()); return true; }
            if (k == Keys.T && m == Keys.Control) { NewTab(DefaultProfile()); return true; }
            if (k == Keys.F4 && m == (Keys.Control | Keys.Shift)) { if (_activeIndex >= 0) CloseTab(_activeIndex); return true; }
            if (k == Keys.W && m == (Keys.Control | Keys.Shift))
            {
                if (_activeIndex < 0) return true;
                TabEntry e = _entries[_activeIndex];
                if (e.Host.Root != null && e.Host.Root.IsLeaf) CloseTab(_activeIndex);
                else e.Host.CloseActive();
                return true;
            }
            if (k == Keys.Tab && (m & Keys.Control) != 0)
            {
                if (_entries.Count > 1)
                {
                    bool back = (m & Keys.Shift) != 0;
                    int n = _activeIndex + (back ? -1 : 1);
                    if (n < 0) n = _entries.Count - 1;
                    if (n >= _entries.Count) n = 0;
                    SelectTab(n);
                }
                return true;
            }
            if (k >= Keys.D1 && k <= Keys.D9 && m == Keys.Control)
            {
                int idx = k - Keys.D1;
                if (idx < _entries.Count) SelectTab(idx);
                return true;
            }
            if (k >= Keys.D1 && k <= Keys.D9 && m == (Keys.Control | Keys.Shift))
            {
                int idx = k - Keys.D1;
                if (idx < _settings.Profiles.Count) NewTab(_settings.Profiles[idx]);
                return true;
            }
            if (k == Keys.D && m == (Keys.Alt | Keys.Shift) && !_fullscreen) { SplitActive(false); return true; }
            if ((k == Keys.OemMinus || k == Keys.Subtract) && m == (Keys.Alt | Keys.Shift)) { SplitActive(true); return true; }
            if ((k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down) && m == Keys.Alt)
            {
                if (_activeIndex >= 0)
                {
                    _entries[_activeIndex].Host.FocusDirection(k);
                    UpdateTitles();
                }
                return true;
            }
            if (k == Keys.F && m == (Keys.Control | Keys.Shift))
            {
                if (_activeIndex >= 0 && _entries[_activeIndex].Host.Active != null)
                    _entries[_activeIndex].Host.Active.OpenSearch();
                return true;
            }
            if (k == Keys.Oemcomma && m == Keys.Control) { OpenSettings(); return true; }
            if (k == Keys.Oemplus && m == Keys.Control) { ZoomActive(1); return true; }
            if (k == Keys.Add && m == Keys.Control) { ZoomActive(1); return true; }
            if (k == Keys.OemMinus && m == Keys.Control) { ZoomActive(-1); return true; }
            if (k == Keys.Subtract && m == Keys.Control) { ZoomActive(-1); return true; }
            if (k == Keys.D0 && m == Keys.Control)
            {
                if (_activeIndex >= 0) { _entries[_activeIndex].Host.ResetZoomAll(); UpdateTitles(); }
                return true;
            }
            if (k == Keys.F11) { ToggleFullscreen(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void ZoomActive(int delta)
        {
            if (_activeIndex < 0) return;
            _entries[_activeIndex].Host.ZoomAll(delta);
        }

        void ToggleFullscreen()
        {
            _fullscreen = !_fullscreen;
            if (_fullscreen)
            {
                _prevBounds = Bounds;
                _prevState = WindowState;
                _tabs.Visible = false;
                Padding = new Padding(0);
                WindowState = FormWindowState.Normal;
                Bounds = Screen.FromHandle(Handle).Bounds;
                WindowState = FormWindowState.Maximized;
            }
            else
            {
                _tabs.Visible = true;
                WindowState = FormWindowState.Normal;
                Bounds = _prevBounds;
                WindowState = _prevState;
                Padding = new Padding(10);
            }
        }

        // ---------------- window chrome ----------------

        int HitTestBorder(Point screen)
        {
            Point p = PointToClient(screen);
            int edge = 7;
            bool left = p.X <= edge, right = p.X >= ClientSize.Width - edge;
            bool top = p.Y <= edge, bottom = p.Y >= ClientSize.Height - edge;
            if (top && left) return HTTOPLEFT;
            if (top && right) return HTTOPRIGHT;
            if (bottom && left) return HTBOTTOMLEFT;
            if (bottom && right) return HTBOTTOMRIGHT;
            if (left) return HTLEFT;
            if (right) return HTRIGHT;
            if (top) return HTTOP;
            if (bottom) return HTBOTTOM;
            return HTCLIENT;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCCALCSIZE)
            {
                if (m.WParam != IntPtr.Zero)
                {
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            else if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if ((int)m.Result == HTCLIENT && WindowState == FormWindowState.Normal)
                {
                    Point sp = new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF));
                    int hit = HitTestBorder(sp);
                    if (hit != HTCLIENT) { m.Result = (IntPtr)hit; return; }
                }
                return;
            }
            else if (m.Msg == WM_GETMINMAXINFO)
            {
                MinimizeToWorkArea(m);
                return;
            }
            base.WndProc(ref m);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct MINMAXINFO { public POINT Reserved; public POINT MaxSize; public POINT MaxPosition; public POINT MinTrackSize; public POINT MaxTrackSize; }
        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll")]
        static extern bool GetMonitorInfo(IntPtr hmon, ref MONITORINFO mi);
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        void MinimizeToWorkArea(Message m)
        {
            MINMAXINFO mmi = (MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(MINMAXINFO));
            IntPtr mon = MonitorFromWindow(Handle, 2);
            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (GetMonitorInfo(mon, ref mi))
            {
                RECT r = _fullscreen ? mi.rcMonitor : mi.rcWork;
                mmi.MaxPosition.X = r.Left - mi.rcMonitor.Left;
                mmi.MaxPosition.Y = r.Top - mi.rcMonitor.Top;
                mmi.MaxSize.X = r.Right - r.Left;
                mmi.MaxSize.Y = r.Bottom - r.Top;
                mmi.MinTrackSize.X = 620;
                mmi.MinTrackSize.Y = 400;
            }
            Marshal.StructureToPtr(mmi, m.LParam, false);
            m.Result = IntPtr.Zero;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.DrawImage(Theme.GetBackground(Width, Height), new Rectangle(0, 0, Width, Height));
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try
            {
                foreach (TabEntry entry in _entries)
                {
                    try { entry.Host.Dispose(); } catch { }
                }
                _entries.Clear();
            }
            catch { }
            base.OnFormClosing(e);
        }
    }

    public sealed class CosmicMenuRenderer : ToolStripProfessionalRenderer
    {
        public CosmicMenuRenderer() : base(new CosmicColorTable()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(20, 14, 36))) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (Pen p = new Pen(Color.FromArgb(80, 139, 92, 246), 1f))
                e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            Rectangle r = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
            using (GraphicsPath p = Theme.RoundRect(r, 5f))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(46, 139, 92, 246)))
                e.Graphics.FillPath(b, p);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (Pen p = new Pen(Color.FromArgb(45, 255, 255, 255), 1f))
                e.Graphics.DrawLine(p, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Selected ? Theme.Text : Color.FromArgb(205, Theme.TextDim);
            base.OnRenderItemText(e);
        }
    }

    public sealed class CosmicColorTable : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return Color.Transparent; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuBorder { get { return Color.Transparent; } }
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(20, 14, 36); } }
        public override Color ImageMarginGradientBegin { get { return Color.FromArgb(20, 14, 36); } }
        public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(20, 14, 36); } }
        public override Color ImageMarginGradientEnd { get { return Color.FromArgb(20, 14, 36); } }
        public override Color SeparatorDark { get { return Color.FromArgb(45, 255, 255, 255); } }
        public override Color SeparatorLight { get { return Color.Transparent; } }
    }
}
