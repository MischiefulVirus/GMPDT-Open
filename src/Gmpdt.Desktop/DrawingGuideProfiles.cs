// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PaintClone;

internal sealed record RelativeGuide(CanvasGuideKind Kind, double X, double Y);

internal sealed record DrawingGuideProfile(string Name, bool Visible, bool Snap, bool ShowScale,
    CanvasRulerUnit Unit, double Dpi, RelativeGuide[] Guides)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PerspectiveScene? Scene { get; init; }

    internal static DrawingGuideProfile Capture(string name, CanvasDrawingGuides guides, int width, int height)
    {
        CheckCanvas(width, height);
        var profile = new DrawingGuideProfile(name.Trim(), guides.Visible, guides.Snap,
            guides.ShowScale, guides.Unit, guides.Dpi, guides.Items.Select(guide =>
                new RelativeGuide(guide.Kind, guide.Position.X / (double)width, guide.Position.Y / (double)height)).ToArray())
            { Scene = guides.Scene };
        if (!profile.IsValid()) throw new InvalidDataException("The guide preset has an invalid name or contains a guide too far from the canvas.");
        return profile;
    }

    internal bool IsValid()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > DrawingGuideProfileStore.MaxName ||
            Name.Any(char.IsControl) || !Enum.IsDefined(Unit) || !double.IsFinite(Dpi) ||
            Dpi is < 1 or > 9600 || Guides == null || Guides.Length > CanvasDrawingGuides.MaxGuides)
            return false;
        if (Scene != null && !Scene.IsValid()) return false;
        int vanishingPoints = 0;
        foreach (var guide in Guides)
        {
            if (guide == null || !Enum.IsDefined(guide.Kind) || !double.IsFinite(guide.X) || !double.IsFinite(guide.Y))
                return false;
            switch (guide.Kind)
            {
                case CanvasGuideKind.Horizontal when guide.X != 0 || guide.Y is < 0 or > 1:
                case CanvasGuideKind.Vertical when guide.Y != 0 || guide.X is < 0 or > 1:
                case CanvasGuideKind.VanishingPoint when guide.X is < -4096 or > 4096 || guide.Y is < -4096 or > 4096:
                    return false;
                case CanvasGuideKind.VanishingPoint when ++vanishingPoints > CanvasDrawingGuides.MaxVanishingPoints:
                    return false;
            }
        }
        return true;
    }

    internal void ApplyTo(CanvasDrawingGuides guides, int width, int height)
    {
        CheckCanvas(width, height);
        if (!IsValid()) throw new InvalidDataException("This drawing guide preset is invalid.");
        guides.Items.Clear();
        foreach (var guide in Guides)
            guides.Add(guide.Kind, new PointF((float)(guide.X * width), (float)(guide.Y * height)));
        guides.Scene = Scene;
        guides.Visible = Visible;
        guides.Snap = Snap;
        guides.ShowScale = ShowScale;
        guides.Unit = Unit;
        guides.Dpi = Dpi;
    }

    private static void CheckCanvas(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
    }
}

internal sealed class DrawingGuideProfileStore(string path)
{
    internal const int MaxName = 48;
    internal const int MaxProfiles = 16;
    private const int MaxBytes = 128 * 1024;
    private sealed record Data(int Version, DrawingGuideProfile[] Profiles);

    internal IReadOnlyList<DrawingGuideProfile> List()
    {
        if (!File.Exists(path)) return Array.Empty<DrawingGuideProfile>();
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length <= 0 || input.Length > MaxBytes)
            throw new InvalidDataException("The drawing guide preset file is empty or too large.");
        var buffer = new byte[(int)input.Length];
        input.ReadExactly(buffer);
        if (input.ReadByte() != -1) throw new InvalidDataException("The guide preset file changed while it was being read.");
        var result = JsonSerializer.Deserialize<Data>(buffer);
        if (result?.Version != 1 || result.Profiles == null || result.Profiles.Length > MaxProfiles ||
            result.Profiles.Any(profile => profile?.IsValid() != true) ||
            result.Profiles.Select(profile => profile.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != result.Profiles.Length)
            throw new InvalidDataException("The drawing guide preset file is invalid. It has not been overwritten.");
        return result.Profiles;
    }

    internal void Add(DrawingGuideProfile profile)
    {
        if (!profile.IsValid()) throw new InvalidDataException("The drawing guide preset is invalid.");
        var entries = List();
        if (entries.Any(item => string.Equals(item.Name, profile.Name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A guide preset with that name already exists. Choose a different name.");
        if (entries.Count >= MaxProfiles) throw new InvalidOperationException("Remove a guide preset before adding another.");
        Write(entries.Append(profile).ToArray());
    }

    internal bool Remove(string name)
    {
        var entries = List();
        var filtered = entries.Where(item => !string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (filtered.Length == entries.Count) return false;
        Write(filtered);
        return true;
    }

    private void Write(DrawingGuideProfile[] entries)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(new Data(1, entries));
        if (data.Length > MaxBytes) throw new InvalidDataException("The guide preset data is too large.");
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        string stage = Path.Combine(directory, ".guide-presets-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                output.Write(data);
            File.Move(stage, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(stage); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
