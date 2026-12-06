using System;
using System.Drawing;
using System.Windows.Forms;

namespace PaintClone
{
    internal sealed class BlendModePicker : ComboBox
    {
        internal BlendModePicker(BlendMode current)
        {
            AccessibleName = "Layer blend mode";
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 23;
            Items.AddRange(Enum.GetNames<BlendMode>());
            SelectedIndex = (int)current;
            DrawItem += DrawModeRow;
        }

        void DrawModeRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using var fill = new SolidBrush(selected ? EditorTheme.Selection : EditorTheme.Window);
            e.Graphics.FillRectangle(fill, e.Bounds);
            e.Graphics.DrawImageUnscaled(EditorIcons.ForBlend((BlendMode)e.Index), e.Bounds.X + 3, e.Bounds.Y + 1);
            TextRenderer.DrawText(e.Graphics, (string)Items[e.Index], Font,
                new Rectangle(e.Bounds.X + 27, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 28), e.Bounds.Height),
                EditorTheme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        }
    }

    internal static partial class EditorIcons
    {
        internal static Bitmap ForBlend(BlendMode mode) => Get("Blend:" + mode);

        private static bool DrawBlend(string name, Graphics g, Pen line, Pen emphasis)
        {
            if (!name.StartsWith("Blend:", StringComparison.Ordinal) ||
                !Enum.TryParse(name.AsSpan(6), out BlendMode mode)) return false;
            string mark = mode switch
            {
                BlendMode.Normal => "=", BlendMode.Multiply => "×", BlendMode.Additive => "+",
                BlendMode.ColorBurn => "▼", BlendMode.ColorDodge => "△", BlendMode.Overlay => "◐",
                BlendMode.Difference => "Δ", BlendMode.Negation => "−", BlendMode.Lighten => "↑",
                BlendMode.Darken => "↓", BlendMode.Screen => "▥", BlendMode.Xor => "⊕",
                BlendMode.Reflect => "↔", BlendMode.Glow => "✦", BlendMode.LinearBurn => "↘",
                BlendMode.DarkerColor => "◆", BlendMode.LighterColor => "◇", BlendMode.SoftLight => "∿",
                BlendMode.VividLight => "!", BlendMode.LinearLight => "↗", BlendMode.PinLight => "⌇",
                BlendMode.HardMix => "▦", BlendMode.Divide => "÷", BlendMode.Hue => "H",
                BlendMode.Saturation => "S", BlendMode.Color => "C", BlendMode.Luminosity => "L",
                _ => "·"
            };
            if (mode is BlendMode.Hue or BlendMode.Saturation or BlendMode.Color or BlendMode.Luminosity)
                g.DrawEllipse(emphasis, 2, 2, 15, 15);
            else
            {
                g.DrawLine(emphasis, 2, 16, 6, 16);
                g.DrawLine(line, 2, 12, 2, 16);
            }
            using var brush = new SolidBrush(line.Color);
            using var font = new Font("Segoe UI Symbol", 13, FontStyle.Regular, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(mark, font, brush, new RectangleF(3, 0, 15, 17), format);
            return true;
        }
    }
}
