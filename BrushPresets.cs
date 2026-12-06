using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;

namespace PaintClone
{
    internal sealed record BrushPreset(string Name, int Seed = 9421, float Grain = 0, float Scatter = 0,
        float Rotation = 0, float RotationJitter = 0, bool FollowStroke = false,
        float TextureScale = 1, float WetMix = 0, float Taper = 0, bool DualColor = false,
        float Stabilization = .35f, int TipWidth = 0, int TipHeight = 0, byte[] Tip = null,
        int DefaultHardness = -1, float DefaultSize = 0, int DefaultSpacing = 0, float Opacity = 1)
    {
        internal static readonly BrushPreset[] Builtins =
        {
            new BrushPreset("Round", DefaultHardness: 75),
            new BrushPreset("Fine Inker", Taper: .56f, Stabilization: .60f, DefaultHardness: 100, DefaultSize: 3),
            new BrushPreset("Bold Manga Pen", Taper: .82f, Stabilization: .52f, DefaultHardness: 99, DefaultSize: 9),
            new BrushPreset("Felt Liner", Grain: .08f, Taper: .13f, DefaultHardness: 93, DefaultSize: 6),
            new BrushPreset("Monoline Pen", Stabilization: .68f, DefaultHardness: 100, DefaultSize: 4),
            new BrushPreset("Rough Storyboard", Grain: .27f, Taper: .45f, Stabilization: .20f, DefaultHardness: 73, DefaultSize: 7),
            new BrushPreset("Cel Fill", Stabilization: .30f, DefaultHardness: 100, DefaultSize: 28),
            new BrushPreset("Cel Shadow Edge", Taper: .38f, Stabilization: .55f, DefaultHardness: 96, DefaultSize: 16),
            new BrushPreset("Soft Airbrush", Stabilization: .42f, DefaultHardness: 6, DefaultSize: 78, Opacity: .30f),
            new BrushPreset("Blush Shader", DefaultHardness: 20, DefaultSize: 54, Opacity: .24f),
            new BrushPreset("Hair Highlight", Taper: .60f, Stabilization: .60f, FollowStroke: true, DefaultHardness: 86, DefaultSize: 13)
                .WithTip(BrushTipLibrary.Shape.Nib, .33f, .24f),
            new BrushPreset("Rim Light", Taper: .72f, Stabilization: .60f, DefaultHardness: 80, DefaultSize: 5),
            new BrushPreset("Screentone Dust", DefaultSize: 21, DefaultSpacing: 58, RotationJitter: 45)
                .WithTip(BrushTipLibrary.Shape.DotCluster),
            new BrushPreset("Mapping Pen", Taper: .24f, Stabilization: .5f, DefaultHardness: 100, DefaultSize: 2),
            new BrushPreset("G-Pen Nib", Taper: .65f, FollowStroke: true, DefaultSize: 11)
                .WithTip(BrushTipLibrary.Shape.Nib, .50f),
            new BrushPreset("Oblique Calligraphy", Rotation: -36, DefaultSize: 18)
                .WithTip(BrushTipLibrary.Shape.Flat, .37f),
            new BrushPreset("Square Cel Block", DefaultSize: 34, FollowStroke: true)
                .WithTip(BrushTipLibrary.Shape.Flat, .80f),
            new BrushPreset("Flat Shadow Chisel", Rotation: 28, DefaultSize: 24)
                .WithTip(BrushTipLibrary.Shape.Flat, .43f, .18f),
            new BrushPreset("Soft Round Glaze", DefaultSize: 42, DefaultHardness: 37, Opacity: .42f),
            new BrushPreset("Hard Overlay Glaze", DefaultSize: 28, DefaultHardness: 95, Opacity: .49f),
            new BrushPreset("Opacity Wash", DefaultSize: 90, DefaultHardness: 58, Opacity: .16f),
            new BrushPreset("Layout Pencil", Grain: .30f, DefaultSize: 4, DefaultHardness: 68, Opacity: .56f),
            new BrushPreset("Broad Graphite Side", Grain: .41f, Rotation: -20, DefaultSize: 22, Opacity: .74f)
                .WithTip(BrushTipLibrary.Shape.Chalk, .46f, .37f),
            new BrushPreset("Dry Ink Rake", Grain: .15f, FollowStroke: true, DefaultSize: 26, DefaultSpacing: 9)
                .WithTip(BrushTipLibrary.Shape.Rake, .59f, .38f),
            new BrushPreset("Chalk Block", Grain: .37f, DefaultSize: 29, Opacity: .70f)
                .WithTip(BrushTipLibrary.Shape.Chalk, .84f, .30f),
            new BrushPreset("Parallel Speed Lines", FollowStroke: true, DefaultSize: 18, DefaultSpacing: 7)
                .WithTip(BrushTipLibrary.Shape.Rake, .89f, .46f),
            new BrushPreset("Petal Stamp", DefaultSize: 38, DefaultSpacing: 115, RotationJitter: 28)
                .WithTip(BrushTipLibrary.Shape.Petal, .9f),
            new BrushPreset("Sparkle Stamp", DefaultSize: 26, DefaultSpacing: 135, RotationJitter: 15)
                .WithTip(BrushTipLibrary.Shape.Cross),
            new BrushPreset("Ink Stipple", DefaultSize: 17, DefaultSpacing: 80, RotationJitter: 180)
                .WithTip(BrushTipLibrary.Shape.DotCluster, .75f, .18f),
            new BrushPreset("Watercolor", Grain: .40f, WetMix: .55f, Taper: .45f, DualColor: true),
            new BrushPreset("Oil bristle", Grain: .48f, Scatter: .09f, FollowStroke: true, WetMix: .28f),
            new BrushPreset("Alcohol marker", Grain: .13f, WetMix: .17f, Taper: .25f),
            new BrushPreset("Graphite", Grain: .64f, TextureScale: .7f, Taper: .45f),
            new BrushPreset("Crayon", Grain: .72f, TextureScale: 1.8f, Scatter: .13f),
            new BrushPreset("Spray", Grain: .87f, Scatter: .9f, RotationJitter: 180)
        };

        internal bool RequiresDabs => Tip != null || Scatter > 0;
        internal static BrushPreset Load(string path)
        {
            if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new InvalidDataException("Brush file is too large.");
            if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            {
                using var original = new Bitmap(path);
                float ratio = Math.Min(1, 256f / Math.Max(original.Width, original.Height));
                int w = Math.Max(1, (int)(original.Width * ratio)), h = Math.Max(1, (int)(original.Height * ratio));
                using var tip = Px.Make(w, h);
                using (var g = Graphics.FromImage(tip))
                {
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.DrawImage(original, new Rectangle(0, 0, w, h));
                }
                var pixels = Px.Get(tip);
                var values = new byte[pixels.Length];
                bool hasTransparency = Array.Exists(pixels, p => p >>> 24 != 255);
                for (int i = 0; i < pixels.Length; i++)
                {
                    int p = pixels[i];
                    values[i] = hasTransparency ? (byte)(p >>> 24) :
                        (byte)(255 - (299 * ((p >> 16) & 255) + 587 * ((p >> 8) & 255) + 114 * (p & 255)) / 1000);
                }
                return new BrushPreset(Path.GetFileNameWithoutExtension(path), TipWidth: w, TipHeight: h, Tip: values);
            }
            var brush = JsonSerializer.Deserialize<BrushPreset>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Invalid brush preset.");
            if (string.IsNullOrWhiteSpace(brush.Name) || brush.Tip is { } tipData &&
                (brush.TipWidth is < 1 or > 256 || brush.TipHeight is < 1 or > 256 ||
                 tipData.Length != brush.TipWidth * brush.TipHeight))
                throw new InvalidDataException("Invalid brush name or brush tip dimensions.");
            return brush with
            {
                Grain = Clamp(brush.Grain, 0, 1), Scatter = Clamp(brush.Scatter, 0, 3),
                Rotation = Clamp(brush.Rotation, -360, 360), RotationJitter = Clamp(brush.RotationJitter, 0, 360),
                TextureScale = Clamp(brush.TextureScale, .2f, 20), WetMix = Clamp(brush.WetMix, 0, 1),
                Taper = Clamp(brush.Taper, 0, 1), Stabilization = Clamp(brush.Stabilization, 0, .95f),
                DefaultHardness = Math.Clamp(brush.DefaultHardness, -1, 100), DefaultSize = Clamp(brush.DefaultSize, 0, 500),
                DefaultSpacing = Math.Clamp(brush.DefaultSpacing, 0, 400), Opacity = Clamp(brush.Opacity, 0, 1)
            };
        }

        private static float Clamp(float value, float min, float max) => Math.Clamp(float.IsFinite(value) ? value : 0, min, max);

        internal void Save(string path)
        {
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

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
