// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private static readonly FilePickerFileType PrecisionBrushFileType = new("GMPDT precision brush")
        { Patterns = new[] { "*.gmp16brush", "*.GMP16BRUSH" } };

    internal PrecisionBrushPreset CapturePrecisionBrushPreset() => new((double)(diameter.Value ?? 12),
        (ushort)Math.Round((strength.Value ?? 100) * 65535m / 100),
        (ushort)Math.Round((paintHardness.Value ?? 100) * 65535m / 100), paintTexture);

    internal void SetPrecisionBrushPreset(PrecisionBrushPreset preset)
    {
        diameter.Value = (decimal)preset.Diameter;
        strength.Value = preset.Opacity * 100m / 65535;
        paintHardness.Value = preset.Hardness * 100m / 65535;
        paintTexture = preset.Texture;
        clearPaintTexture.IsEnabled = paintTexture != null;
    }

    private async Task OpenPrecisionBrushPresetAsync()
    {
        if (closed || IsBusy) return;
        SetBusy(true);
        try
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open 16-bit brush preset", AllowMultiple = false, FileTypeFilter = new[] { PrecisionBrushFileType },
            });
            if (files.Count == 0) return;
            using var file = files[0];
            if (closed) return;
            using var input = await file.OpenReadAsync();
            var loaded = await Task.Run(() => PrecisionBrushPreset.Load(input));
            if (closed) return;
            SetPrecisionBrushPreset(loaded);
            status.Text = "Loaded brush settings without changing the current image.";
        }
        catch (Exception error) when (IsFileError(error)) { if (!closed) status.Text = error.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    private async Task SavePrecisionBrushPresetAsync()
    {
        if (closed || IsBusy) return;
        SetBusy(true);
        try
        {
            using var bytes = new MemoryStream();
            CapturePrecisionBrushPreset().Save(bytes);
            using var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save new precision brush preset", SuggestedFileName = "Precision brush",
                DefaultExtension = "gmp16brush", FileTypeChoices = new[] { PrecisionBrushFileType }, ShowOverwritePrompt = false,
            });
            if (file == null || closed) return;
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".gmp16brush";
            if (!path.EndsWith(".gmp16brush", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a file ending in .gmp16brush.");
            await Task.Run(() =>
            {
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                bytes.WriteTo(output);
            });
            if (!closed) status.Text = "Saved 16-bit brush settings: " + Path.GetFileName(path);
        }
        catch (Exception error) when (IsFileError(error)) { if (!closed) status.Text = error.Message; }
        finally { if (!closed) SetBusy(false); }
    }
}
