using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Delos
{
    public sealed class PaneNode
    {
        public TerminalControl Leaf;
        public PaneNode A;
        public PaneNode B;
        public bool Vertical; // true: A | B  (side by side)
        public float Ratio = 0.5f;
        public Rectangle Bounds;
        public bool IsLeaf { get { return Leaf != null; } }
    }

    /// <summary>Recursive split container that hosts terminals and draws cosmic dividers.</summary>
    public sealed class PaneHost : Control
    {
        const int Gap = 8;
        readonly SettingsConfig _settings;
        readonly Palette _palette;
        PaneNode _root;
        TerminalControl _active;
        PaneNode _dragNode;
        PaneNode _hoverNode;
        bool _dragging;

        public event Action<PaneHost> ActiveTitleChanged;
        public event Action<PaneHost, TerminalControl> LeafExited;
        public event Action<PaneHost, TerminalControl> LeafCreated;
        public event Action<PaneHost, TerminalControl, bool> ZoomRequested;
        public event Action<PaneHost, TerminalControl> NewTabRequested;
        public event Action<PaneHost> Empty;

        public PaneNode Root { get { return _root; } }
        public TerminalControl Active { get { return _active; } }

        public PaneHost(SettingsConfig settings, Palette palette)
        {
            _settings = settings;
            _palette = palette;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Panel;
        }

        public TerminalControl Start(ProfileConfig profile)
        {
            _root = new PaneNode();
            TerminalControl t = CreateTerminal(profile);
            _root.Leaf = t;
            _active = t;
            LayoutPanes();
            t.Focus();
            Invalidate();
            return t;
        }

        TerminalControl CreateTerminal(ProfileConfig profile)
        {
            TerminalControl t = new TerminalControl(profile, _settings, _palette);
            t.UserFocused += ct => { _active = ct; Invalidate(); };
            t.TitleChanged += ct => { Action<PaneHost> h = ActiveTitleChanged; if (h != null) h(this); };
            t.Exited += ct => { Action<PaneHost, TerminalControl> h = LeafExited; if (h != null) h(this, ct); };
            t.ZoomRequested += (ct, up) => { Action<PaneHost, TerminalControl, bool> h = ZoomRequested; if (h != null) h(this, ct, up); };
            t.NewTabRequested += ct => { Action<PaneHost, TerminalControl> h = NewTabRequested; if (h != null) h(this, ct); };
            Controls.Add(t);
            Action<PaneHost, TerminalControl> ch = LeafCreated;
            if (ch != null) ch(this, t);
            return t;
        }

        public void Split(bool vertical)
        {
            if (_active == null || _root == null) return;
            TerminalControl fresh = CreateTerminal(_active.Profile);
            PaneNode leafNode = FindNode(_root, _active);
            if (leafNode == null) return;
            PaneNode freshNode = new PaneNode();
            freshNode.Leaf = fresh;
            PaneNode split = new PaneNode();
            split.A = leafNode;
            split.B = freshNode;
            split.Vertical = vertical;
            split.Ratio = 0.5f;
            ReplaceNode(leafNode, split);
            LayoutPanes();
            _active = fresh;
            fresh.Focus();
            Invalidate();
        }

        public void CloseActive()
        {
            if (_active == null) CloseLeaf(_active);
        }

        public void CloseLeaf(TerminalControl t)
        {
            if (t == null || _root == null) return;
            PaneNode node = FindNode(_root, t);
            if (node == null) return;
            if (node == _root)
            {
                Controls.Remove(t);
                t.Dispose();
                _root = null;
                _active = null;
                Action<PaneHost> h = Empty;
                if (h != null) h(this);
                return;
            }
            PaneNode parent = FindParent(_root, node);
            PaneNode sibling = parent.A == node ? parent.B : parent.A;
            ReplaceNode(parent, sibling);
            Controls.Remove(t);
            t.Dispose();
            List<TerminalControl> leaves = Leaves();
            if (leaves.Count > 0)
            {
                TerminalControl next = leaves[0];
                foreach (TerminalControl l in leaves)
                {
                    if (l != t) { next = l; break; }
                }
                _active = next;
                next.Focus();
            }
            LayoutPanes();
            Invalidate();
        }

        void ReplaceNode(PaneNode oldNode, PaneNode newNode)
        {
            if (_root == oldNode) { _root = newNode; return; }
            PaneNode parent = FindParent(_root, oldNode);
            if (parent == null) return;
            if (parent.A == oldNode) parent.A = newNode; else parent.B = newNode;
        }

        PaneNode FindParent(PaneNode node, PaneNode target)
        {
            if (node == null || node.IsLeaf) return null;
            if (node.A == target || node.B == target) return node;
            PaneNode r = FindParent(node.A, target);
            if (r != null) return r;
            return FindParent(node.B, target);
        }

        PaneNode FindNode(PaneNode node, TerminalControl t)
        {
            if (node == null) return null;
            if (node.IsLeaf) return node.Leaf == t ? node : null;
            PaneNode r = FindNode(node.A, t);
            if (r != null) return r;
            return FindNode(node.B, t);
        }

        public List<TerminalControl> Leaves()
        {
            List<TerminalControl> list = new List<TerminalControl>();
            CollectLeaves(_root, list);
            return list;
        }

        void CollectLeaves(PaneNode n, List<TerminalControl> list)
        {
            if (n == null) return;
            if (n.IsLeaf) { list.Add(n.Leaf); return; }
            CollectLeaves(n.A, list);
            CollectLeaves(n.B, list);
        }

        public void FocusNext(bool backward)
        {
            List<TerminalControl> leaves = Leaves();
            if (leaves.Count == 0) return;
            int idx = leaves.IndexOf(_active);
            if (idx < 0) idx = 0;
            idx = (idx + (backward ? -1 : 1) + leaves.Count) % leaves.Count;
            _active = leaves[idx];
            _active.Focus();
            Invalidate();
        }

        public void FocusDirection(Keys dir)
        {
            if (_active == null) return;
            List<TerminalControl> leaves = Leaves();
            if (leaves.Count < 2) return;
            Rectangle cur = _active.Bounds;
            Point cc = new Point(cur.X + cur.Width / 2, cur.Y + cur.Height / 2);
            TerminalControl best = null;
            double bestDist = double.MaxValue;
            foreach (TerminalControl t in leaves)
            {
                if (t == _active) continue;
                Rectangle r = t.Bounds;
                Point tc = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                bool valid = false;
                if (dir == Keys.Left && tc.X < cc.X) valid = true;
                if (dir == Keys.Right && tc.X > cc.X) valid = true;
                if (dir == Keys.Up && tc.Y < cc.Y) valid = true;
                if (dir == Keys.Down && tc.Y > cc.Y) valid = true;
                if (!valid) continue;
                double dx = tc.X - cc.X, dy = tc.Y - cc.Y;
                double dist = dx * dx + dy * dy;
                if (dist < bestDist) { bestDist = dist; best = t; }
            }
            if (best != null)
            {
                _active = best;
                best.Focus();
                Invalidate();
            }
        }

        public void LayoutPanes()
        {
            if (_root == null) return;
            LayoutNode(_root, ClientRectangle);
            Invalidate();
        }

        void LayoutNode(PaneNode n, Rectangle r)
        {
            n.Bounds = r;
            if (n.IsLeaf)
            {
                if (n.Leaf != null && n.Leaf.Bounds != r) n.Leaf.Bounds = r;
                return;
            }
            int availW = Math.Max(20, r.Width - Gap);
            int availH = Math.Max(20, r.Height - Gap);
            if (n.Vertical)
            {
                int leftW = (int)Math.Round(availW * n.Ratio);
                if (leftW < 40) leftW = 40;
                if (leftW > availW - 40) leftW = availW - 40;
                Rectangle a = new Rectangle(r.X, r.Y, leftW, r.Height);
                Rectangle b = new Rectangle(r.X + leftW + Gap, r.Y, r.Width - leftW - Gap, r.Height);
                LayoutNode(n.A, a);
                LayoutNode(n.B, b);
            }
            else
            {
                int topH = (int)Math.Round(availH * n.Ratio);
                if (topH < 30) topH = 30;
                if (topH > availH - 30) topH = availH - 30;
                Rectangle a = new Rectangle(r.X, r.Y, r.Width, topH);
                Rectangle b = new Rectangle(r.X, r.Y + topH + Gap, r.Width, r.Height - topH - Gap);
                LayoutNode(n.A, a);
                LayoutNode(n.B, b);
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            LayoutPanes();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.DrawImage(Theme.GetBackground(Width, Height), new Rectangle(0, 0, Width, Height));
            if (_root != null) PaintDividers(g, _root);
            if (Leaves().Count > 1 && _active != null)
            {
                Rectangle r = _active.Bounds;
                r.Inflate(-1, -1);
                using (GraphicsPath p = Theme.RoundRect(new RectangleF(r.X, r.Y, r.Width, r.Height), 12f))
                using (LinearGradientBrush br = new LinearGradientBrush(
                    new RectangleF(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height)),
                    Color.FromArgb(110, Theme.Violet), Color.FromArgb(90, Theme.Cyan), 45f))
                using (Pen pen = new Pen(br, 1f))
                {
                    pen.Alignment = PenAlignment.Inset;
                    g.DrawPath(pen, p);
                }
            }
        }

        void PaintDividers(Graphics g, PaneNode n)
        {
            if (n.IsLeaf) return;
            Rectangle r = n.Bounds;
            bool hot = (n == _hoverNode || n == _dragNode);
            Color c = hot ? Color.FromArgb(150, Theme.Cyan) : Color.FromArgb(45, Theme.Violet);
            using (Pen pen = new Pen(c, 1f))
            {
                if (n.Vertical)
                {
                    int x = r.X + (int)Math.Round((r.Width - Gap) * n.Ratio) + Gap / 2;
                    g.DrawLine(pen, x, r.Y + 10, x, r.Bottom - 10);
                }
                else
                {
                    int y = r.Y + (int)Math.Round((r.Height - Gap) * n.Ratio) + Gap / 2;
                    g.DrawLine(pen, r.X + 10, y, r.Right - 10, y);
                }
            }
            PaintDividers(g, n.A);
            PaintDividers(g, n.B);
        }

        PaneNode HitDivider(PaneNode n, Point p)
        {
            if (n == null || n.IsLeaf) return null;
            Rectangle r = n.Bounds;
            if (n.Vertical)
            {
                int x = r.X + (int)Math.Round((r.Width - Gap) * n.Ratio) + Gap / 2;
                if (Math.Abs(p.X - x) <= 4 && p.Y >= r.Y && p.Y <= r.Bottom) return n;
            }
            else
            {
                int y = r.Y + (int)Math.Round((r.Height - Gap) * n.Ratio) + Gap / 2;
                if (Math.Abs(p.Y - y) <= 4 && p.X >= r.X && p.X <= r.Right) return n;
            }
            PaneNode r1 = HitDivider(n.A, p);
            if (r1 != null) return r1;
            return HitDivider(n.B, p);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging && _dragNode != null)
            {
                Rectangle r = _dragNode.Bounds;
                if (_dragNode.Vertical)
                {
                    float ratio = (e.X - r.X - Gap / 2f) / Math.Max(1f, r.Width - Gap);
                    _dragNode.Ratio = Math.Max(0.15f, Math.Min(0.85f, ratio));
                }
                else
                {
                    float ratio = (e.Y - r.Y - Gap / 2f) / Math.Max(1f, r.Height - Gap);
                    _dragNode.Ratio = Math.Max(0.15f, Math.Min(0.85f, ratio));
                }
                LayoutPanes();
                return;
            }
            PaneNode hit = HitDivider(_root, e.Location);
            if (hit != _hoverNode)
            {
                _hoverNode = hit;
                Cursor = hit == null ? Cursors.Default : (hit.Vertical ? Cursors.SizeWE : Cursors.SizeNS);
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            PaneNode hit = HitDivider(_root, e.Location);
            if (hit != null && e.Button == MouseButtons.Left)
            {
                _dragNode = hit;
                _dragging = true;
                Capture = true;
            }
            else
            {
                if (_active != null) _active.Focus();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                _dragNode = null;
                Capture = false;
            }
        }

        public void ZoomAll(int delta)
        {
            foreach (TerminalControl t in Leaves()) t.Zoom(delta);
        }

        public void ResetZoomAll()
        {
            foreach (TerminalControl t in Leaves()) t.ResetZoom();
        }

        public void FocusFirst()
        {
            List<TerminalControl> leaves = Leaves();
            if (leaves.Count > 0) { _active = leaves[0]; _active.Focus(); }
        }
    }
}
