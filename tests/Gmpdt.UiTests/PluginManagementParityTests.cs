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
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

/// <summary>
/// Exercises the Avalonia plugin manager against the shared trusted <see cref="PluginHost"/>
/// catalog. Every case uses temp folders that contain only controlled manifest metadata
/// (and, for the install path checks, an empty placeholder DLL used solely for the
/// existence check). No real plugin binary is ever loaded: packages stay disabled, or the
/// install is blocked before the copy, so the catalog never reaches LoadPackage.
/// </summary>
public class PluginManagementParityTests
{
    // ------------------------------------------------------------------ listing

    [AvaloniaFact]
    public void CatalogListing_PreservesStatus_Details_And_DisablesApplyOnOverrides()
    {
        var root = NewTempRoot();
        try
        {
            WriteManifest(root, "a", "demo.one", name: "Demo One", version: "2.3.0",
                description: "Adds one thing");
            WriteRaw(root, "broken", "{ this is not json");
            WriteManifest(root, "dup1", "dup.plugin", name: "Dup A");
            WriteManifest(root, "dup2", "dup.plugin", name: "Dup B");
            LoadRoot(root);

            using var session = new Session();
            var task = session.Window.ShowManagePluginsAsync(Context(usePreferences: false, refresh: RefreshCatalog));
            var dialog = PumpForDialog(session.Window, MainWindow.PluginManagerTitle);

            Assert.Equal(root, TextBoxByName(dialog, "Plugins folder path").Text);
            Assert.Equal(4, DialogCheckBoxes(dialog).Count());

            ClickRow(CheckBoxByName(dialog, "Demo One"));
            var details = TextBoxByName(dialog, "Plugin details").Text;
            Assert.Contains("demo.one", details);
            Assert.Contains("2.3.0", details);
            Assert.Contains("Disabled", details);
            Assert.Contains("Adds one thing", details);

            ClickRow(CheckBoxByName(dialog, "broken"));
            Assert.Contains("Invalid package", TextBoxByName(dialog, "Plugin details").Text);

            ClickRow(CheckBoxByName(dialog, "Dup A"));
            Assert.Contains("Duplicate plugin ID", TextBoxByName(dialog, "Plugin details").Text);

            Assert.Contains("Startup overrides are active.", TextBlockByName(dialog, "Plugin note").Text);
            Assert.False(ButtonByContent(dialog, "Apply").IsEnabled);

            Click(dialog, "Cancel");
            PumpUntil(() => task.IsCompleted, "closing the manager should complete the dialog task");
        }
        finally
        {
            ResetCatalog();
            Cleanup(root);
        }
    }

    [AvaloniaFact]
    public void DetectPlugins_ReloadsCatalog_AndKeepsStagedChecks()
    {
        var root = NewTempRoot();
        try
        {
            WriteManifest(root, "one", "demo.one", name: "Demo One");
            LoadRoot(root);

            using var session = new Session();
            bool refreshed = false;
            var task = session.Window.ShowManagePluginsAsync(Context(usePreferences: true,
                refresh: () => { PluginHost.Refresh(); refreshed = true; }));
            var dialog = PumpForDialog(session.Window, MainWindow.PluginManagerTitle);

            var one = CheckBoxByName(dialog, "Demo One");
            Assert.False(one.IsChecked);

            // Trusting the first package requires an explicit consent prompt.
            one.IsChecked = true;
            ClickRow(one);
            Click(PumpForDialog(dialog, "Enable plugin"), "OK");
            PumpUntil(() => ButtonByContent(dialog, "Apply").IsEnabled, "apply should stay available");

            // A newly detected package appears while the staged check survives.
            WriteManifest(root, "two", "demo.two", name: "Demo Two");
            Click(dialog, "Detect Plugins");
            PumpUntil(() => DialogCheckBoxes(dialog).Count() == 2, "detect should reload the catalog");

            Assert.True(refreshed);
            Assert.True(CheckBoxByName(dialog, "Demo One").IsChecked);
            Assert.False(CheckBoxByName(dialog, "Demo Two").IsChecked);

            Click(dialog, "Cancel");
            PumpUntil(() => task.IsCompleted, "detect then cancel should complete");
        }
        finally
        {
            ResetCatalog();
            Cleanup(root);
        }
    }

