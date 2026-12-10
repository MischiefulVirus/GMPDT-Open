// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone
{
    /// <summary>
    /// Avalonia parity for the WinForms <c>PluginUi.cs</c> trusted local plugin manager.
    /// Discovery, validation, enable/disable policy and the trusted settings file all come
    /// from the shared <see cref="PluginHost"/> in Core; this file only adds the portable UI
    /// and the hook surface the desktop root needs.
    ///
    /// Effect listings are refreshed with the catalog. Installing from an explicitly
    /// picked local folder still requires consent; folder drops are not install actions.
    /// </summary>
    public sealed partial class MainWindow
    {
        internal const string PluginManagerTitle = "GMPDT Plugins";
        internal const string PluginDetectHint =
            "Detect scans the plugins folder. Apply enables checked packages immediately.";
        internal const string PluginEnableConsent =
            "Trust and run this version of the plugin? Its code runs inside GMPDT with your account permissions. " +
            "Any changed package needs new approval. Disabling it prevents future loads; restart to end this session.";
        internal const string PluginInstallConsentFormat =
            "Install {0} ({1}) without enabling it? Review it in Manage Plugins before granting code your account permissions.";

        /// <summary>
        /// Raised after <see cref="RefreshPlugins"/> reloads the trusted catalog. The root
        /// uses this to rebuild the plugin menu, invalidate tab composites and audit the
        /// reload. This file never touches the menu or tabs itself.
        /// </summary>
        internal event Action PluginsRefreshed;

        /// <summary>
        /// Optional audited transport for "Open Plugins Folder" / "Plugin Development Guide".
        /// The argument is an absolute path to an existing plugins root or guide file. When
        /// null, the manager opens no process and only reports the path.
        /// </summary>
        internal Func<string, Task> PluginPathLauncher { get; set; }

        /// <summary>Production catalog/settings view used by the manager UI.</summary>
        internal sealed class PluginManagerContext
        {
            public Func<string> Root;
            public Func<bool> UsePreferences;
            public Func<IReadOnlyList<PluginHost.Package>> Packages;
            public Func<string> CatalogError;
            public Func<HashSet<string>> ReadEnabled;
            public Action RefreshCatalog;
            public Action<IEnumerable<string>, IEnumerable<string>> SaveEnabled;
        }

        private PluginManagerContext DefaultPluginManagerContext() => new()
        {
            Root = () => PluginHost.Root,
            UsePreferences = () => PluginHost.UsePreferences,
            Packages = () => PluginHost.Packages,
            CatalogError = () => PluginHost.CatalogError,
            ReadEnabled = () => PluginHost.ReadEnabled(),
            RefreshCatalog = RefreshPlugins,
            SaveEnabled = (displayed, enabled) => PluginHost.SaveEnabled(displayed, enabled),
        };

        // ------------------------------------------------------------ policy helpers

        /// <summary>WinForms gating: only preference-driven toggles for reviewable packages.</summary>
        internal static bool CanTogglePackage(PluginHost.Package package, bool usePreferences) =>
            usePreferences &&
            package != null &&
            !package.Status.StartsWith("Invalid package", StringComparison.Ordinal) &&
            !package.Status.StartsWith("Duplicate plugin", StringComparison.Ordinal);

        internal static string PluginPackageLabel(PluginHost.Package package) =>
            package?.Manifest?.Name ?? Path.GetFileName(package?.Folder ?? "");

        /// <summary>Same fields and order as the WinForms status box.</summary>
        internal static string DescribePluginPackage(PluginHost.Package package)
        {
            if (package == null) return "";
            return string.Join(Environment.NewLine, new[]
            {
                package.Manifest?.Id,
                package.Manifest?.Version,
                package.Status,
                package.Manifest?.Description,
                package.RenderError,
            }.Where(line => !string.IsNullOrEmpty(line)));
        }

        // ------------------------------------------------------------ refresh hook

        /// <summary>
        /// Reloads the trusted catalog and resets the repeat target if a plugin effect it
        /// pointed at changed. Raises <see cref="PluginsRefreshed"/>; the root owns menu
        /// insertion, tab invalidation and native audit in response.
        /// </summary>
        internal void RefreshPlugins()
        {
            PluginHost.Refresh();
            if (lastEffect?.PluginEffectId != null)
            {
                var previous = lastEffectValues;
                var found = Fx.FindEffect(lastEffect.Key);
                bool invalid = found == null || previous == null ||
                    found.Ps.Length != previous.Length ||
                    found.Ps.Where((parameter, index) => !Fx.IsValidParameter(parameter, previous[index])).Any();
                if (invalid)
                {
                    lastEffect = null;
                    lastEffectValues = null;
                }
                else
                {
                    lastEffect = found;
                }
                RepeatEffectStateChanged?.Invoke();
            }
            PluginsRefreshed?.Invoke();
        }

        private readonly List<object> pluginMenuEntries = new();

        private void SyncPluginEffectMenu()
        {
            var menu = this.FindControl<MenuItem>("EffectsMenu");
            if (menu == null) return;
            foreach (var previous in pluginMenuEntries) menu.Items.Remove(previous);
            pluginMenuEntries.Clear();
            pluginMenuEntries.AddRange(CreatePluginMenuItems());
            foreach (var item in pluginMenuEntries)
            {
                if (item is MenuItem row) row.Classes.Add("pluginEffectMenu");
                menu.Items.Add(item);
            }
        }

        // ------------------------------------------------------------ menu hook

        /// <summary>
        /// Builds the plugin portion of the Effects menu. Returns a separator followed by
        /// one submenu per loaded package that declares effects, if any.
        /// The root inserts these; this method never touches the live menu.
        /// </summary>
        internal IReadOnlyList<object> CreatePluginMenuItems()
        {
            var additions = new List<object>();
            foreach (var package in PluginHost.Packages.Where(item => item.Effects.Length > 0))
            {
                var plugin = new MenuItem
                {
                    Header = package.Manifest.Name,
                    Icon = OriginalMenuIcon(EditorIcons.Get("Plugin Category")),
                };
                foreach (var group in package.Effects.GroupBy(effect => effect.Cat).OrderBy(group => group.Key))
                {
                    var category = new MenuItem
                    {
                        Header = group.Key,
                        Icon = OriginalMenuIcon(EditorIcons.ForCategory(group.Key)),
                    };
                    foreach (var effect in group.OrderBy(effect => effect.Name))
                    {
                        var item = EffectItem(effect);
                        ToolTip.SetTip(item, effect.Description);
                        category.Items.Add(item);
                    }
                    plugin.Items.Add(category);
                }
                if (additions.Count == 0) additions.Add(new Separator());
                additions.Add(plugin);
            }

            return additions;
        }

        // ------------------------------------------------------------ install hook

        /// <summary>
        /// Parity for the WinForms DropPluginFolder flow: safe metadata inspection, explicit
        /// trust consent, then the trusted install/copy. Never runs without confirmation and
        /// never downloads or shells. Called by the root from its reviewed intake only.
        /// </summary>
        private async Task PickPluginFolderAsync(Window owner)
        {
            try
            {
                var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Install GMPDT plugin",
                    AllowMultiple = false,
                });
                if (folders.Count == 0 || windowClosed) return;
                using var folder = folders[0];
                if (folder.TryGetLocalPath() is { } path) await InstallPluginFolderAsync(path, owner);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(owner, "Could not install plugin", error.Message);
            }
        }

        internal async Task InstallPluginFolderAsync(string folder, Window owner = null)
        {
            if (windowClosed || string.IsNullOrWhiteSpace(folder)) return;
            try
            {
                var manifest = PluginHost.InspectFolder(folder);
                if (!await Dialogs.Confirm(owner ?? this, "Install GMPDT plugin",
                        string.Format(PluginInstallConsentFormat, manifest.Name, manifest.Id)))
                    return;
                if (windowClosed) return;

                RefreshPlugins();
                PluginHost.InstallFolder(folder, manifest);
                RefreshPlugins();

                await Dialogs.Info(owner ?? this, "Plugin installed",
                    "Installed, not enabled. Open Manage Plugins to review and enable this package.");
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(owner ?? this, "Could not install plugin", error.Message);
            }
        }

        // ------------------------------------------------------------ manager dialog

        internal Task ShowManagePluginsAsync() => ShowManagePluginsAsync(DefaultPluginManagerContext());

        internal async Task ShowManagePluginsAsync(PluginManagerContext context, Window owner = null)
        {
            if (windowClosed || context == null) return;
            bool usePreferences = context.UsePreferences();

            var window = new Window
            {
                Title = PluginManagerTitle,
                Width = 560,
                Height = 600,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };

            var path = new TextBox { IsReadOnly = true, Text = context.Root() ?? "" };
            AutomationProperties.SetName(path, "Plugins folder path");

            var rowsHost = new StackPanel { Spacing = 2 };
            var list = new ScrollViewer
            {
                Height = 150,
                Content = rowsHost,
            };

            var details = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 96,
            };
            AutomationProperties.SetName(details, "Plugin details");

            var detect = new Button { Content = "Detect Plugins", MinWidth = 110 };
            var open = new Button { Content = "Open Plugins Folder", MinWidth = 150 };
            var guide = new Button { Content = "Plugin Development Guide", MinWidth = 170 };
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { detect, open, guide },
            };

            var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11 };
            AutomationProperties.SetName(note, "Plugin note");

            var apply = new Button
            {
                Content = "Apply",
                MinWidth = 84,
                IsDefault = true,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var cancel = new Button
            {
                Content = "Cancel",
                MinWidth = 84,
                IsCancel = true,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children = { cancel, apply },
            };

            var body = new StackPanel { Spacing = 8, Margin = new Thickness(18) };
            body.Children.Add(new TextBlock { Text = "Folder", FontSize = 12 });
            body.Children.Add(path);
            body.Children.Add(new TextBlock { Text = "Packages", FontSize = 12 });
            body.Children.Add(list);
            body.Children.Add(new TextBlock { Text = "Details", FontSize = 12 });
            body.Children.Add(details);
            body.Children.Add(actions);
            body.Children.Add(note);
            body.Children.Add(buttons);
            window.Content = body;

            var packages = Array.Empty<PluginHost.Package>();
            var rows = new List<CheckBox>();
            var previous = new List<bool>();
            bool populating = false;

            bool CanToggle(int index) => CanTogglePackage(packages[index], usePreferences);

            void UpdateApplyState()
            {
                apply.IsEnabled = usePreferences &&
                    Enumerable.Range(0, packages.Length).Any(CanToggle);
            }

            void ShowDetails(int index)
            {
                if (index < 0 || index >= packages.Length) { details.Text = ""; return; }
                details.Text = DescribePluginPackage(packages[index]);
            }

            void Populate(Dictionary<string, bool> staged = null)
            {
                packages = context.Packages().ToArray();
                var enabled = packages
                    .Where(package => package.Enabled && package.Manifest != null)
                    .Select(package => package.Manifest.Id)
                    .ToHashSet(StringComparer.Ordinal);
                if (usePreferences)
                {
                    try
                    {
                        var stored = context.ReadEnabled?.Invoke();
                        if (stored != null) enabled = stored;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                        JsonException or InvalidDataException)
                    {
                    }
                }

                populating = true;
                rowsHost.Children.Clear();
                rows.Clear();
                previous.Clear();
                for (int i = 0; i < packages.Length; i++)
                {
                    var package = packages[i];
                    int index = i;
                    bool canToggle = CanToggle(i);
                    string id = package.Manifest?.Id;
                    bool isChecked;
                    if (canToggle && id != null)
                        isChecked = staged != null && staged.TryGetValue(id, out bool pending)
                            ? pending && package.ReviewDigest != null
                            : enabled.Contains(id);
                    else
                        isChecked = package.Enabled;

                    var box = new CheckBox
                    {
                        Content = PluginPackageLabel(package),
                        IsChecked = isChecked,
                        Tag = index,
                    };
                    AutomationProperties.SetName(box, PluginPackageLabel(package));
                    box.Click += (_, _) => OnRowClicked(box, index);
                    rows.Add(box);
                    previous.Add(isChecked);
                    rowsHost.Children.Add(box);
                }
                populating = false;

                if (packages.Length > 0) ShowDetails(0);
                else details.Text = "No plugin packages were found.";

                note.Text = (context.CatalogError() ?? PluginDetectHint) +
                    (usePreferences ? "" : " Startup overrides are active.");
                UpdateApplyState();
            }

            async void OnRowClicked(CheckBox box, int index)
            {
                if (populating) return;
                ShowDetails(index);
                bool newValue = box.IsChecked == true;
                bool oldValue = previous[index];

                void Revert()
                {
                    populating = true;
                    box.IsChecked = oldValue;
                    populating = false;
                    previous[index] = oldValue;
                    UpdateApplyState();
                }

                if (!CanToggle(index))
                {
                    Revert();
                    return;
                }
                if (newValue && !oldValue)
                {
                    var reviewed = packages[index];
                    try
                    {
                        string digest = PluginHost.Review(reviewed);
                        if (!await Dialogs.Confirm(window, "Enable plugin", PluginEnableConsent +
                            Environment.NewLine + reviewed.Manifest.Name + " " + reviewed.Manifest.Version + " (" + reviewed.Manifest.Id + ")"))
                        {
                            Revert();
                            return;
                        }
                        reviewed.ReviewDigest = digest;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                    {
                        Revert();
                        await Dialogs.Info(window, "Could not review plugin", error.Message);
                        return;
                    }
                }
                previous[index] = newValue;
                UpdateApplyState();
            }

            Dictionary<string, bool> CollectStaged()
            {
                var staged = new Dictionary<string, bool>(StringComparer.Ordinal);
                for (int i = 0; i < packages.Length; i++)
                {
                    string id = packages[i].Manifest?.Id;
                    if (id != null && CanToggle(i)) staged[id] = rows[i].IsChecked == true;
                }
                return staged;
            }

            detect.Click += (_, _) =>
            {
                var staged = CollectStaged();
                context.RefreshCatalog();
                Populate(staged);
            };

            open.Click += async (_, _) =>
            {
                try
                {
                    string root = context.Root();
                    Directory.CreateDirectory(root);
                    if (PluginPathLauncher != null) await PluginPathLauncher(root);
                    else await Dialogs.Info(window, "Plugins folder",
                        root + Environment.NewLine + Environment.NewLine +
                        "Open this folder from your file manager to add trusted plugins.");
                }
                catch (Exception error)
                {
                    if (!windowClosed) await Dialogs.Info(window, "Could not open plugins folder", error.Message);
                }
            };

            guide.Click += async (_, _) =>
            {
                try
                {
                    string file = Path.Combine(AppContext.BaseDirectory, "PAINTCLONE-PLUGIN-SDK.md");
                    if (PluginPathLauncher != null) await PluginPathLauncher(file);
                    else await Dialogs.Info(window, "Plugin Development Guide",
                        file + Environment.NewLine + Environment.NewLine +
                        (File.Exists(file) ? "Open this file to read the SDK guide." : "The SDK guide is not installed."));
                }
                catch (Exception error)
                {
                    if (!windowClosed) await Dialogs.Info(window, "Could not open plugin guide", error.Message);
                }
            };

            cancel.Click += (_, _) => window.Close();

            apply.Click += async (_, _) =>
            {
                try
                {
                    context.SaveEnabled(DisplayedIds(), CheckedIds());
                    context.RefreshCatalog();
                    window.Close();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                {
                    await Dialogs.Info(window, "Could not save plugin settings", error.Message);
                }

                IEnumerable<string> DisplayedIds() => Enumerable.Range(0, packages.Length)
                    .Where(CanToggle).Where(i => packages[i].Manifest != null)
                    .Select(i => packages[i].Manifest.Id);
                IEnumerable<string> CheckedIds() => Enumerable.Range(0, packages.Length)
                    .Where(CanToggle).Where(i => packages[i].Manifest != null && previous[i] && rows[i].IsChecked == true)
                    .Select(i => packages[i].Manifest.Id);
            };

            populating = true;
            Populate();
            populating = false;
            DragDrop.SetAllowDrop(window, true);
            window.AddHandler(DragDrop.DragEnterEvent, (_, e) =>
            {
                e.DragEffects = HasFileDropPayload(e.DataTransfer) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            });
            window.AddHandler(DragDrop.DragOverEvent, (_, e) =>
            {
                e.DragEffects = HasFileDropPayload(e.DataTransfer) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            });
            window.AddHandler(DragDrop.DropEvent, async (_, e) =>
            {
                e.Handled = true;
                string[] folders = GetLocalDropPaths(e.DataTransfer)
                    .Where(IsDroppedPluginFolder)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                e.DragEffects = folders.Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
                if (folders.Length == 0) return;
                await Task.Yield();
                foreach (string folder in folders)
                {
                    await InstallPluginFolderAsync(folder, window);
                    Populate(CollectStaged());
                }
            });
            await window.ShowDialog(owner ?? this);
        }
    }
}
