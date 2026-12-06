using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PaintClone
{
    partial class MainForm
    {
        Panel brushBrowser;
        ListBox brushList;
        Label brushDetails;
        NumericUpDown hardnessControl;
        NumericUpDown spacingControl;
        readonly Dictionary<BrushPreset, Bitmap> brushSwatches = new();
        readonly List<BrushPreset> customBrushes = new();
        bool syncingBrushes;

        Control CreateBrushBrowser()
        {
            brushBrowser = new Panel { Dock = DockStyle.Left, Width = 220, AccessibleName = "Brush browser" };
            var title = Header("Brushes");
            var tabs = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Brush collection" };
            tabs.Items.AddRange(new object[] { "Digital illustration", "Other brushes", "Custom" });
            brushDetails = new Label { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8), AutoEllipsis = true };
            var actions = WorkspaceBar(DockStyle.Bottom);
            AddAction(actions, "Import tip or brush preset", ImportBrushPreset);
            AddAction(actions, "Edit brush dynamics", EditBrushDynamics);
            brushList = new ListBox
            {
                Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 48, IntegralHeight = false,
                BorderStyle = BorderStyle.None, AccessibleName = "Brush presets", DisplayMember = nameof(BrushPreset.Name)
            };
            brushList.DrawItem += DrawBrushItem;
            brushList.SelectedIndexChanged += (_, _) =>
            {
                if (!syncingBrushes && brushList.SelectedItem is BrushPreset brush)
                    SelectBrushPreset(brush);
            };
            tabs.SelectedIndexChanged += (_, _) =>
            {
                syncingBrushes = true;
                brushList.Items.Clear();
                int otherStart = Array.FindIndex(BrushPreset.Builtins, p => p.Name == "Watercolor");
                var brushes = tabs.SelectedIndex switch
                {
                    0 => BrushPreset.Builtins.Take(otherStart),
                    1 => BrushPreset.Builtins.Skip(otherStart),
                    _ => customBrushes
                };
                brushList.Items.AddRange(brushes.Cast<object>().ToArray());
                syncingBrushes = false;
                SelectBrushInBrowser(O.Brush);
            };
            tabs.SelectedIndex = 0;
            brushBrowser.Controls.AddRange(new Control[] { brushList, actions, brushDetails, tabs, title });
            brushBrowser.Disposed += (_, _) =>
            {
                foreach (var image in brushSwatches.Values) image.Dispose();
                brushSwatches.Clear();
            };
            return brushBrowser;
        }

        void SyncBrushBrowser()
        {
            if (brushBrowser != null) brushBrowser.Visible = ActiveTool?.Name == "Paintbrush";
        }

        void SelectBrushInBrowser(BrushPreset brush)
        {
            if (brushList == null || syncingBrushes) return;
            if (!BrushPreset.Builtins.Contains(brush) && !customBrushes.Contains(brush))
            {
                customBrushes.Add(brush);
                if (brushBrowser.Controls.OfType<ComboBox>().FirstOrDefault()?.SelectedIndex == 2)
                    brushList.Items.Add(brush);
            }
            syncingBrushes = true;
            brushList.SelectedIndex = brushList.Items.IndexOf(brush);
            syncingBrushes = false;
            brushDetails.Text = $"{brush.Name}\nTaper {brush.Taper:P0}  ·  Stabilization {brush.Stabilization:P0}";
        }

        void DrawBrushItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || brushList.Items[e.Index] is not BrushPreset preset) return;
            DrawRow(e.Graphics, e.Bounds, e.State);
            TextRenderer.DrawText(e.Graphics, preset.Name, e.Font, new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 2, e.Bounds.Width - 16, 18),
                EditorTheme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (!brushSwatches.TryGetValue(preset, out var swatch))
            {
                using var doc = new Document(185, 24);
                doc.Layers.Add(new Layer(185, 24, "Preview"));
                var options = new Opts { Brush = preset, Width = Math.Clamp(preset.DefaultSize, 4, 19),
                    Hardness = preset.DefaultHardness < 0 ? 75 : preset.DefaultHardness,
                    Spacing = Math.Max(1, preset.DefaultSpacing) };
                options.TextFont.Dispose();
                var stroke = new BrushStroke(doc, options, Color.Black, Color.Gray, false, false);
                for (int x = 10; x < 175; x += 2) stroke.Add(new PointF(x, 12 + 3 * (float)Math.Sin(x / 21d)));
                swatch = Px.Make(185, 24);
                using (var graphics = Graphics.FromImage(swatch))
                {
                    graphics.Clear(Color.White);
                    graphics.DrawImageUnscaled(doc.Active.Bmp, 0, 0);
                }
                brushSwatches.Add(preset, swatch);
            }
            e.Graphics.DrawImageUnscaled(swatch, e.Bounds.X + 8, e.Bounds.Y + 21);
            e.DrawFocusRectangle();
        }
    }
}
