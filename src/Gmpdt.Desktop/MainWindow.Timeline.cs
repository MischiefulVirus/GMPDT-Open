// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
#if MAGICK_CODECS
using ImageMagick;
#else
using SkiaSharp;
#endif
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;
using AvaloniaBitmap = Avalonia.Media.Imaging.Bitmap;

namespace PaintClone
{
    /// <summary>
    /// Frame list behind the Animation Timeline. It mirrors the original
    /// <c>TimelineWindow</c> storage rules: cloned frames only, a single canvas size,
    /// 240 frames, 4096 pixels per side, the same memory ceiling and a 20-60000 ms
    /// per-frame duration. Rendering, undo and window lifetime stay in the editor.
    /// </summary>
    public sealed partial class AnimationTimeline : IDisposable
    {
        public const int MaxFrames = 240;
        public const int MaxSide = 4096;
        public const int MinimumDelay = 20;
        public const int MaximumDelay = 60000;
        public const int DefaultDelay = 100;
        internal const long MaximumPixels = 120_000_000;

        public readonly record struct Frame(SD.Bitmap Image, int Delay)
        {
            internal Guid Id { get; init; }
            internal byte[] Cel { get; init; }
            internal EffectTweenSegment Tween { get; init; }
            internal int TweenIndex { get; init; }
        }

        internal bool IsModified { get; private set; }
        internal void MarkSaved() => IsModified = false;
        internal int FindFrame(Guid id) => frames.FindIndex(frame => frame.Id == id);
        private static Frame NewFrame(SD.Bitmap image, int delay, byte[] cel = null) =>
            new Frame(image, ClampDelay(delay)) { Id = Guid.NewGuid(), Cel = cel };

        private readonly List<Frame> frames = new();

        public int Count => frames.Count;

        public Frame this[int index] => frames[index];

        public int Add(SD.Bitmap image, int delay = DefaultDelay)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            Validate(image);
            if (frames.Count >= MaxFrames)
                throw new InvalidOperationException($"The timeline can hold {MaxFrames} frames.");
            long total = (long)image.Width * image.Height * (frames.Count + 1);
            if (total > MaximumPixels)
                throw new InvalidOperationException("The timeline is at its memory limit.");
            frames.Add(NewFrame(Px.Clone(image), delay));
            IsModified = true;
            return frames.Count - 1;
        }

        /// <summary>Replaces a frame's pixels while keeping its editable duration.</summary>
        public void Replace(int index, SD.Bitmap image)
        {
            CheckIndex(index);
            if (image == null) throw new ArgumentNullException(nameof(image));
            Validate(image);
            var previous = frames[index];
            var replacement = Px.Clone(image);
            DetachTween(previous.Tween);
            frames[index] = previous with { Image = replacement, Cel = null, Tween = null, TweenIndex = 0 };
            IsModified = true;
            previous.Image.Dispose();
        }

        public int Duplicate(int index)
        {
            CheckIndex(index);
            if (frames.Count >= MaxFrames)
                throw new InvalidOperationException($"The timeline can hold {MaxFrames} frames.");
            var source = frames[index];
            long total = (long)source.Image.Width * source.Image.Height * (frames.Count + 1);
            if (total > MaximumPixels)
                throw new InvalidOperationException("The timeline is at its memory limit.");
            CheckCelBytes(source.Cel?.Length ?? 0);
            var duplicate = NewFrame(Px.Clone(source.Image), source.Delay, source.Cel);
            if (index + 1 < Count && ReferenceEquals(frames[index + 1].Tween, source.Tween))
                DetachTween(source.Tween);
            frames.Insert(index + 1, duplicate);
            IsModified = true;
            return index + 1;
        }

        public void Remove(int index)
        {
            CheckIndex(index);
            var frame = frames[index];
            DetachTween(frame.Tween);
            frames.RemoveAt(index);
            IsModified = true;
            frame.Image.Dispose();
        }

        /// <summary>Swaps a frame with its neighbour and returns the new index.</summary>
        public int Move(int index, int delta)
        {
            int target = index + delta;
            if (delta == 0 || index < 0 || index >= frames.Count || target < 0 || target >= frames.Count)
                return index;
            DetachTween(frames[index].Tween);
            DetachTween(frames[target].Tween);
            (frames[index], frames[target]) = (frames[target], frames[index]);
            IsModified = true;
            return target;
        }

