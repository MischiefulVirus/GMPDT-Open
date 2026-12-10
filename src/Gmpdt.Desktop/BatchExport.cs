// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.VisualBasic.FileIO;

namespace PaintClone;

internal delegate int[] BatchRecipeRenderer(int[] pixels, int width, int height, CancellationToken cancellation);

internal enum BatchFit { Fit, Fill }

internal sealed record BatchExportOptions(int Size, BatchFit Fit, bool Png, bool WebP)
{
    internal string[] Extensions()
    {
        if (Size is < 16 or > 4096 || (!Png && !WebP) || !Enum.IsDefined(Fit))
            throw new ArgumentException("Choose a square size from 16 to 4096 px, a fit mode, and at least one output format.");
        return Png && WebP ? new[] { ".png", ".webp" } : new[] { Png ? ".png" : ".webp" };
    }
}

internal sealed record BatchExportItem(string Source, IReadOnlyDictionary<string, string> Variables, IReadOnlyList<string> Outputs);
internal sealed record BatchExportPlan(BatchExportOptions Options, IReadOnlyList<BatchExportItem> Items);
internal sealed record BatchExportProgress(int Completed, int Total, string Message);
internal sealed record BatchExportResult(int Saved, int Failed, bool Cancelled, IReadOnlyList<string> Errors);

internal static class BatchExport
{
    internal const int MaxInputs = 500;
    private const long MaxImageBytes = 128L * 1024 * 1024;
    private const long MaxCsvBytes = 1024 * 1024;
    private const int MaxCells = 32;
    private const int MaxVariableLength = 2048;
    private static readonly Regex Variable = new(@"\{\{([A-Za-z][A-Za-z0-9_]{0,63})\}\}", RegexOptions.CultureInvariant);

    internal static BatchExportPlan PlanFolder(string sources, string destination, BatchExportOptions options,
        CancellationToken token)
    {
        var extensions = options.Extensions();
        var used = OccupiedNames(destination);
        var inputs = new List<string>();
        foreach (var source in Directory.EnumerateFiles(sources))
        {
            token.ThrowIfCancellationRequested();
            if (DocumentIo.CanOpen(source) && !DocumentIo.IsLayeredFormat(source) && !IsLink(source))
                inputs.Add(source);
            if (inputs.Count > MaxInputs)
                throw new InvalidOperationException($"Choose a folder with at most {MaxInputs} supported images.");
        }
        if (inputs.Count == 0) throw new InvalidOperationException("No supported raster images were found in that folder.");
        var items = inputs.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ThenBy(path => path, StringComparer.Ordinal)
            .Select(path => Item(path, null, Path.GetFileNameWithoutExtension(path), destination, extensions, used)).ToArray();
        return new(options, items);
    }