    [AvaloniaFact]
    public void DetectDropsAStagedEnableWhenItsReviewedFilesChange()
    {
        var root = NewTempRoot();
        try
        {
            WriteManifest(root, "one", "demo.one", name: "One");
            LoadRoot(root);
            var context = Context(usePreferences: true, refresh: () =>
            {
                PluginHost.Refresh();
                var current = Assert.Single(PluginHost.Packages);
                current.ReviewDigest = PluginHost.Review(current); // Another review, not a saved enable.
            });
            using var session = new Session();
            var task = session.Window.ShowManagePluginsAsync(context);
            var dialog = PumpForDialog(session.Window, MainWindow.PluginManagerTitle);
            var first = CheckBoxByName(dialog, "One");
            first.IsChecked = true;
            ClickRow(first);
            Click(PumpForDialog(dialog, "Enable plugin"), "OK");
            PumpUntil(() => ButtonByContent(dialog, "Apply").IsEnabled, "consent should stage an edit");

            File.WriteAllText(Path.Combine(root, "one", "readme.txt"), "updated documentation");
            Click(dialog, "Detect Plugins");
            Assert.False(CheckBoxByName(dialog, "One").IsChecked);
            Assert.False(ButtonByContent(dialog, "Apply").IsEnabled);
            Assert.False(File.Exists(Path.Combine(root, "enabled.json")));
            Click(dialog, "Cancel");
            PumpUntil(() => task.IsCompleted, "cancel should close the manager");
        }
        finally { ResetCatalog(); Cleanup(root); }
    }

    [AvaloniaFact]
    public void DetectRereadsUntouchedRowsAndApplyOnlySavesExplicitChanges()
    {
        var root = NewTempRoot();
        try
        {
            WriteManifest(root, "one", "demo.one", name: "One");
            WriteManifest(root, "two", "demo.two", name: "Two");
            WriteManifest(root, "three", "demo.three", name: "Three");
            LoadRoot(root);

            // Model two normal editor windows, without granting or running any code.
            var enabled = new HashSet<string>(StringComparer.Ordinal) { "demo.one", "demo.two" };
            var context = Context(usePreferences: true, refresh: () => { });
            context.ReadEnabled = () => new HashSet<string>(enabled, StringComparer.Ordinal);
            IReadOnlyDictionary<string, string> saved = null;
            context.SaveEdits = edits => saved = new Dictionary<string, string>(edits);
            using var session = new Session();
            var task = session.Window.ShowManagePluginsAsync(context);
            var dialog = PumpForDialog(session.Window, MainWindow.PluginManagerTitle);
            Assert.False(ButtonByContent(dialog, "Apply").IsEnabled);

            var first = CheckBoxByName(dialog, "One");
            first.IsChecked = false;
            ClickRow(first);
            enabled.Remove("demo.two");
            enabled.Add("demo.three");
            Click(dialog, "Detect Plugins");

            Assert.False(CheckBoxByName(dialog, "One").IsChecked);
            Assert.False(CheckBoxByName(dialog, "Two").IsChecked);
            Assert.True(CheckBoxByName(dialog, "Three").IsChecked);
            Click(dialog, "Apply");
            PumpUntil(() => task.IsCompleted, "apply should save the explicit edit");
            var change = Assert.Single(saved);
            Assert.Equal("demo.one", change.Key);
            Assert.Null(change.Value);
        }
        finally { ResetCatalog(); Cleanup(root); }
    }

    // ------------------------------------------------------------------ policy

