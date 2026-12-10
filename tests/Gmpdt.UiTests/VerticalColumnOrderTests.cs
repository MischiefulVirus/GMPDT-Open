// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class VerticalColumnOrderTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Real_text_tool_sets_column_side_and_OpenRaster_preserves_the_choice(bool rtl)
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        var temp = Directory.CreateTempSubdirectory("gmpdt-text-columns-");
        try
        {
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.None);
            ToggleButton FindToggle(string name) => window.GetLogicalDescendants().OfType<ToggleButton>()
                .Single(t => AutomationProperties.GetName(t) == name);
            var selector = FindToggle("Right-to-left vertical columns");
            Assert.False(selector.IsVisible);
            FindToggle("Vertical text").IsChecked = true;
            Assert.True(selector.IsVisible);
            Assert.False(selector.IsChecked);
            if (rtl) selector.IsChecked = true;

            // Leave the first column empty: all visible glyph pixels must then be on
            // the chosen side of the original anchor. A Latin glyph keeps this portable
            // on CI hosts without a Japanese font.
            const int anchor = 160;
            var point = view.TranslatePoint(new Point(view.PanX + view.Zoom * anchor,
                view.PanY + view.Zoom * 100), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Shift);
            window.KeyTextInput("I");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            var text = Assert.IsType<TextLayerData>(doc.Active.Settings.Text);
            Assert.True(text.Vertical);
            Assert.Equal(rtl, text.RightToLeftColumns);
            Assert.Equal("\nI", text.Content.Replace("\r", ""));
            var pixels = Px.Get(doc.Active.Bmp);
            int leftmost = doc.W, rightmost = -1;
            for (int i = 0; i < pixels.Length; i++) if ((pixels[i] >>> 24) != 0)
            {
                leftmost = Math.Min(leftmost, i % doc.W);
                rightmost = Math.Max(rightmost, i % doc.W);
            }
            Assert.True(rightmost >= leftmost, "No ink in the committed text layer.");
            Assert.True(rtl ? rightmost < anchor : leftmost > anchor,
                $"Column pixels span {leftmost}..{rightmost}; original anchor is {anchor} (RTL={rtl}).");

            string file = Path.Combine(temp.FullName, "columns.ora");
            DocumentIo.Save(doc, file);
            using var loaded = DocumentIo.Open(file);
            var layer = loaded.Layers.Single(l => l.Settings.Text != null);
            Assert.Equal(text, layer.Settings.Text);
            Assert.Equal(pixels, Px.Get(layer.Bmp));
            string json = JsonSerializer.Serialize(text);
            Assert.Equal(rtl, json.Contains(nameof(TextLayerData.RightToLeftColumns), StringComparison.Ordinal));
            if (!rtl) Assert.False(JsonSerializer.Deserialize<TextLayerData>(json)!.RightToLeftColumns);
        }
        finally
        {
            doc.MarkSaved();
            window.Close();
            temp.Delete(true);
        }
    }
}
