using System;

using System.Collections.Generic;

using System.Drawing;

using System.Globalization;

using System.Linq;

using System.IO;

using System.Windows.Forms;



namespace PaintClone

{

    internal sealed class ColorPanel : Panel

    {

        const int Columns = 12, PaletteTop = 151, PageSize = 48;
        int Cell => Math.Clamp((ClientSize.Width - 20) / Columns, 12, 21);

        static readonly Rectangle wheelBounds = new Rectangle(9, 7, 106, 106);

        static readonly Bitmap wheel = MakeWheel();

        readonly List<Swatch> palette = PaletteLibrary.DefaultPalette.Colors.ToList();

        readonly Label paletteInfo = new Label { AutoEllipsis = true, Cursor = Cursors.Hand };

        string paletteName = "Default";
        string activePaletteId = "default";
        ContextMenuStrip paletteChooser;

        int page, selection = -1;

        internal string PaletteName => paletteName;
        internal string PaletteId => activePaletteId;

        internal IReadOnlyList<Swatch> Swatches => palette;

        readonly MainForm editor;

        readonly DarkSlider alpha = new DarkSlider { AccessibleName = "Color opacity" };

        readonly TextBox hex = new TextBox { MaxLength = 7, AccessibleName = "RGB hex color" };

        readonly Button primary = new Button { AccessibleName = "Edit primary color", Tag = EditorTheme.ColorSwatch };

        readonly Button secondary = new Button { AccessibleName = "Edit secondary color", Tag = EditorTheme.ColorSwatch };

        readonly Label opacityLabel = new Label();

        bool dragging, syncing;



        public ColorPanel(MainForm editor)

        {

            this.editor = editor;

            DoubleBuffered = true;

            primary.SetBounds(127, 10, 39, 28);

            secondary.SetBounds(172, 10, 39, 28);

            primary.Click += (s, e) => Pick(true);

            secondary.Click += (s, e) => Pick(false);

            var swap = new Button { Image = EditorIcons.Get("Swap"), AccessibleName = "Swap primary and secondary colors" };

            swap.SetBounds(221, 10, 36, 28);

            swap.Click += (s, e) => { var color = editor.Primary; editor.Primary = editor.Secondary; editor.Secondary = color; };

            var label = new Label { Text = "Hex", Bounds = new Rectangle(127, 48, 38, 22), TextAlign = ContentAlignment.MiddleLeft };

            hex.SetBounds(172, 47, 85, 23);

            hex.KeyDown += (s, e) =>

            {

                if (e.KeyCode == Keys.Enter) { ApplyHex(); editor.Canvas.Focus(); e.SuppressKeyPress = true; }

                if (e.KeyCode == Keys.Escape) { Sync(); editor.Canvas.Focus(); e.SuppressKeyPress = true; }

            };

            hex.Leave += (s, e) => ApplyHex();

            opacityLabel.SetBounds(127, 77, 128, 15);

            alpha.SetBounds(124, 94, 135, 22);

            alpha.ValueChanged += () =>

            {

                if (!syncing) editor.Primary = Color.FromArgb((int)Math.Round(alpha.Value * 255), editor.Primary);

            };

            Controls.AddRange(new Control[] { primary, secondary, swap, label, hex, opacityLabel, alpha });

            var button = new Button { Text = "Palette", Image = EditorIcons.Get("Palette"), ImageAlign = ContentAlignment.MiddleLeft, TextAlign = ContentAlignment.MiddleRight, AccessibleName = "Palette actions", Bounds = new Rectangle(10, 120, 71, 24) };

            var prev = new Button { Image = EditorIcons.Get("Previous swatches"), AccessibleName = "Previous palette page", Bounds = new Rectangle(208, 120, 24, 24) };

            var next = new Button { Image = EditorIcons.Get("Next swatches"), AccessibleName = "Next palette page", Bounds = new Rectangle(234, 120, 24, 24) };

            paletteInfo.Bounds = new Rectangle(85, 123, 121, 22);

            paletteInfo.TextAlign = ContentAlignment.MiddleLeft;

            prev.Click += (s, e) => ChangePage(-1);

            next.Click += (s, e) => ChangePage(1);

            var menu = new ContextMenuStrip { Renderer = EditorTheme.Renderer };

            button.ContextMenuStrip = menu;

            button.Click += (s, e) => menu.Show(button, new Point(0, button.Height));

            paletteInfo.Click += (s, e) => ShowPaletteChooser(paletteInfo);

            menu.Items.Add("Choose palette...", EditorIcons.Get("Palette"), (s, e) => ShowPaletteChooser(button));

            menu.Items.Add("Import palette�", EditorIcons.ForCommand("Import palette�"), (s, e) => Import(false));

            menu.Items.Add("Append swatches�", EditorIcons.ForCommand("Append swatches�"), (s, e) => Import(true));

            menu.Items.Add("Export palette�", EditorIcons.ForCommand("Export palette�"), (s, e) => Export());

            menu.Items.Add("Use as startup palette", EditorIcons.ForCommand("Use as startup palette"), (s, e) => SaveStartupPalette());

            menu.Items.Add(new ToolStripSeparator());

            menu.Items.Add("Add primary color", EditorIcons.ForCommand("Add primary color"), (s, e) => AddPrimary(false));

            menu.Items.Add("Replace selected with primary", EditorIcons.ForCommand("Replace selected with primary"), (s, e) => AddPrimary(true));

            menu.Items.Add("Rename selected swatch�", EditorIcons.ForCommand("Rename selected swatch�"), (s, e) => RenameSwatch());

            menu.Items.Add("Remove selected swatch", EditorIcons.ForCommand("Remove selected swatch"), (s, e) =>

            {

                if (selection < 0) return;

                palette.RemoveAt(selection);
                activePaletteId = null;

                selection = -1;

                ChangePage(0);

            });

            menu.Items.Add("Restore default palette", EditorIcons.ForCommand("Restore default palette"), (s, e) =>

                SelectPreset(PaletteLibrary.DefaultPalette));

            Disposed += (_, _) => paletteChooser?.Dispose();

            Controls.AddRange(new Control[] { button, prev, next, paletteInfo });

            void ArrangeColorControls()
            {
                int edge = ClientSize.Width - 13;
                int chip = Math.Clamp((edge - 127 - 12) / 3, 22, 39);
                primary.Width = chip;
                secondary.SetBounds(primary.Right + 6, 10, chip, 28);
                swap.SetBounds(secondary.Right + 6, 10, chip, 28);
                hex.Left = Math.Min(172, edge - 55);
                hex.Width = Math.Max(55, edge - hex.Left);
                label.Width = Math.Max(20, hex.Left - label.Left - 4);
                alpha.Width = Math.Max(55, edge - alpha.Left);
                opacityLabel.Width = Math.Max(55, edge - opacityLabel.Left);
                next.Left = edge - next.Width;
                prev.Left = next.Left - prev.Width - 2;
                paletteInfo.Width = Math.Max(20, prev.Left - paletteInfo.Left - 2);
                Invalidate();
            }
            Resize += (_, _) => ArrangeColorControls();
            ArrangeColorControls();

            try

            {

                if (File.Exists(StartupPalette))

                {

                    var loaded = PaletteFiles.Load(StartupPalette);

                    var imported = PaletteLibrary.RememberImported(loaded.Name, loaded.Colors);
                    SetPalette(imported.Name, imported.Colors, false, imported.Id);

                }

            }

            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException)

