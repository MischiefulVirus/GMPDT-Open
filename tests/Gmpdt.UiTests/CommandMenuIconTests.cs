// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class CommandMenuIconTests
{
    [AvaloniaFact]
    public void StudioCommandsHaveDistinctArtworkAndTogglesKeepTheirCheckmarks()
    {
        var window = new MainWindow();
        try
        {
            window.InitializeStudioLayout();
            var studio = Menu(window, "_Studio");
            var commands = studio.Items.OfType<MenuItem>()
                .Where(item => item.ToggleType == MenuItemToggleType.None).ToArray();
            Assert.NotEmpty(commands);
            var icons = commands.Select(item => Assert.IsType<Image>(item.Icon)).ToArray();
            Assert.All(icons, icon => Assert.False(icon.IsHitTestVisible));
            Assert.Equal(icons.Length, icons.Select(icon => icon.Source).Distinct().Count());

            var toggles = studio.Items.OfType<MenuItem>()
                .Where(item => item.ToggleType == MenuItemToggleType.CheckBox).ToArray();
            Assert.Equal(2, toggles.Length);
            Assert.All(toggles, item => { Assert.Null(item.Icon); Assert.True(item.IsChecked); });

            var timelapse = Command(studio, "_Timelapse");
            Assert.Null(Command(timelapse, "Record _edits").Icon);
            Assert.IsType<Image>(Command(timelapse, "Export _Timelapse…").Icon);
            Assert.IsType<Image>(Command(Command(studio, "_Restore Default Layout"), "_Save Layout…").Icon);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void MainCommandIconsDoNotReplaceLabelsGesturesOrStatusText()
    {
        var window = new MainWindow();
        try
        {
            var open = Command(Menu(window, "_File"), "_Open…");
            Assert.IsType<Image>(open.Icon);
            Assert.NotNull(open.InputGesture);
            Assert.IsType<Image>(Command(Menu(window, "_Edit"), "_Paste").Icon);
            Assert.IsType<Image>(Command(Menu(window, "_Image"), "_Resize…").Icon);
            Assert.IsType<Image>(Command(Menu(window, "_Layers"), "_Add New Layer").Icon);
            var help = Menu(window, "_Help");
            Assert.IsType<Image>(Command(help, "Graphics Diagnostics…").Icon);
            Assert.Null(window.FindControl<MenuItem>("UpdateCheckStatusMenu")!.Icon);
            Assert.Null(window.FindControl<MenuItem>("CheckUpdatesAtStartupMenu")!.Icon);
        }
        finally { window.Close(); }
    }

    private static MenuItem Menu(MainWindow window, string header) =>
        Assert.Single(window.FindControl<Menu>("EditorMenu")!.Items.OfType<MenuItem>(), item => Equals(item.Header, header));

    private static MenuItem Command(MenuItem parent, string header) =>
        Assert.Single(parent.Items.OfType<MenuItem>(), item => Equals(item.Header, header));
}