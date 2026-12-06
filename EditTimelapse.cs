using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PaintClone
{
    internal sealed class EditTimelapse
    {
        readonly TimelapseFrames storage = new();
        long lastEdit = Stopwatch.GetTimestamp();
        public int Count => storage.Count;
        public bool Recording
        {
            get => storage.Recording;
            set { storage.Recording = value; lastEdit = Stopwatch.GetTimestamp(); }
        }
        public TimeSpan ActiveEditing => storage.ActiveEditing;
        internal void RecordEditTime()
        {
            long now = Stopwatch.GetTimestamp();
            if (Recording) storage.AddEditingTime(Stopwatch.GetElapsedTime(lastEdit, now));
            lastEdit = now;
        }
        public byte[][] Snapshot() => storage.Snapshot();
        public void Write(ZipArchive archive) => storage.Write(archive);
        public void Read(ZipArchive archive) => storage.Read(archive);
        public bool CaptureFailed { get; private set; }

        internal static Size FrameSize(int width, int height)
        {
            double scale = Math.Min(1, TimelapseFrames.MaxSide / (double)Math.Max(width, height));
            return new Size(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
        }

        public void Capture(Document doc)
        {
            if (!Recording || doc.Layers.Count == 0) return;
            try
            {
                using var bitmap = Fit(doc.Composite(), FrameSize(doc.W, doc.H));
                using var encoded = new MemoryStream();
                bitmap.Save(encoded, ImageFormat.Png);
                storage.Add(encoded.ToArray());
                CaptureFailed = false;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or
                IOException or System.Runtime.InteropServices.ExternalException)
            { CaptureFailed = true; }
        }

        internal sealed record ProjectCard(string Name, int Width, int Height, int Layers, int Frames, TimeSpan Editing)
        {
            public static ProjectCard From(Document doc) => new(Path.GetFileName(doc.FilePath ?? doc.Name),
                doc.W, doc.H, doc.Layers.Count, doc.Timelapse.Count, doc.Timelapse.ActiveEditing);

            public string EditingLabel => Editing == TimeSpan.Zero ? "Not recorded" : Editing.TotalHours >= 1
                ? $"{(long)Editing.TotalHours}h {Editing.Minutes}m"
                : Editing.TotalMinutes >= 1 ? $"{Editing.Minutes}m {Editing.Seconds}s"
                : Editing.TotalSeconds >= 1 ? $"{Editing.Seconds}s" : "<1s";
        }

        public static void SaveGif(string path, byte[][] frames, Size size, int fps, ProjectCard card = null)
        {
            if (card != null) size = new Size(Math.Max(320, size.Width), Math.Max(180, size.Height));
            IEnumerable<(Bitmap, int)> Decode()
            {
                for (int i = 0; i < frames.Length; i++)
                {
                    Bitmap fitted = null;
                    try
                    {
                        using var stream = new MemoryStream(frames[i], false);
                        using var image = Image.FromStream(stream, false, true);
                        fitted = Fit(image, size);
                    }
                    catch (ArgumentException) { }
                    catch (System.Runtime.InteropServices.ExternalException) { }
                    if (fitted != null)
                        using (fitted) yield return (fitted, i == frames.Length - 1 ? 1000 : 1000 / fps);
                }
                if (card != null)
                    using (var summary = DrawProjectCard(card, size)) yield return (summary, 4000);
            }
            GifTimeline.Save(path, size, Decode());
        }

        static Bitmap DrawProjectCard(ProjectCard card, Size size)
        {
            var image = Px.Make(size.Width, size.Height);
            using var g = Graphics.FromImage(image);
            g.Clear(Color.FromArgb(16, 16, 16));
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float scale = Math.Min(size.Width / 320f, size.Height / 180f);
            using var label = new Font("Segoe UI", 12 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            using var title = new Font("Segoe UI", 22 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            using var detail = new Font("Segoe UI", 14 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            using var muted = new SolidBrush(Color.Silver);
            using var text = new SolidBrush(Color.WhiteSmoke);
            using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap };
            float x = 22 * scale, y = (size.Height - 180 * scale) / 2 + 22 * scale;
            g.DrawString("PROJECT SUMMARY", label, muted, x, y);
            g.DrawString(string.IsNullOrWhiteSpace(card.Name) ? "Untitled" : card.Name, title, text,
                new RectangleF(x, y + 23 * scale, size.Width - x * 2, 35 * scale), format);
            g.DrawString($"Tracked editing time   {card.EditingLabel}", detail, text, x, y + 67 * scale);
            g.DrawString($"{card.Width} × {card.Height} px   ·   {card.Layers} layers", detail, muted, x, y + 94 * scale);
            g.DrawString($"{card.Frames} timelapse frames", detail, muted, x, y + 117 * scale);
            return image;
        }

        static Bitmap Fit(Image source, Size target)
        {
            var bitmap = Px.Make(target.Width, target.Height);
            try
            {
                using var graphics = Graphics.FromImage(bitmap);
                graphics.Clear(Color.White);
                graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                double scale = Math.Min(target.Width / (double)source.Width, target.Height / (double)source.Height);
                int w = Math.Max(1, (int)Math.Round(source.Width * scale)), h = Math.Max(1, (int)Math.Round(source.Height * scale));
                if (!LargeRasterPreview.DrawScaled(graphics, source,
                    new Rectangle((target.Width - w) / 2, (target.Height - h) / 2, w, h)))
                    throw new InvalidOperationException("The canvas is busy.");
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }
    }

    partial class MainForm
    {
        ToolStripMenuItem TimelapseMenu()
        {
            var recording = M("Record edits", Keys.None, ToggleTimelapse);
            var export = M("Export Timelapse…", Keys.None, ExportTimelapse);
            var menu = Sub("Timelapse", recording, export);
            menu.DropDownOpening += (_, _) =>
            {
                recording.Enabled = export.Enabled = Doc != null;
                recording.Checked = Doc?.Timelapse.Recording == true;
            };
            return menu;
        }

        void ToggleTimelapse()
        {
            var doc = Doc;
            if (doc == null) return;
            doc.Timelapse.Recording = !doc.Timelapse.Recording;
            if (doc.Timelapse.Recording) doc.Timelapse.Capture(doc);
        }

        async void ExportTimelapse()
        {
            var doc = Doc;
            if (doc == null) return;
            FinishPendingOperation();
            if (doc.Timelapse.Count < 2)
            {
                ShowInfo("Export Timelapse", "Make at least one recorded image edit before exporting a timelapse.");
                return;
            }
            var fps = Dlg.Num(12, 1, 30);
            var includeCard = new CheckBox { Text = "Include project summary", Checked = true };
            var count = new Label { Text = $"{doc.Timelapse.Count} frames" +
                (doc.Timelapse.CaptureFailed ? " · some captures failed" : ""), Width = 265 };
            if (!Dlg.Show(this, "Export Timelapse", ("Frames per second", fps), ("Recording", count), ("", includeCard))) return;
            using var picker = new SaveFileDialog { InitialDirectory = PlatformPaths.Pictures,
                Filter = "Animated GIF|*.gif", FileName = SafeFileName(Path.GetFileNameWithoutExtension(doc.Name)) + " Timelapse" };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            string path = picker.FileName, temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            var frames = doc.Timelapse.Snapshot();
            var size = EditTimelapse.FrameSize(doc.W, doc.H);
            int speed = (int)fps.Value;
            var card = includeCard.Checked ? EditTimelapse.ProjectCard.From(doc) : null;
            try
            {
                await Task.Run(() => EditTimelapse.SaveGif(temp, frames, size, speed, card));
                File.Move(temp, path, true);
                if (!IsDisposed) ShowInfo("Timelapse exported", path);
            }
            catch (Exception error) { if (!IsDisposed) ShowInfo("Could not export timelapse", error.Message); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