        public bool SetDelay(int index, int delayMilliseconds)
        {
            if (index < 0 || index >= frames.Count) return false;
            int clamped = ClampDelay(delayMilliseconds);
            if (frames[index].Delay == clamped) return false;
            frames[index] = frames[index] with { Delay = clamped };
            IsModified = true;
            return true;
        }

        public void Clear()
        {
            foreach (var frame in frames) frame.Image.Dispose();
            frames.Clear();
        }

        /// <summary>
        /// Writes the frames to a GIF through the shared <see cref="GifTimeline"/> codec.
        /// Output is staged in a sibling temp file and only moved into place after a
        /// complete encode, so cancellation never leaves a truncated destination.
        /// </summary>
        public static void ExportGif(string path, AnimationTimeline timeline, CancellationToken cancellationToken = default)
        {
            if (timeline == null) throw new ArgumentNullException(nameof(timeline));
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose a GIF destination.", nameof(path));
            if (timeline.Count == 0) throw new InvalidOperationException("Capture at least one frame.");
            cancellationToken.ThrowIfCancellationRequested();

            string full = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(directory)) directory = Directory.GetCurrentDirectory();
            string temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                GifTimeline.Save(temp, new CancellableFrames(timeline, cancellationToken));
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temp, full, true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        /// <summary>
        /// Reads every frame and per-frame delay from a GIF using the
        /// selected in-process codec and appends them to the timeline.
        /// </summary>
        public static int ImportGif(string path, AnimationTimeline timeline)
        {
            if (timeline == null) throw new ArgumentNullException(nameof(timeline));
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose a GIF to import.", nameof(path));

#if MAGICK_CODECS
            using var images = new MagickImageCollection();
            images.Read(path);
            if (images.Count > 1) images.Coalesce();

            if (timeline.Count + images.Count > MaxFrames)
                throw new InvalidOperationException($"The timeline can hold {MaxFrames} frames.");

            var decoded = new List<(SD.Bitmap Image, int Delay)>(images.Count);
            try
            {
                foreach (var image in images)
                {
                    using var png = new MemoryStream(image.ToByteArray(MagickFormat.Png32));
                    int ticks = image.AnimationTicksPerSecond;
                    long milliseconds = ticks == 0
                        ? 0
                        : (long)Math.Round(image.AnimationDelay * 1000.0 / ticks);
                    int delay = milliseconds <= 0
                        ? MinimumDelay
                        : (int)Math.Min(MaximumDelay, milliseconds);
                    decoded.Add((new SD.Bitmap(png), delay));
                }
                foreach (var frame in decoded) timeline.Add(frame.Image, frame.Delay);
                return decoded.Count;
            }
            finally
            {
                foreach (var frame in decoded) frame.Image.Dispose();
            }
#else
            using var codec = SKCodec.Create(path);
            if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Gif)
                throw new InvalidDataException("Choose a valid GIF to import.");
            int count = Math.Max(1, codec.FrameCount);
            if (timeline.Count + count > MaxFrames)
                throw new InvalidOperationException($"The timeline can hold {MaxFrames} frames.");
            int width = codec.Info.Width, height = codec.Info.Height;
            if (width is < 1 or > MaxSide || height is < 1 or > MaxSide ||
                (long)width * height * (timeline.Count + count) > MaximumPixels)
                throw new InvalidDataException("The animated GIF exceeds the timeline's image size or memory limit.");
            if (timeline.Count != 0 && timeline[0].Image.Size != new SD.Size(width, height))
                throw new InvalidOperationException("All timeline frames must have the same dimensions.");

