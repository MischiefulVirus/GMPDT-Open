// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone;

public sealed partial class MainWindow
{
    private CustomPixelFilterPreset lastAcceptedPixelFilter = CustomPixelFilterPreset.Example;

    private static readonly FilePickerFileType CustomPixelFilterFileType =
        new("GMPDT pixel-filter preset") { Patterns = new[] { "*.gmppixel" } };

    private void InitializeCustomPixelFilterMenu()
    {
        if (this.FindControl<MenuItem>("EffectsMenu") is not { } menu) return;
        var item = new MenuItem
        {
            Name = "CustomPixelFilterMenu", Header = "Custom Pixel Filter…",
            Icon = OriginalMenuIcon(EditorIcons.ForEffect("Custom Pixel Filter")),
        };
        AutomationProperties.SetName(item, "Custom Pixel Filter");
        item.Click += async (_, _) => await EditCustomPixelFilterAsync();
        menu.Items.Add(item);
    }

    internal async Task EditCustomPixelFilterAsync()
    {
        var tab = activeTab;
        if (tab == null || !await PrepareEffectCommandAsync(tab, regularRasterOnly: true)) return;

        var initial = lastAcceptedPixelFilter;
        var window = new Window
        {
            Title = "Custom Pixel Filter",
            Width = 590,
            Height = 625,
            MinWidth = 420,
            MinHeight = 420,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var source = new TextBox
        {
            Text = initial.Source,
            AcceptsReturn = true,
            MaxLength = CustomPixelFilter.MaxCharacters,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("monospace"),
            MinHeight = 160,
            MaxHeight = 238,
        };
        AutomationProperties.SetName(source, "Pixel filter formulas");
        ToolTip.SetTip(source, "Use # for comments. Channel assignments read the same original pixel.");
        var status = Help("Rendering preview…");
        AutomationProperties.SetName(status, "Pixel filter preview status");
        var p = new Slider { Minimum = 0, Maximum = 1, Value = initial.P };
        var q = new Slider { Minimum = 0, Maximum = 1, Value = initial.Q };
        var t = new Slider { Minimum = 0, Maximum = 1, Value = initial.T };
        var apply = new Button { Content = "Apply", IsDefault = true, IsEnabled = false, MinWidth = 84 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 84 };
        var example = new Button { Content = "Insert example" };
        var open = new Button { Content = "Open preset…" };
        var save = new Button { Content = "Save preset…" };
        var dialog = new EffectParameterDialog(window, apply, status, () => new[] { p.Value, q.Value, t.Value });

        var instructions = Help("Write one assignment per line: r, g, b or a. Omitted channels are unchanged. " +
            "Read r, g, b, a, luma, x and y (0–1), and use p, q or t for adjustable controls.");
        var functions = Help("Use + − * / %, pi, sin, cos, abs, floor, fract, clamp(x), min, max, pow, mix, " +
            "or sampleR/G/B/A(dx,dy) for a nearby source pixel (±16 px).");
        var panel = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                instructions, source, functions, SliderRow("p", p), SliderRow("q", q), SliderRow("t", t),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { example, open, save } },
                status,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancel, apply },
                },
            },
        };
        window.Content = new ScrollViewer { Content = panel };

        CustomPixelFilterPreset ReadPreset() => new(1, source.Text ?? "", p.Value, q.Value, t.Value);
        void SetPreset(CustomPixelFilterPreset preset)
        {
            source.Text = preset.Source;
            p.Value = preset.P;
            q.Value = preset.Q;
            t.Value = preset.T;
        }

        source.TextChanged += (_, _) => dialog.NotifyChanged();
        foreach (var slider in new[] { p, q, t }) slider.ValueChanged += (_, _) => dialog.NotifyChanged();
        example.Click += (_, _) => SetPreset(CustomPixelFilterPreset.Example);
        apply.Click += (_, _) => { if (apply.IsEnabled) dialog.Accept(); };
        cancel.Click += (_, _) => window.Close();

        open.Click += async (_, _) =>
        {
            try
            {
                var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Open pixel-filter preset",
                    AllowMultiple = false,
                    FileTypeFilter = new[] { CustomPixelFilterFileType },
                });
                if (files.Count != 1 || !window.IsVisible) return;
                using var input = await files[0].OpenReadAsync();
                var loaded = await Task.Run(() => CustomPixelFilterPreset.Load(input));
                if (window.IsVisible) SetPreset(loaded);
            }
            catch (Exception error) when (error is IOException or FormatException or UnauthorizedAccessException or NotSupportedException)
            {
                if (window.IsVisible) await Dialogs.Info(window, "Open preset failed", error.Message);
            }
        };

        save.Click += async (_, _) =>
        {
            try
            {
                // Validate and encode before choosing (and possibly replacing) a file.
                using var encoded = new MemoryStream();
                ReadPreset().Save(encoded);
                var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Save pixel-filter preset",
                    SuggestedFileName = "custom-filter.gmppixel",
                    DefaultExtension = "gmppixel",
                    FileTypeChoices = new[] { CustomPixelFilterFileType },
                    ShowOverwritePrompt = true,
                });
                if (file == null || !window.IsVisible) return;
                using var output = await file.OpenWriteAsync();
                if (output.CanSeek) output.SetLength(0);
                encoded.Position = 0;
                await encoded.CopyToAsync(output);
            }
            catch (Exception error) when (error is IOException or FormatException or UnauthorizedAccessException or NotSupportedException)
            {
                if (window.IsVisible) await Dialogs.Info(window, "Save preset failed", error.Message);
            }
        };

        await ShowEffectPreview(tab, null, dialog, () => ReadPreset().Compile().ToEffect());
        if (dialog.Accepted) lastAcceptedPixelFilter = ReadPreset();

        static TextBlock Help(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
        static Grid SliderRow(string variable, Slider slider)
        {
            var label = new TextBlock { Text = variable, VerticalAlignment = VerticalAlignment.Center };
            var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            void Update() => value.Text = slider.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            slider.ValueChanged += (_, _) => Update();
            Update();
            AutomationProperties.SetName(slider, $"Pixel filter {variable}");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("20,*,42"), ColumnSpacing = 8, Children = { label, slider, value } };
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(value, 2);
            return row;
        }
    }
}