            {

                System.Diagnostics.Trace.WriteLine(ex);

            }

            ChangePage(0);

            Sync();

        }



        private static string StartupPalette => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),

            "PaintClone", "startup-palette.json");



        private void SaveStartupPalette()

        {

            try

            {

                string path = StartupPalette;

                Directory.CreateDirectory(Path.GetDirectoryName(path));

                PaletteFiles.Save(path, paletteName, palette, true);

            }

            catch (Exception ex) { editor.ShowInfo("Could not save startup palette", ex.Message); }

        }



        internal void SetPalette(string name, Swatch[] colors, bool append, string paletteId = null)

        {

            if ((append ? palette.Count : 0) + colors.Length > PaletteFiles.MaxColors)

                throw new InvalidOperationException("The combined palette is too large.");

            if (!append)

            {

                palette.Clear();

                paletteName = name;

                activePaletteId = paletteId;

            }

            else activePaletteId = null;

            palette.AddRange(colors);

            selection = -1;

            page = 0;

            ChangePage(0);

        }



        private void SelectPreset(PalettePreset preset)
        {
            SetPalette(preset.Name, preset.Colors, false, preset.Id);
        }

        private void ShowPaletteChooser(Control anchor)
        {
            paletteChooser?.Dispose();
            paletteChooser = BuildPaletteChooser();
            paletteChooser.Show(anchor, new Point(0, anchor.Height));
        }

        private ContextMenuStrip BuildPaletteChooser()
        {
            var chooser = new ContextMenuStrip { Renderer = EditorTheme.Renderer };
            AddPresetItem(chooser.Items, PaletteLibrary.DefaultPalette);

            var builtIns = new ToolStripMenuItem("Professional palettes") { Enabled = PaletteLibrary.BuiltIns.Length > 0 };
            foreach (PalettePreset preset in PaletteLibrary.BuiltIns)
                AddPresetItem(builtIns.DropDownItems, preset);
            chooser.Items.Add(builtIns);

            var imported = PaletteLibrary.LoadImported();
            var importedItem = new ToolStripMenuItem("Imported palettes") { Enabled = imported.Count > 0 };
            if (imported.Count == 0)
                importedItem.DropDownItems.Add("No imported palettes yet").Enabled = false;
            else
                foreach (PalettePreset preset in imported)
                    AddPresetItem(importedItem.DropDownItems, preset);
            chooser.Items.Add(importedItem);

            chooser.Items.Add(new ToolStripSeparator());
            chooser.Items.Add("Import palette...", EditorIcons.ForCommand("Import palette…"), (s, e) => Import(false));
            return chooser;

            void AddPresetItem(ToolStripItemCollection items, PalettePreset preset)
            {
                var item = new ToolStripMenuItem(preset.Name)
                {
                    Checked = string.Equals(activePaletteId, preset.Id, StringComparison.Ordinal),
                    ToolTipText = string.IsNullOrWhiteSpace(preset.Source)
                        ? preset.Description
                        : $"{preset.Description}\n{preset.Credit}: {preset.Source}"
                };
                item.Click += (_, _) => SelectPreset(preset);
                items.Add(item);
            }
        }

        internal void UseSwatch(int index, bool secondaryColor)

        {

            if ((uint)index >= (uint)palette.Count) throw new ArgumentOutOfRangeException(nameof(index));

            selection = index;

            page = index / PageSize;

            SetColor(palette[index].Color, secondaryColor, preserveOpacity: false);

            ChangePage(0);

        }



        private void ChangePage(int delta)

        {

            int pages = Math.Max(1, (palette.Count + PageSize - 1) / PageSize);

            page = Math.Clamp(page + delta, 0, pages - 1);

            paletteInfo.Text = pages == 1 ? $"▾ {paletteName}" : $"▾ {page + 1}/{pages}  {paletteName}";

            paletteInfo.AccessibleName = $"{paletteName}, page {page + 1} of {pages}, {palette.Count} colors";

            Invalidate();

        }



        private void AddPrimary(bool replace)

        {

            activePaletteId = null;

            if (replace)

            {

                if (selection >= 0) palette[selection] = palette[selection] with { Color = editor.Primary };

            }

            else

            {

                if (palette.Count == PaletteFiles.MaxColors) return;

                palette.Add(new Swatch(editor.Primary));

                selection = palette.Count - 1;

                page = selection / PageSize;

            }

            ChangePage(0);

        }



        private void RenameSwatch()

        {

            if (selection < 0) return;

            var name = new TextBox { Text = palette[selection].Name, MaxLength = 200 };

            if (Dlg.Show(editor, "Rename swatch", ("Name", name)))

            {

                palette[selection] = palette[selection] with { Name = name.Text };

                activePaletteId = null;

            }

        }



        private void Import(bool append)

        {

            using var picker = new OpenFileDialog { Filter = PaletteFiles.ImportFilter };

            if (picker.ShowDialog(editor) != DialogResult.OK) return;

            try

            {

                var loaded = PaletteFiles.Load(picker.FileName);
                var imported = PaletteLibrary.RememberImported(loaded.Name, loaded.Colors);
                SetPalette(imported.Name, loaded.Colors, append, append ? null : imported.Id);

            }

            catch (Exception ex) { editor.ShowInfo("Could not import palette", ex.Message); }

        }



        private void Export()

        {

            using var picker = new SaveFileDialog { InitialDirectory = PlatformPaths.Pictures, Filter = PaletteFiles.ExportFilter, FileName = "Palette", AddExtension = true };

            if (picker.ShowDialog(editor) != DialogResult.OK) return;

            try { PaletteFiles.Save(picker.FileName, paletteName, palette, true); }

            catch (Exception ex) { editor.ShowInfo("Could not export palette", ex.Message); }

        }



        public void Sync()

        {

            syncing = true;

            primary.BackColor = Color.FromArgb(255, editor.Primary);

            secondary.BackColor = Color.FromArgb(255, editor.Secondary);

            opacityLabel.Text = $"Opacity  {editor.Primary.A}";

            alpha.Value = editor.Primary.A / 255d;

            hex.Text = $"#{editor.Primary.R:X2}{editor.Primary.G:X2}{editor.Primary.B:X2}";

            syncing = false;

            Invalidate();

        }



        void ApplyHex()

        {

            string value = hex.Text.Trim().TrimStart('#');

            if (value.Length == 6 && int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))

                editor.Primary = Color.FromArgb((editor.Primary.A << 24) | rgb);

            else

                Sync();

        }



        void Pick(bool isPrimary)

        {

            Color color = isPrimary ? editor.Primary : editor.Secondary;

            var red = Dlg.Num(color.R, 0, 255);

            var green = Dlg.Num(color.G, 0, 255);

            var blue = Dlg.Num(color.B, 0, 255);

            var opacity = Dlg.Num(color.A, 0, 255);

            if (!Dlg.Show(editor, isPrimary ? "Primary Color" : "Secondary Color",

                ("Red", red), ("Green", green), ("Blue", blue), ("Opacity", opacity))) return;

            var picked = Color.FromArgb((int)opacity.Value, (int)red.Value, (int)green.Value, (int)blue.Value);

            if (isPrimary) editor.Primary = picked;

            else editor.Secondary = picked;

        }



        static Bitmap MakeWheel()

        {

            var bitmap = new Bitmap(wheelBounds.Width, wheelBounds.Height);

            for (int y = 0; y < bitmap.Height; y++)

                for (int x = 0; x < bitmap.Width; x++)

                {

                    var color = WheelColor(wheelBounds.X + x + 0.5, wheelBounds.Y + y + 0.5, false);

                    bitmap.SetPixel(x, y, color);

                }

            return bitmap;

        }



        static Color WheelColor(double x, double y, bool clamp)

        {

            double radius = wheelBounds.Width / 2d;

            double dx = (x - wheelBounds.X - radius) / radius;

            double dy = (y - wheelBounds.Y - radius) / radius;

            double distance = Math.Sqrt(dx * dx + dy * dy);

            if (!clamp && distance > 1) return Color.Transparent;

            double hue = Math.Atan2(dy, dx) * 180 / Math.PI;

            return Color.FromArgb(Fx.FromHsl(hue, 1, 1 - Math.Min(1, distance) / 2));

        }




        protected override void OnPaint(PaintEventArgs e)

        {

            e.Graphics.DrawImageUnscaled(wheel, wheelBounds.Location);

            for (int i = 0; i < PageSize && page * PageSize + i < palette.Count; i++)

            {

                int index = page * PageSize + i;

                var bounds = new Rectangle(10 + i % Columns * Cell, PaletteTop + i / Columns * Cell, Cell - 2, Cell - 2);

                e.Graphics.FillRectangle(Brushes.White, bounds);

                e.Graphics.FillRectangle(Brushes.Gray, bounds.X, bounds.Y, bounds.Width / 2, bounds.Height / 2);

                e.Graphics.FillRectangle(Brushes.Gray, bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2,

                    bounds.Width - bounds.Width / 2, bounds.Height - bounds.Height / 2);

                using var brush = new SolidBrush(palette[index].Color);

                e.Graphics.FillRectangle(brush, bounds);

                if (index == selection)

                {

                    e.Graphics.DrawRectangle(Pens.Black, bounds);

                    bounds.Inflate(-1, -1);

                    e.Graphics.DrawRectangle(Pens.White, bounds);

                }

            }

        }



        protected override void OnMouseWheel(MouseEventArgs e)

        {

            if (e.Y >= PaletteTop) ChangePage(e.Delta < 0 ? 1 : -1);

            else base.OnMouseWheel(e);

        }



        protected override void OnMouseDown(MouseEventArgs e)

        {

            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;

            bool alternate = e.Button == MouseButtons.Right;

            if (wheelBounds.Contains(e.Location))

            {

                var color = WheelColor(e.X, e.Y, false);

                if (color.A == 0) return;

                SetColor(color, alternate);

                dragging = true;

                Capture = true;

            }

            else if (e.X >= 10 && e.Y >= PaletteTop)

            {

                int col = (e.X - 10) / Cell, row = (e.Y - PaletteTop) / Cell;

                int index = page * PageSize + row * Columns + col;

                if (col < Columns && row < PageSize / Columns && index < palette.Count)

                    UseSwatch(index, alternate);

            }

        }



        protected override void OnMouseMove(MouseEventArgs e)

        {

            if (dragging && Capture) SetColor(WheelColor(e.X, e.Y, true), e.Button == MouseButtons.Right);

        }



        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; Capture = false; }



        void SetColor(Color color, bool alternate, bool preserveOpacity = true)

        {

            if (alternate) editor.Secondary = preserveOpacity ? Color.FromArgb(editor.Secondary.A, color) : color;

            else editor.Primary = preserveOpacity ? Color.FromArgb(editor.Primary.A, color) : color;

        }

    }

}





