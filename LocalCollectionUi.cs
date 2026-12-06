using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PaintClone
{
    partial class MainForm
    {
        private void BrowseArtwork()
        {
            BrowseLocalCollection("Local Artwork Gallery", path =>
            {
                FinishPendingOperation();
                OpenFile(path);
            }, new[] { ".ora", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" });
        }

        private void BrowseBrushLibrary()
        {
            BrowseLocalCollection("Local Brush Library", path =>
            {
                try { SelectBrushPreset(BrushPreset.Load(path)); }
                catch (Exception ex) { ShowInfo("Could not load brush", ex.Message); }
            }, new[] { ".json", ".png", ".bmp", ".gif" });
        }

        private void BrowseLocalCollection(string title, Action<string> open, string[] extensions)
        {
            using var picker = new FolderBrowserDialog { Description = title };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            string[] files;
            try
            {
                files = Directory.EnumerateFiles(picker.SelectedPath)
                    .Where(path => extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).Take(5000).ToArray();
            }
            catch (Exception ex) { ShowInfo(title, ex.Message); return; }

            using var form = new DarkForm { Text = title, Size = new Size(590, 500), StartPosition = FormStartPosition.CenterParent };
            var search = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Search this folder" };
            var list = new ListBox { Dock = DockStyle.Fill, AccessibleName = "Matching files" };
            var load = new Button { Dock = DockStyle.Bottom, Text = "Open selected", Height = 34, Enabled = false };
            string selected = null;
            void Filter()
            {
                list.BeginUpdate();
                try
                {
                    list.Items.Clear();
                    foreach (var path in files)
                        if (Path.GetFileName(path).Contains(search.Text, StringComparison.OrdinalIgnoreCase))
                            list.Items.Add(Path.GetFileName(path));
                }
                finally { list.EndUpdate(); }
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            }
            void Pick()
            {
                if (list.SelectedItem is not string name) return;
                selected = Path.Combine(picker.SelectedPath, name);
                form.DialogResult = DialogResult.OK;
            }
            search.TextChanged += (s,e) => Filter();
            list.SelectedIndexChanged += (s,e) => load.Enabled = list.SelectedIndex >= 0;
            list.DoubleClick += (s,e) => Pick();
            load.Click += (s,e) => Pick();
            form.Controls.Add(list);
            form.Controls.Add(load);
            form.Controls.Add(search);
            form.AcceptButton = load;
            EditorTheme.Style(form);
            Filter();
            if (form.ShowDialog(this) == DialogResult.OK && selected != null) open(selected);
        }
    }
}
