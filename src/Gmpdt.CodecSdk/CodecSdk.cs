// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Gmpdt.Codecs;

/// <summary>
/// Version of the codec plugin API surface in this assembly. A package's
/// manifest declares the API version it was built against; the host accepts
/// a package only when the major version matches <see cref="Major"/>.
/// </summary>
public static class CodecSdk
{
    public const string ApiVersion = "1.0";
    public const int Major = 1;
    public const int Minor = 0;

    /// <summary>Parses "major.minor" and reports whether the host can load it.</summary>
    public static bool IsCompatible(string? apiVersion)
    {
        if (string.IsNullOrWhiteSpace(apiVersion)) return false;
        var parts = apiVersion.Trim().Split('.');
        return parts.Length == 2
            && int.TryParse(parts[0], out int major) && major == Major
            && int.TryParse(parts[1], out int minor) && minor >= 0;
    }
}

/// <summary>Hard input/output bounds the host enforces for every codec call.</summary>
public sealed class CodecLimits
{
    public int MaxBytes { get; init; } = 32 * 1024 * 1024;
    public int MaxDimension { get; init; } = 16384;
    public int MaxPixels { get; init; } = 16 * 1024 * 1024;

    public static readonly CodecLimits Default = new();

    public int PixelCount(long width, long height)
    {
        if (width < 1 || height < 1 || width > MaxDimension || height > MaxDimension
            || width * height > MaxPixels)
            throw new InvalidDataException(
                $"Image dimensions exceed the codec limit ({MaxDimension} per side, {MaxPixels:N0} pixels).");
        return (int)(width * height);
    }

    public void ValidateEncoded(ReadOnlyMemory<byte> bytes, string what = "Encoded image")
    {
        if (bytes.IsEmpty || bytes.Length > MaxBytes)
            throw new InvalidDataException($"{what} is empty or exceeds the {MaxBytes:N0}-byte codec limit.");
    }

    public void ValidateInput(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.IsEmpty || bytes.Length > MaxBytes)
            throw new InvalidDataException($"Image is empty or exceeds the {MaxBytes:N0}-byte codec limit.");
    }
}

/// <summary>
/// One flattened image exchanged between host and plugin: tight RGBA32,
/// row-major, length exactly <c>4 * Width * Height</c>. Plugins must not
/// retain or mutate the buffer after the call returns.
/// </summary>
public sealed class CodecImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }

    public CodecImage(int width, int height, byte[] rgba, CodecLimits? limits = null)
    {
        var lim = limits ?? CodecLimits.Default;
        lim.PixelCount(width, height);
        ArgumentNullException.ThrowIfNull(rgba);
        if (rgba.LongLength != 4L * width * height)
            throw new ArgumentException("RGBA buffer length must be exactly 4 * Width * Height.", nameof(rgba));
        Width = width;
        Height = height;
        Rgba = rgba;
    }
}

/// <summary>How a codec treats transparency when encoding.</summary>
public enum AlphaHandling
{
    /// <summary>The format stores alpha; the host passes RGBA through unchanged.</summary>
    Preserve,
    /// <summary>
    /// The format has no alpha channel. The host composites the image onto
    /// white before calling <see cref="IImageCodec.Encode"/>.
    /// </summary>
    CompositeOnWhite,
}

/// <summary>
/// One image codec supplied by a plugin package. Implementations must
/// enforce <see cref="CodecLimits"/> for both directions and must treat all
/// input bytes as hostile (bounded parsing, no unbounded allocations).
/// </summary>
public interface IImageCodec
{
    /// <summary>Stable unique lowercase ID (for example "qoi"). Renaming breaks saved references.</summary>
    string Id { get; }
    /// <summary>Human-readable format name shown in open/export dialogs.</summary>
    string DisplayName { get; }
    /// <summary>File extensions this codec opens, including the leading dot, lowercase (for example ".qoi").</summary>
    IReadOnlyList<string> Extensions { get; }
    /// <summary>
    /// Extensions offered for export (subset of <see cref="Extensions"/>).
    /// Defaults to <see cref="Extensions"/> when <see cref="CanEncode"/> is true.
    /// </summary>
    IReadOnlyList<string> ExportExtensions => CanEncode ? Extensions : Array.Empty<string>();
    bool CanDecode { get; }
    bool CanEncode { get; }
    AlphaHandling Alpha { get; }
    /// <summary>Plain-language conversion note shown before an export is written, if any.</summary>
    string? ConversionNote => null;
    /// <summary>
    /// Optional size/profile preflight for encoding (for example a format
    /// that requires exactly one canvas size). Throw
    /// <see cref="InvalidDataException"/> for an unsupported size; the host
    /// calls this before showing the export confirmation and again before
    /// encoding.
    /// </summary>
    void ValidateSize(int width, int height, CodecLimits limits) { }

