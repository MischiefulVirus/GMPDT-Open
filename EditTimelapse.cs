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
