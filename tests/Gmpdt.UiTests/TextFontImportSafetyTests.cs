// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class TextFontImportSafetyTests
{
    [AvaloniaFact]
    public void AcceptingUnchangedTextWithMissingFontPreservesTheOriginalRaster()
    {
        const string missing = "GMPDT Fixture Missing Font 6435";
        var window = new MainWindow();
        window.Show();
        var document = window.FindControl<DocumentView>("View")!.Document;
        var original = AddTextMetadata(document, missing);
        var originalBitmap = document.Active.Bmp;
        originalBitmap.SetPixel(3, 5, SD.Color.Magenta);
        int history = document.HI;

        try
        {
            var picker = EditTextLayer(window);
            Assert.Equal(missing, picker.SelectedItem);
            var label = Assert.IsType<TextBlock>(picker.SelectionBoxItemTemplate.Build(missing));
            Assert.Equal(missing + " (not installed)", label.Text);
            Assert.NotNull(ToolTip.GetTip(label));

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Same(originalBitmap, document.Active.Bmp);
            Assert.Equal(SD.Color.Magenta.ToArgb(), document.Active.Bmp.GetPixel(3, 5).ToArgb());
            Assert.Equal(original, document.Active.Settings.Text);
            Assert.Equal(history, document.HI);
            Assert.False(window.FindControl<Button>("FinishEditAction")!.IsEnabled);

            EditTextLayer(window);
            window.KeyTextInput(" edited");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Imported text edited", document.Active.Settings.Text.Content);
            Assert.Equal(missing, document.Active.Settings.Text.Family);
            Assert.Equal(history + 1, document.HI);
        }
        finally
        {
            document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void OpeningAFontCaseVariantUsesOneCatalogRowAndKeepsTheDocumentsSpelling()
    {
        const string authoredFamily = "aRiAl";
        var window = new MainWindow();
        window.Show();
        var document = window.FindControl<DocumentView>("View")!.Document;
        var original = AddTextMetadata(document, authoredFamily);
        int history = document.HI;

        try
        {
            var picker = EditTextLayer(window);
            string listed = Assert.Single(picker.Items.OfType<string>(),
                name => name.Equals(authoredFamily, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(listed, picker.SelectedItem);
            var label = Assert.IsType<TextBlock>(picker.SelectionBoxItemTemplate.Build(listed));
            Assert.Equal(listed, label.Text);

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(original, document.Active.Settings.Text);
            Assert.Equal(authoredFamily, document.Active.Settings.Text.Family);
            Assert.Equal(history, document.HI);
        }
        finally
        {
            document.MarkSaved();
            window.Close();
        }
    }

    private static TextLayerData AddTextMetadata(Document document, string family)
    {
        var data = new TextLayerData("Imported text", 100, 55, family, 24, 0, 0,
            SD.Color.Black.ToArgb(), true, 0, SD.Color.White.ToArgb(), 0, 0, false);
        document.Active.Settings = document.Active.Settings with { Text = data };
        return data;
    }

    private static ComboBox EditTextLayer(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        var menu = window.GetLogicalDescendants().OfType<MenuItem>().Single(item =>
            item.Header?.ToString()?.Replace("_", "").StartsWith("Edit Text Layer", StringComparison.Ordinal) == true);
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        return Assert.Single(window.GetLogicalDescendants().OfType<ComboBox>(),
            item => AutomationProperties.GetName(item) == "Font family");
    }
}
