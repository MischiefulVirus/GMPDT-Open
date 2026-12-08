using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;

namespace PaintClone
{
    partial class MainForm
    {
        private ToolStripLabel currentBrush;

        internal void AddPresetOptions(ToolStrip bar)
        {
            var menu = new ToolStripDropDownButton("Brush presets", EditorIcons.Get("Brush presets"));
            foreach (var preset in BrushPreset.Builtins)
                menu.DropDownItems.Add(preset.Name, EditorIcons.Get(preset.Name), (s, e) => SelectBrushPreset(preset));
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add("Search local brush folder…", EditorIcons.Get("Folder"), (s, e) => BrowseBrushLibrary());
            menu.DropDownItems.Add("Import tip or brush preset…", EditorIcons.Get("Open"), (s, e) => ImportBrushPreset());
            menu.DropDownItems.Add("Edit brush dynamics…", EditorIcons.Get("Brush Dynamics"), (s, e) => EditBrushDynamics());
            menu.DropDownItems.Add("Export brush preset…", EditorIcons.Get("Export"), (s, e) => ExportBrushPreset());
            currentBrush = new ToolStripLabel(O.Brush.Name);
            AddOpt(bar, "B", menu);
            AddOpt(bar, "B", currentBrush);
        }

        private void SelectBrushPreset(BrushPreset preset)
        {
            O.Brush = preset;
            if (currentBrush != null) currentBrush.Text = preset.Name;
            if (preset.DefaultSize >= .25f && widthControl != null) widthControl.Value = (decimal)preset.DefaultSize;
            if (preset.DefaultHardness >= 0 && hardnessControl != null) hardnessControl.Value = preset.DefaultHardness;
            if (spacingControl != null && (preset.DefaultSpacing > 0 || Array.IndexOf(BrushPreset.Builtins, preset) >= 0))
                spacingControl.Value = Math.Max(1, preset.DefaultSpacing);
            SelectBrushInBrowser(preset);
        }

        private void ImportBrushPreset()
        {
            using var picker = new OpenFileDialog { Filter = "Brush preset or tip|*.json;*.png;*.bmp;*.gif|All files|*.*" };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try { SelectBrushPreset(BrushPreset.Load(picker.FileName)); }
            catch (Exception ex) { ShowInfo("Could not load brush", ex.Message); }
        }

        private void ExportBrushPreset()
        {
            using var picker = new SaveFileDialog { InitialDirectory = PlatformPaths.Pictures, Filter = "GMPDT brush preset|*.json", FileName = SafeFileName(O.Brush.Name) };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try { O.Brush.Save(picker.FileName); }
            catch (Exception ex) { ShowInfo("Could not save brush", ex.Message); }
        }

        private void EditBrushDynamics()
        {
            var brush = O.Brush;
            var name = new TextBox { Text = brush.Name, MaxLength = 80 };
            var grain = Dlg.Num((decimal)(brush.Grain * 100), 0, 100);
            var scatter = Dlg.Num((decimal)(brush.Scatter * 100), 0, 300);
            var rotation = Dlg.Num((decimal)brush.Rotation, -360, 360);
            var jitter = Dlg.Num((decimal)brush.RotationJitter, 0, 360);
            var follow = new CheckBox { Checked = brush.FollowStroke };
            var scale = Dlg.Num((decimal)brush.TextureScale, .2m, 20);
            scale.DecimalPlaces = 1;
            var mix = Dlg.Num((decimal)(brush.WetMix * 100), 0, 100);
            var taper = Dlg.Num((decimal)(brush.Taper * 100), 0, 100);
            var dual = new CheckBox { Checked = brush.DualColor };
            var stable = Dlg.Num((decimal)(brush.Stabilization * 100), 0, 95);
            var opacity = Dlg.Num((decimal)(brush.Opacity * 100), 0, 100);
            var spacing = Dlg.Num((decimal)O.Spacing, 1, 400);
            if (!Dlg.Show(this, "Brush dynamics", ("Name", name), ("Grain %", grain), ("Scatter %", scatter),
                ("Rotation °", rotation), ("Rotation jitter °", jitter), ("Follow stroke", follow), ("Texture scale", scale),
                ("Wet mix %", mix), ("Start taper %", taper), ("Use both colors", dual), ("Stabilization %", stable),
                ("Stroke opacity %", opacity), ("Preset spacing %", spacing))) return;
            SelectBrushPreset(brush with
            {
                Name = string.IsNullOrWhiteSpace(name.Text) ? brush.Name : name.Text.Trim(), Grain = (float)grain.Value / 100,
                Scatter = (float)scatter.Value / 100, Rotation = (float)rotation.Value, RotationJitter = (float)jitter.Value,
                FollowStroke = follow.Checked, TextureScale = (float)scale.Value, WetMix = (float)mix.Value / 100,
                Taper = (float)taper.Value / 100, DualColor = dual.Checked, Stabilization = (float)stable.Value / 100,
                Opacity = (float)opacity.Value / 100, DefaultSpacing = (int)spacing.Value
            });
        }
    }
}
