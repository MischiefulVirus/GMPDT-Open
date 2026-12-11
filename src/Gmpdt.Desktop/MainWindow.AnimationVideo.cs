// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone;

internal sealed partial class AnimationTimelineWindow
{
    private bool videoDialogOpen;
    private async Task ShowVideoExportAsync()
    {
        if (videoDialogOpen) return;
        if (timeline.Count == 0) { ShowError("Export video", "Create at least one animation frame."); return; }
        videoDialogOpen = true;
        try
        {
            StopPlayback();
            var dialog = new AnimationVideoExportWindow(() =>
            {
                owner.SyncEditedAnimationCel();
                return AnimationVideoExporter.Capture(timeline);
            });
            await dialog.ShowDialog(this);
        }
        catch (Exception error) { ShowError("Export video", error.Message); }
        finally { videoDialogOpen = false; }
    }
}

internal sealed class AnimationVideoExportWindow : Window
{
    private readonly Func<AnimationTimeline> capture;
    internal ComboBox Format { get; } = new() { ItemsSource = new[] { "MP4 (H.264)", "WebM (VP9)" }, SelectedIndex = 0 };
    internal TextBox Audio { get; } = new() { Watermark = "No audio (optional local file)" };
    private readonly TextBlock encoderStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button export = new() { Content = "Export video..." };
    private readonly Button cancel = new() { Content = "Close" };
    private readonly StackPanel options = new() { Spacing = 6 };
    private string executable = AnimationVideoExporter.FindTool("ffmpeg");
    private bool encoderChosen;
    private CancellationTokenSource job;
    private bool closeWhenReady;
    private bool choosingDestination;
    private bool dialogClosed;

