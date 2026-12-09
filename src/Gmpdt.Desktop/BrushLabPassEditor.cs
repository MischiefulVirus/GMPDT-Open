// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone;

internal sealed class BrushLabPassEditor
{
    private readonly Row[] rows;
    internal Control Content { get; }
    internal event Action Changed;

    private sealed class TipPicker
    {
        private BrushMaterial material;
        internal Control Content { get; }
        internal event Action Changed;

        internal TipPicker(Window owner, string name, BrushMaterial initial)
        {
            material = initial;
            var description = new TextBlock();
            var tint = new CheckBox { Content = "Tint image with selected swatch", IsChecked = material?.Tint == true };
            var import = new Button { Content = "Load Tip…" };
            var clear = new Button { Content = "Use Round Tip" };
            AutomationProperties.SetName(import, $"{name} load tip");
            AutomationProperties.SetName(clear, $"{name} use round tip");
            AutomationProperties.SetName(tint, $"{name} tint image with selected swatch");
            tint.IsCheckedChanged += (_, _) => Changed?.Invoke();
            clear.Click += (_, _) => Set(null);
            import.Click += async (_, _) =>
            {
                try
                {
                    var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = $"Choose {name.ToLowerInvariant()} tip", AllowMultiple = false,
                        FileTypeFilter = new[] { new FilePickerFileType("PNG, BMP, GIF, or path-only SVG")
                            { Patterns = new[] { "*.png", "*.bmp", "*.gif", "*.svg" } } },
                    });
                    if (files.Count == 0) return;
                    using var file = files[0];
                    if (!owner.IsVisible) return;
                    string path = file.TryGetLocalPath() ?? throw new InvalidDataException("Choose a file on this computer.");
                    if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase))
                        Set(SvgBrushTipImport.Load(path));
                    else
                    {
                        if (!CustomBrushImport.TryReadImageSize(path, out var error)) throw new InvalidDataException(error);
                        Set(BrushMaterial.FromImage(path));
                    }
                }
                catch (Exception ex) when (CustomBrushLibrary.IsBrushFileError(ex))
                {
                    if (owner.IsVisible) await Dialogs.Info(owner, "Could not load overlay tip", ex.Message);
                }
            };
            Content = new StackPanel
            {
                Spacing = 5, Children =
                {
                    description, new WrapPanel { ItemSpacing = 5, LineSpacing = 5, Children = { import, clear } }, tint,
                },
            };
            Refresh();

            void Set(BrushMaterial value)
            {
                material = value;
                tint.IsChecked = material?.Tint == true;
                Refresh();
                Changed?.Invoke();
            }

            void Refresh()
            {
                description.Text = material == null ? "Round tip" :
                    material.VectorTip != null ? "SVG path tip" : $"Image tip ({material.Width} × {material.Height})";
                tint.IsEnabled = clear.IsEnabled = material != null;
            }

            Tint = tint;
        }

        private CheckBox Tint { get; }
        internal BrushMaterial Read() => material == null ? null : material with { Tint = Tint.IsChecked == true };
    }

    private sealed record Row(CheckBox Enabled, NumericUpDown Width, NumericUpDown X, NumericUpDown Y,
        NumericUpDown Opacity, CheckBox Secondary, CheckBox Clip, ComboBox Blend, ComboBox Mask, NumericUpDown Spacing,
        NumericUpDown Rotation, CheckBox Follow, TipPicker Tip, CheckBox PrivateTexture, BrushLabTextureEditor Texture);

    internal BrushLabPassEditor(Window owner, BrushPass[] initial)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 8, 0), Spacing = 8 };
        stack.Children.Add(new TextBlock
        {
            Text = "Overlays paint above the base stroke. Spacing 0 follows the base spacing. Non-overlapping stipple keeps overlays on the base dabs.",
            TextWrapping = TextWrapping.Wrap,
        });
        rows = new Row[2];
        for (int i = 0; i < rows.Length; i++)
        {
            string name = $"Overlay {i + 1}";
            bool active = initial != null && i < initial.Length;
            BrushPass p = active ? initial[i] : new BrushPass();
            var enabled = new CheckBox { Content = name, IsChecked = active };
            var width = Number("Width ×", p.Width, .1m, 2m, .05m);
            var x = Number("Horizontal offset ×", p.OffsetX, -2, 2, .05m);
            var y = Number("Vertical offset ×", p.OffsetY, -2, 2, .05m);
            var opacity = Number("Opacity %", p.Opacity * 100, 0, 100, 1);
            var spacing = Number("Dab spacing %", p.SpacingPercent, 0, 400, 1);
            var rotation = Number("Tip rotation °", p.Rotation, -360, 360, 1);
            var follow = new CheckBox { Content = "Rotate tip along stroke", IsChecked = p.FollowStroke };
            var secondary = new CheckBox { Content = "Use secondary color", IsChecked = p.Secondary };
            var clip = new CheckBox { Content = "Clip to base stroke", IsChecked = p.ClipToBase };
            var ownTexture = new CheckBox { Content = "Override base paper texture", IsChecked = p.UseOwnTexture };
            AutomationProperties.SetName(follow, $"{name} rotate tip along stroke");
            AutomationProperties.SetName(ownTexture, $"{name} override base paper texture");
            var blend = new ComboBox { ItemsSource = Enum.GetNames<BrushPassBlend>(), SelectedIndex = (int)p.Blend };
            AutomationProperties.SetName(blend, $"{name} blend mode");
            var mask = new ComboBox { Items = { "Paint", "Keep overlap", "Cut overlap" }, SelectedIndex = (int)p.Mask };
            AutomationProperties.SetName(mask, $"{name} mask");
            ToolTip.SetTip(mask, "Use this pass's alpha as a stencil for earlier passes. Does not erase previous strokes.");
            UpdateMaskControls();
            var fields = new WrapPanel { ItemSpacing = 9, LineSpacing = 6 };
            fields.Children.Add(Field("Width ×", width));
            fields.Children.Add(Field("Horizontal offset ×", x));
            fields.Children.Add(Field("Vertical offset ×", y));
            fields.Children.Add(Field("Opacity %", opacity));
            fields.Children.Add(Field("Blend", blend));
            fields.Children.Add(Field("Compositing", mask));
            fields.Children.Add(Field("Dab spacing %", spacing));
            fields.Children.Add(Field("Tip rotation °", rotation));
            fields.Children.Add(secondary);
            fields.Children.Add(clip);
            fields.Children.Add(follow);
            var tip = new TipPicker(owner, name, p.Tip);
            var texture = new BrushLabTextureEditor(owner, p.Texture);
            var textureExpander = new Expander
            {
                Header = $"{name} paper texture", Content = texture.Content, IsEnabled = p.UseOwnTexture,
            };
            var panel = new StackPanel
            {
                Spacing = 6, IsVisible = active,
                Children = { fields, tip.Content, ownTexture, textureExpander },
            };
            stack.Children.Add(enabled);
            stack.Children.Add(panel);
            rows[i] = new Row(enabled, width, x, y, opacity, secondary, clip, blend, mask,
                spacing, rotation, follow, tip, ownTexture, texture);

            enabled.IsCheckedChanged += (_, _) => { panel.IsVisible = enabled.IsChecked == true; Changed?.Invoke(); };
            secondary.IsCheckedChanged += (_, _) => Changed?.Invoke();
            clip.IsCheckedChanged += (_, _) => Changed?.Invoke();
            follow.IsCheckedChanged += (_, _) => Changed?.Invoke();
            ownTexture.IsCheckedChanged += (_, _) => { textureExpander.IsEnabled = ownTexture.IsChecked == true; Changed?.Invoke(); };
            blend.SelectionChanged += (_, _) => Changed?.Invoke();
            mask.SelectionChanged += (_, _) => { UpdateMaskControls(); Changed?.Invoke(); };

            void UpdateMaskControls() => blend.IsEnabled = clip.IsEnabled = secondary.IsEnabled = mask.SelectedIndex <= 0;
            tip.Changed += () => Changed?.Invoke();
            texture.Changed += () => Changed?.Invoke();

            NumericUpDown Number(string label, float value, decimal min, decimal max, decimal step)
            {
                var control = new NumericUpDown
                {
                    Minimum = min, Maximum = max, Value = (decimal)value, Increment = step,
                    FormatString = "0.##", Width = 100, ClipValueToMinMax = true,
                };
                AutomationProperties.SetName(control, $"{name} {label}");
                control.ValueChanged += (_, _) => Changed?.Invoke();
                return control;
            }
        }
        Content = new Expander { Header = "Stacked brush passes", Content = stack };
    }

    internal BrushPass[] Read()
    {
        var enabled = new List<BrushPass>(2);
        foreach (var row in rows)
            if (row.Enabled.IsChecked == true)
                enabled.Add(new BrushPass((float)(row.Width.Value ?? .5m), (float)(row.X.Value ?? 0),
                    (float)(row.Y.Value ?? 0), (float)(row.Opacity.Value ?? 100) / 100,
                    row.Secondary.IsChecked == true,
                    (BrushPassBlend)Math.Clamp(row.Blend.SelectedIndex, 0, Enum.GetValues<BrushPassBlend>().Length - 1),
                    row.Clip.IsChecked == true)
                {
                    Tip = row.Tip.Read(), SpacingPercent = (float)(row.Spacing.Value ?? 0),
                    Rotation = (float)(row.Rotation.Value ?? 0), FollowStroke = row.Follow.IsChecked == true,
                    Mask = (BrushPassMask)Math.Clamp(row.Mask.SelectedIndex, 0, 2),
                    UseOwnTexture = row.PrivateTexture.IsChecked == true, Texture = row.Texture.Read(),
                });
        return enabled.Count > 0 ? enabled.ToArray() : null;
    }

    private static Control Field(string label, Control content) => new StackPanel
    {
        VerticalAlignment = VerticalAlignment.Center,
        Spacing = 2, Children = { new TextBlock { Text = label }, content },
    };
}
