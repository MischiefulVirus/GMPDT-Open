using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PaintClone
{
    internal static class EditorTheme
    {
        public static ThemePalette Palette { get; private set; } = ThemeSettings.LoadStartup();
        public static Color Window => Palette[ThemeColor.Window];
        public static Color Surface => Palette[ThemeColor.Surface];
        public static Color Raised => Palette[ThemeColor.Raised];
        public static Color Canvas => Palette[ThemeColor.Canvas];
        public static Color Border => Palette[ThemeColor.Border];
        public static Color Text => Palette[ThemeColor.Text];
        public static Color Muted => Palette[ThemeColor.Muted];
        public static Color Accent => Palette[ThemeColor.Accent];
        public static Color Selection => Palette[ThemeColor.Selection];
        public static readonly object ColorSwatch = new object();
        public static readonly ToolStripRenderer Renderer = new DarkRenderer();
        static readonly Bitmap checker = MakeChecker();

        public static bool IsDark(Color color) => (color.R * 299 + color.G * 587 + color.B * 114) < 128000;

        public static void Apply(ThemePalette palette, Form previewDialog = null)
        {
            if (Palette.SameColors(palette)) return;
            Palette = palette;
            EditorIcons.RefreshColors();
            foreach (Form form in Application.OpenForms)
            {
                Style(form);
                form.Invalidate(true);
            }
            if (previewDialog != null && !previewDialog.Visible) Style(previewDialog);
        }

        public static void Style(Control control)
        {
            if (!ReferenceEquals(control.Tag, ColorSwatch))
            {
                control.ForeColor = Text;
                control.BackColor = control switch
                {
                    PaintClone.Canvas => Canvas,
                    Form or MenuStrip or DocumentTabs or StatusStrip => Window,
                    ListBox or TextBoxBase or UpDownBase or ComboBox => Window,
                    Label { Tag: "header" } => Raised,
                    Panel { Tag: "workspace border" } => Border,
                    _ => Surface
                };
            }
            if (control is ButtonBase button)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.MouseOverBackColor = ReferenceEquals(button.Tag, ColorSwatch) ? Color.Empty : Raised;
                button.FlatAppearance.MouseDownBackColor = ReferenceEquals(button.Tag, ColorSwatch) ? Color.Empty : Selection;
                button.FlatAppearance.BorderColor = Border;
                button.FlatAppearance.CheckedBackColor = Selection;
                button.UseVisualStyleBackColor = false;
            }
            if (control is ComboBox combo) combo.FlatStyle = FlatStyle.Flat;
            if (control is DarkForm form && form.IsHandleCreated) form.StyleCaption();
            if (control.ContextMenuStrip is { } context) Style(context);
            if (control is ToolStrip strip)
            {
                foreach (ToolStripItem item in strip.Items)
                {
                    item.ForeColor = Text;
                    if (item is ToolStripControlHost host) Style(host.Control);
                    if (item is ToolStripDropDownItem { HasDropDownItems: true } dropDown) Style(dropDown.DropDown);
                }
            }
            foreach (Control child in control.Controls) Style(child);
        }

        public static Bitmap MakeChecker()
        {
            var bitmap = new Bitmap(16, 16);
            using var g = Graphics.FromImage(bitmap);
            using var alternate = new SolidBrush(Color.FromArgb(87, 87, 87));
            g.Clear(Color.FromArgb(60, 60, 60));
            g.FillRectangle(alternate, 0, 0, 8, 8);
            g.FillRectangle(alternate, 8, 8, 8, 8);
            return bitmap;
        }

        public static void DrawThumbnail(Graphics g, Image image, Rectangle bounds)
        {
            using var background = new TextureBrush(checker);
            g.FillRectangle(background, bounds);
            float scale = Math.Min(bounds.Width / (float)image.Width, bounds.Height / (float)image.Height);
            int w = Math.Max(1, (int)(image.Width * scale)), h = Math.Max(1, (int)(image.Height * scale));
            var oldMode = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            LargeRasterPreview.DrawScaled(g, image, new Rectangle(bounds.X + (bounds.Width - w) / 2, bounds.Y + (bounds.Height - h) / 2, w, h));
            g.InterpolationMode = oldMode;
            using var border = new Pen(Border);
            g.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
        }

        sealed class DarkRenderer : ToolStripProfessionalRenderer
        {
            public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? Text : Muted;
                base.OnRenderItemText(e);
            }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = Text;
                base.OnRenderArrow(e);
            }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using var pen = new Pen(Border);
                if (e.ToolStrip is ToolStripDropDown)
                    e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
                else
                    e.Graphics.DrawLine(pen, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
            }
        }

        sealed class DarkColors : ProfessionalColorTable
        {
            public DarkColors() { UseSystemColors = false; }
            public override Color MenuItemSelected => Raised;
            public override Color MenuItemBorder => Border;
            public override Color MenuBorder => Border;
            public override Color MenuItemSelectedGradientBegin => Raised;
            public override Color MenuItemSelectedGradientEnd => Raised;
            public override Color MenuItemPressedGradientBegin => Selection;
            public override Color MenuItemPressedGradientMiddle => Selection;
            public override Color MenuItemPressedGradientEnd => Selection;
            public override Color ToolStripDropDownBackground => Surface;
            public override Color ImageMarginGradientBegin => Surface;
            public override Color ImageMarginGradientMiddle => Surface;
            public override Color ImageMarginGradientEnd => Surface;
            public override Color CheckBackground => Selection;
            public override Color CheckSelectedBackground => Raised;
            public override Color CheckPressedBackground => Selection;
            public override Color MenuStripGradientBegin => Window;
            public override Color MenuStripGradientEnd => Window;
            public override Color ToolStripGradientBegin => Surface;
            public override Color ToolStripGradientMiddle => Surface;
            public override Color ToolStripGradientEnd => Surface;
            public override Color StatusStripGradientBegin => Window;
            public override Color StatusStripGradientEnd => Window;
            public override Color SeparatorDark => Border;
            public override Color SeparatorLight => Surface;
            public override Color ButtonSelectedBorder => Border;
            public override Color ButtonSelectedGradientBegin => Raised;
            public override Color ButtonSelectedGradientMiddle => Raised;
            public override Color ButtonSelectedGradientEnd => Raised;
            public override Color ButtonPressedGradientBegin => Selection;
            public override Color ButtonPressedGradientMiddle => Selection;
            public override Color ButtonPressedGradientEnd => Selection;
            public override Color ButtonCheckedGradientBegin => Selection;
            public override Color ButtonCheckedGradientMiddle => Selection;
            public override Color ButtonCheckedGradientEnd => Selection;
        }
    }

    internal class DarkForm : Form
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            StyleCaption();
        }

        internal void StyleCaption()
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
            int enabled = EditorTheme.IsDark(EditorTheme.Window) ? 1 : 0;
            if (DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(Handle, 19, ref enabled, sizeof(int));
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
            int border = ColorTranslator.ToWin32(EditorTheme.Border);
            int caption = ColorTranslator.ToWin32(EditorTheme.Window);
            int text = ColorTranslator.ToWin32(EditorTheme.Text);
            DwmSetWindowAttribute(Handle, 34, ref border, sizeof(int));
            DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(Handle, 36, ref text, sizeof(int));
        }
    }

    internal sealed class DarkSlider : Control
    {
        double value;
        public event Action ValueChanged;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public double Value
        {
            get => value;
            set
            {
                double next = Math.Clamp(value, 0, 1);
                if (this.value == next) return;
                this.value = next;
                Invalidate();
                ValueChanged?.Invoke();
            }
        }

        public DarkSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.Slider;
            Height = 24;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float y = Height / 2f;
            float x = 7 + (float)Value * (Width - 14);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var track = new Pen(EditorTheme.Border, 3);
            using var progress = new Pen(Enabled ? EditorTheme.Accent : EditorTheme.Muted, 3);
            using var thumb = new SolidBrush(Enabled ? EditorTheme.Accent : EditorTheme.Muted);
            g.DrawLine(track, 7, y, Width - 7, y);
            g.DrawLine(progress, 7, y, x, y);
            g.FillEllipse(thumb, x - 4, y - 5, 8, 10);
            if (Focused) ControlPaint.DrawFocusRectangle(g, ClientRectangle, EditorTheme.Text, BackColor);
        }

        void SetFromMouse(int x) => Value = (x - 7d) / Math.Max(1, Width - 14);
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            Capture = true;
            SetFromMouse(e.X);
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (Capture) SetFromMouse(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left) Capture = false; }
        protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(keyData);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Left: Value -= 0.02; break;
                case Keys.Right: Value += 0.02; break;
                case Keys.Home: Value = 0; break;
                case Keys.End: Value = 1; break;
                default: return;
            }
            e.Handled = true;
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }

    internal sealed class DocumentTab
    {
        public Document Document { get; }
        public ToolStripButton Button { get; }
        public ToolStripButton CloseButton { get; }
        public float? Zoom;
        public PointF Offset;

        public DocumentTab(Document document, ToolStripButton button, ToolStripButton close)
        {
            Document = document;
            Button = button;
            CloseButton = close;
        }
    }

    internal sealed class DocumentTabs : ToolStrip
    {
        readonly List<DocumentTab> tabs = new List<DocumentTab>();
        readonly ToolStripLabel emptyLabel;
        public IReadOnlyList<DocumentTab> ItemsList => tabs;
        public DocumentTab Selected { get; private set; }
        public event Action<DocumentTab> BeforeSelectionChanged, CloseRequested;
        public event Action SelectionChanged;

        public DocumentTabs()
        {
            AutoSize = false;
            Renderer = EditorTheme.Renderer;
            GripStyle = ToolStripGripStyle.Hidden;
            ImageScalingSize = new Size(38, 30);
            Padding = new Padding(8, 5, 8, 5);
            ShowItemToolTips = true;
            emptyLabel = new ToolStripLabel("No image open") { ForeColor = EditorTheme.Muted };
            Items.Add(emptyLabel);
        }

        public void Add(Document document)
        {
            var button = new ToolStripButton(document.Name)
            {
                DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, TextAlign = ContentAlignment.MiddleLeft,
                ImageAlign = ContentAlignment.MiddleLeft, ImageScaling = ToolStripItemImageScaling.None,
                AutoSize = false, Size = new Size(164, 40), Padding = new Padding(5, 0, 3, 0),
                Margin = new Padding(0, 1, 0, 1)
            };
            var close = new ToolStripButton("Close " + document.Name, EditorIcons.Get("Close"))
            {
                DisplayStyle = ToolStripItemDisplayStyle.Image, ImageScaling = ToolStripItemImageScaling.None,
                AutoSize = false, Size = new Size(25, 40), Margin = new Padding(0, 1, 6, 1),
                ToolTipText = "Close " + document.Name
            };
            var tab = new DocumentTab(document, button, close);
            close.Click += (s, e) => CloseRequested?.Invoke(tab);
            button.Click += (s, e) => Select(tab);
            button.MouseUp += (s, e) => { if (e.Button == MouseButtons.Middle) CloseRequested?.Invoke(tab); };
            tabs.Add(tab);
            Items.Add(button);
            Items.Add(close);
            Select(tab);
        }

        public void Select(DocumentTab tab)
        {
            if (tab == Selected) return;
            if (Selected != null)
            {
                BeforeSelectionChanged?.Invoke(Selected);
                Selected.Button.Checked = false;
            }
            Selected = tab;
            if (tab != null) tab.Button.Checked = true;
            emptyLabel.Available = tab == null;
            SelectionChanged?.Invoke();
        }

        public void Remove(DocumentTab tab)
        {
            int index = tabs.IndexOf(tab);
            if (index < 0) return;
            tabs.RemoveAt(index);
            if (Selected == tab) Select(tabs.Count == 0 ? null : tabs[Math.Min(index, tabs.Count - 1)]);
            Items.Remove(tab.CloseButton);
            tab.CloseButton.Dispose();
            Items.Remove(tab.Button);
            tab.Button.Image?.Dispose();
            tab.Button.Dispose();
        }

        public void Cycle(int direction)
        {
            int index = tabs.IndexOf(Selected);
            Select(tabs[(index + direction + tabs.Count) % tabs.Count]);
        }

        public void UpdateThumbnail()
        {
            if (Selected == null) return;
            var tab = Selected;
            string fullName = tab.Document.Name + (tab.Document.Dirty ? " *" : "");
            tab.Button.ToolTipText = fullName;
            tab.Button.AccessibleName = fullName;
            tab.CloseButton.Text = tab.CloseButton.ToolTipText = "Close " + tab.Document.Name;
            int length = fullName.Length;
            if (TextRenderer.MeasureText(fullName, Font).Width > 105)
            {
                while (length > 1 && TextRenderer.MeasureText(fullName.Substring(0, length) + "…", Font).Width > 105) length--;
                tab.Button.Text = fullName.Substring(0, length) + "…";
            }
            else tab.Button.Text = fullName;
            var thumbnail = new Bitmap(38, 30);
            using (var g = Graphics.FromImage(thumbnail))
                EditorTheme.DrawThumbnail(g, tab.Document.Composite(), new Rectangle(0, 0, thumbnail.Width, thumbnail.Height));
            var previous = tab.Button.Image;
            tab.Button.Image = thumbnail;
            previous?.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) foreach (var tab in tabs) tab.Button.Image?.Dispose();
            base.Dispose(disposing);
        }
    }

    partial class MainForm
    {
        readonly ToolTip tips = new ToolTip();
        DarkSlider zoomSlider;
        bool settingZoom;
        ToolStripButton undoButton, redoButton;
        ToolStripMenuItem repeatEffect;
        Effect lastEffect;
        double[] lastEffectValues;

        static ToolStrip WorkspaceBar(DockStyle dock) => new ToolStrip
        {
            Dock = dock, AutoSize = false, Height = 33, GripStyle = ToolStripGripStyle.Hidden,
            Renderer = EditorTheme.Renderer, Padding = new Padding(5, 0, 5, 0)
        };

        static ToolStripButton AddAction(ToolStrip strip, string name, Action action)
        {
            var button = new ToolStripButton(name, EditorIcons.Get(name), (s, e) => action())
            {
                DisplayStyle = ToolStripItemDisplayStyle.Image, ImageScaling = ToolStripItemImageScaling.None,
                ToolTipText = name, AccessibleName = name, Padding = new Padding(3, 0, 3, 0)
            };
            strip.Items.Add(button);
            return button;
        }

        ToolStripMenuItem EffectItem(Effect effect, Keys shortcut)
        {
            var item = M(effect.Name + (effect.Ps.Length > 0 || effect.Special != null ? "…" : ""), shortcut, () => RunEffect(effect));
            item.Tag = effect;
            item.ToolTipText = effect.Special == null ? "Shift+click or Shift+Enter to apply defaults and keep the menu open." : "";
            item.Image = EditorIcons.ForEffect(effect.Name);
            item.ImageScaling = ToolStripItemImageScaling.None;
            return item;
        }

        static void DrawRow(Graphics g, Rectangle bounds, DrawItemState state)
        {
            bool selected = (state & DrawItemState.Selected) != 0;
            using var fill = new SolidBrush(selected ? EditorTheme.Selection : EditorTheme.Window);
            g.FillRectangle(fill, bounds);
            if (selected)
            {
                using var edge = new SolidBrush(EditorTheme.Accent);
                g.FillRectangle(edge, bounds.X, bounds.Y, 2, bounds.Height);
            }
        }

        void DrawHistoryItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= histList.Items.Count) return;
            DrawRow(e.Graphics, e.Bounds, e.State);
            var bounds = e.Bounds;
            var name = (string)histList.Items[e.Index];
            var icon = EditorIcons.ForCommand(name);
            e.Graphics.DrawImage(icon, new Rectangle(bounds.X + 8, bounds.Y + 4, 16, 16));
            bounds.X += 31;
            bounds.Width -= 36;
            TextRenderer.DrawText(e.Graphics, (string)histList.Items[e.Index], e.Font, bounds, EditorTheme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        }

        void Cut()
        {
            if (Copy(false)) PixelOp("Cut", c => 0);
        }

        ToolStripMenuItem PasteMenuItem()
        {
            var item = M("Paste", Keys.None, () => Paste(0));
            item.ShortcutKeyDisplayString = "Ctrl+V";
            return item;
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.V))
            {
                if (Control.FromChildHandle(message.HWnd) is TextBoxBase field && field.ContainsFocus)
                {
                    if (!field.ReadOnly) field.Paste();
                    return true;
                }
                if (HasTextInputFocus(this)) return false;
                Paste(0);
                return true;
            }
            if (NudgeCanvasEdit(keyData)) return true;
            if (HasPendingOperation && keyData == Keys.Enter) return FinishPendingOperation();
            if (HasPendingOperation && keyData == Keys.Escape) { CancelPendingOperation(); return true; }
            if (keyData is (Keys.Control | Keys.Tab) or (Keys.Control | Keys.Shift | Keys.Tab) && tabs.ItemsList.Count > 1)
            {
                int direction = (keyData & Keys.Shift) == 0 ? 1 : -1;
                tabs.Cycle(direction);
                Canvas.Focus();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        static bool HasTextInputFocus(Control control)
        {
            if (control is TextBoxBase or UpDownBase or ComboBox { DropDownStyle: not ComboBoxStyle.DropDownList })
                return control.ContainsFocus;
            foreach (Control child in control.Controls)
                if (child.ContainsFocus && HasTextInputFocus(child)) return true;
            return false;
        }

        sealed class QuickEffectMenuInput : IMessageFilter
        {
            readonly MainForm editor;
            internal QuickEffectMenuInput(MainForm editor) => this.editor = editor;

            public bool PreFilterMessage(ref Message message)
            {
                const int LeftDown = 0x0201, LeftUp = 0x0202, LeftDoubleClick = 0x0203, KeyDown = 0x0100;
                if ((ModifierKeys & Keys.Shift) == 0 || editor.Doc == null) return false;
                bool mouse = message.Msg is LeftDown or LeftUp or LeftDoubleClick;
                bool enter = message.Msg == KeyDown && (Keys)(int)message.WParam == Keys.Enter;
                if (!mouse && !enter) return false;
                if (enter && ((long)message.LParam & (1L << 30)) != 0) return false;
                foreach (var item in editor.MainMenuStrip.Items.OfType<ToolStripMenuItem>())
                {
                    if (item.Text is not ("Adjustments" or "Effects")) continue;
                    var effect = FindEffectItem(item, mouse);
                    if (effect == null) continue;
                    if (enter || message.Msg == LeftUp) editor.RunEffect(effect, quick: true);
                    return true;
                }
                return false;
            }

            static Effect FindEffectItem(ToolStripMenuItem menu, bool mouse)
            {
                if (!menu.HasDropDownItems || !menu.DropDown.Visible) return null;
                var dropdown = menu.DropDown;
                foreach (var item in dropdown.Items.OfType<ToolStripMenuItem>())
                {
                    var nested = FindEffectItem(item, mouse);
                    if (nested != null) return nested;
                    if (item.Enabled && item.Tag is Effect { Special: null } effect &&
                        (mouse ? item.Bounds.Contains(dropdown.PointToClient(MousePosition)) : item.Selected))
                        return effect;
                }
                return null;
            }
        }

        internal void ShowInfo(string title, string text)
        {
            using var dialog = new DarkForm
            {
                Text = title, ClientSize = new Size(435, 139), FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false
            };
            var label = new Label { Text = text, Bounds = new Rectangle(17, 16, 401, 71) };
            var close = new Button { Text = "Close", DialogResult = DialogResult.OK, Bounds = new Rectangle(333, 99, 85, 27) };
            dialog.Controls.AddRange(new Control[] { label, close });
            dialog.AcceptButton = dialog.CancelButton = close;
            EditorTheme.Style(dialog);
            dialog.ShowDialog(this);
        }

        DialogResult ConfirmSave(string name) => Ask(
            "Unsaved changes", $"Save changes to {name}?", "Save", "Discard");

        DialogResult Ask(string title, string message, string yes, string no)
        {
            using var dialog = new DarkForm
            {
                Text = title, ClientSize = new Size(450, 136), FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false
            };
            var label = new Label { Text = message, Bounds = new Rectangle(16, 16, 418, 66) };
            var accept = new Button { Text = yes, DialogResult = DialogResult.Yes, Bounds = new Rectangle(153, 92, 88, 28) };
            var decline = new Button { Text = no, DialogResult = DialogResult.No, Bounds = new Rectangle(249, 92, 88, 28) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(345, 92, 88, 28) };
            dialog.Controls.AddRange(new Control[] { label, accept, decline, cancel });
            dialog.AcceptButton = accept;
            dialog.CancelButton = cancel;
            EditorTheme.Style(dialog);
            return dialog.ShowDialog(this);
        }

        void RepeatEffect()
        {
            if (Doc != null && lastEffect != null) RunEffect(lastEffect, lastEffectValues);
        }
    }
}

