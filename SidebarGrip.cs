using System;
using System.Drawing;
using System.Windows.Forms;

namespace PaintClone
{
    internal sealed class SidebarGrip : Control
    {
        readonly Control sidebar;
        readonly int minimum, preferred, maximum;
        readonly Func<int> available;
        readonly int direction;
        int initialX, initialWidth;

        internal SidebarGrip(Control sidebar, int minimum, int maximum, Func<int> available)
        {
            this.sidebar = sidebar;
            this.minimum = minimum;
            this.maximum = maximum;
            this.available = available;
            preferred = sidebar.Width;
            direction = sidebar.Dock == DockStyle.Left ? 1 : -1;
            Dock = sidebar.Dock;
            Width = 7;
            Cursor = Cursors.VSplit;
            TabStop = true;
            AccessibleName = "Resize " + sidebar.AccessibleName;
            SetStyle(ControlStyles.Selectable | ControlStyles.OptimizedDoubleBuffer, true);
            sidebar.VisibleChanged += (_, _) => Visible = sidebar.Visible;
        }

        void ResizeSidebar(int width)
        {
            int max = Math.Max(minimum, Math.Min(maximum, available()));
            sidebar.Width = Math.Clamp(width, minimum, max);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks == 2) { ResizeSidebar(preferred); return; }
            Focus();
            initialX = PointToScreen(e.Location).X;
            initialWidth = sidebar.Width;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Capture && e.Button == MouseButtons.Left)
                ResizeSidebar(initialWidth + direction * (PointToScreen(e.Location).X - initialX));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) Capture = false;
        }

        protected override bool IsInputKey(Keys keyData) =>
            (keyData & Keys.KeyCode) is Keys.Left or Keys.Right || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode is not (Keys.Left or Keys.Right)) return;
            ResizeSidebar(sidebar.Width + direction * (e.KeyCode == Keys.Right ? 8 : -8));
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var brush = new SolidBrush(Focused || Capture ? EditorTheme.Accent : EditorTheme.Border);
            int y = Height / 2;
            for (int i = -1; i <= 1; i++) e.Graphics.FillEllipse(brush, 2, y + i * 6, 3, 3);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }
}
