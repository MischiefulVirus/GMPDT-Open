using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PaintClone
{
    internal sealed class FontPreviewPicker : ToolStripComboBox
    {
        readonly Dictionary<string, Font> previews = new(StringComparer.Ordinal);

        internal FontPreviewPicker(string[] families)
        {
            AccessibleName = "Font family";
            Width = 145;
            DropDownStyle = ComboBoxStyle.DropDownList;
            ComboBox.DrawMode = DrawMode.OwnerDrawFixed;
            ComboBox.DropDownWidth = 380;
            ComboBox.ItemHeight = Math.Max(24, ComboBox.Font.Height + 8);
            ComboBox.DropDown += (_, _) =>
            {
                ComboBox.ItemHeight = Math.Max(24, ComboBox.Font.Height + 8);
                Rectangle screen = Screen.FromControl(ComboBox).WorkingArea;
                ComboBox.DropDownWidth = Math.Min(Math.Max(380, ComboBox.Width), screen.Width);
            };
            ComboBox.DrawItem += DrawPreview;
            Items.AddRange(families);
            if (Items.Count > 0) SelectedIndex = 0;
        }

        void DrawPreview(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            string name = (string)Items[e.Index];
            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool closed = (e.State & DrawItemState.ComboBoxEdit) != 0;
            using var background = new SolidBrush(selected ? EditorTheme.Selection : EditorTheme.Window);
            e.Graphics.FillRectangle(background, e.Bounds);
            Color ink = (e.State & DrawItemState.Disabled) != 0 ? EditorTheme.Muted : EditorTheme.Text;
            var bounds = Rectangle.Inflate(e.Bounds, -5, 0);
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;
            if (closed)
            {
                TextRenderer.DrawText(e.Graphics, name, ComboBox.Font, bounds, ink, flags);
            }
            else
            {
                int labelWidth = (int)(bounds.Width * .47);
                var label = new Rectangle(bounds.X, bounds.Y, labelWidth, bounds.Height);
                var sample = new Rectangle(label.Right + 8, bounds.Y, Math.Max(1, bounds.Width - labelWidth - 8), bounds.Height);
                TextRenderer.DrawText(e.Graphics, name, ComboBox.Font, label, ink, flags);
                TextRenderer.DrawText(e.Graphics, "Aa Bb 123", GetPreviewFont(name) ?? ComboBox.Font, sample, ink, flags);
            }
            e.DrawFocusRectangle();
        }

        Font GetPreviewFont(string name)
        {
            if (previews.TryGetValue(name, out var font)) return font;
            try
            {
                using var family = new FontFamily(name);
                foreach (FontStyle style in new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic, FontStyle.Bold | FontStyle.Italic })
                    if (family.IsStyleAvailable(style))
                    {
                        font = new Font(family, 11f, style);
                        break;
                    }
            }
            catch (ArgumentException) { }
            previews.Add(name, font);
            return font;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var font in previews.Values) font?.Dispose();
                previews.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
