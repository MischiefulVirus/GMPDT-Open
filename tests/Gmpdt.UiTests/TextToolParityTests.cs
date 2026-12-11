// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using SkiaSharp;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class TextToolParityTests
{
    [AvaloniaFact]
    public void FontPickerTemplateHandlesAnEmptyRecycledRowAndStillPreviewsFonts()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            Render(window);
            window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.None);
            var picker = Assert.Single(window.GetLogicalDescendants().OfType<ComboBox>(),
                combo => AutomationProperties.GetName(combo) == "Font family");

            picker.IsDropDownOpen = true;
            Render(window);
            Assert.True(picker.IsDropDownOpen);
            picker.IsDropDownOpen = false;

            // Reproduce the null data passed to this exact template by container recycling.
            var empty = Assert.IsType<Grid>(picker.ItemTemplate.Build(null));
            Assert.Equal(string.Empty, Assert.IsType<TextBlock>(empty.Children[0]).Text);
            Assert.Null(Assert.IsType<FontPickerPreview>(empty.Children[1]).Outline);
            var valid = Assert.IsType<Grid>(picker.ItemTemplate.Build("Arial"));
            Assert.Equal("Arial", Assert.IsType<TextBlock>(valid.Children[0]).Text);
            Assert.Equal("Arial", Assert.IsType<TextBlock>(picker.SelectionBoxItemTemplate.Build("Arial")).Text);
            Assert.True(Assert.IsType<FontPickerPreview>(valid.Children[1]).Outline.Bounds.Width > 0);

            // Each row renders the same sample string. Different outline widths therefore
            // prove it resolves actual faces rather than drawing all samples in the UI font.
            var samples = picker.Items.OfType<string>().Take(40)
                .Select(family => Assert.IsType<Grid>(picker.ItemTemplate.Build(family)))
                .Select(row => Assert.IsType<FontPickerPreview>(row.Children[1]).Outline.Bounds.Width);
            Assert.True(samples.Distinct().Take(2).Count() > 1);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void FontPickerLetterJumpDoesNotInvokeTheBrushShortcut(bool open)
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            Render(window);
            var view = window.FindControl<DocumentView>("View")!;
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.None);
            var picker = Assert.Single(window.GetLogicalDescendants().OfType<ComboBox>(),
                combo => AutomationProperties.GetName(combo) == "Font family");
            picker.ItemsSource = new[] { "Arial", "Brush Test Sans", "Monospace" };
            picker.SelectedIndex = 0;
            Assert.True(picker.Focus());
            picker.IsDropDownOpen = open;
            Render(window);

            // Backends deliver a key-down followed by the typed character.
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            window.KeyTextInput("b");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Brush Test Sans", picker.SelectedItem);
            Assert.Equal("Text", window.FindControl<TextBlock>("CurrentTool")!.Text);

            picker.IsDropDownOpen = false;
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            Assert.Equal("Paintbrush", window.FindControl<TextBlock>("CurrentTool")!.Text);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void EditableText_PreviewsWithoutMutation_ReopensAndCommitsOnce()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        const int x = 160, y = 100;
        try
        {
            Render(window);
            window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.None);
            Assert.Equal("Text", window.FindControl<TextBlock>("CurrentTool")!.Text);
            Assert.True(window.FindControl<ContentControl>("TextOptionsHost")!.IsVisible);
            int history = document.HI;

            ClickImage(window, view, x, y, MouseButton.Left);
            window.KeyTextInput("Hello");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Shift);
            window.KeyTextInput("world");
            Dispatcher.UIThread.RunJobs();
            Assert.Single(document.Layers);
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
            Assert.True(window.FindControl<Button>("FinishEditAction")!.IsEnabled);

            using (var screenshot = Capture(window))
            {
                if (System.Environment.GetEnvironmentVariable("GMPDT_PARITY_SCREENSHOT") is { Length: > 0 } path)
                {
                    using var file = System.IO.File.Create(path);
                    using var png = screenshot.Encode(SKEncodedImageFormat.Png, 100);
                    png.SaveTo(file);
                }
                var origin = ImagePoint(window, view, x, y);
                int ink = 0;
                for (int py = (int)origin.Y + 4; py < origin.Y + 26; py++)
                    for (int px = (int)origin.X + 5; px < origin.X + 55; px++)
                    {
                        var color = screenshot.GetPixel(px, py);
                        if (color.Red < 128 && color.Green < 128 && color.Blue < 128) ink++;
                    }
                Assert.True(ink > 10); // Inspect canvas pixels, not a textbox or guide border.
            }
            Assert.Equal(SD.Color.White.ToArgb(), document.Active.Bmp.GetPixel(x + 9, y + 12).ToArgb());

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(2, document.Layers.Count);
            Assert.Equal(history + 1, document.HI);
            Assert.Equal("Text", document.Hist[document.HI].Name);
            Assert.Equal("Hello", document.Active.Name);
            var original = Assert.IsType<TextLayerData>(document.Active.Settings.Text);
            Assert.Equal("Hello\nworld", original.Content.Replace("\r", ""));
            Assert.Equal("Arial", original.Family);
            Assert.Equal(24, original.Size);
            Assert.Contains(Px.Get(document.Active.Bmp), argb => (argb >>> 24) != 0);

            Reopen(window);
            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            window.KeyTextInput("Cancelled replacement");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(original, document.Active.Settings.Text);
            Assert.Equal(history + 1, document.HI);

            Reopen(window);
            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            window.KeyTextInput("Edited");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(2, document.Layers.Count);
            Assert.Equal("Edited", document.Active.Settings.Text.Content);
            Assert.Equal(history + 2, document.HI);
            document.Undo();
            Assert.Equal(original, document.Active.Settings.Text);
            document.Undo();
            Assert.Single(document.Layers);
            Assert.False(document.Dirty);
        }
        finally
        {
            document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void RasterText_UsesRightButtonColorAndSelection_AndEscCancelsAFirstDraft()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        try
        {
            using (var graphics = SD.Graphics.FromImage(document.Active.Bmp)) graphics.Clear(SD.Color.Transparent);
            document.Mask = new byte[document.W * document.H];
            for (int y = 0; y < document.H; y++)
                for (int x = 0; x < 129; x++)
                    document.Mask[y * document.W + x] = 255;
            document.Commit("Fixture");
            document.MarkSaved();

            Render(window);
            window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.None);
            var editable = window.GetLogicalDescendants().OfType<ToggleButton>()
                .Single(control => AutomationProperties.GetName(control) == "Editable text");
            editable.IsChecked = false;
            int history = document.HI;

            ClickImage(window, view, 100, 100, MouseButton.Right);
            window.KeyTextInput("HELLO");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(document.Dirty);
            Assert.Equal(history, document.HI);
            Assert.False(window.FindControl<Button>("FinishEditAction")!.IsEnabled);
            Assert.All(Px.Get(document.Active.Bmp), argb => Assert.Equal(0, argb >>> 24));

            ClickImage(window, view, 100, 100, MouseButton.Right);
            window.KeyTextInput("HELLO");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Single(document.Layers);
            Assert.Null(document.Active.Settings.Text);
            Assert.Equal(history + 1, document.HI);
            var pixels = Px.Get(document.Active.Bmp);
            Assert.Contains(pixels, argb => (argb >>> 24) > 200 && (argb & 0xffffff) == 0xffffff);
            for (int y = 90; y < 165; y++)
                for (int x = 129; x < 240; x++)
                    Assert.Equal(0, pixels[y * document.W + x] >>> 24);
            document.Undo();
            Assert.False(document.Dirty);
        }
        finally
        {
            document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TextGuideCanBeMovedAndTypographyIsPersistedOnTheEditableLayer()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var document = view.Document;
        try
        {
            Render(window);
            window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.None);
            SetToggle("Vertical text", true);
            SetToggle("Underline", true);
            SetToggle("Text antialiasing", false);
            ClickImage(window, view, 140, 90, MouseButton.Left);
            window.KeyTextInput("AB");
            Dispatcher.UIThread.RunJobs();

            var from = ImagePoint(window, view, 146, 97);
            var to = ImagePoint(window, view, 196, 137);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

            var data = Assert.IsType<TextLayerData>(document.Active.Settings.Text);
            Assert.InRange(data.X, 189f, 191f);
            Assert.InRange(data.Y, 129f, 131f);
            Assert.True(data.Vertical);
            Assert.False(data.Antialias);
            Assert.NotEqual(0, data.Style & (int)SD.FontStyle.Underline);
            var alpha = Px.Get(document.Active.Bmp).Select(argb => argb >>> 24).Distinct().ToArray();
            Assert.Contains(255, alpha);
            Assert.Equal(2, alpha.Length);
        }
        finally
        {
            document.MarkSaved();
            window.Close();
        }

        void SetToggle(string name, bool value) =>
            window.GetLogicalDescendants().OfType<ToggleButton>()
                .Single(control => AutomationProperties.GetName(control) == name).IsChecked = value;
    }

    private static void Reopen(Window window)
    {
        var menu = window.GetLogicalDescendants().OfType<MenuItem>().Single(item =>
            item.Header?.ToString()?.Replace("_", "").StartsWith("Edit Text Layer", StringComparison.Ordinal) == true);
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var _ = window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static Point ImagePoint(Window window, DocumentView view, int x, int y) =>
        view.TranslatePoint(new Point(view.PanX + x * view.Zoom, view.PanY + y * view.Zoom), window)!.Value;

    private static void ClickImage(Window window, DocumentView view, int x, int y, MouseButton button)
    {
        var point = ImagePoint(window, view, x, y);
        window.MouseDown(point, button);
        window.MouseUp(point, button);
        Dispatcher.UIThread.RunJobs();
    }

    private static SKBitmap Capture(Window window)
    {
        using var frame = window.CaptureRenderedFrame();
        using var stream = new MemoryStream();
        frame.Save(stream);
        stream.Position = 0;
        return SKBitmap.Decode(stream);
    }
}
