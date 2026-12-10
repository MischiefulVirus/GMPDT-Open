// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static bool IsAbrBrushFile(string path) =>
        path?.EndsWith(".abr", StringComparison.OrdinalIgnoreCase) == true;

    private static AbrBrushImport.Pack SaveAbrTips(string path, CustomBrushLibrary store)
    {
        var pack = AbrBrushImport.Read(path);
        var names = store.Load().Concat(BrushPreset.Builtins).Concat(AnimeBrushPresets.All)
            .Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var batch = new List<BrushPreset>(pack.Tips.Count);
        foreach (var tip in pack.Tips)
        {
            if (!CustomBrushLibrary.TryValidate(tip, out var clean, out var error))
                throw new InvalidDataException(error);
            batch.Add(clean with { Name = BrushCatalog.UniqueName(clean.Name, names, "import") });
        }
        // Validate the complete file first. On a write failure remove only files this import
        // created; the caller's brush and all pre-existing library entries stay untouched.
        var created = new List<string>(batch.Count);
        try
        {
            foreach (var tip in batch) created.Add(store.SaveCatalogCopy(tip));
        }
        catch
        {
            foreach (string file in created)
                try { File.Delete(file); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { System.Diagnostics.Trace.WriteLine(error); }
            throw;
        }
        return pack with { Tips = batch };
    }

    private void ActivateAbrTips(AbrBrushImport.Pack imported)
    {
        foreach (var brush in imported.Tips) RememberCustomBrush(brush);
        SelectCustomBrushPreset(imported.Tips[0]);
        RefreshBrushCatalog(showCustom: true);
    }

    private async Task ImportPickedAbrFileAsync(string path)
    {
        try
        {
            var store = RequireBrushLibrary();
            var imported = await Task.Run(() => SaveAbrTips(path, store));
            if (windowClosed) return;
            ActivateAbrTips(imported);
            string skipped = imported.SkippedLegacyRecords == 0 ? "" :
                $" Skipped {imported.SkippedLegacyRecords} non-sampled record(s).";
            await Dialogs.Info(this, "ABR tips imported",
                $"Added {imported.Tips.Count} sampled tip(s) to Custom. Selected: {imported.Tips[0].Name}. " +
                "Photoshop dynamics, textures, and descriptor-only presets are not transferred." + skipped);
        }
        catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
        {
            if (!windowClosed) await Dialogs.Info(this, "Could not import ABR", error.Message);
        }
    }
}
