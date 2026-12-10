using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PaintClone
{
    partial class MainForm
    {
        ToolStripMenuItem effectsMenu;
        ToolStripItem[] pluginItems = Array.Empty<ToolStripItem>();

        void DropPluginFolder(string folder)
        {
            try
            {
                var manifest = PluginHost.InspectFolder(folder);
                if (MessageBox.Show(this, $"Install {manifest.Name} ({manifest.Id}) without enabling it? Review it in Manage Plugins before granting code your account permissions.",
                    "Install GMPDT plugin", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
                RefreshPlugins();
                PluginHost.InstallFolder(folder, manifest);
                RefreshPlugins();
                ShowInfo("Plugin installed", "Installed, not enabled. Open Manage Plugins to review and enable this package.");
            }
            catch (Exception error) { ShowInfo("Could not install plugin", error.Message); }
        }

        void RebuildPluginMenus()
        {
            foreach (var item in pluginItems)
            {
                effectsMenu.DropDownItems.Remove(item);
                item.Dispose();
            }
            var additions = new System.Collections.Generic.List<ToolStripItem> { Sep() };
            foreach (var package in PluginHost.Packages.Where(item => item.Effects.Length > 0))
            {
                var plugin = Sub(package.Manifest.Name);
                plugin.Image = EditorIcons.Get("Plugin Category");
                foreach (var group in package.Effects.GroupBy(effect => effect.Cat).OrderBy(group => group.Key))
                {
                    var category = Sub(group.Key);
                    category.Image = EditorIcons.ForCategory(group.Key);
                    foreach (var effect in group.OrderBy(effect => effect.Name))
                    {
                        var item = EffectItem(effect, Keys.None);
                        item.ToolTipText = effect.Description;
                        category.DropDownItems.Add(item);
                    }
                    plugin.DropDownItems.Add(category);
                }
                additions.Add(plugin);
            }
            additions.Add(M("Manage Plugins…", Keys.None, ManagePlugins));
            pluginItems = additions.ToArray();
            effectsMenu.DropDownItems.AddRange(pluginItems);
            EditorTheme.Style(effectsMenu.DropDown);
        }

        void RefreshPlugins()
        {
            PluginHost.Refresh();
            if (lastEffect?.PluginEffectId != null)
            {
                lastEffect = Fx.FindEffect(lastEffect.Key);
                if (lastEffect == null || lastEffect.Ps.Length != lastEffectValues.Length ||
                    lastEffect.Ps.Where((p, i) => !Fx.IsValidParameter(p, lastEffectValues[i])).Any())
                {
                    lastEffect = null;
                    lastEffectValues = null;
                    repeatEffect.Text = "Repeat Last Effect";
                }
            }
            RebuildPluginMenus();
            foreach (var tab in tabs.ItemsList) tab.Document.InvalidateComposite();
            RefreshUI();
        }

        void ManagePlugins()
        {
            const string detectHint = "Detect scans the plugins folder. Apply enables checked packages immediately.";
            var list = new CheckedListBox { Width = 490, Height = 150, CheckOnClick = true, AccessibleName = "Installed plugins" };
            var packages = Array.Empty<PluginHost.Package>();
            var status = new TextBox
            {
                Width = 490, Height = 86, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                AccessibleName = "Plugin details"
            };
            bool CanToggle(int index) => PluginHost.UsePreferences &&
                !packages[index].Status.StartsWith("Invalid package", StringComparison.Ordinal) &&
                !packages[index].Status.StartsWith("Duplicate plugin", StringComparison.Ordinal);
            bool populating = false;
            list.ItemCheck += (_, args) =>
            {
                if (populating) return;
                if (!CanToggle(args.Index)) args.NewValue = args.CurrentValue;
                else if (args.NewValue == CheckState.Checked)
                {
                    var reviewed = packages[args.Index];
                    try
                    {
                        string digest = PluginHost.Review(reviewed);
                        if (MessageBox.Show(this, $"Trust and run {reviewed.Manifest.Name} {reviewed.Manifest.Version} ({reviewed.Manifest.Id})? " +
                            "Plugins run with your Windows account permissions. Changed packages need new approval. Restart after disabling a plugin.",
                            "Enable plugin", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.OK)
                            reviewed.ReviewDigest = digest;
                        else args.NewValue = args.CurrentValue;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
                    {
                        args.NewValue = args.CurrentValue;
                        ShowInfo("Could not review plugin", error.Message);
                    }
                }
            };
            list.SelectedIndexChanged += (_, _) =>
            {
                if (list.SelectedIndex < 0) return;
                var package = packages[list.SelectedIndex];
                status.Text = string.Join(Environment.NewLine, new[] {
                    package.Manifest?.Id, package.Manifest?.Version, package.Status,
                    package.Manifest?.Description, package.RenderError
                }.Where(line => !string.IsNullOrEmpty(line)));
            };
            var path = new TextBox { Width = 490, ReadOnly = true, Text = PluginHost.Root, AccessibleName = "Plugins folder path" };
            var detect = new Button { Text = "Detect Plugins", Width = 121 };
            var open = new Button { Text = "Open Plugins Folder", Width = 165 };
            var guide = new Button { Text = "Plugin Development Guide", Width = 181 };
            var actions = new FlowLayoutPanel { Width = 490, Height = 32, WrapContents = false };
            actions.Controls.AddRange(new Control[] { detect, open, guide });
            open.Click += (_, _) =>
            {
                try
                {
                    Directory.CreateDirectory(PluginHost.Root);
                    Process.Start(new ProcessStartInfo(PluginHost.Root) { UseShellExecute = true });
                }
                catch (Exception error) { ShowInfo("Could not open plugins folder", error.Message); }
            };
            guide.Click += (_, _) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "PAINTCLONE-PLUGIN-SDK.md"))
                    { UseShellExecute = true });
                }
                catch (Exception error) { ShowInfo("Could not open plugin guide", error.Message); }
            };
            var note = new Label {
                Width = 490, Height = 33 };
            using var dialog = Dlg.Create("GMPDT Plugins", ("Folder", path), ("Packages", list), ("Details", status),
                ("", actions), ("", note));
            var apply = (Button)dialog.AcceptButton;
            apply.Text = "Apply";
            void Populate(System.Collections.Generic.Dictionary<string, bool> staged = null)
            {
                packages = PluginHost.Packages.ToArray();
                var enabled = packages.Where(package => package.Enabled).Select(package => package.Manifest.Id).ToHashSet();
                if (PluginHost.UsePreferences)
                {
                    try { enabled = PluginHost.ReadEnabled(); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException) { }
                }
                list.Items.Clear();
                for (int i = 0; i < packages.Length; i++)
                {
                    var package = packages[i];
                    list.Items.Add(package.Manifest?.Name ?? Path.GetFileName(package.Folder));
                    if (CanToggle(i) ? (staged != null && staged.TryGetValue(package.Manifest.Id, out bool pending)
                        ? pending && package.ReviewDigest != null : enabled.Contains(package.Manifest.Id)) : package.Enabled)
                        list.SetItemChecked(i, true);
                }
                if (packages.Length > 0) list.SelectedIndex = 0;
                else status.Text = "No plugin packages were found.";
                note.Text = (PluginHost.CatalogError ?? detectHint) + (PluginHost.UsePreferences ? "" : " Startup overrides are active.");
                apply.Enabled = PluginHost.UsePreferences && packages.Where((_, i) => CanToggle(i)).Any();
            }
            populating = true;
            Populate();
            populating = false;
            detect.Click += (_, _) =>
            {
                var staged = Enumerable.Range(0, packages.Length).Where(CanToggle)
                    .ToDictionary(i => packages[i].Manifest.Id, list.GetItemChecked);
                RefreshPlugins();
                populating = true;
                Populate(staged);
                populating = false;
            };
            dialog.FormClosing += (_, args) =>
            {
                if (dialog.DialogResult != DialogResult.OK) return;
                try
                {
                    PluginHost.SaveEnabled(Enumerable.Range(0, packages.Length).Where(CanToggle).Select(i => packages[i].Manifest.Id),
                        list.CheckedIndices.Cast<int>().Where(CanToggle).Select(i => packages[i].Manifest.Id));
                    RefreshPlugins();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
                {
                    args.Cancel = true;
                    MessageBox.Show(dialog, error.Message, "Could not save plugin settings", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            dialog.ShowDialog(this);
        }
    }
}
