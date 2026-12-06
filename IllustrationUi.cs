using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PaintClone
{
    partial class MainForm
    {
        private Form referenceWindow;

        private ToolStripMenuItem AdvancedLayers() => Sub("Illustration layers",
            M("Add Adjustment Layer…", Keys.None, () => EditAdjustment(true)),
            M("Edit Adjustment Layer…", Keys.None, () => EditAdjustment(false)),
            M("Edit Text Layer…", Keys.None, OpenTextLayer),
            M("Edit Vector Layer…", Keys.None, OpenShapeLayer),
            M("Set Editable Effect on Layer…", Keys.None, EditLayerEffect),
            M("Remove Editable Layer Effect", Keys.None, () =>
            {
                FinishPendingOperation();
                if (Doc?.Active.Settings.LayerEffect == null) return;
                Doc.Active.Settings = Doc.Active.Settings with { LayerEffect = null };
                Doc.Commit("Remove Editable Layer Effect", false);
            }),
            M("Toggle Clip to Layer Below", Keys.None, ToggleClipping),
            M("Toggle Alpha Lock", Keys.None, ToggleAlphaLock),
            M("Folder from Layer and Layer Below…", Keys.None, CreateLayerFolder),
            M("Offset Folder…", Keys.None, OffsetLayerFolder),
            M("Ungroup Folder", Keys.None, RemoveLayerFolder),
            M("Move Folder Up", Keys.None, () => MoveLayerFolder(1)),
            M("Move Folder Down", Keys.None, () => MoveLayerFolder(-1)),
            M("Toggle Folder Visibility", Keys.None, ToggleFolderVisibility),
            M("Rasterize Active Layer", Keys.None, RasterizeSpecialLayer),
            M("Export Active Layer as PNG…", Keys.None, ExportActiveLayer),
            M("Export All Layers as PNG…", Keys.None, ExportAllLayers),
            M("Add Screentone Layer…", Keys.None, AddScreentone),
            M("Pick Layer from Canvas", Keys.None, () => SetTool("Pick Layer")));

        private static string LayerCaption(Layer layer)
        {
            var s = layer.Settings;
            string markers = (s.Clipped ? "↳ " : "") + (s.AlphaLock ? "α " : "") +
                (s.Text != null ? "T " : s.Adjustment != null ? "ƒ " : "");
            return (s.FolderName == null ? "" : s.FolderName + " › ") + markers + layer.Name;
        }

        private void ToggleClipping()
        {
            if (Doc?.Active == null || Doc.Cur == 0) return;
            FinishPendingOperation();
            var layer = Doc.Active;
            layer.Settings = layer.Settings with { Clipped = !layer.Settings.Clipped };
            Doc.Commit("Layer Clipping", false);
        }

        private void ToggleAlphaLock()
        {
            if (Doc?.Active == null || Doc.Active.Settings.Adjustment != null) return;
            FinishPendingOperation();
            var layer = Doc.Active;
            layer.Settings = layer.Settings with { AlphaLock = !layer.Settings.AlphaLock };
            Doc.Commit("Alpha Lock", false);
        }

        private Param EffectParameter(Param p)
        {
            if (p.ColorSlot == 0) return p;
            return new Param { Name = p.Name, Min = p.Min, Max = p.Max, Int = p.Int, Color = p.Color,
                ColorSlot = p.ColorSlot, Choices = p.Choices, Def = (p.ColorSlot == 1 ? Primary : Secondary).ToArgb() };
        }

        private static Effect[] AdjustmentChoices() => Fx.AllEffects
            .Where(fx => fx.Run != null && fx.SupportsLiveLayers).OrderBy(fx => fx.Name).ToArray();

        private LiveAdjustment ChooseAdjustment(string title, LiveAdjustment current, string defaultEffect)
        {
            var options = AdjustmentChoices();
            var selector = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 245 };
            selector.Items.AddRange(options.Select(fx => fx.PluginEffectId == null ? fx.Name :
                fx.Name + " (" + fx.PluginPackageId + ")").Cast<object>().ToArray());
            selector.SelectedIndex = Math.Max(0, Array.FindIndex(options, fx => fx.Key == (current?.Effect ?? defaultEffect)));
            if (!Dlg.Show(this, title, ("Effect", selector))) return null;
            var effect = options[selector.SelectedIndex];
            var parameters = effect.Ps.Select((p, i) => new SliderRow(new Param
            {
                Name = p.Name, Min = p.Min, Max = p.Max, Int = p.Int, Color = p.Color, ColorSlot = p.ColorSlot, Choices = p.Choices,
                Def = current?.Effect == effect.Key && current.Values.Length == effect.Ps.Length &&
                    Fx.IsValidParameter(p, current.Values[i]) ? current.Values[i] : EffectParameter(p).Def
            })).ToArray();
            if (parameters.Length > 0 && !Dlg.Show(this, effect.Name,
                parameters.Select(row => (row.P.Name, (Control)row)).ToArray())) return null;
            return new LiveAdjustment(effect.Key, parameters.Select(row => row.Value).ToArray());
        }

        private void EditAdjustment(bool create)
        {
            var doc = Doc;
            if (doc == null || (!create && doc.Active.Settings.Adjustment == null)) return;
            var selected = ChooseAdjustment(create ? "Add adjustment layer" : "Edit adjustment layer",
                create ? null : doc.Active.Settings.Adjustment, "Color Balance");
            if (selected == null) return;
            FinishPendingOperation();
            PutAdjustment(doc, selected, create);
        }

        private void EditLayerEffect()
        {
            var doc = Doc;
            if (doc == null || doc.Active.Settings.Adjustment != null) return;
            var selected = ChooseAdjustment("Editable effect on layer", doc.Active.Settings.LayerEffect, "Outer Glow");
            if (selected == null) return;
            FinishPendingOperation();
            doc.Active.Settings = doc.Active.Settings with { LayerEffect = selected };
            doc.Commit("Set Editable Layer Effect", false);
        }

        private static void PutAdjustment(Document doc, LiveAdjustment adjustment, bool create)
        {
            if (create)
            {
                var folder = doc.Active.Settings;
                doc.AddLayer(false);
                doc.Active.Settings = new LayerSettings(FolderId: folder.FolderId, FolderName: folder.FolderName);
            }
            doc.Active.Name = adjustment.Resolve()?.Name ?? adjustment.Effect;
            doc.Active.Settings = doc.Active.Settings with { Adjustment = adjustment, Text = null, Shape = null, AlphaLock = false };
            doc.Commit(create ? "Add Adjustment Layer" : "Edit Adjustment Layer", false);
        }

        private void OpenTextLayer()
        {
            var doc = Doc;
            var text = doc?.Active.Settings.Text;
            if (text == null) return;
            FinishPendingOperation();
            if (doc.Active.Settings.Text == null) return;
            SetTool("Text");
            BeginExistingText(text);
        }

        private void SyncTextLayerOptions()
        {
            textVertical.Checked = O.VerticalText;
            antialiasOption.Checked = O.AA;
            textAlignment.SelectedIndex = (int)O.TextAlignment;
        }

        private void BeginExistingText(TextLayerData text)
        {
            SetTextFont(text.OpenFont());
            O.AA = text.Antialias;
            O.TextAlignment = (StringAlignment)Math.Clamp(text.Alignment, 0, 2);
            O.TextOutline = Math.Clamp(text.OutlineWidth, 0, 40);
            O.LetterSpacing = Math.Clamp(text.LetterSpacing, -10, 100);
            O.LineSpacing = Math.Clamp(text.LineSpacing, -10, 200);
            O.VerticalText = text.Vertical;
            Primary = Color.FromArgb(text.Color);
            Secondary = Color.FromArgb(text.OutlineColor);
            SyncTextLayerOptions();
            BeginCanvasEdit(new TextCanvasEdit(this, Doc, new PointF(text.X, text.Y), false, true, true)
            {
                Text = text.Content ?? ""
            });
            draftText.SelectionStart = draftText.TextLength;
            UpdateTextDraft();
        }

        private void OpenShapeLayer()
        {
            var doc = Doc;
            if (doc?.Active.Settings.Shape is not { } model) return;
            FinishPendingOperation();
            var shape = ShapeCanvasEdit.Restore(this, doc, model);
            if (shape == null) return;
            SetTool(ShapeCanvasEdit.Names[model.Kind]);
            Primary = Color.FromArgb(model.First);
            Secondary = Color.FromArgb(model.Second);
            widthControl.Value = Math.Clamp((decimal)model.Width, widthControl.Minimum, widthControl.Maximum);
            shapeFill.SelectedIndex = Math.Clamp(model.Fill, 0, 2);
            lineStyleControl.SelectedIndex = Math.Clamp(model.Dash, 0, 4);
            curveSelector.SelectedIndex = model.Curve ? 1 : 0;
            O.AA = antialiasOption.Checked = model.Antialias;
            BeginCanvasEdit(shape);
            Canvas.Focus();
        }

        private void RasterizeSpecialLayer()
        {
            var doc = Doc;
            var layer = doc?.Active;
            if (layer == null) return;
            FinishPendingOperation();
            layer = doc.Active;
            if (layer.Settings.Text != null || layer.Settings.Shape != null)
            {
                layer.Settings = layer.Settings with { Text = null, Shape = null };
                doc.Commit("Rasterize Layer", false);
                return;
            }
            if (layer.Settings.Adjustment == null || doc.Cur == 0) return;
            ShowInfo("Adjustment layer", "Use Merge Layer Down to bake an adjustment into the layer below.");
        }

        private void CreateLayerFolder()
        {
            var doc = Doc;
            if (doc == null || doc.Cur == 0) return;
            if (doc.Active.Settings.FolderId != null || doc.Layers[doc.Cur - 1].Settings.FolderId != null)
            {
                ShowInfo("Create folder", "Select two adjacent layers outside an existing folder.");
                return;
            }
            var name = new TextBox { Text = "Layer Folder", MaxLength = 100 };
            if (!Dlg.Show(this, "New layer folder", ("Name", name))) return;
            FinishPendingOperation();
            var id = Guid.NewGuid().ToString("N");
            for (int i = doc.Cur - 1; i <= doc.Cur; i++)
            {
                var layer = doc.Layers[i];
                layer.Settings = layer.Settings with { FolderId = id, FolderName = name.Text.Trim().Length == 0 ? "Layer Folder" : name.Text.Trim() };
            }
            doc.Commit("Create Layer Folder", false);
        }

        private static Layer[] FolderMembers(Document doc)
        {
            string id = doc?.Active.Settings.FolderId;
            return id == null ? Array.Empty<Layer>() : doc.Layers.Where(layer => layer.Settings.FolderId == id).ToArray();
        }

        private void RemoveLayerFolder()
        {
            FinishPendingOperation();
            var members = FolderMembers(Doc);
            if (members.Length == 0) return;
            foreach (var layer in members) layer.Settings = layer.Settings with { FolderId = null, FolderName = null };
            Doc.Commit("Ungroup Layer Folder", false);
        }

        private void ToggleFolderVisibility()
        {
            FinishPendingOperation();
            var members = FolderMembers(Doc);
            if (members.Length == 0) return;
            bool show = !members.Any(layer => layer.Visible);
            foreach (var layer in members) layer.Visible = show;
            Doc.Commit("Layer Folder Visibility", false);
        }

        private void MoveLayerFolder(int direction)
        {
            FinishPendingOperation();
            var doc = Doc;
            var members = FolderMembers(doc);
            if (members.Length == 0) return;
            int first = doc.Layers.IndexOf(members[0]), last = doc.Layers.IndexOf(members[^1]);
            if (last - first + 1 != members.Length) { ShowInfo("Move folder", "Make the folder's layers adjacent before reordering the folder."); return; }
            int adjacent = direction > 0 ? last + 1 : first - 1;
            if (adjacent < 0 || adjacent >= doc.Layers.Count) return;
            string group = doc.Layers[adjacent].Settings.FolderId;
            int count = 1;
            while (group != null && adjacent + direction * count >= 0 && adjacent + direction * count < doc.Layers.Count
                && doc.Layers[adjacent + direction * count].Settings.FolderId == group)
                count++;
            var selected = doc.Active;
            doc.Layers.RemoveRange(first, members.Length);
            doc.Layers.InsertRange(first + direction * count, members);
            doc.Cur = doc.Layers.IndexOf(selected);
            doc.Commit("Move Layer Folder", false);
        }

        private void OffsetLayerFolder()
        {
            if (FolderMembers(Doc).Length == 0) return;
            var x = Dlg.Num(0, -20000, 20000);
            var y = Dlg.Num(0, -20000, 20000);
            if (!Dlg.Show(this, "Offset layer folder", ("Horizontal pixels", x), ("Vertical pixels", y))) return;
            FinishPendingOperation();
            var doc = Doc;
            int dx = (int)x.Value, dy = (int)y.Value;
            if (dx == 0 && dy == 0) return;
            var prepared = new Dictionary<Layer, Bitmap>();
            try
            {
                foreach (var layer in FolderMembers(doc))
                {
                    if (layer.Settings.Adjustment != null) continue;
                    var bitmap = Px.Make(doc.W, doc.H);
                    prepared.Add(layer, bitmap);
                    using var g = Graphics.FromImage(bitmap);
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImageUnscaled(layer.Bmp, dx, dy);
                }
            }
            catch
            {
                foreach (var bitmap in prepared.Values) bitmap.Dispose();
                throw;
            }
            foreach (var pair in prepared)
            {
                pair.Key.Bmp.Dispose();
                pair.Key.Bmp = pair.Value;
                pair.Key.Dirty = true;
                if (pair.Key.Settings.Text is { } text)
                    pair.Key.Settings = pair.Key.Settings with { Text = text with { X = text.X + dx, Y = text.Y + dy } };
                if (pair.Key.Settings.Shape is { } shape)
                {
                    var geometry = (float[])shape.Geometry.Clone();
                    for (int i = 0; i < geometry.Length; i += 2)
                    {
                        if (i == 10) continue; // The source bounds size is a length.
                        geometry[i] += dx;
                        geometry[i + 1] += dy;
                    }
                    pair.Key.Settings = pair.Key.Settings with { Shape = shape with { X = shape.X + dx, Y = shape.Y + dy, Geometry = geometry } };
                }
            }
            doc.Commit("Offset Layer Folder", false);
        }

        private void ExportActiveLayer()
        {
            if (Doc == null) return;
            FinishPendingOperation();
            var layer = Doc.Active;
            if (layer.Settings.Adjustment != null) { ShowInfo("Export layer", "Adjustment layers contain effect settings. Export the composite to include their output."); return; }
            using var file = new SaveFileDialog { InitialDirectory = PlatformPaths.Pictures, Filter = "PNG image|*.png", FileName = SafeFileName(layer.Name) };
            if (file.ShowDialog(this) != DialogResult.OK) return;
            try { layer.Bmp.Save(file.FileName, ImageFormat.Png); }
            catch (Exception ex) { ShowInfo("Could not export layer", ex.Message); }
        }

        private void ExportAllLayers()
        {
            if (Doc == null) return;
            FinishPendingOperation();
            using var picker = new FolderBrowserDialog { InitialDirectory = PlatformPaths.Pictures, Description = "Export individual layer PNGs" };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                int number = 0;
                foreach (var layer in Doc.Layers)
                {
                    if (layer.Settings.Adjustment != null) continue;
                    string stem = Path.Combine(picker.SelectedPath, $"{++number:00} {SafeFileName(layer.Name)}");
                    string path = stem + ".png";
                    for (int suffix = 2; File.Exists(path); suffix++) path = stem + $" ({suffix}).png";
                    using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    layer.Bmp.Save(target, ImageFormat.Png);
                }
            }
            catch (Exception ex) { ShowInfo("Could not export layers", ex.Message); }
        }

        private static string SafeFileName(string name)
        {
            string safe = string.Concat((name ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c))
                .Trim().TrimEnd('.');
            if (safe.Length == 0) return "Layer";
            return safe.Substring(0, Math.Min(safe.Length, 96));
        }

        private void AddScreentone()
        {
            if (Doc == null) return;
            var spacing = Dlg.Num(12, 2, 128);
            var size = Dlg.Num(40, 5, 100);
            if (!Dlg.Show(this, "Screentone layer", ("Spacing", spacing), ("Dot size %", size))) return;
            FinishPendingOperation();
            var doc = Doc;
            var bitmap = Px.Make(doc.W, doc.H);
            int step = (int)spacing.Value;
            float diameter = step * (float)size.Value / 100;
            using (var g = Graphics.FromImage(bitmap))
            using (var ink = new SolidBrush(Primary))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int y = 0; y < doc.H; y += step)
                    for (int x = (y / step % 2) * (step / 2); x < doc.W; x += step)
                        g.FillEllipse(ink, x - diameter / 2, y - diameter / 2, diameter, diameter);
            }
            if (doc.Mask != null)
            {
                var pixels = Px.Get(bitmap);
                for (int i = 0; i < pixels.Length; i++) pixels[i] = Px.Lerp(0, pixels[i], doc.Mask[i]);
                Px.Set(bitmap, pixels);
            }
            doc.Layers.Insert(++doc.Cur, new Layer(bitmap, "Screentone"));
            doc.Commit("Add Screentone Layer");
        }

        internal void PickLayer(PointF p)
        {
            var doc = Doc;
            if (doc == null) return;
            FinishPendingOperation();
            int x = Math.Clamp((int)p.X, 0, doc.W - 1), y = Math.Clamp((int)p.Y, 0, doc.H - 1);
            for (int i = doc.Layers.Count - 1; i >= 0; i--)
            {
                var layer = doc.Layers[i];
                if (!layer.Visible || layer.Opacity <= 0 || layer.Settings.Adjustment != null || layer.Bmp.GetPixel(x, y).A == 0) continue;
                int basis = i;
                while (basis > 0 && doc.Layers[basis].Settings.Clipped) basis--;
                var baseLayer = doc.Layers[basis];
                if (!baseLayer.Visible || baseLayer.Settings.Clipped || baseLayer.Bmp.GetPixel(x, y).A == 0) continue;
                doc.Cur = i;
                RefreshUI();
                return;
            }
        }

        private void OpenReferenceImage()
        {
            using var picker = new OpenFileDialog { Filter = ImageCodecs.ImportFilter };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var bitmap = LoadBitmap(picker.FileName);
                referenceWindow?.Close();
                var form = new DarkForm
                {
                    Text = "Reference • " + Path.GetFileName(picker.FileName), Size = new Size(425, 455),
                    ShowInTaskbar = false, TopMost = true
                };
                var picture = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Image = bitmap };
                form.Controls.Add(picture);
                EditorTheme.Style(form);
                form.FormClosed += (s, e) => { bitmap.Dispose(); if (referenceWindow == form) referenceWindow = null; };
                referenceWindow = form;
                form.Show(this);
            }
            catch (Exception ex) { ShowInfo("Could not open reference image", ex.Message); }
        }
    }

    internal sealed class PickLayerTool : Tool
    {
        internal PickLayerTool(MainForm form) : base(form, "Pick Layer") { }
        public override void Down(MouseEventArgs e, PointF p) => F.PickLayer(p);
    }
}