    [AvaloniaFact]
    public void Enabling_A_Trusted_Package_Requires_Consent_And_Persists_In_Preferences_Scope()
    {
        var root = NewTempRoot();
        try
        {
            WriteManifest(root, "one", "demo.one", name: "Demo One");
            LoadRoot(root);

            using var session = new Session();
            // Reload is intentionally suppressed here: persisting the trusted choice must
            // not reach LoadPackage, which would need a real plugin binary (out of scope).
            var task = session.Window.ShowManagePluginsAsync(Context(usePreferences: true,
                refresh: () => { }));
            var dialog = PumpForDialog(session.Window, MainWindow.PluginManagerTitle);

            var box = CheckBoxByName(dialog, "Demo One");
            box.IsChecked = true;
            ClickRow(box);

            var consent = PumpForDialog(dialog, "Enable plugin");
            Assert.Contains("trust", DialogText(consent).ToLowerInvariant());
            Assert.Contains("permissions", DialogText(consent).ToLowerInvariant());
            Click(consent, "OK");
            PumpUntil(() => box.IsChecked == true, "accepted consent keeps the box checked");

            Click(dialog, "Apply");
            PumpUntil(() => task.IsCompleted, "apply should save and close the manager");

            Assert.True(File.Exists(Path.Combine(root, "enabled.json")));
            Assert.Contains("demo.one", PluginHost.ReadEnabled());
            // No binary was loaded; the metadata-only package is still just disabled.
            Assert.Equal("Disabled", Assert.Single(PluginHost.Packages).Status);
        }
        finally
        {
            ResetCatalog();
            Cleanup(root);
        }
    }

    [AvaloniaFact]
    public void Declining_Consent_Reverts_The_Checkbox()
    {
        var root = NewTempRoot();
        try
        {
            WriteManifest(root, "one", "demo.one", name: "Demo One");
            LoadRoot(root);

            using var session = new Session();
            var task = session.Window.ShowManagePluginsAsync(Context(usePreferences: true, refresh: () => { }));
            var dialog = PumpForDialog(session.Window, MainWindow.PluginManagerTitle);

            var box = CheckBoxByName(dialog, "Demo One");
            box.IsChecked = true;
            ClickRow(box);
            Click(PumpForDialog(dialog, "Enable plugin"), "Cancel");
            PumpUntil(() => box.IsChecked == false, "declined consent must revert the checkbox");

            Assert.False(box.IsChecked);
            Assert.False(File.Exists(Path.Combine(root, "enabled.json")));

            Click(dialog, "Cancel");
            PumpUntil(() => task.IsCompleted, "cancel should close the manager");
        }
        finally
        {
            ResetCatalog();
            Cleanup(root);
        }
    }

    [AvaloniaFact]
    public void Invalid_And_Duplicate_Packages_Cannot_Be_Enabled_Even_When_Preferences_Are_On()
    {
        var root = NewTempRoot();
        try
        {
            WriteRaw(root, "broken", "{ nope");
            WriteManifest(root, "dup1", "dup.plugin", name: "Dup A");
            WriteManifest(root, "dup2", "dup.plugin", name: "Dup B");
            LoadRoot(root);

            using var session = new Session();
            var task = session.Window.ShowManagePluginsAsync(Context(usePreferences: true, refresh: () => { }));
            var dialog = PumpForDialog(session.Window, MainWindow.PluginManagerTitle);

            var broken = CheckBoxByName(dialog, "broken");
            broken.IsChecked = true;
            ClickRow(broken);
            Assert.False(broken.IsChecked);
            Assert.DoesNotContain(dialog.OwnedWindows, window => window.Title == "Enable plugin");

            var duplicate = CheckBoxByName(dialog, "Dup A");
            duplicate.IsChecked = true;
            ClickRow(duplicate);
            Assert.False(duplicate.IsChecked);
            Assert.DoesNotContain(dialog.OwnedWindows, window => window.Title == "Enable plugin");

            Assert.False(ButtonByContent(dialog, "Apply").IsEnabled);

            Click(dialog, "Cancel");
            PumpUntil(() => task.IsCompleted, "cancel should close the manager");
        }
        finally
        {
            ResetCatalog();
            Cleanup(root);
        }
    }

    // ------------------------------------------------------------------ hooks