    internal static BatchExportPlan PlanVariants(string template, string csv, string destination,
        BatchExportOptions options, CancellationToken token)
    {
        if (!string.Equals(Path.GetExtension(template), ".ora", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose an editable .ora cover template.");
        CheckInput(template, MaxImageBytes);
        CheckInput(csv, MaxCsvBytes);
        var extensions = options.Extensions();
        var used = OccupiedNames(destination);
        using var parser = new TextFieldParser(csv, new UTF8Encoding(false, true))
        {
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false,
        };
        parser.SetDelimiters(",");
        string[] headers = parser.ReadFields()?.Select(name => name.Trim()).ToArray();
        if (headers == null || headers.Length is < 1 or > MaxCells ||
            headers.Any(header => !Variable.IsMatch("{{" + header + "}}") ||
                !string.Equals(Variable.Match("{{" + header + "}}").Groups[1].Value, header, StringComparison.Ordinal)) ||
            headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Length)
            throw new InvalidDataException("CSV needs unique headers such as title, artist, or filename (letters, digits and underscores).");

        using var doc = DocumentIo.Open(template);
        var placeholders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var layer in doc.Layers)
        {
            token.ThrowIfCancellationRequested();
            if (layer.Settings.Text is { Content: not null } text)
                foreach (Match match in Variable.Matches(text.Content)) placeholders.Add(match.Groups[1].Value);
        }
        if (placeholders.Count == 0)
            throw new InvalidDataException("Add at least one placeholder such as {{title}} to an editable text layer in the template.");
        foreach (var name in placeholders)
            if (!headers.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException($"CSV is missing a column for {{{{{name}}}}}.");

        var items = new List<BatchExportItem>();
        while (!parser.EndOfData)
        {
            token.ThrowIfCancellationRequested();
            if (items.Count >= MaxInputs)
                throw new InvalidDataException($"Use no more than {MaxInputs} rows.");
            long row = parser.LineNumber;
            var fields = parser.ReadFields();
            if (fields == null || fields.Length != headers.Length || fields.Any(field => field.Length > MaxVariableLength))
                throw new InvalidDataException($"CSV line {row}: expected {headers.Length} fields of at most {MaxVariableLength} characters.");
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < headers.Length; i++) map.Add(headers[i], fields[i]);
            string stem = map.TryGetValue("filename", out string name) && !string.IsNullOrWhiteSpace(name)
                ? name : $"{Path.GetFileNameWithoutExtension(template)}-{items.Count + 1:000}";
            items.Add(Item(template, map, stem, destination, extensions, used));
        }
        if (items.Count == 0) throw new InvalidDataException("The CSV has no data rows.");
        return new(options, items.ToArray());
    }

    private static HashSet<string> OccupiedNames(string destination) => new(
        Directory.EnumerateFileSystemEntries(destination).Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);

    private static BatchExportItem Item(string source, IReadOnlyDictionary<string, string> variables, string stem,
        string directory, string[] extensions, HashSet<string> used)
    {
        stem = SafeStem(stem);
        string unique = stem;
        for (int suffix = 2; extensions.Any(extension => used.Contains(unique + extension)); suffix++)
            unique = $"{stem}-{suffix.ToString(CultureInfo.InvariantCulture)}";
        var paths = new string[extensions.Length];
        for (int i = 0; i < paths.Length; i++)
        {
            string name = unique + extensions[i];
            used.Add(name);
            paths[i] = Path.Combine(directory, name);
        }
        return new(source, variables, paths);
    }

    private static string SafeStem(string stem)
    {
        var name = new StringBuilder(Math.Min(stem.Length, 80));
        foreach (var rune in stem.EnumerateRunes())
        {
            if (name.Length + rune.Utf16SequenceLength > 80) break;
            if (Rune.IsControl(rune) || (rune.IsAscii && "<>:\"/\\|?*".Contains((char)rune.Value)))
                name.Append('_');
            else name.Append(rune.ToString());
        }
        string result = name.ToString().Trim(' ', '.');
        if (result.Length == 0) return "image";
        string first = result.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (first is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (first.Length == 4 && (first.StartsWith("COM", StringComparison.Ordinal) ||
             first.StartsWith("LPT", StringComparison.Ordinal)) && "123456789¹²³".Contains(first[3])))
            return "_" + result;
        return result;
    }

    internal static BatchExportResult Run(BatchExportPlan plan, BatchRecipeRenderer effect,
        Action<BatchExportProgress> progress, CancellationToken token)
    {
        int saved = 0, failed = 0, completed = 0;
        List<string> errors = new();
        int total = plan.Items.Sum(item => item.Outputs.Count);
        foreach (var item in plan.Items)
        {
            if (token.IsCancellationRequested) break;
            Bitmap square;
            try { square = Render(item, plan.Options, effect, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception error) when (Reportable(error))
            {
                failed += item.Outputs.Count;
                completed += item.Outputs.Count;
                Error(Path.GetFileName(item.Source), error);
                progress?.Invoke(new(completed, total, $"Skipped {Path.GetFileName(item.Source)}"));
                continue;
            }
            using (square)
            {
                foreach (var output in item.Outputs)
                {
                    if (token.IsCancellationRequested) break;
                    try { WriteNew(square, output, token); saved++; }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                    catch (Exception error) when (Reportable(error)) { failed++; Error(Path.GetFileName(output), error); }
                    progress?.Invoke(new(++completed, total, Path.GetFileName(output)));
                }
            }
        }
        return new(saved, failed, token.IsCancellationRequested && completed < total, errors);

        void Error(string name, Exception error)
        {
            if (errors.Count < 15) errors.Add(name + ": " + error.Message);
        }
    }

    internal static bool Reportable(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException or NotSupportedException or FormatException or MalformedLineException;

    internal static byte[] Sample(BatchExportPlan plan, BatchRecipeRenderer effect, CancellationToken token)
    {
        using var image = Render(plan.Items[0], plan.Options, effect, token);
        using var preview = Square(image, Math.Min(plan.Options.Size, 320), BatchFit.Fit);
        using var data = new MemoryStream();
        preview.Save(data, ImageFormat.Png);
        return data.ToArray();
    }

    private static Bitmap Render(BatchExportItem item, BatchExportOptions options,
        BatchRecipeRenderer effect, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CheckInput(item.Source, MaxImageBytes);
        using var source = item.Variables == null ? LoadRaster(item.Source) : RenderVariant(item, token);
        token.ThrowIfCancellationRequested();
        var square = Square(source, options.Size, options.Fit);
        try
        {
            if (effect != null)
            {
                var pixels = effect(Px.Get(square), square.Width, square.Height, token);
                if (pixels == null || pixels.Length != square.Width * square.Height)
                    throw new InvalidOperationException("The recipe did not return a complete image.");
                Px.Set(square, pixels);
            }
            token.ThrowIfCancellationRequested();
            return square;
        }
        catch { square.Dispose(); throw; }
    }

    private static Bitmap LoadRaster(string path)
    {
        if (DocumentIo.IsPrecisionPath(path))
            throw new NotSupportedException("Export a copy from the 16-bit workspace before using 8-bit batch export.");
        try { return DocumentIo.OpenLocalRaster(path); }
#if MAGICK_CODECS
        catch (ImageMagick.MagickException error) { throw new InvalidDataException("Cannot decode this image.", error); }
#else
        catch (ArgumentException error) { throw new InvalidDataException("Cannot decode this image.", error); }
#endif
    }

    private static Bitmap RenderVariant(BatchExportItem item, CancellationToken token)
    {
        using var doc = DocumentIo.Open(item.Source);
        bool changed = false;
        foreach (var layer in doc.Layers)
        {
            token.ThrowIfCancellationRequested();
            if (layer.Settings.Text is not { Content: not null } oldText || !Variable.IsMatch(oldText.Content))
                continue;
            string content = Variable.Replace(oldText.Content,
                match => item.Variables.TryGetValue(match.Groups[1].Value, out var value) ? value :
                    throw new InvalidDataException($"Template now uses a placeholder not planned for this batch: {match.Value}."));
            if (content.Length > 32_768)
                throw new InvalidDataException("A substituted text layer exceeds 32768 characters.");
            var next = oldText with { Content = content };
            var pixels = MainWindow.DrawBatchTemplateText(next, doc.W, doc.H);
            var prior = layer.Bmp;
            layer.Bmp = pixels;
            layer.Settings = layer.Settings with { Text = next };
            prior.Dispose();
            changed = true;
        }
        if (!changed) throw new InvalidDataException("The template no longer contains editable placeholders.");
        doc.InvalidateComposite();
        return doc.CopyExportComposite();
    }

    private static Bitmap Square(Bitmap source, int size, BatchFit fit)
    {
        // A source that already matches the requested size must not be resampled.
        if (source.Width == size && source.Height == size) return Px.Clone(source);
        var target = Px.Make(size, size);
        try
        {
            double sx = size / (double)source.Width, sy = size / (double)source.Height;
            double scale = fit == BatchFit.Fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
            int width = Math.Max(1, (int)Math.Round(source.Width * scale));
            int height = Math.Max(1, (int)Math.Round(source.Height * scale));
            using var g = Graphics.FromImage(target);
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, new Rectangle((size - width) / 2, (size - height) / 2, width, height),
                0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
            return target;
        }
        catch { target.Dispose(); throw; }
    }

    private static bool IsLink(string path)
    {
        var info = new FileInfo(path);
        return info.LinkTarget != null || (info.Exists && (info.Attributes & System.IO.FileAttributes.ReparsePoint) != 0);
    }

    private static void CheckInput(string source, long maxBytes)
    {
        if (IsLink(source)) throw new IOException("Choose a regular input file rather than a filesystem link.");
        if (new FileInfo(source).Length > maxBytes)
            throw new InvalidDataException($"Input exceeds the {maxBytes / (1024 * 1024)} MiB batch limit.");
    }

    private static void WriteNew(Bitmap image, string output, CancellationToken token)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(output));
        string extension = Path.GetExtension(output);
        string staging = Path.Combine(directory, ".gmpdt-batch-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(staging, "image" + extension);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(staging);
        else Directory.CreateDirectory(staging, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            ImageCodecs.Save(image, file, extension);
            token.ThrowIfCancellationRequested();
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                if (stream.Length == 0) throw new IOException("The encoder produced an empty file.");
                stream.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(file, output, overwrite: false);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            try { Directory.Delete(staging); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}