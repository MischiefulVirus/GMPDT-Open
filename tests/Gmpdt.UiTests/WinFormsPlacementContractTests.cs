// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class WinFormsPlacementContractTests
{
    private const int Ink = unchecked((int)0xff86d224);

    private sealed class ImageSource : IImageClipboard
    {
        public Task<ClipboardImage> ReadImageAsync() =>
            Task.FromResult(new ClipboardImage(3, 2, new[] { Ink, Ink, Ink, Ink, Ink, Ink }));

        public Task WritePngAsync(byte[] png) => Task.CompletedTask;
    }

    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; } = new();
        public DocumentView View { get; }

        public Session()
        {
            Window.ClipboardOverride = new ImageSource();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            View = Window.FindControl<DocumentView>("View");
            View.Fit();
            View.PanX = 0;
            View.PanY = 0;
            View.Focus();
            Dispatcher.UIThread.RunJobs();
        }

        public void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, modifiers);
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows) dialog.Close();
            var state = JsonSerializer.SerializeToElement(Window.ExecuteAutomation("get_state",
                JsonSerializer.SerializeToElement(new { })));
            for (int i = state.GetProperty("tabs").GetArrayLength() - 1; i >= 0; i--)
                Window.ExecuteAutomation("close_tab", JsonSerializer.SerializeToElement(new { index = i, discard = true }));
            if (Window.IsVisible) Window.Close();
        }
    }

    [AvaloniaFact]
    public void Normal_Paste_Is_A_Pending_Active_Layer_Edit_Until_Enter_And_Undoes_Once()
    {
        using var s = new Session();
        var doc = s.View.Document;
        int before = doc.Active.Bmp.GetPixel(0, 0).ToArgb();
        int history = doc.HI;

        s.Key(PhysicalKey.V, RawInputModifiers.Control);
        Assert.True(s.Window.FindControl<Button>("FinishEditAction").IsEnabled);
        Assert.Single(doc.Layers);
        Assert.Equal(history, doc.HI);
        Assert.Equal(before, doc.Active.Bmp.GetPixel(0, 0).ToArgb());
        Assert.False(doc.Dirty);

        s.Key(PhysicalKey.ArrowRight);
        s.Key(PhysicalKey.ArrowDown, RawInputModifiers.Control);
        Assert.Equal(history, doc.HI);
        s.Key(PhysicalKey.Enter);
        Assert.Single(doc.Layers);
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(before, doc.Active.Bmp.GetPixel(0, 0).ToArgb());
        Assert.Equal(Ink, doc.Active.Bmp.GetPixel(1, 10).ToArgb());
        Assert.False(s.Window.FindControl<Button>("FinishEditAction").IsEnabled);
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(history, doc.HI);
        Assert.Equal(before, doc.Active.Bmp.GetPixel(1, 10).ToArgb());
    }

    [AvaloniaFact]
    public void Escape_Cancels_New_Layer_Placement_And_Enter_Creates_It_Only_Once()
    {
        using var s = new Session();
        var doc = s.View.Document;
        int history = doc.HI;

        s.Key(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(s.Window.FindControl<Button>("CancelEditAction").IsEnabled);
        Assert.Single(doc.Layers);
        s.Key(PhysicalKey.Escape);
        Assert.Single(doc.Layers);
        Assert.Equal(history, doc.HI);
        Assert.False(doc.Dirty);

        s.Key(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Shift);
        s.Key(PhysicalKey.Enter);
        Assert.Equal(2, doc.Layers.Count);
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(Ink, doc.Active.Bmp.GetPixel(0, 0).ToArgb());
    }

    [AvaloniaFact]
    public void Paste_Into_New_Image_Opens_Clipboard_Dimensions_Without_A_Placement()
    {
        using var s = new Session();
        var initial = s.View.Document;
        s.Key(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Alt);
        var pasted = s.View.Document;
        Assert.NotSame(initial, pasted);
        Assert.Equal("Pasted Image", pasted.Name);
        Assert.Equal((3, 2), (pasted.W, pasted.H));
        Assert.Equal(Ink, pasted.Active.Bmp.GetPixel(2, 1).ToArgb());
        Assert.False(s.Window.FindControl<Button>("FinishEditAction").IsEnabled);
    }
}
