using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class BrushLibraryTests
{
    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }

        public Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
        }
    }

    private static ComboBox Collection(MainWindow window) =>
        window.FindControl<DockPanel>("BrushPane").Children.OfType<ComboBox>().Single();

    private static ListBox Presets(MainWindow window) =>
        window.FindControl<ListBox>("BrushPaneList");

    private static string[] Names(ListBox list) =>
        list.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName).ToArray();

    private static string[] DigitalNames() =>
        BrushPreset.Builtins.TakeWhile(preset => preset.Name != "Watercolor").Select(preset => preset.Name).ToArray();

    private static string[] OtherNames() =>
        BrushPreset.Builtins.SkipWhile(preset => preset.Name != "Watercolor").Select(preset => preset.Name).ToArray();

    [AvaloniaFact]
    public void Brush_Pane_Replaces_The_Caption_With_A_Collection_Switch_Listing_Builtins_In_Order()
    {
        using var s = new Session();
        var window = s.Window;
        var pane = window.FindControl<DockPanel>("BrushPane");
        var combo = Collection(window);

        Assert.Equal(Dock.Top, DockPanel.GetDock(combo));
        Assert.Same(combo, pane.Children.OfType<ComboBox>().Single());
        Assert.DoesNotContain(pane.Children.OfType<Border>(),
            border => border.Child is TextBlock text && text.Text == "Digital illustration");
        Assert.Equal(new[] { "Digital illustration", "Other brushes" },
            combo.Items.Cast<object>().Select(item => item?.ToString()).ToArray());
        Assert.DoesNotContain("Custom", combo.Items.Cast<object>().Select(item => item?.ToString()));
        Assert.Equal(0, combo.SelectedIndex);

        var list = Presets(window);
        Assert.Equal(DigitalNames(), Names(list));
        Assert.Equal("Watercolor", BrushPreset.Builtins[DigitalNames().Length].Name);
        Assert.All(list.Items.OfType<ListBoxItem>(), item =>
        {
            var row = Assert.IsType<DockPanel>(item.Content);
            Assert.Equal(48, row.Height);
            Assert.NotNull(Assert.Single(row.Children.OfType<Image>()).Source);
        });
    }

    [AvaloniaFact]
    public void Brush_Pane_Switches_Between_Digital_And_Other_Brushes_At_Watercolor()
    {
        using var s = new Session();
        var window = s.Window;
        var combo = Collection(window);
        var list = Presets(window);

        combo.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(OtherNames(), Names(list));
        Assert.Equal("Watercolor", Names(list).First());

        combo.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(DigitalNames(), Names(list));
        Assert.Equal("Round", Names(list).First());
        Assert.DoesNotContain("Watercolor", Names(list));
    }

    [Fact]
    public void Builtin_Previews_Render_Distinct_Round_Taper_Grain_And_Dab_Strokes()
    {
        int[] Preview(string name)
        {
            var preset = BrushPreset.Builtins.Single(candidate => candidate.Name == name);
            using var bitmap = BrushPresetRaster.RenderPreview(preset);
            return Px.Get(bitmap);
        }

        var round = Preview("Round");
        var taper = Preview("Fine Inker");
        var grain = Preview("Graphite");
        var dab = Preview("Screentone Dust");

        // The preview surface is white with an inked stroke for every preset.
        Assert.Contains(round, pixel => pixel != unchecked((int)0xFFFFFFFF));
        Assert.Contains(taper, pixel => pixel != unchecked((int)0xFFFFFFFF));
        Assert.Contains(grain, pixel => pixel != unchecked((int)0xFFFFFFFF));
        Assert.Contains(dab, pixel => pixel != unchecked((int)0xFFFFFFFF));

        // Each renderer feature produces visibly different output instead of the same round blob.
        Assert.False(round.SequenceEqual(taper), "taper should change the rendered stroke");
        Assert.False(round.SequenceEqual(grain), "grain should change the rendered stroke");
        Assert.False(round.SequenceEqual(dab), "a stamped dab tip should change the rendered stroke");
        Assert.False(taper.SequenceEqual(grain));
        Assert.False(grain.SequenceEqual(dab));
    }

    [AvaloniaFact]
    public void Switching_Collections_Preserves_The_Active_Preset_And_Brush_Size()
    {
        using var s = new Session();
        var window = s.Window;
        var combo = Collection(window);
        var list = Presets(window);
        var size = window.FindControl<NumericUpDown>("BrushSize");
        var details = window.FindControl<TextBlock>("BrushPaneDetails");

        var soft = list.Items.OfType<ListBoxItem>()
            .Single(item => AutomationProperties.GetName(item) == "Soft Airbrush");
        list.SelectedItem = soft;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(78m, size.Value);
        Assert.StartsWith("Soft Airbrush", details.Text);

        combo.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(78m, size.Value);
        Assert.StartsWith("Soft Airbrush", details.Text);

        combo.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(78m, size.Value);
        Assert.StartsWith("Soft Airbrush", details.Text);
        Assert.Equal("Soft Airbrush", AutomationProperties.GetName(Assert.IsType<ListBoxItem>(list.SelectedItem)));
    }
}
