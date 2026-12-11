// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public class StudioMotionParityTests : IDisposable
{
    private readonly string root;

    public StudioMotionParityTests()
    {
        root = Path.Combine(Path.GetTempPath(), "gmpdt-studio-motion-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private string TempFile(string name) => Path.Combine(root, name);

    private static SD.Bitmap Solid(int width, int height, SD.Color color)
    {
        var bitmap = Px.Make(width, height);
        var pixels = new int[width * height];
        Array.Fill(pixels, color.ToArgb());
        Px.Set(bitmap, pixels);
        return bitmap;
    }

    private static int Pixel(SD.Bitmap bitmap, int x = 2, int y = 2) => bitmap.GetPixel(x, y).ToArgb();

    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }

        public Session(bool initializeStudio = false)
        {
            Window = new MainWindow();
            if (initializeStudio) Window.InitializeStudioLayout();
            Window.Show();
            Pump();
        }

        public void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible)
            {
                int count = State(Window).GetProperty("tabs").GetArrayLength();
                for (int index = count - 1; index >= 0; index--)
                    Run(Window, "close_tab", new { index, discard = true });
            }
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static object Run(MainWindow window, string command, object args = null) =>
        window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { }));

    private static JsonElement State(MainWindow window) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { })));

    [AvaloniaFact]
    public void Animation_Timeline_Orders_Frames_And_Edits_Delays()
    {
        using var timeline = new AnimationTimeline();
        using var red = Solid(16, 16, SD.Color.Red);
        using var green = Solid(16, 16, SD.Color.Lime);
        using var blue = Solid(16, 16, SD.Color.Blue);

        Assert.Equal(0, timeline.Add(red, 100));
        Assert.Equal(1, timeline.Add(green, 200));
        Assert.Equal(2, timeline.Add(blue, 300));

        Assert.Equal(new[] { 100, 200, 300 }, new[] { timeline[0].Delay, timeline[1].Delay, timeline[2].Delay });
        Assert.Equal(
            new[] { SD.Color.Red.ToArgb(), SD.Color.Lime.ToArgb(), SD.Color.Blue.ToArgb() },
            new[] { Pixel(timeline[0].Image), Pixel(timeline[1].Image), Pixel(timeline[2].Image) });

        // Duplicate inserts a copy directly after the source with the same duration.
        Assert.Equal(1, timeline.Duplicate(0));
        Assert.Equal(4, timeline.Count);
        Assert.Equal(100, timeline[1].Delay);
        Assert.Equal(SD.Color.Red.ToArgb(), Pixel(timeline[1].Image));

        // Neighbour swaps preserve the frame payload and return the new selection.
        Assert.Equal(2, timeline.Move(3, -1));
        Assert.Equal(SD.Color.Blue.ToArgb(), Pixel(timeline[2].Image));
        Assert.Equal(SD.Color.Lime.ToArgb(), Pixel(timeline[3].Image));

        // Delay edits clamp to the original 20-60000 ms window.
        Assert.True(timeline.SetDelay(0, 450));
        Assert.Equal(450, timeline[0].Delay);
        Assert.True(timeline.SetDelay(0, 1));
        Assert.Equal(AnimationTimeline.MinimumDelay, timeline[0].Delay);

        timeline.Remove(1);
        Assert.Equal(3, timeline.Count);
        Assert.Equal(SD.Color.Blue.ToArgb(), Pixel(timeline[1].Image));

        // Frame/document boundaries from the original timeline.
        using var narrow = Solid(8, 8, SD.Color.White);
        Assert.Throws<InvalidOperationException>(() => timeline.Add(narrow, 100));
        using var wide = Solid(AnimationTimeline.MaxSide + 1, 1, SD.Color.White);
        Assert.Throws<InvalidOperationException>(() => timeline.Add(wide, 100));
    }

    [AvaloniaFact]
    public void Animation_Timeline_Gif_RoundTrips_Frame_Order_And_Timing()
    {
        using var source = new AnimationTimeline();
        using var red = Solid(16, 16, SD.Color.Red);
        using var green = Solid(16, 16, SD.Color.Lime);
        using var blue = Solid(16, 16, SD.Color.Blue);
        source.Add(red, 80);
        source.Add(green, 160);
        source.Add(blue, 500);

        string path = TempFile("timeline.gif");
        AnimationTimeline.ExportGif(path, source);
        Assert.True(File.Exists(path));

        using var imported = new AnimationTimeline();
        Assert.Equal(3, AnimationTimeline.ImportGif(path, imported));

        Assert.Equal(
            new[] { SD.Color.Red.ToArgb(), SD.Color.Lime.ToArgb(), SD.Color.Blue.ToArgb() },
            new[] { Pixel(imported[0].Image), Pixel(imported[1].Image), Pixel(imported[2].Image) });
        Assert.Equal(new[] { 80, 160, 500 }, new[] { imported[0].Delay, imported[1].Delay, imported[2].Delay });
    }

    [AvaloniaFact]
    public void Animation_Timeline_Cancelled_Export_Leaves_Existing_File_Untouched()
    {
        using var timeline = new AnimationTimeline();
        using var frame = Solid(8, 8, SD.Color.Red);
        timeline.Add(frame, 100);

        string path = TempFile("cancelled.gif");
        File.WriteAllText(path, "keep-me");

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            AnimationTimeline.ExportGif(path, timeline, cancellation.Token));
        Assert.Equal("keep-me", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public void Animation_Timeline_Capture_Follows_Document_And_Undo()
    {
        using var session = new Session();
        var window = session.Window;

        Run(window, "new_image", new { width = 40, height = 40, name = "Animation" });
        Run(window, "paint_stroke", new
        {
            points = new[] { new { x = 6, y = 20 }, new { x = 34, y = 20 } },
            size = 12,
            color = "#FF0000",
        });

        Assert.Equal(0, window.CaptureAnimationFrame(120));
        Assert.Equal(120, window.AnimationFrames[0].Delay);

        Run(window, "paint_stroke", new
        {
            points = new[] { new { x = 20, y = 6 }, new { x = 20, y = 34 } },
            size = 12,
            color = "#00FF00",
        });
        Assert.Equal(1, window.CaptureAnimationFrame());

        Assert.False(Px.Get(window.AnimationFrames[1].Image)
            .SequenceEqual(Px.Get(window.AnimationFrames[0].Image)),
            "the second frame should reflect the second stroke");

        Run(window, "history", new { action = "undo" });
        Assert.Equal(2, window.CaptureAnimationFrame());

        // After undo the canvas is back to the state captured by frame 0.
        Assert.True(Px.Get(window.AnimationFrames[2].Image)
            .SequenceEqual(Px.Get(window.AnimationFrames[0].Image)),
            "the frame captured after undo should match the pre-stroke frame");

        session.Pump();
    }

    [AvaloniaFact]
    public void Timelapse_Recording_Flag_Seeds_Initial_Frame_And_Tracks_Edits()
    {
        using var session = new Session();
        var window = session.Window;

        Run(window, "new_image", new { width = 32, height = 32, name = "Timelapse" });

        Assert.True(window.TimelapseRecording);
        Assert.Equal(1, window.TimelapseFrameCount); // "New Image" seeded the initial frame.

        window.ToggleTimelapseRecording();
        Assert.False(window.TimelapseRecording);

        Run(window, "paint_stroke", new
        {
            points = new[] { new { x = 6, y = 16 }, new { x = 26, y = 16 } },
            size = 8,
            color = "#3366FF",
        });
        Assert.Equal(1, window.TimelapseFrameCount); // paused recording does not capture.

        window.ToggleTimelapseRecording();
        Assert.True(window.TimelapseRecording);
        Assert.Equal(2, window.TimelapseFrameCount); // re-enabling seeds the current canvas.

        Run(window, "paint_stroke", new
        {
            points = new[] { new { x = 16, y = 6 }, new { x = 16, y = 26 } },
            size = 8,
            color = "#FF9933",
        });
        Assert.Equal(3, window.TimelapseFrameCount);

        session.Pump();
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task Timelapse_Export_Matches_Frames_Fps_And_Summary_Card()
    {
        using var session = new Session();
        var window = session.Window;

        Run(window, "new_image", new { width = 32, height = 32, name = "Motion" });
        Run(window, "paint_stroke", new
        {
            points = new[] { new { x = 6, y = 16 }, new { x = 26, y = 16 } },
            size = 8,
            color = "#3366FF",
        });
        Run(window, "paint_stroke", new
        {
            points = new[] { new { x = 16, y = 6 }, new { x = 16, y = 26 } },
            size = 8,
            color = "#FF9933",
        });

        int recorded = window.TimelapseFrameCount;
        Assert.True(recorded >= 3, "expected the seeded frame plus the recorded edits");

        string path = TempFile("timelapse.gif");
        Assert.True(await window.ExportTimelapseAsync(10, includeProjectSummary: true, path));
        Assert.True(File.Exists(path));

        using var imported = new AnimationTimeline();
        Assert.Equal(recorded + 1, AnimationTimeline.ImportGif(path, imported));

        // 10 fps => 100 ms per frame, the final recorded frame holds for one second,
        // and the summary card is appended for four seconds.
        Assert.Equal(100, imported[0].Delay);
        Assert.Equal(1000, imported[recorded - 1].Delay);
        Assert.Equal(4000, imported[recorded].Delay);

        string plain = TempFile("timelapse-no-card.gif");
        Assert.True(await window.ExportTimelapseAsync(10, includeProjectSummary: false, plain));
        using var withoutCard = new AnimationTimeline();
        Assert.Equal(recorded, AnimationTimeline.ImportGif(plain, withoutCard));

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        string cancelled = TempFile("timelapse-cancelled.gif");
        Assert.False(await window.ExportTimelapseAsync(10, includeProjectSummary: true, cancelled, cancellation.Token));
        Assert.False(File.Exists(cancelled));

        session.Pump();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async System.Threading.Tasks.Task Timelapse_Destination_Uses_Only_The_Original_Tab(bool closeOriginal)
    {
        using var session = new Session();
        var window = session.Window;

        void Record(string name, int width, string color)
        {
            Run(window, "new_image", new { width, height = 32, name });
            Run(window, "paint_stroke", new
            {
                points = new[] { new { x = 6, y = 16 }, new { x = 26, y = 16 } },
                size = 8,
                color,
            });
            Assert.True(window.CanExportTimelapse);
        }

        Record("Original", 32, "#FF0000");
        var original = window.FindControl<DocumentView>("View")!.Document;
        int index = State(window).GetProperty("tabs").GetArrayLength() - 1;
        Record("Other", 48, "#0000FF");
        Assert.NotSame(original, window.FindControl<DocumentView>("View")!.Document);

        string path = TempFile("original.gif");
        if (closeOriginal)
        {
            Run(window, "close_tab", new { index, discard = true });
            File.WriteAllText(path, "existing GIF");
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                window.ExportPickedTimelapseAsync(original, 10, false, path));
            Assert.Equal("existing GIF", File.ReadAllText(path));
            return;
        }

        Assert.True(await window.ExportPickedTimelapseAsync(original, 10, false, path));
        using var frames = new AnimationTimeline();
        Assert.Equal(2, AnimationTimeline.ImportGif(path, frames));
        Assert.Equal(32, frames[1].Image.Width);
        Assert.Equal(SD.Color.Red.ToArgb(), Pixel(frames[1].Image, 16, 16));
    }

    [AvaloniaFact]
    public void Studio_Motion_Menu_Opens_A_Single_Modeless_Timeline()
    {
        using var session = new Session(initializeStudio: true);
        var window = session.Window;

        Assert.True(window.InstallStudioMotionMenuItems());

        var menu = window.GetLogicalDescendants().OfType<Menu>().First();
        var studio = menu.Items.OfType<MenuItem>()
            .Single(item => AutomationProperties.GetName(item) == "Studio");
        var names = studio.Items.OfType<MenuItem>().Select(AutomationProperties.GetName).ToArray();
        Assert.Contains("Animation Timeline", names);
        Assert.Contains("Timelapse", names);

        var animation = studio.Items.OfType<MenuItem>()
            .Single(item => AutomationProperties.GetName(item) == "Animation Timeline");
        animation.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        session.Pump();
        Assert.True(window.AnimationTimelineVisible);
        int owned = window.OwnedWindows.Count;
        Assert.True(owned >= 1);

        // Re-invoking reuses the existing window instead of spawning a second one.
        animation.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        session.Pump();
        Assert.Equal(owned, window.OwnedWindows.Count);

        window.CloseAnimationTimeline();
        session.Pump();
        Assert.False(window.AnimationTimelineVisible);
    }
}