    /// <summary>Decode one complete file image within <paramref name="limits"/>.</summary>
    CodecImage Decode(ReadOnlyMemory<byte> data, CodecLimits limits);
    /// <summary>
    /// Encode one flattened image. When <see cref="Alpha"/> is
    /// <see cref="AlphaHandling.CompositeOnWhite"/> the host has already
    /// composited onto white. Throw <see cref="InvalidDataException"/> for
    /// unsupported dimensions/profiles instead of silently altering the image.
    /// </summary>
    byte[] Encode(CodecImage image, CodecLimits limits);
}

/// <summary>
/// Codec identifier rules. A codec ID is either a reserved bare official ID
/// (for example <c>qoi</c>, owned by the GMPDT project's official packages)
/// or a namespaced third-party ID of the form <c>&lt;publisherId&gt;.&lt;name&gt;</c>
/// (for example <c>example.xyz</c>). The namespace prefix must equal the
/// package's declared publisher ID, which prevents collisions with official
/// codecs and impersonation of other publishers' namespaces.
/// </summary>
public static class CodecIdentity
{
    public static bool IsNamespaced(string? id) => !string.IsNullOrEmpty(id) && id.Contains('.');

    public static string? NamespaceOf(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        int dot = id.IndexOf('.');
        return dot > 0 ? id[..dot] : null;
    }

    public static bool IsValid(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 72) return false;
        if (IsNamespaced(id))
        {
            var parts = id.Split('.');
            return parts.Length == 2 && IsSlug(parts[0]) && IsLocalName(parts[1]);
        }
        return IsLocalName(id);
    }

    private static bool IsSlug(string s) =>
        s.Length >= 2 && s.Length <= 41 && s[0] >= 'a' && s[0] <= 'z'
        && s.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-');

    private static bool IsLocalName(string s) =>
        s.Length >= 1 && s.Length <= 31 && s[0] >= 'a' && s[0] <= 'z'
        && s.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-');
}

/// <summary>Runtime information handed to a plugin when the host loads it.</summary>
public sealed class PluginContext
{
    /// <summary>Directory containing the installed package (entry assembly, natives, licenses).</summary>
    public string PluginDirectory { get; }
    /// <summary>Host runtime identifier, e.g. "win-x64" or "linux-x64".</summary>
    public string RuntimeIdentifier { get; }
    /// <summary>
    /// Per-run writable scratch directory inside the worker's sandbox.
    /// Plugins must write only here (and read only from
    /// <see cref="PluginDirectory"/>); the host provides no other paths.
    /// </summary>
    public string SandboxDirectory { get; }

    public PluginContext(string pluginDirectory, string runtimeIdentifier, string? sandboxDirectory = null)
    {
        PluginDirectory = pluginDirectory ?? throw new ArgumentNullException(nameof(pluginDirectory));
        RuntimeIdentifier = runtimeIdentifier ?? throw new ArgumentNullException(nameof(runtimeIdentifier));
        SandboxDirectory = sandboxDirectory ?? Path.Combine(Path.GetTempPath(), "gmpdt-codec-sandbox");
    }

    /// <summary>Directory for this platform's native binaries inside the package.</summary>
    public string NativeDirectory =>
        System.IO.Path.Combine(PluginDirectory, "runtimes", RuntimeIdentifier, "native");
}

/// <summary>
/// Entry point of a codec plugin package. The host discovers the single
/// public implementation of this interface in the package's entry assembly
/// (parameterless constructor) and calls <see cref="Initialize"/> once.
/// </summary>
public interface ICodecPlugin
{
    void Initialize(PluginContext context);
    IReadOnlyList<IImageCodec> Codecs { get; }
}
