// SPDX-License-Identifier: GPL-3.0-or-later
using System;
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
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    private async void OnBatchExport(object sender, RoutedEventArgs e)
    {
        if (windowClosed || OwnedWindows.OfType<BatchExportWindow>().Any()) return;
        var window = new BatchExportWindow();
        SetThemeResources(window, CurrentEditorTheme);
        await window.ShowDialog(this);
    }

    internal static SD.Bitmap DrawBatchTemplateText(TextLayerData text, int width, int height)
    {
        var bitmap = Px.Make(width, height);
        try
        {
            using var layout = new DesktopTextLayout(text);
            var bounds = new SD.Rectangle(0, 0, width, height);
            layout.Draw(bitmap, bounds, bounds.Size);
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }
}

// Implement Register in the recipe integration, using EffectRecipe.Read and EffectRecipe.Render.
// The batch service doesn't parse recipes or need another copy of the effect registry.
internal static partial class BatchRecipeAdapter
{
    internal static readonly Func<Stream, Func<int[], int, int, int[]>> OpenRecipe;
    static BatchRecipeAdapter()
    {
        Func<Stream, Func<int[], int, int, int[]>> open = null;
        Register(ref open);
        OpenRecipe = open;
    }
    static partial void Register(ref Func<Stream, Func<int[], int, int, int[]>> open);
}

internal sealed class BatchExportWindow : Window
{
    private readonly ComboBox mode = new() { Name = "BatchMode", ItemsSource = new[] { "Image folder", "Cover template + CSV" }, SelectedIndex = 0 };
    private readonly ComboBox fit = new() { ItemsSource = new[] { "Fit with transparency", "Fill and center crop" }, SelectedIndex = 0 };
    private readonly NumericUpDown size = new() { Name = "BatchSize", Minimum = 16, Maximum = 4096, Increment = 16, Value = 1024 };
    private readonly CheckBox png = new() { Content = "PNG", IsChecked = true };
    private readonly CheckBox webp = new() { Content = "WebP", IsChecked = true };
    private readonly TextBox source = new() { Name = "BatchSource", IsReadOnly = true, Watermark = "No folder selected" };
    private readonly TextBox template = new() { Name = "BatchTemplate", IsReadOnly = true, Watermark = "No .ora template selected" };
    private readonly TextBox csv = new() { Name = "BatchCsv", IsReadOnly = true, Watermark = "No .csv file selected" };
    private readonly TextBox output = new() { Name = "BatchOutput", IsReadOnly = true, Watermark = "No output folder selected" };
    private readonly TextBox recipe = new() { Name = "BatchRecipe", IsReadOnly = true, Watermark = "None" };
    private readonly ProgressBar progress = new() { Minimum = 0, Maximum = 1, IsVisible = false, Height = 10 };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ListBox names = new() { Name = "BatchNames", MaxHeight = 160, MinHeight = 110 };
    private readonly Image sample = new() { Width = 132, Height = 132, Stretch = Stretch.Uniform };
    private readonly Button preview = new() { Content = "Preview plan" };
    private readonly Button run = new() { Name = "BatchRun", Content = "Export planned files", IsEnabled = false };
    private readonly Button cancel = new() { Content = "Cancel", IsEnabled = false };
    private readonly StackPanel options = new() { Spacing = 6 };
    private BatchExportPlan plan;
    private Func<int[], int, int, int[]> effect;
    private CancellationTokenSource operation;
    private bool closed;
    private Bitmap image;

