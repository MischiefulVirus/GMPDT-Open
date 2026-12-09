// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class BrushSizeLayoutTests
{
    [AvaloniaFact]
    public void BrushSizeFieldCentersItsEditableNumber()
    {
        var main = new MainWindow();
        main.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            using var frame = main.CaptureRenderedFrame();
            var number = main.FindControl<NumericUpDown>("BrushSize")!;
            var editor = number.GetVisualDescendants().OfType<TextBox>().Single(part => part.Name == "PART_TextBox");
            var content = editor.GetVisualDescendants().OfType<TextPresenter>().Single();
            Assert.True(number.IsVisible);
            Assert.Equal(TextAlignment.Center, content.TextAlignment);
            Assert.Equal(4m.ToString("0.00", CultureInfo.CurrentCulture), content.Text);
            var layout = content.TextLayout;
            var line = Assert.Single(layout.TextLines);
            var center = content.TranslatePoint(new Point(line.Start + line.Width / 2, layout.Height / 2), number)!.Value;
            Assert.InRange(center.X, number.Bounds.Width / 2 - 2, number.Bounds.Width / 2 + 2);
            Assert.InRange(center.Y, number.Bounds.Height / 2 - 2, number.Bounds.Height / 2 + 2);
        }
        finally { main.Close(); }
    }
}