    public AnimationVideoExportWindow(Func<AnimationTimeline> capture)
    {
        this.capture = capture;
        Title = "Export animation video"; Width = 494; Height = 420;
        MinWidth = 360; MinHeight = 285; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var browseSound = new Button { Content = "Choose audio..." };
        var clearSound = new Button { Content = "Clear audio" };
        var locate = new Button { Content = "Locate FFmpeg..." };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { export, cancel } };
        options.Children.Add(new TextBlock { Text = "Video format" });
        options.Children.Add(Format);
        options.Children.Add(new TextBlock { Text = "Soundtrack (starts at frame 1)" });
        options.Children.Add(Audio);
        options.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { browseSound, clearSound } });
        options.Children.Add(new TextBlock { Text = "Frames keep their timing. Longer audio is trimmed; shorter audio ends in silence. Transparent pixels use black, and odd canvas edges are padded for video.", TextWrapping = TextWrapping.Wrap });
        options.Children.Add(encoderStatus);
        options.Children.Add(locate);
        Content = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(14), Spacing = 10, Children = { options, buttons, status } } };
        UpdateEncoderStatus();
        clearSound.Click += (_, _) => Audio.Text = "";
        browseSound.Click += async (_, _) => await ChooseInputAsync(audio: true);
        locate.Click += async (_, _) => await ChooseInputAsync(audio: false);
        export.Click += async (_, _) => await ChooseDestinationAsync();
        cancel.Click += (_, _) => { if (job == null) Close(); else job.Cancel(); };
        Closed += (_, _) => dialogClosed = true;
        Closing += (_, e) =>
        {
            if (job == null) return;
            e.Cancel = true; closeWhenReady = true; job.Cancel();
        };
    }

    private void UpdateEncoderStatus()
    {
        encoderStatus.Text = executable == null
            ? "FFmpeg wasn't found. Install FFmpeg and restart GMPDT, or locate its executable. Nothing is downloaded by the app."
            : "Local encoder: " + executable;
        export.IsEnabled = !dialogClosed && !choosingDestination && executable != null && job == null;
    }

    private AnimationVideoFormat SelectedFormat => Format.SelectedIndex == 1 ? AnimationVideoFormat.WebM : AnimationVideoFormat.Mp4;
    private async Task ChooseInputAsync(bool audio)
    {
        if (job != null) return;
        try
        {
            string binary = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
            var type = audio
                ? new FilePickerFileType("Audio") { Patterns = new[] { "*.wav", "*.mp3", "*.flac", "*.ogg", "*.opus", "*.m4a", "*.aac" } }
                : new FilePickerFileType("FFmpeg executable") { Patterns = new[] { binary } };
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            { Title = audio ? "Choose local audio" : "Locate your installed FFmpeg", AllowMultiple = false, FileTypeFilter = new[] { type } });
            if (files.Count == 0) return;
            var path = files[0].TryGetLocalPath() ?? throw new IOException("Choose a file stored on this computer.");
            if (audio) { _ = AnimationVideoExporter.AudioDemuxer(path); Audio.Text = path; }
            else
            {
                var compare = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (!string.Equals(Path.GetFileName(path), binary, compare) || !Path.IsPathFullyQualified(path) ||
                    !File.Exists(path) || OperatingSystem.IsWindows() && path.StartsWith(@"\\", StringComparison.Ordinal))
                    throw new IOException("Choose the local " + binary + " executable.");
                executable = path; encoderChosen = true; UpdateEncoderStatus();
            }
        }
        catch (Exception error) { status.Text = error.Message; }
    }

    private Task ChooseDestinationAsync() =>
        ChooseDestinationAsync(async options =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(options);
            return file == null ? null : file.TryGetLocalPath() ?? throw new IOException("Choose a local destination.");
        });

    internal async Task ChooseDestinationAsync(Func<FilePickerSaveOptions, Task<string>> pickDestination)
    {
        if (dialogClosed || choosingDestination || job != null) return;
        var format = SelectedFormat;
        choosingDestination = true;
        options.IsEnabled = export.IsEnabled = false;
        try
        {
            var ext = AnimationVideoExporter.Extension(format);
            var path = await pickDestination(new FilePickerSaveOptions
            {
                Title = "Export animation video", SuggestedFileName = "Animation." + ext, DefaultExtension = ext,
                FileTypeChoices = new[] { new FilePickerFileType(ext.ToUpperInvariant() + " video") { Patterns = new[] { "*." + ext } } }
            });
            if (!dialogClosed && path != null) await ExportToAsync(path, format);
        }
        catch (Exception error) { if (!dialogClosed) status.Text = error.Message; }
        finally
        {
            choosingDestination = false;
            if (!dialogClosed) { options.IsEnabled = true; UpdateEncoderStatus(); }
        }
    }

    internal string ExportStatus => status.Text;
    internal Task<bool> ExportToAsync(string path) => ExportToAsync(path, SelectedFormat);

    private async Task<bool> ExportToAsync(string path, AnimationVideoFormat format)
    {
        if (dialogClosed || job != null) return false;
        string audio = string.IsNullOrWhiteSpace(Audio.Text) ? null : Audio.Text.Trim();
        using var current = new CancellationTokenSource();
        job = current;
        options.IsEnabled = export.IsEnabled = false;
        cancel.Content = "Cancel export";
        status.Text = "Checking local FFmpeg encoders...";
        try
        {
            var encoder = await AnimationVideoExporter.FindEncoderAsync(format, audio != null, encoderChosen ? executable : null, current.Token);
            if (encoder == null)
            {
                string needs = format == AnimationVideoFormat.Mp4 ? "libx264" : "libvpx-vp9";
                if (audio != null) needs += format == AnimationVideoFormat.Mp4 ? " and AAC" : " and Opus";
                throw new IOException("No suitable FFmpeg build found. Locate a local build with " + needs + " support.");
            }
            executable = encoder;
            status.Text = "Encoding animation...";
            using var snapshot = capture();
            await Task.Run(() => AnimationVideoExporter.EncodeAsync(path, snapshot, executable, audio, format, current.Token));
            status.Text = "Exported: " + path;
            return true;
        }
        catch (OperationCanceledException) { status.Text = "Export cancelled. The destination was not changed."; }
        catch (Exception error) { status.Text = error.Message; }
        finally
        {
            job = null;
            options.IsEnabled = !choosingDestination; cancel.Content = "Close"; UpdateEncoderStatus();
            if (closeWhenReady) Close();
        }
        return false;
    }
}
