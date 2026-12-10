// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class BatchExportTests
{
    private static readonly BatchExportOptions Both = new(64, BatchFit.Fit, true, true);

    private sealed class Scratch : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "gmpdt-batch-test-" + Guid.NewGuid().ToString("N"));
        internal string Inputs { get; }
        internal string Outputs { get; }
        internal Scratch()
        {
            Inputs = Directory.CreateDirectory(Path.Combine(root, "in")).FullName;
            Outputs = Directory.CreateDirectory(Path.Combine(root, "out")).FullName;
        }
        public void Dispose()
        {
            foreach (string dir in new[] { Inputs, Outputs })
            {
                foreach (string file in Directory.EnumerateFiles(dir)) File.Delete(file);
                Directory.Delete(dir);
            }
            Directory.Delete(root);
        }
    }

    private static string Input(Scratch dir, string file = "cover.png")
    {
        string path = Path.Combine(dir.Inputs, file);
        using var image = Px.Make(4, 2);
        using (var g = SD.Graphics.FromImage(image)) g.Clear(SD.Color.Red);
        DocumentIo.Export(image, path);
        return path;
    }

    [Fact]
    public void Folder_dry_run_is_read_only_and_does_not_replace_raced_destination()
    {
        using var temp = new Scratch();
        string source = Input(temp);
        byte[] before = File.ReadAllBytes(source);
        File.WriteAllText(Path.Combine(temp.Outputs, "COVER.png"), "preserved");
        var plan = BatchExport.PlanFolder(temp.Inputs, temp.Outputs, Both, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "cover-2.png", "cover-2.webp" }, plan.Items.Single().Outputs.Select(Path.GetFileName));
        Assert.Single(Directory.EnumerateFileSystemEntries(temp.Outputs));
        Assert.NotEmpty(BatchExport.Sample(plan, null, TestContext.Current.CancellationToken));
        Assert.Single(Directory.EnumerateFileSystemEntries(temp.Outputs));

        var outputs = plan.Items.Single().Outputs;
        File.WriteAllText(outputs[0], "raced");
        var report = BatchExport.Run(plan, null, null, TestContext.Current.CancellationToken);
        Assert.Equal(1, report.Saved);
        Assert.Equal(1, report.Failed);
        Assert.Equal("raced", File.ReadAllText(outputs[0]));
        Assert.Equal("preserved", File.ReadAllText(Path.Combine(temp.Outputs, "COVER.png")));
        Assert.Equal(before, File.ReadAllBytes(source));
        using var image = ImageCodecs.Load(outputs[1]);
        Assert.Equal(new SD.Size(64, 64), image.Size);
        Assert.Equal(0, image.GetPixel(32, 2).A);
        Assert.InRange(image.GetPixel(32, 32).R, 235, 255);
        Assert.Empty(Directory.EnumerateDirectories(temp.Outputs));
    }

    [Fact]
    public void Fifty_inputs_export_to_both_formats_without_changing_any_source()
    {
        using var temp = new Scratch();
        var originals = Enumerable.Range(1, 50)
            .Select(i => Input(temp, $"cover-{i:00}.png")).ToDictionary(path => path, File.ReadAllBytes);
        var plan = BatchExport.PlanFolder(temp.Inputs, temp.Outputs, new(32, BatchFit.Fit, true, true),
            TestContext.Current.CancellationToken);
        Assert.Equal(50, plan.Items.Count);
        var report = BatchExport.Run(plan, null, null, TestContext.Current.CancellationToken);
        Assert.Equal(100, report.Saved);
        Assert.Equal(0, report.Failed);
        Assert.Equal(100, Directory.EnumerateFiles(temp.Outputs).Count());
        foreach (var source in originals)
            Assert.Equal(source.Value, File.ReadAllBytes(source.Key));
    }

    [Fact]
    public void Cancellation_keeps_finished_outputs_and_does_not_start_more()
    {
        using var temp = new Scratch();
        Input(temp, "a.png");
        Input(temp, "b.png");
        var plan = BatchExport.PlanFolder(temp.Inputs, temp.Outputs, Both, TestContext.Current.CancellationToken);
        using var cancel = new CancellationTokenSource();
        var result = BatchExport.Run(plan, null, _ => cancel.Cancel(), cancel.Token);
        Assert.True(result.Cancelled);
        Assert.Equal(1, result.Saved);
        Assert.Equal(0, result.Failed);
        Assert.Equal("a.png", Path.GetFileName(Assert.Single(Directory.EnumerateFiles(temp.Outputs))));
        Assert.Empty(Directory.EnumerateDirectories(temp.Outputs));
    }

    [Fact]
    public void Csv_fills_editable_title_from_quoted_rows_without_touching_template()
    {
        using var temp = new Scratch();
        string template = Path.Combine(temp.Inputs, "cover.ora");
        string csv = Path.Combine(temp.Inputs, "titles.csv");
        using (var doc = new Document(128, 128))
        {
            var title = new TextLayerData("{{title}}", 4, 4, "Arial", 16, 0, 0, unchecked((int)0xffffffff), true,
                0, 0, 0, 0, false);
            doc.Layers.Add(new Layer(MainWindow.DrawBatchTemplateText(title, 128, 128), "Title")
            { Settings = new LayerSettings(Text: title) });
            doc.Cur = 0;
            doc.Commit("Template", keepText: true);
            DocumentIo.Save(doc, template);
        }
        byte[] original = File.ReadAllBytes(template);
        File.WriteAllText(csv, "title,filename\r\n\"First, cover\",../CON\r\n\"Second \"\"cover\"\"\",../CON\r\n");
        var plan = BatchExport.PlanVariants(template, csv, temp.Outputs,
            new(128, BatchFit.Fill, true, false), TestContext.Current.CancellationToken);
        Assert.Equal("First, cover", plan.Items[0].Variables["title"]);
        Assert.Equal("Second \"cover\"", plan.Items[1].Variables["title"]);
        Assert.Equal(new[] { "_CON.png", "_CON-2.png" }, plan.Items.SelectMany(item => item.Outputs).Select(Path.GetFileName));
        var report = BatchExport.Run(plan, null, null, TestContext.Current.CancellationToken);
        Assert.Equal(2, report.Saved);
        Assert.Equal(0, report.Failed);
        Assert.Equal(original, File.ReadAllBytes(template));
        using var one = ImageCodecs.Load(plan.Items[0].Outputs[0]);
        using var two = ImageCodecs.Load(plan.Items[1].Outputs[0]);
        Assert.Contains(Px.Get(one), color => (color >>> 24) != 0);
        Assert.NotEqual(Px.Get(one), Px.Get(two));
        File.WriteAllText(csv, "wrong\r\ntext\r\n");
        Assert.Throws<InvalidDataException>(() =>
            BatchExport.PlanVariants(template, csv, temp.Outputs, new(64, BatchFit.Fit, true, false), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Image_recipe_adapter_is_called_once_per_source_at_the_output_size()
    {
        using var temp = new Scratch();
        Input(temp);
        var plan = BatchExport.PlanFolder(temp.Inputs, temp.Outputs, Both, TestContext.Current.CancellationToken);
        int calls = 0;
        var result = BatchExport.Run(plan, (pixels, width, height, _) =>
        {
            calls++;
            Assert.Equal(64, width);
            Assert.Equal(64, height);
            Array.Fill(pixels, unchecked((int)0xff00ff00));
            return pixels;
        }, null, TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);
        Assert.Equal(2, result.Saved);
        using var image = ImageCodecs.Load(plan.Items.Single().Outputs[0]);
        Assert.Equal(SD.Color.Lime.ToArgb(), image.GetPixel(12, 12).ToArgb());
    }

    [AvaloniaFact]
    public async Task File_menu_opens_the_workflow_and_requires_a_read_only_plan_before_export()
    {
        using var temp = new Scratch();
        Input(temp);
        var editor = new MainWindow();
        try
        {
            editor.Show();
            var item = editor.GetLogicalDescendants().OfType<MenuItem>()
                .Single(control => control.Header is string text && text.StartsWith("Batch Export and Cover Variants"));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var batch = Assert.IsType<BatchExportWindow>(Assert.Single(editor.OwnedWindows));
            T Find<T>(string name) where T : Control =>
                batch.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);
            var run = Find<Button>("BatchRun");
            Assert.False(run.IsEnabled);
            Find<TextBox>("BatchSource").Text = temp.Inputs;
            Find<TextBox>("BatchOutput").Text = temp.Outputs;
            Find<NumericUpDown>("BatchSize").Value = 48;
            await batch.PreviewPlanAsync();
            Assert.True(run.IsEnabled);
            Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Outputs));
            await batch.RunPlanAsync();
            Assert.False(run.IsEnabled);
            Assert.Equal(2, Directory.EnumerateFiles(temp.Outputs).Count());
        }
        finally
        {
            foreach (var dialog in editor.OwnedWindows.ToArray()) dialog.Close();
            editor.Close();
        }
    }

    [AvaloniaFact]
    public async Task Saved_vhs_recipe_is_rendered_in_batch_by_the_shared_engine()
    {
        using var temp = new Scratch();
        string source = Path.Combine(temp.Inputs, "vhs-source.png");
        string recipe = Path.Combine(temp.Inputs, "VHS Cover.gmpfx");
        using (var image = Px.Make(64, 64))
        {
            var colors = Enumerable.Range(0, 4096).Select(i =>
                unchecked((int)0xff000000) | (i * 3571 & 0xffffff)).ToArray();
            Px.Set(image, colors);
            DocumentIo.Export(image, source);
        }
        using (var preset = File.Create(recipe)) EffectRecipe.VhsCover.Write(preset);
        var original = File.ReadAllBytes(source);
        var editor = new MainWindow();
        try
        {
            editor.Show();
            var item = editor.GetLogicalDescendants().OfType<MenuItem>()
                .Single(control => control.Header is string title && title.StartsWith("Batch Export and Cover Variants"));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var batch = Assert.IsType<BatchExportWindow>(Assert.Single(editor.OwnedWindows));
            T Find<T>(string name) where T : Control =>
                batch.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);
            Find<TextBox>("BatchSource").Text = temp.Inputs;
            Find<TextBox>("BatchOutput").Text = temp.Outputs;
            Find<TextBox>("BatchRecipe").Text = recipe;
            Find<NumericUpDown>("BatchSize").Value = 64;
            await batch.PreviewPlanAsync();
            Assert.True(Find<Button>("BatchRun").IsEnabled);
            await batch.RunPlanAsync();
            using var input = ImageCodecs.Load(source);
            using var actual = ImageCodecs.Load(Path.Combine(temp.Outputs, "vhs-source.png"));
            var originalPixels = Px.Get(input);
            var expected = EffectRecipe.VhsCover.Render(originalPixels, 64, 64);
            Assert.NotEqual(originalPixels, expected);
            Assert.Equal(expected, Px.Get(actual));
            Assert.Equal(original, File.ReadAllBytes(source));
        }
        finally
        {
            foreach (var dialog in editor.OwnedWindows.ToArray()) dialog.Close();
            editor.Close();
        }
    }
}