    [AvaloniaFact]
    public void RefreshPlugins_RaisesTheRootHook_AndReloadsMetadata()
    {
        var root = NewTempRoot();
        try
        {
            LoadRoot(root);
            using var session = new Session();

            int fired = 0;
            session.Window.PluginsRefreshed += () => fired++;

            WriteManifest(root, "one", "demo.one", name: "Demo One");
            session.Window.RefreshPlugins();

            Assert.Equal(1, fired);
            Assert.Equal("demo.one", Assert.Single(PluginHost.Packages).Manifest.Id);
            Assert.Empty(PluginHost.Effects);
        }
        finally
        {
            ResetCatalog();
            Cleanup(root);
        }
    }

    [AvaloniaFact]
    public void EmptyCatalog_Does_Not_Add_Management_To_The_Effects_Menu()
    {
        var root = NewTempRoot();
        try
        {
            LoadRoot(root);
            using var session = new Session();

            var items = session.Window.CreatePluginMenuItems();

            Assert.Empty(items);
        }
        finally
        {
            ResetCatalog();
            Cleanup(root);
        }
    }

    // ------------------------------------------------------------------ install

    [AvaloniaFact]
    public void InstallWithoutManifest_ShowsClearError_AndLeavesFoldersUntouched()
    {
        var root = NewTempRoot();
        var source = NewTempRoot();
        try
        {
            LoadRoot(root);
            using var session = new Session();

            var task = session.Window.InstallPluginFolderAsync(source);
            var info = PumpForDialog(session.Window, "Could not install plugin");
            Assert.False(string.IsNullOrWhiteSpace(DialogText(info)));
            Click(info, "OK");
            PumpUntil(() => task.IsCompleted, "missing manifest should surface an error and finish");

            Assert.Empty(Directory.GetFileSystemEntries(source));
            Assert.Empty(Directory.GetFileSystemEntries(root));
            Assert.Empty(PluginHost.Packages);
        }
        finally
        {
            ResetCatalog();
            Cleanup(source);
            Cleanup(root);
        }
    }

    [AvaloniaFact]
    public void Install_Requires_Consent_Then_The_Preferences_Guard_Blocks_Any_Folder_Change()
    {
        var root = NewTempRoot();
        var source = NewTempRoot();
        try
        {
            string package = Path.Combine(source, "pkg");
            WriteManifest(source, "pkg", "demo.install", name: "Install Me");
            // Placeholder only: InspectFolder checks the DLL exists; it is never loaded
            // because the override guard blocks the copy before any install happens.
            File.WriteAllText(Path.Combine(package, "Plugin.dll"), "");

            LoadRoot(root);
            using var session = new Session();

            var task = session.Window.InstallPluginFolderAsync(package);
            var consent = PumpForDialog(session.Window, "Install GMPDT plugin");
            var text = DialogText(consent);
            Assert.Contains("without enabling", text);
            Assert.Contains("permissions", text.ToLowerInvariant());
            Click(consent, "OK");

            var info = PumpForDialog(session.Window, "Could not install plugin");
            Assert.Contains("Open GMPDT normally to install plugins.", DialogText(info));
            Click(info, "OK");
            PumpUntil(() => task.IsCompleted, "override guard should abort the install");

            Assert.False(Directory.Exists(Path.Combine(root, "demo.install")));
            Assert.Empty(Directory.GetFileSystemEntries(root));
            Assert.True(File.Exists(Path.Combine(package, "plugin.json")));
            Assert.True(File.Exists(Path.Combine(package, "Plugin.dll")));
        }
        finally
        {
            ResetCatalog();
            Cleanup(source);
            Cleanup(root);
        }
    }

    [AvaloniaFact]
    public void InstallCancelled_At_Consent_Leaves_Folders_Untouched()
    {
        var root = NewTempRoot();
        var source = NewTempRoot();
        try
        {
            string package = Path.Combine(source, "pkg");
            WriteManifest(source, "pkg", "demo.install", name: "Install Me");
            File.WriteAllText(Path.Combine(package, "Plugin.dll"), "");

            LoadRoot(root);
            using var session = new Session();

            var task = session.Window.InstallPluginFolderAsync(package);
            Click(PumpForDialog(session.Window, "Install GMPDT plugin"), "Cancel");
            PumpUntil(() => task.IsCompleted, "declining install should finish without side effects");

            Assert.Empty(Directory.GetFileSystemEntries(root));
            Assert.True(File.Exists(Path.Combine(package, "plugin.json")));
        }
        finally
        {
            ResetCatalog();
            Cleanup(source);
            Cleanup(root);
        }
    }