            var frameInfo = codec.FrameInfo;
            // Stage decoded frames. A decode error must leave the original timeline untouched.
            var decoded = new List<Frame>(count);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    var bitmap = new SD.Bitmap(width, height);
                    using var frame = bitmap.Pixels.PeekPixels();
                    var result = codec.GetPixels(frame.Info, frame.GetPixels(), frame.RowBytes, new SKCodecOptions(i));
                    if (result != SKCodecResult.Success)
                    {
                        bitmap.Dispose();
                        throw new InvalidDataException($"Could not decode GIF frame {i + 1}.");
                    }
                    int delay = frameInfo.Length > i ? frameInfo[i].Duration : DefaultDelay;
                    decoded.Add(NewFrame(bitmap, delay));
                }
                timeline.frames.AddRange(decoded);
                timeline.IsModified = true;
                return count;
            }
            catch
            {
                foreach (var frame in decoded) frame.Image.Dispose();
                throw;
            }
#endif
        }

        private static int ClampDelay(int delay) => Math.Clamp(delay, MinimumDelay, MaximumDelay);

        private void Validate(SD.Bitmap image)
        {
            if (image.Width <= 0 || image.Height <= 0)
                throw new ArgumentException("Timeline frames must have positive dimensions.");
            if (image.Width > MaxSide || image.Height > MaxSide)
                throw new InvalidOperationException($"Timeline frames are limited to {MaxSide} pixels per side.");
            if (frames.Count > 0 && frames[0].Image.Size != image.Size)
                throw new InvalidOperationException("All frames must have the same canvas size.");
        }

        private void CheckIndex(int index)
        {
            if (index < 0 || index >= frames.Count) throw new ArgumentOutOfRangeException(nameof(index));
        }

        public void Dispose() => Clear();

        // The shared GifTimeline enumerate signature lets us cancel between frames. The
        // temp file is deleted by ExportGif if this throws mid-encode.
        private sealed class CancellableFrames : IReadOnlyList<(SD.Bitmap Image, int Delay)>
        {
            private readonly AnimationTimeline timeline;
            private readonly CancellationToken cancellationToken;

            public CancellableFrames(AnimationTimeline timeline, CancellationToken cancellationToken)
            {
                this.timeline = timeline;
                this.cancellationToken = cancellationToken;
            }

            public int Count
            {
                get
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return timeline.Count;
                }
            }

            public (SD.Bitmap Image, int Delay) this[int index]
            {
                get
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (index < 0 || index >= timeline.Count) throw new ArgumentOutOfRangeException(nameof(index));
                    var frame = timeline[index];
                    return (frame.Image, frame.Delay);
                }
            }

            public IEnumerator<(SD.Bitmap Image, int Delay)> GetEnumerator()
            {
                for (int index = 0; index < Count; index++) yield return this[index];
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }

    /// <summary>
    /// Modeless animation tools. The editor retains the project while this window is hidden.
    /// </summary>
    internal sealed partial class AnimationTimelineWindow : Window
    {
        private readonly MainWindow owner;
        private readonly AnimationTimeline timeline;
        private readonly ListBox list;
        private readonly Image preview;
        private readonly NumericUpDown delay;
        private readonly DispatcherTimer timer;
        private int current;
        private bool syncing;

        internal AnimationTimelineWindow(MainWindow owner, AnimationTimeline timeline)
        {
            this.owner = owner;
            this.timeline = timeline;

            Title = "Animation Timeline";
            Width = 720;
            Height = 460;
            MinWidth = 520;
            MinHeight = 320;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.Parse("#1E1E1E"));

            delay = new NumericUpDown
            {
                Minimum = AnimationTimeline.MinimumDelay,
                Maximum = AnimationTimeline.MaximumDelay,
                Value = AnimationTimeline.DefaultDelay,
                Increment = 10,
                Width = 84,
                FormatString = "0",
                ClipValueToMinMax = true,
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(delay, "Duration (ms)");
            delay.ValueChanged += OnDelayChanged;

            var controls = new WrapPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Margin = new Thickness(8, 6) };
            controls.Children.Add(MakeButton("Capture canvas", CaptureFrame));
            controls.Children.Add(MakeButton("Animate effect…", () => _ = AnimateEffectAsync()));
            controls.Children.Add(MakeButton("Replace frame", ReplaceFrame));
            controls.Children.Add(MakeButton("Remove frame", RemoveFrame));
            controls.Children.Add(MakeButton("Duplicate frame", DuplicateFrame));
            controls.Children.Add(MakeButton("Earlier", () => MoveFrame(-1)));
            controls.Children.Add(MakeButton("Later", () => MoveFrame(1)));
            controls.Children.Add(MakeButton("Import GIF…", ImportGif));
            controls.Children.Add(MakeButton("Import APNG…", () => _ = ImportApngAsync()));
            controls.Children.Add(MakeButton("Export GIF…", ExportGif));
            controls.Children.Add(MakeButton("Play / pause", TogglePlayback));
            controls.Children.Add(MakeButton("Export APNG…", () => _ = ExportApngAsync()));
            controls.Children.Add(MakeButton("Export video...", () => _ = ShowVideoExportAsync()));
            controls.Children.Add(new TextBlock
            {
                Text = "Duration (ms)",
                Margin = new Thickness(6, 7, 3, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            controls.Children.Add(delay);

            list = new ListBox
            {
                Width = 178,
                Background = new SolidColorBrush(Color.Parse("#101010")),
                BorderThickness = new Thickness(0),
            };
            AutomationProperties.SetName(list, "Timeline frames");
            list.SelectionChanged += (_, _) => ShowSelected();

            preview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(8) };
            AutomationProperties.SetName(preview, "Timeline preview");

            var root = new DockPanel();
            var projectControls = BuildProjectControls();
            DockPanel.SetDock(projectControls, Dock.Top);
            root.Children.Add(projectControls);
            DockPanel.SetDock(controls, Dock.Top);
            root.Children.Add(controls);
            DockPanel.SetDock(list, Dock.Left);
            root.Children.Add(list);
            root.Children.Add(preview);
            Content = root;

            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(AnimationTimeline.DefaultDelay) };
            timer.Tick += (_, _) => AdvancePlayback();
            if (timeline.Count > 0) RefreshList(0);
            Closing += (_, args) =>
            {
                if (owner.AnimationOwnerClosed) return;
                try { owner.SyncEditedAnimationCel(); }
                catch (Exception error) { args.Cancel = true; ShowError("Close timeline", error.Message); }
            };
            Closed += (_, _) => Release();
        }

        private static Button MakeButton(string text, Action action)
        {
            var button = new Button
            {
                Content = text,
                Margin = new Thickness(0, 0, 4, 4),
            };
            button.Click += (_, _) => action();
            return button;
        }

        private int DelayValue => (int)(delay.Value ?? AnimationTimeline.DefaultDelay);

        private void CaptureFrame()
        {
            try
            {
                owner.SyncEditedAnimationCel();
                int index = owner.CaptureEditableAnimationFrame(DelayValue);
                if (index >= 0) RefreshList(index);
            }
            catch (Exception error)
            {
                ShowError("Capture frame", error.Message);
            }
        }

        private void ReplaceFrame()
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count) return;
            try
            {
                owner.SyncEditedAnimationCel();
                if (owner.CaptureEditableAnimationFrame(DelayValue, index) >= 0) RefreshList(index);
            }
            catch (Exception error)
            {
                ShowError("Replace frame", error.Message);
            }
        }

        private void RemoveFrame()
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count) return;
            StopPlayback();
            owner.DetachDeletedAnimationCel(timeline[index].Id);
            timeline.Remove(index);
            RefreshList(Math.Min(index, timeline.Count - 1));
        }

        private void DuplicateFrame()
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count) return;
            try
            {
                owner.SyncEditedAnimationCel();
                int copy = timeline.Duplicate(index);
                RefreshList(copy);
            }
            catch (Exception error)
            {
                ShowError("Duplicate frame", error.Message);
            }
        }

        private void MoveFrame(int delta)
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count) return;
            int moved = timeline.Move(index, delta);
            if (moved != index) RefreshList(moved);
        }

        private void OnDelayChanged(object sender, NumericUpDownValueChangedEventArgs e)
        {
            if (syncing) return;
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count) return;
            int value = (int)(e.NewValue ?? AnimationTimeline.DefaultDelay);
            if (timeline.SetDelay(index, value)) RefreshList(index);
        }

        private void TogglePlayback()
        {
            if (timer.IsEnabled)
            {
                StopPlayback();
                return;
            }
            if (timeline.Count == 0) return;
            try { owner.SyncEditedAnimationCel(); }
            catch (Exception error) { ShowError("Play animation", error.Message); return; }
            current = Math.Clamp(current, 0, timeline.Count - 1);
            SetPreview(timeline[current].Image);
            timer.Interval = TimeSpan.FromMilliseconds(timeline[current].Delay);
            timer.Start();
        }

        private void AdvancePlayback()
        {
            if (timeline.Count == 0)
            {
                StopPlayback();
                return;
            }
            current = (current + 1) % timeline.Count;
            SetPreview(timeline[current].Image);
            timer.Interval = TimeSpan.FromMilliseconds(timeline[current].Delay);
        }

        private void StopPlayback() => timer.Stop();

        private void RefreshList(int selected)
        {
            StopPlayback();
            syncing = true;
            try
            {
                list.ItemsSource = Captions();
                list.SelectedIndex = timeline.Count == 0 ? -1 : Math.Clamp(selected, 0, timeline.Count - 1);
            }
            finally
            {
                syncing = false;
            }
            ShowSelected();
            owner.RefreshOnionNeighbours();
        }

        private string[] Captions()
        {
            var captions = new string[timeline.Count];
            for (int index = 0; index < captions.Length; index++)
                captions[index] = $"Frame {index + 1} · {timeline[index].Delay} ms";
            return captions;
        }

        private void ShowSelected()
        {
            if (syncing) return;
            StopPlayback();
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count)
            {
                current = 0;
                SetPreview(null);
                return;
            }
            current = index;
            syncing = true;
            try
            {
                delay.Value = timeline[index].Delay;
            }
            finally
            {
                syncing = false;
            }
            SetPreview(timeline[index].Image);
        }

        private void SetPreview(SD.Bitmap image)
        {
            var previous = preview.Source as AvaloniaBitmap;
            preview.Source = image == null ? null : ToAvalonia(image);
            previous?.Dispose();
        }

        private static AvaloniaBitmap ToAvalonia(SD.Bitmap image)
        {
            using var stream = new MemoryStream();
            image.Save(stream, SDI.ImageFormat.Png);
            stream.Position = 0;
            return new AvaloniaBitmap(stream);
        }

        private async void ImportGif()
        {
            try
            {
                var files = await owner.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = "Import GIF",
                    AllowMultiple = false,
                    FileTypeFilter = GifTypes(),
                });
                if (files.Count == 0) return;
                string path = files[0].TryGetLocalPath();
                if (string.IsNullOrEmpty(path)) throw new IOException("Choose a GIF stored on this computer.");
                int start = timeline.Count;
                int added = AnimationTimeline.ImportGif(path, timeline);
                RefreshList(added > 0 ? start : list.SelectedIndex);
            }
            catch (Exception error)
            {
                ShowError("Import GIF", error.Message);
            }
        }

        private async void ExportGif()
        {
            if (timeline.Count == 0) return;
            try
            {
                var file = await owner.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
                {
                    Title = "Export GIF",
                    SuggestedFileName = "Animation",
                    DefaultExtension = "gif",
                    FileTypeChoices = GifTypes(),
                });
                if (file == null) return;
                string path = file.TryGetLocalPath();
                if (string.IsNullOrEmpty(path)) return;
                owner.SyncEditedAnimationCel();
                AnimationTimeline.ExportGif(path, timeline);
            }
            catch (Exception error)
            {
                ShowError("Export GIF", error.Message);
            }
        }

        private static Avalonia.Platform.Storage.FilePickerFileType[] GifTypes() => new[]
        {
            new Avalonia.Platform.Storage.FilePickerFileType("Animated GIF") { Patterns = new[] { "*.gif" } },
        };

        private void ShowError(string title, string message)
        {
            _ = Dialogs.Info(this, title, message);
        }

        private void Release()
        {
            timer.Stop();
            var image = preview.Source as AvaloniaBitmap;
            preview.Source = null;
            image?.Dispose();
            owner.SetAnimationOnionVisible(false);
        }
    }

    public sealed partial class MainWindow
    {
        private AnimationTimeline animationTimeline;
        private AnimationTimelineWindow animationTimelineWindow;

        /// <summary>The editable frame list backing the Animation Timeline.</summary>
        public AnimationTimeline AnimationFrames => animationTimeline ??= new AnimationTimeline();

        public bool AnimationTimelineVisible => animationTimelineWindow != null;

        /// <summary>
        /// Shows the modeless Animation Timeline, reusing the existing window when one
        /// is already open (single-window parity with the original editor).
        /// </summary>
        public void ShowAnimationTimeline()
        {
            if (windowClosed) return;
            if (animationTimelineWindow != null)
            {
                animationTimelineWindow.Activate();
                return;
            }
            animationProjectActivated = true;
            var model = AnimationFrames;
            var window = new AnimationTimelineWindow(this, model);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(animationTimelineWindow, window)) animationTimelineWindow = null;
            };
            animationTimelineWindow = window;
            try
            {
                window.Show(this);
            }
            catch
            {
                animationTimelineWindow = null;
                throw;
            }
        }

        public void CloseAnimationTimeline()
        {
            var window = animationTimelineWindow;
            window?.Close();
            if (windowClosed)
            {
                animationTimeline?.Dispose();
                animationTimeline = null;
                ResetAnimationCelLink();
            }
        }

        /// <summary>Clones the active document's composite under the timeline boundaries.</summary>
        public SD.Bitmap CaptureAnimationSnapshot()
        {
            var document = doc;
            if (document == null) return null;
            if (document.W > AnimationTimeline.MaxSide || document.H > AnimationTimeline.MaxSide)
                throw new InvalidOperationException(
                    $"Timeline frames are limited to {AnimationTimeline.MaxSide} pixels per side.");
            return document.CopyExportComposite();
        }

        /// <summary>Captures the active canvas as the next timeline frame.</summary>
        public int CaptureAnimationFrame(int delayMilliseconds = AnimationTimeline.DefaultDelay)
        {
            using var bitmap = CaptureAnimationSnapshot();
            if (bitmap == null) return -1;
            return AnimationFrames.Add(bitmap, delayMilliseconds);
        }

        /// <summary>
        /// Creates the Studio animation/timelapse entries. The root Studio wiring can
        /// either add these returned items or call <see cref="InstallStudioMotionMenuItems"/>.
        /// </summary>
        public IReadOnlyList<MenuItem> CreateStudioMotionMenuItems()
        {
            var animation = new MenuItem { Header = "_Animation Timeline…" };
            AutomationProperties.SetName(animation, "Animation Timeline");
            animation.Click += (_, _) => ShowAnimationTimeline();

            var timelapse = new MenuItem { Header = "_Timelapse" };
            AutomationProperties.SetName(timelapse, "Timelapse");

            var record = new MenuItem
            {
                Header = "Record _edits",
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = TimelapseRecording,
            };
            AutomationProperties.SetName(record, "Record Edits");
            record.Click += (_, _) =>
            {
                ToggleTimelapseRecording();
                record.IsChecked = TimelapseRecording;
                record.IsEnabled = doc != null;
            };

            var export = new MenuItem { Header = "Export _Timelapse…" };
            AutomationProperties.SetName(export, "Export Timelapse");
            export.IsEnabled = CanExportTimelapse;
            export.Click += async (_, _) => await ExportTimelapseInteractiveAsync();

            timelapse.SubmenuOpened += (_, _) =>
            {
                record.IsChecked = TimelapseRecording;
                record.IsEnabled = doc != null;
                export.IsEnabled = doc != null;
            };
            timelapse.Items.Add(record);
            timelapse.Items.Add(export);
            return new MenuItem[] { timelapse, animation };
        }

        /// <summary>Idempotently appends the animation/timelapse entries to the Studio menu.</summary>
        public bool InstallStudioMotionMenuItems()
        {
            if (windowClosed) return false;
            var studio = this.GetLogicalDescendants().OfType<Menu>().FirstOrDefault()?
                .Items.OfType<MenuItem>()
                .FirstOrDefault(item => AutomationProperties.GetName(item) == "Studio");
            if (studio == null) return false;
            if (studio.Items.OfType<MenuItem>().Any(item => AutomationProperties.GetName(item) == "Animation Timeline"))
                return true;
            foreach (var item in CreateStudioMotionMenuItems()) studio.Items.Add(item);
            return true;
        }
    }
}
