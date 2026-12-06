using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace PaintClone
{
    partial class MainForm
    {
        private NumericUpDown widthControl;
        private NumericUpDown textSize;
        private ToolStripComboBox fontFamily, shapeFill, shapeSelector, lineStyleControl, curveSelector;
        private bool settingShape;
        private readonly FontStyle[] textStyles = { FontStyle.Bold, FontStyle.Italic, FontStyle.Underline, FontStyle.Strikeout };
        private ToolStripButton[] textStyleButtons;
        private ToolStripButton textVertical, antialiasOption;
        private ToolStripComboBox textAlignment;
        private bool settingFont;

        private void AddBrushOptions(ToolStrip bar)
        {
            var smaller = new ToolStripButton("âˆ’") { AccessibleName = "Decrease brush size" };
            var larger = new ToolStripButton("Increase brush size", EditorIcons.Get("Add")) { DisplayStyle = ToolStripItemDisplayStyle.Image, AccessibleName = "Increase brush size" };
            smaller.Click += (s, e) => widthControl.Value = Math.Max(widthControl.Minimum, widthControl.Value - 1);
            larger.Click += (s, e) => widthControl.Value = Math.Min(widthControl.Maximum, widthControl.Value + 1);
            AddOpt(bar, "W", smaller);
            AddOpt(bar, "W", larger);

            AddPresetOptions(bar);
            AddNumber("Hardness", 75, 0, 100, n => O.Hardness = n);
            AddNumber("Spacing", 1, 1, 400, n => O.Spacing = n);
            AddOpt(bar, "B", new ToolStripLabel("Fill"));
            var patterns = Enum.GetValues<HatchStyle>().Distinct().Where(s => (int)s >= 0 && (int)s <= 52).ToArray();
            AddOpt(bar, "B", Combo(new[] { "Solid color" }.Concat(patterns.Select(s => s.ToString())).ToArray(),
                128, i => O.BrushPattern = i == 0 ? -1 : (int)patterns[i - 1]));
            var smooth = Toggle("Smooth stroke", true, value => O.BrushSmoothing = value);
            AddOpt(bar, "B", smooth);
            AddOpt(bar, "B", Combo(Enum.GetNames<BlendMode>().Concat(new[] { "Overwrite" }).ToArray(),
                105, i => O.BrushBlend = i == Enum.GetValues<BlendMode>().Length ? -1 : i));
            AddOpt(bar, "B", Combo(new[] { "Smooth selection", "Pixel selection" }, 128, i => O.PixelClipping = i == 1));

            void AddNumber(string label, int initial, int min, int max, Action<int> set)
            {
                AddOpt(bar, "B", new ToolStripLabel(label + " %"));
                var ctl = Dlg.Num(initial, min, max);
                ctl.AccessibleName = label; if (label == "Hardness") hardnessControl = ctl; else if (label == "Spacing") spacingControl = ctl;
                ctl.ValueChanged += (s, e) => set((int)ctl.Value);
                AddOpt(bar, "B", new ToolStripControlHost(ctl) { AutoSize = false, Width = 54 });
            }
        }

        private void AddTextAndShapeOptions(ToolStrip bar)
        {
            string[] fonts = FontFamily.Families.Select(f => f.Name).Distinct().OrderBy(n => n).ToArray();
            fontFamily = new FontPreviewPicker(fonts);
            fontFamily.SelectedIndexChanged += (_, _) => ApplyFontOptions();
            AddOpt(bar, "X", fontFamily);
            textSize = Dlg.Num(24, 1, 500);
            textSize.DecimalPlaces = 1;
            textSize.AccessibleName = "Font size in points";
            textSize.ValueChanged += (s, e) => ApplyFontOptions();
            AddOpt(bar, "X", new ToolStripControlHost(textSize) { AutoSize = false, Width = 64 });
            string[] labels = { "Bold", "Italic", "Underline", "Strikeout" };
            textStyleButtons = labels.Select(label => Toggle(label, false, _ => ApplyFontOptions())).ToArray();
            foreach (var button in textStyleButtons) AddOpt(bar, "X", button);
            AddOpt(bar, "X", textAlignment = Combo(new[] { "Align left", "Center", "Align right" }, 100, i =>
            {
                O.TextAlignment = (StringAlignment)i;
                RefreshTextDraft();
            }));
            SyncFontOptions();
            AddOpt(bar, "X", Toggle("Editable text", true, v => O.EditableText = v));
            AddOpt(bar, "X", textVertical = Toggle("Vertical text", false, v => { O.VerticalText = v; RefreshTextDraft(); }));
            var typography = new ToolStripButton("Text spacing / outline", EditorIcons.Get("Text spacing / outline"));
            typography.Click += (s, e) => ConfigureTextSpacing();
            AddOpt(bar, "X", typography);

            shapeSelector = Combo(ShapeCanvasEdit.Names, 140, i =>
            {
                if (settingShape) return;
                SetTool(ShapeCanvasEdit.Names[i]);
                Canvas.Focus();
            });
            shapeSelector.AccessibleName = "Shape preset";
            AddOptionIcons(shapeSelector);
            AddOpt(bar, "L", shapeSelector);
            AddOpt(bar, "C", curveSelector = Combo(new[] { "Straight", "Bézier curve" }, 94, i =>
            {
                O.CurveLine = i == 1;
                Canvas.Invalidate();
            }));

            AddOpt(bar, "M", Combo(ImageResampling.Names, 138, i =>
            {
                O.SelectionResample = ImageResampling.At(i);
                Canvas.Invalidate();
            }));
            var styles = new[] { DashStyle.Solid, DashStyle.Dash, DashStyle.Dot, DashStyle.DashDot, DashStyle.DashDotDot };
            AddOpt(bar, "L", lineStyleControl = Combo(new[] { "Solid line", "Dashed", "Dotted", "Dash dot", "Dash dot dot" }, 108, i =>
            {
                O.LineStyle = styles[i];
                Canvas.Invalidate();
            }));
            AddOptionIcons(curveSelector);
            AddOptionIcons(lineStyleControl);
            AddOpt(bar, "L", Toggle("Vector layer", false, value => O.EditableShapes = value));
        }

        private static void AddOptionIcons(ToolStripComboBox item)
        {
            var combo = item.ComboBox;
            combo.DrawMode = DrawMode.OwnerDrawFixed;
            combo.ItemHeight = Math.Max(combo.ItemHeight, 20);
            combo.DrawItem += (_, e) =>
            {
                e.DrawBackground();
                if (e.Index < 0 || e.Index >= combo.Items.Count) return;
                string label = combo.GetItemText(combo.Items[e.Index]);
                var icon = EditorIcons.Get(label);
                e.Graphics.DrawImage(icon, e.Bounds.X + 2, e.Bounds.Y + (e.Bounds.Height - 16) / 2, 16, 16);
                var text = new Rectangle(e.Bounds.X + 22, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 24), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, label, e.Font, text, e.ForeColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                e.DrawFocusRectangle();
            };
        }

        private void SyncShapeSelector(string name)
        {
            if (shapeSelector == null) return;
            int index = Array.IndexOf(ShapeCanvasEdit.Names, name);
            if (index < 0) return;
            settingShape = true;
            try { shapeSelector.SelectedIndex = index; }
            finally { settingShape = false; }
        }

        private static ToolStripButton Toggle(string label, bool initial, Action<bool> set)
        {
            var item = new ToolStripButton(label, EditorIcons.Get(label))
            {
                CheckOnClick = true, Checked = initial, AccessibleName = label,
                DisplayStyle = label is "Bold" or "Italic" or "Underline" or "Strikeout"
                    ? ToolStripItemDisplayStyle.Image : ToolStripItemDisplayStyle.ImageAndText
            };
            item.Click += (s, e) => set(item.Checked);
            return item;
        }

        private void ConfigureTextSpacing()
        {
            var letter = Dlg.Num((decimal)O.LetterSpacing, -10, 100);
            var line = Dlg.Num((decimal)O.LineSpacing, -10, 200);
            var outline = Dlg.Num((decimal)O.TextOutline, 0, 40);
            letter.DecimalPlaces = line.DecimalPlaces = outline.DecimalPlaces = 1;
            if (!Dlg.Show(this, "Text spacing and outline",
                ("Character spacing", letter), ("Extra line spacing", line), ("Outline (secondary color)", outline))) return;
            O.LetterSpacing = (float)letter.Value;
            O.LineSpacing = (float)line.Value;
            O.TextOutline = (float)outline.Value;
            RefreshTextDraft();
        }

        private void ApplyFontOptions()
        {
            if (settingFont || fontFamily == null || textSize == null || textStyleButtons == null) return;
            FontStyle style = FontStyle.Regular;
            for (int i = 0; i < textStyleButtons.Length; i++)
                if (textStyleButtons[i].Checked) style |= textStyles[i];
            try { SetTextFont(new Font((string)fontFamily.SelectedItem ?? O.TextFont.Name, (float)textSize.Value, style)); }
            catch (ArgumentException) { SyncFontOptions(); }
        }

        private void SetTextFont(Font value)
        {
            var previous = O.TextFont;
            O.TextFont = value;
            previous.Dispose();
            SyncFontOptions();
            RefreshTextDraft();
        }

        private void SyncFontOptions()
        {
            settingFont = true;
            try
            {
                fontFamily.SelectedItem = O.TextFont.Name;
                textSize.Value = Math.Clamp((decimal)O.TextFont.SizeInPoints, textSize.Minimum, textSize.Maximum);
                for (int i = 0; i < textStyleButtons.Length; i++)
                    textStyleButtons[i].Checked = (O.TextFont.Style & textStyles[i]) != 0;
            }
            finally { settingFont = false; }
        }

        private void RefreshTextDraft()
        {
            if (pendingEdit is TextCanvasEdit) draftText.Focus();
            Canvas.Invalidate();
        }
    }
}
