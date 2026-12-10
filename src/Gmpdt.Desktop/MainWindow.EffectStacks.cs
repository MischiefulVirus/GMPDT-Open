// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static readonly FilePickerFileType EffectRecipeFileType = new("GMPDT effect recipe")
    {
        Patterns = new[] { "*.gmpfx", "*.GMPFX" },
    };

    private async void OnEditLayerEffectStack(object sender, RoutedEventArgs e) => await EditLayerEffectStack();

    internal async Task EditLayerEffectStack()
    {
        if (doc?.Layers.Count is not > 0) return;
        EndInteractions();
        FinishCanvasDraft();
        var tab = activeTab;
        var document = tab?.Document;
        var layer = document?.Active;
        if (layer == null || layer.Settings.Adjustment != null || layer.HasClippedCoverage) return;
        int layerIndex = document.Cur;
        int previewWidth = document.W, previewHeight = document.H;
        var snapshot = document.Hist[document.HI];
        var previous = layer.Settings.EffectStack;
        var recipeEffects = AdjustmentChoices().Where(effect => effect.PluginEffectId == null).ToArray();
        var entries = previous?.Steps.ToList() ?? new List<LayerEffectStep>();
        if (previous == null && layer.Settings.LayerEffect is { } legacy)
        {
            var legacyStep = LayerEffectStep.FromAdjustment(legacy, 0);
            if (!legacyStep.IsValid())
            {
                await Dialogs.Info(this, "Layer Effect Stack",
                    "This layer has a legacy effect that cannot be converted to a recipe. Remove it or edit it with the single-effect command.");
                return;
            }
            entries.Add(legacyStep);
        }

        var window = new Window
        {
            Title = "Layer Effect Stack",
            Width = 560, Height = 430, MinWidth = 460, MinHeight = 380,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var name = new TextBox { Text = previous?.Name ?? "Custom Effects", MaxLength = EffectRecipe.MaximumNameLength };
        AutomationProperties.SetName(name, "Recipe name");
        var list = new ListBox();
        AutomationProperties.SetName(list, "Effect steps");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var preview = new CheckBox { Content = "Preview on canvas", IsChecked = true };
        var previewStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var add = new Button { Content = "Add Effect" };
        var edit = new Button { Content = "Edit Parameters" };
        var toggle = new Button { Content = "Toggle Effect" };
        var remove = new Button { Content = "Remove" };
        var up = new Button { Content = "Move Up" };
        var down = new Button { Content = "Move Down" };
        var vhs = new Button { Content = "Load VHS Cover" };
        var open = new Button { Content = "Open Recipe…" };
        var save = new Button { Content = "Save Recipe…" };
        var apply = new Button { Content = "Apply", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        bool accepted = false, busy = false, opened = false, closed = false, rendering = false;
        int previewRevision = 0;
        CancellationTokenSource previewCancellation = null;
        int[] previewSource = null;
        EffectRecipe parameterPreview = null;
        var originalEntries = entries.ToArray();
        string originalName = name.Text;

        EffectRecipe CurrentRecipe() => new(EffectRecipe.CurrentVersion, (name.Text ?? "").Trim(), entries.ToImmutableArray());

        void UpdateButtons()
        {
            int selected = list.SelectedIndex;
            var step = selected >= 0 && selected < entries.Count ? entries[selected] : null;
            add.IsEnabled = !busy && entries.Count < EffectRecipe.MaximumSteps;
            edit.IsEnabled = !busy && step?.Resolve()?.Ps.Length > 0;
            toggle.IsEnabled = remove.IsEnabled = !busy && step != null;
            up.IsEnabled = !busy && selected > 0;
            down.IsEnabled = !busy && selected >= 0 && selected + 1 < entries.Count;
            vhs.IsEnabled = open.IsEnabled = !busy;
            save.IsEnabled = !busy && entries.Count > 0;
            apply.IsEnabled = !busy;
        }

        bool PreviewTargetIsCurrent() =>
            EffectTargetIsCurrent(tab, document, layer, layerIndex, previewWidth, previewHeight, snapshot);

        void ClearStackPreview(string message)
        {
            view.ClearEditFrame();
            previewStatus.Text = message;
        }

        void OnPreviewDocumentChanged()
        {
            if (closed || PreviewTargetIsCurrent()) return;
            previewRevision++;
            previewCancellation?.Cancel();
            ClearStackPreview("The preview target changed.");
        }

        EffectRecipe PreviewRecipe() => parameterPreview ?? CurrentRecipe() with { Name = "Preview" };

        bool CanRenderPreview()
        {
            if (closed) return false;
            if (preview.IsChecked != true)
            {
                ClearStackPreview("Showing the layer before these edits.");
                return false;
            }
            if (!PreviewTargetIsCurrent())
            {
                ClearStackPreview("The preview target changed.");
                return false;
            }
            if ((long)previewWidth * previewHeight > 4_194_304)
            {
                ClearStackPreview("Live stack preview is limited to canvases up to 4 MP.");
                return false;
            }
            var recipe = PreviewRecipe();
            if (!recipe.Steps.IsEmpty && !recipe.IsValid())
            {
                ClearStackPreview("Preview unavailable: invalid effect settings.");
                return false;
            }
            return true;
        }

        // Keep the last valid overlay until the latest staged settings are ready.
        // Off, invalid, stale target, current failure, and close clear it immediately.
        async void QueuePreview()
        {
            previewRevision++;
            previewCancellation?.Cancel();
            if (!opened || !CanRenderPreview() || rendering) return;
            rendering = true;
            try
            {
                while (CanRenderPreview())
                {
                    int revision = previewRevision;
                    var recipe = PreviewRecipe();
                    previewStatus.Text = "Rendering stack preview…";
                    previewSource ??= Px.Get(layer.Bmp);
                    var source = previewSource;
                    var width = previewWidth;
                    var height = previewHeight;
                    using var work = new CancellationTokenSource();
                    previewCancellation = work;
                    int[] pixels;
                    try
                    {
                        pixels = await Task.Run(() => recipe.Steps.IsEmpty ? source :
                            recipe.RenderBackground(source, width, height, work.Token), work.Token);
                    }
                    catch (OperationCanceledException) when (work.IsCancellationRequested) { continue; }
                    catch (Exception) when (revision != previewRevision) { continue; }
                    finally { previewCancellation = null; }
                    if (closed) return;
                    if (revision != previewRevision) continue;
                    if (!CanRenderPreview()) return;
                    ShowEffectPreviewFrame(document, layer, pixels, width, height, pixelsIncludeLayerEffects: true);
                    previewStatus.Text = "Preview ready";
                    return;
                }
            }
            catch (Exception error)
            {
                if (!closed) ClearStackPreview("Preview unavailable: " + error.Message);
            }
            finally { rendering = false; }
        }

        void Refresh(int selected)
        {
            list.ItemsSource = entries.Select((step, i) =>
                $"{i + 1}. {step.Resolve()?.Name ?? step.Effect}{(step.Enabled ? "" : " (disabled)")}").ToArray();
            list.SelectedIndex = entries.Count == 0 ? -1 : Math.Clamp(selected, 0, entries.Count - 1);
            UpdateButtons();
            QueuePreview();
        }

        void LoadRecipe(EffectRecipe recipe)
        {
            name.Text = recipe.Name;
            entries = recipe.Steps.ToList();
            Refresh(0);
            status.Text = "Recipe loaded into the editor. Apply to update the layer.";
        }

        void Move(int direction)
        {
            int index = list.SelectedIndex, next = index + direction;
            if (index < 0 || next < 0 || next >= entries.Count) return;
            (entries[index], entries[next]) = (entries[next], entries[index]);
            Refresh(next);
        }

        async Task Configure(bool existing)
        {
            int selected = list.SelectedIndex;
            var step = existing && selected >= 0 && selected < entries.Count ? entries[selected] : null;
            if (busy || (existing && step == null) || (!existing && entries.Count >= EffectRecipe.MaximumSteps)) return;
            int seed = step?.Seed ?? Random.Shared.Next();
            LayerEffectStep Replacement(LiveAdjustment settings) =>
                LayerEffectStep.FromAdjustment(settings, seed) with { Enabled = step?.Enabled ?? true };
            void PreviewParameters(LiveAdjustment settings)
            {
                var pending = Replacement(settings);
                var steps = entries.ToImmutableArray();
                steps = step == null ? steps.Add(pending) : steps.SetItem(selected, pending);
                parameterPreview = new(EffectRecipe.CurrentVersion, "Preview", steps);
                QueuePreview();
            }
            busy = true;
            UpdateButtons();
            try
            {
                var result = await ChooseAdjustment("Add effect to stack",
                    step == null ? null : new LiveAdjustment(step.Effect, step.Values.ToArray()),
                    "Outer Glow", window, recipeEffects, step?.Resolve(), PreviewParameters);
                parameterPreview = null;
                if (result == null) { QueuePreview(); return; }
                var replacement = Replacement(result);
                if (!replacement.IsValid()) { QueuePreview(); return; }
                if (step != null) entries[selected] = replacement;
                else { entries.Add(replacement); selected = entries.Count - 1; }
                Refresh(selected);
            }
            finally { parameterPreview = null; busy = false; UpdateButtons(); }
        }

        async Task UseRecipeFile(bool writing)
        {
            if (busy) return;
            busy = true;
            UpdateButtons();
            try
            {
                if (writing)
                {
                    using var bytes = new MemoryStream();
                    var recipe = CurrentRecipe();
                    recipe.Write(bytes);
                    using var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = "Save new GMPDT effect recipe",
                        SuggestedFileName = LayerOutputFileStem(recipe.Name),
                        DefaultExtension = "gmpfx",
                        FileTypeChoices = new[] { EffectRecipeFileType },
                        ShowOverwritePrompt = false,
                    });
                    if (file == null) return;
                    string path = file.TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
                    if (Path.GetExtension(path).Length == 0) path += ".gmpfx";
                    if (!path.EndsWith(".gmpfx", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Choose a file ending in .gmpfx.");
                    await Task.Run(() =>
                    {
                        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        bytes.WriteTo(output);
                    });
                    status.Text = "Saved " + Path.GetFileName(path) + ".";
                }
                else
                {
                    var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = "Open GMPDT effect recipe", AllowMultiple = false,
                        FileTypeFilter = new[] { EffectRecipeFileType },
                    });
                    if (files.Count == 0) return;
                    using var file = files[0];
                    using var stream = await file.OpenReadAsync();
                    LoadRecipe(await Task.Run(() => EffectRecipe.Read(stream)));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
            { status.Text = error.Message; }
            finally { busy = false; UpdateButtons(); }
        }

        list.SelectionChanged += (_, _) => UpdateButtons();
        preview.IsCheckedChanged += (_, _) => QueuePreview();
        window.Opened += (_, _) => { opened = true; QueuePreview(); };
        add.Click += async (_, _) => await Configure(false);
        edit.Click += async (_, _) => await Configure(true);
        toggle.Click += (_, _) =>
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= entries.Count) return;
            entries[index] = entries[index] with { Enabled = !entries[index].Enabled };
            Refresh(index);
        };
        remove.Click += (_, _) =>
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= entries.Count) return;
            entries.RemoveAt(index);
            Refresh(index);
        };
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        vhs.Click += (_, _) => LoadRecipe(EffectRecipe.VhsCover);
        open.Click += async (_, _) => await UseRecipeFile(false);
        save.Click += async (_, _) => await UseRecipeFile(true);
        apply.Click += (_, _) =>
        {
            if (busy) return;
            if (entries.Count > 0 && !CurrentRecipe().IsValid())
            {
                status.Text = "Give the recipe a name and include only valid effects.";
                return;
            }
            accepted = true;
            window.Close();
        };
        cancel.Click += (_, _) => window.Close();
        window.Closing += (_, args) => { if (busy) args.Cancel = true; };

        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto"),
            RowSpacing = 8, Margin = new Thickness(16),
        };
        void Place(Control control, int row)
        {
            Grid.SetRow(control, row);
            layout.Children.Add(control);
        }
        static WrapPanel Buttons(params Button[] buttons)
        {
            var row = new WrapPanel { ItemHeight = 32 };
            foreach (var button in buttons)
            {
                button.Margin = new Thickness(0, 0, 5, 0);
                row.Children.Add(button);
            }
            return row;
        }

        Place(new TextBlock { Text = "Effects run top to bottom without changing the original layer pixels." }, 0);
        Place(new StackPanel { Spacing = 4, Children = { new TextBlock { Text = "Recipe name" }, name } }, 1);
        Place(list, 2);
        Place(Buttons(add, edit, toggle, remove, up, down), 3);
        Place(Buttons(vhs, open, save), 4);
        Place(new StackPanel
        {
            Spacing = 4,
            Children = { preview, previewStatus, status, new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8, Children = { cancel, apply },
            } },
        }, 5);
        window.Content = layout;
        Refresh(0);
        document.Changed += OnPreviewDocumentChanged;
        try { await window.ShowDialog(this); }
        finally
        {
            closed = true;
            document.Changed -= OnPreviewDocumentChanged;
            previewCancellation?.Cancel();
            view.ClearEditFrame();
        }
        if (!accepted || (entries.SequenceEqual(originalEntries) && (entries.Count == 0 || CurrentRecipe().Name == originalName)) ||
            !EffectTargetIsCurrent(tab, document, layer, layerIndex, document.W, document.H, snapshot)) return;

        FinishCanvasDraft();
        if (!ActiveLayerStillCurrent(tab, document, layer, layerIndex)) return;
        layer.Settings = layer.Settings with
        {
            LayerEffect = null,
            EffectStack = entries.Count == 0 ? null : CurrentRecipe(),
        };
        document.Commit(entries.Count == 0 ? "Remove Layer Effect Stack" : "Edit Layer Effect Stack", pixels: false);
        view.Refresh();
    }
}