    internal BatchExportWindow()
    {
        Title = "Batch export and cover variants";
        Width = 710;
        Height = 640;
        MinWidth = 590;
        MinHeight = 510;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        AutomationProperties.SetName(mode, "Batch source type");
        AutomationProperties.SetName(size, "Square pixels");
        AutomationProperties.SetName(fit, "Image fit");
        AutomationProperties.SetName(sample, "First output preview");
        AutomationProperties.SetName(names, "Planned output names");
        AutomationProperties.SetName(message, "Batch status");

        var folderRow = PathRow("Image folder", source, "Browse…", () => PickFolder(source, "Choose the image source folder"));
        var templateRow = PathRow("Cover template", template, "Browse…", () => PickFile(template, "Choose an editable .ora template", "*.ora"));
        var csvRow = PathRow("CSV data", csv, "Browse…", () => PickFile(csv, "Choose a CSV file", "*.csv"));
        var instruction = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Use placeholders such as {{title}} in editable text layers. Include a matching CSV header. Optional filename sets the output name." };
        options.Children.Add(Row("Source", mode));
        options.Children.Add(folderRow);
        options.Children.Add(templateRow);
        options.Children.Add(csvRow);
        options.Children.Add(instruction);
        options.Children.Add(PathRow("Output folder", output, "Browse…", () => PickFolder(output, "Choose a folder for finished exports")));
        options.Children.Add(Row("Square size (px)", size));
        options.Children.Add(Row("Resize mode", fit));
        options.Children.Add(Row("File formats", new StackPanel
        {
            Spacing = 14, Orientation = Orientation.Horizontal, Children = { png, webp },
        }));

        if (BatchRecipeAdapter.OpenRecipe != null)
        {
            var clearRecipe = new Button { Content = "Clear" };
            clearRecipe.Click += (_, _) => recipe.Text = string.Empty;
            options.Children.Add(PathRow("Effect recipe", recipe, "Browse…", () => PickFile(recipe,
                "Choose a saved effect recipe", "*.gmpfx"), clearRecipe));
        }

        var switchMode = () =>
        {
            bool variants = mode.SelectedIndex == 1;
            folderRow.IsVisible = !variants;
            templateRow.IsVisible = csvRow.IsVisible = instruction.IsVisible = variants;
            InvalidatePlan();
        };
        mode.SelectionChanged += (_, _) => switchMode();
        fit.SelectionChanged += (_, _) => InvalidatePlan();
        size.ValueChanged += (_, _) => InvalidatePlan();
        png.IsCheckedChanged += (_, _) => InvalidatePlan();
        webp.IsCheckedChanged += (_, _) => InvalidatePlan();
        foreach (var box in new[] { source, template, csv, output, recipe })
            box.TextChanged += (_, _) => InvalidatePlan();
        switchMode();

        preview.Click += async (_, _) => await PreviewPlanAsync();
        run.Click += async (_, _) => await RunPlanAsync();
        cancel.Click += (_, _) => operation?.Cancel();
        var close = new Button { Content = "Close" };
        close.Click += (_, _) => Close();

        var summary = new Grid { ColumnDefinitions = new ColumnDefinitions("*,142"), ColumnSpacing = 10 };
        summary.Children.Add(names);
        Grid.SetColumn(sample, 1);
        summary.Children.Add(sample);
        var actions = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 7,
            Children = { preview, run, cancel, close },
        };
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(18),
                Spacing = 10,
                Children = { options, summary, progress, message, actions },
            },
        };
        Closed += (_, _) =>
        {
            closed = true;
            operation?.Cancel();
            ClearImage();
        };
    }

    private static Grid Row(string label, Control field, Control button = null, Control extra = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("116,*,Auto,Auto"), ColumnSpacing = 7 };
        var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(caption);
        Grid.SetColumn(field, 1);
        grid.Children.Add(field);
        AutomationProperties.SetLabeledBy(field, caption);
        if (button != null)
        {
            Grid.SetColumn(button, 2);
            grid.Children.Add(button);
        }
        if (extra != null)
        {
            Grid.SetColumn(extra, 3);
            grid.Children.Add(extra);
        }
        return grid;
    }

    private static Grid PathRow(string label, TextBox field, string text, Func<Task> pick, Button extra = null)
    {
        var button = new Button { Content = text };
        AutomationProperties.SetName(button, "Choose " + label.ToLowerInvariant());
        button.Click += async (_, _) => await pick();
        return Row(label, field, button, extra);
    }

    private async Task PickFolder(TextBox field, string title)
    {
        try
        {
            if (operation != null || !StorageProvider.CanPickFolder) return;
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title, AllowMultiple = false,
            });
            try
            {
                if (!closed && folders.Count != 0)
                    field.Text = folders[0].TryGetLocalPath() ?? throw new IOException("Choose a folder on this computer.");
            }
            finally { foreach (var folder in folders) folder.Dispose(); }
        }
        catch (Exception error) when (BatchExport.Reportable(error)) { if (!closed) message.Text = error.Message; }
    }

    private async Task PickFile(TextBox field, string title, string pattern)
    {
        try
        {
            if (operation != null || !StorageProvider.CanOpen) return;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title, AllowMultiple = false, FileTypeFilter = new[] { new FilePickerFileType(pattern) { Patterns = new[] { pattern } } },
            });
            try
            {
                if (!closed && files.Count != 0)
                    field.Text = files[0].TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
            }
            finally { foreach (var file in files) file.Dispose(); }
        }
        catch (Exception error) when (BatchExport.Reportable(error)) { if (!closed) message.Text = error.Message; }
    }

    private void ClearImage()
    {
        sample.Source = null;
        image?.Dispose();
        image = null;
    }

    private void InvalidatePlan()
    {
        plan = null;
        effect = null;
        run.IsEnabled = false;
        names.ItemsSource = null;
        ClearImage();
        message.Text = "Preview before exporting. Existing files will not be overwritten.";
    }

    private CancellationTokenSource StartOperation(bool exporting)
    {
        var work = new CancellationTokenSource();
        operation = work;
        progress.IsVisible = true;
        progress.IsIndeterminate = !exporting;
        progress.Value = 0;
        options.IsEnabled = preview.IsEnabled = run.IsEnabled = false;
        cancel.IsEnabled = true;
        return work;
    }

    private void EndOperation()
    {
        operation = null;
        if (closed) return;
        progress.IsVisible = false;
        progress.IsIndeterminate = false;
        options.IsEnabled = preview.IsEnabled = true;
        run.IsEnabled = plan != null;
        cancel.IsEnabled = false;
    }

    internal async Task PreviewPlanAsync()
    {
        if (operation != null || closed) return;
        InvalidatePlan();
        bool variants = mode.SelectedIndex == 1;
        var batch = new BatchExportOptions((int)(size.Value ?? 1024), (BatchFit)fit.SelectedIndex, png.IsChecked == true, webp.IsChecked == true);
        string sourcePath = source.Text, templatePath = template.Text, csvPath = csv.Text, outputPath = output.Text, recipePath = recipe.Text;
        if (string.IsNullOrWhiteSpace(outputPath) || (variants
            ? string.IsNullOrWhiteSpace(templatePath) || string.IsNullOrWhiteSpace(csvPath)
            : string.IsNullOrWhiteSpace(sourcePath)))
        {
            message.Text = "Choose the source and output folders, or a cover template, CSV, and output folder.";
            return;
        }

        using var work = StartOperation(exporting: false);
        try
        {
            message.Text = "Building a read-only plan and rendering the first sample…";
            var prepared = await Task.Run(() =>
            {
                var layout = variants
                    ? BatchExport.PlanVariants(templatePath, csvPath, outputPath, batch, work.Token)
                    : BatchExport.PlanFolder(sourcePath, outputPath, batch, work.Token);
                Func<int[], int, int, int[]> render = null;
                if (!string.IsNullOrWhiteSpace(recipePath))
                {
                    using var file = File.OpenRead(recipePath);
                    render = BatchRecipeAdapter.OpenRecipe(file);
                }
                byte[] bytes = null;
                string warning = null;
                try { bytes = BatchExport.Sample(layout, render, work.Token); }
                catch (Exception error) when (BatchExport.Reportable(error)) { warning = error.Message; }
                return (layout, render, bytes, warning);
            }, work.Token);
            if (closed || work.IsCancellationRequested) return;
            plan = prepared.layout;
            effect = prepared.render;
            var files = plan.Items.SelectMany(item => item.Outputs).Select(Path.GetFileName).ToArray();
            names.ItemsSource = files;
            if (prepared.bytes != null)
            {
                using var pngStream = new MemoryStream(prepared.bytes, writable: false);
                image = new Bitmap(pngStream);
                sample.Source = image;
            }
            message.Text = $"{files.Length} planned files. Nothing has been written." +
                (prepared.warning == null ? string.Empty : " First sample unavailable: " + prepared.warning);
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        { if (!closed) message.Text = "Preview cancelled. No files were written."; }
        catch (Exception error) when (BatchExport.Reportable(error))
        { if (!closed) message.Text = error.Message; }
        finally { EndOperation(); }
    }

    internal async Task RunPlanAsync()
    {
        if (operation != null || plan == null || closed) return;
        using var work = StartOperation(exporting: true);
        var snapshot = plan;
        var render = effect;
        progress.Maximum = snapshot.Items.Sum(item => item.Outputs.Count);
        // Another run must be planned again so names never change after review.
        plan = null;
        effect = null;
        var notifications = new Progress<BatchExportProgress>(tick =>
        {
            if (closed || operation != work) return;
            progress.Value = tick.Completed;
            message.Text = $"{tick.Completed}/{tick.Total}: {tick.Message}";
        });
        try
        {
            var result = await Task.Run(() => BatchExport.Run(snapshot, render, tick => ((IProgress<BatchExportProgress>)notifications).Report(tick), work.Token));
            if (closed) return;
            message.Text = $"{(result.Cancelled ? "Cancelled. " : string.Empty)}{result.Saved} saved, {result.Failed} failed. Originals unchanged.";
            if (result.Errors.Count > 0)
                message.Text += "\n" + string.Join("\n", result.Errors);
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        { if (!closed) message.Text = "Export cancelled before writing any files."; }
        catch (Exception error) when (BatchExport.Reportable(error))
        { if (!closed) message.Text = error.Message; }
        finally { EndOperation(); }
    }
}