    // ------------------------------------------------------------------ infrastructure

    private static MainWindow.PluginManagerContext Context(bool usePreferences, Action refresh) => new()
    {
        Root = () => PluginHost.Root,
        UsePreferences = () => usePreferences,
        Packages = () => PluginHost.Packages,
        CatalogError = () => PluginHost.CatalogError,
        ReadEnabled = () => PluginHost.ReadEnabled(),
        RefreshCatalog = refresh,
        SaveEdits = PluginHost.SaveApprovalEdits,
    };

    private static void RefreshCatalog() => PluginHost.Refresh();

    private static void LoadRoot(string root) =>
        PluginHost.Load(root, false, new HashSet<string>(StringComparer.Ordinal));

    private static void ResetCatalog() =>
        PluginHost.Load(Path.Combine(Path.GetTempPath(), "gmpdt-plugin-reset-" + Guid.NewGuid().ToString("N")),
            true, new HashSet<string>(StringComparer.Ordinal));

    private static string NewTempRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-plugins-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Cleanup(string root)
    {
        try { if (Directory.Exists(root)) Directory.Delete(root, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void WriteManifest(string root, string folder, string id, string name = null,
        string version = "1.0.0", string assembly = "Plugin.dll", string description = "Test package",
        int apiVersion = 1)
    {
        string directory = Path.Combine(root, folder);
        Directory.CreateDirectory(directory);
        var manifest = new Dictionary<string, object>
        {
            ["id"] = id,
            ["name"] = name ?? id,
            ["version"] = version,
            ["apiVersion"] = apiVersion,
            ["assembly"] = assembly,
            ["entryType"] = "Gmpdt.Test.Plugin",
            ["description"] = description,
        };
        File.WriteAllText(Path.Combine(directory, "plugin.json"), JsonSerializer.Serialize(manifest));
        File.WriteAllBytes(Path.Combine(directory, assembly), Array.Empty<byte>()); // Inert data; no plugin code.
    }

    private static void WriteRaw(string root, string folder, string json)
    {
        string directory = Path.Combine(root, folder);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "plugin.json"), json);
    }

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; }

        internal Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame().Dispose();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            int count = Execute(Window, "get_state").GetProperty("tabs").GetArrayLength();
            for (int index = count - 1; index >= 0; index--)
                Execute(Window, "close_tab", new { index, discard = true });
            Window.Close();
        }
    }

    private static IEnumerable<CheckBox> DialogCheckBoxes(Window dialog) =>
        dialog.GetVisualDescendants().OfType<CheckBox>();

    private static CheckBox CheckBoxByName(Window dialog, string name) =>
        DialogCheckBoxes(dialog).Single(box => AutomationProperties.GetName(box) == name);

    private static TextBox TextBoxByName(Window dialog, string name) =>
        dialog.GetVisualDescendants().OfType<TextBox>()
            .Single(box => AutomationProperties.GetName(box) == name);

    private static TextBlock TextBlockByName(Window dialog, string name) =>
        dialog.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => AutomationProperties.GetName(block) == name);

    private static Button ButtonByContent(Window dialog, string content) =>
        dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, content));

    private static string DialogText(Window dialog) => string.Join(Environment.NewLine,
        dialog.GetVisualDescendants().OfType<TextBlock>()
            .Select(block => block.Text)
            .Where(text => !string.IsNullOrEmpty(text)));

    private static void ClickRow(CheckBox box)
    {
        box.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window dialog, string label)
    {
        ButtonByContent(dialog, label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static Window PumpForDialog(Window window, string title)
    {
        Window found = null;
        PumpUntil(() =>
        {
            found = window.OwnedWindows.FirstOrDefault(candidate => candidate.Title == title);
            return found != null;
        }, $"dialog '{title}' should open");
        return found;
    }

    private static void PumpUntil(Func<bool> condition, string message, int timeoutMilliseconds = 8000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < timeoutMilliseconds)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), message);
    }

    private static JsonElement Execute(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));
}
