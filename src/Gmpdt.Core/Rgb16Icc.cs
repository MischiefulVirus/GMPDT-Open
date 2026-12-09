// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaintClone;

/// <summary>Optional Little CMS 2 bridge for whole-project matrix/shaper RGB16 conversion.</summary>
internal static class Rgb16Icc
{
    private const uint FormatRgb16 = (4u << 16) | (3u << 3) | 2u; // native-endian TYPE_RGB_16
    private const uint RelativeColorimetric = 1;
    private const uint DisableOptimization = 0x0100; // avoid acceleration via lower-resolution lookup tables
    internal delegate void TransformRow(ReadOnlySpan<ushort> rgb, Span<ushort> result);

    internal static unsafe T WithSrgbTransform<T>(byte[] profile, CancellationToken cancellationToken,
        Func<TransformRow, T> use)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateMatrixProfile(profile);
        if (!TryLoadLibrary(out var library))
            throw new InvalidOperationException("RGB16 ICC conversion requires the optional Little CMS 2 library.");
        IntPtr source = IntPtr.Zero, srgb = IntPtr.Zero, transform = IntPtr.Zero;
        try
        {
            var close = Bind<CloseProfile>("cmsCloseProfile");
            var delete = Bind<DeleteTransform>("cmsDeleteTransform");
            var open = Bind<OpenProfile>("cmsOpenProfileFromMem");
            var createSrgb = Bind<CreateSrgb>("cmsCreate_sRGBProfile");
            var getColorSpace = Bind<GetColorSpace>("cmsGetColorSpace");
            var isMatrix = Bind<IsMatrixShaper>("cmsIsMatrixShaper");
            var create = Bind<CreateTransform>("cmsCreateTransform");
            var convert = Bind<DoTransform>("cmsDoTransform");
            fixed (byte* bytes = profile)
            {
                try
                {
                    source = open((IntPtr)bytes, (uint)profile.Length);
                    if (source == IntPtr.Zero || getColorSpace(source) != 0x52474220 || isMatrix(source) == 0)
                        throw new InvalidDataException("Little CMS could not read a matrix/shaper RGB ICC profile.");
                    cancellationToken.ThrowIfCancellationRequested();
                    srgb = createSrgb();
                    if (srgb == IntPtr.Zero)
                        throw new InvalidOperationException("Little CMS could not create the sRGB working profile.");
                    transform = create(source, FormatRgb16, srgb, FormatRgb16, RelativeColorimetric, DisableOptimization);
                    if (transform == IntPtr.Zero)
                        throw new InvalidDataException("Little CMS could not build the embedded RGB-to-sRGB transform.");
                    cancellationToken.ThrowIfCancellationRequested();
                    return use(ConvertRow);
                }
                finally
                {
                    if (transform != IntPtr.Zero) { delete(transform); transform = IntPtr.Zero; }
                    if (srgb != IntPtr.Zero) close(srgb);
                    if (source != IntPtr.Zero) close(source);
                }
            }

            void ConvertRow(ReadOnlySpan<ushort> rgb, Span<ushort> result)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (transform == IntPtr.Zero) throw new ObjectDisposedException(nameof(TransformRow));
                if (rgb.IsEmpty || rgb.Length % 3 != 0 || result.Length != rgb.Length ||
                    rgb.Length > 3 * HighDepthPng.MaxSide || rgb.Overlaps(result))
                    throw new ArgumentException("Expected separate packed RGB16 rows of matching bounded length.");
                fixed (ushort* input = rgb, output = result)
                    convert(transform, (IntPtr)input, (IntPtr)output, (uint)(rgb.Length / 3));
            }
        }
        catch (EntryPointNotFoundException ex)
        {
            throw new InvalidOperationException("The installed Little CMS 2 library does not support RGB16 ICC conversion.", ex);
        }
        finally { NativeLibrary.Free(library); }

        TDelegate Bind<TDelegate>(string symbol) where TDelegate : Delegate =>
            Marshal.GetDelegateForFunctionPointer<TDelegate>(NativeLibrary.GetExport(library, symbol));
    }

    private static bool TryLoadLibrary(out IntPtr handle)
    {
        handle = IntPtr.Zero;
        string? name = OperatingSystem.IsWindows() ? "lcms2.dll"
            : OperatingSystem.IsLinux() ? "liblcms2.so.2" : null;
        return name != null && NativeLibrary.TryLoad(name, typeof(Rgb16Icc).Assembly,
            DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories, out handle);
    }

    private static void ValidateMatrixProfile(ReadOnlySpan<byte> profile)
    {
        if (profile.Length is < 132 or > 4 * 1024 * 1024 ||
            BinaryPrimitives.ReadUInt32BigEndian(profile) != profile.Length ||
            !profile.Slice(36, 4).SequenceEqual("acsp"u8) || profile[8] is not (2 or 4))
            throw new InvalidDataException("Invalid embedded ICC header or profile size.");
        if (!profile.Slice(16, 4).SequenceEqual("RGB "u8))
            throw new InvalidDataException("The embedded ICC profile does not describe RGB samples.");
        uint kind = BinaryPrimitives.ReadUInt32BigEndian(profile[12..]);
        if (kind is not (0x6D6E7472 or 0x73636E72 or 0x73706163) ||
            !profile.Slice(20, 4).SequenceEqual("XYZ "u8))
            throw new InvalidDataException("Choose a conventional RGB display/input matrix profile, not a device-link, output, or abstract ICC profile.");
        uint count = BinaryPrimitives.ReadUInt32BigEndian(profile[128..]);
        if (count > 256 || 132 + 12 * count > profile.Length)
            throw new InvalidDataException("The embedded ICC profile has an invalid or oversized tag table.");
        int tagTableEnd = (int)(132 + 12 * count);
        var signatures = new HashSet<uint>();
        int matrixTags = 0;
        for (int i = 0; i < count; i++)
        {
            var tag = profile.Slice(132 + i * 12, 12);
            uint sig = BinaryPrimitives.ReadUInt32BigEndian(tag);
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(tag[4..]);
            uint size = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
            if (!signatures.Add(sig) || offset < tagTableEnd || (offset & 3) != 0 || size < 8 ||
                (ulong)offset + size > (uint)profile.Length)
                throw new InvalidDataException("The embedded ICC profile contains an invalid tag.");
            // Exclude native LUT processing and coded/HDR transfer metadata in this first
            // slice; color conversion is not tone mapping and must not be advertised as such.
            if (sig is 0x63696370 or 0x41324230 or 0x41324231 or 0x41324232 or 0x41324233 or
                0x42324130 or 0x42324131 or 0x42324132 or 0x42324133 or
                0x44324230 or 0x44324231 or 0x44324232 or 0x44324233 or
                0x42324430 or 0x42324431 or 0x42324432 or 0x42324433)
                throw new InvalidDataException("HDR-coded or LUT ICC profiles are not supported by this RGB16 conversion.");
            var payload = profile.Slice((int)offset, (int)size);
            switch (sig)
            {
                case 0x7258595A: // rXYZ
                case 0x6758595A: // gXYZ
                case 0x6258595A: // bXYZ
                case 0x77747074: // wtpt
                    matrixTags++;
                    goto case 0x626B7074;
                case 0x626B7074: // bkpt
                case 0x6C756D69: // lumi
                    if (payload.Length != 20 || !payload[..4].SequenceEqual("XYZ "u8))
                        throw new InvalidDataException("Invalid RGB matrix or white/black-point ICC colorant.");
                    break;
                case 0x72545243: // rTRC
                case 0x67545243: // gTRC
                case 0x62545243: // bTRC
                    matrixTags++;
                    CheckToneCurve(payload);
                    break;
                case 0x63686164: // chad
                    if (payload.Length != 44 || !payload[..4].SequenceEqual("sf32"u8))
                        throw new InvalidDataException("Invalid ICC chromatic adaptation matrix.");
                    break;
            }
        }
        if (matrixTags != 7)
            throw new InvalidDataException("The ICC profile is missing its RGB matrix, transfer curves or media white point.");
    }

    private static void CheckToneCurve(ReadOnlySpan<byte> payload)
    {
        // Verify the actual tags the native matrix/shaper transform will decode.
        // Bound the curve table before it can drive a native allocation.
        uint type = BinaryPrimitives.ReadUInt32BigEndian(payload);
        if (payload.Length >= 12 && type == 0x63757276 /* curv */)
        {
            uint samples = BinaryPrimitives.ReadUInt32BigEndian(payload[8..]);
            if (samples <= 65536 && FitsTag(payload, 12 + 2 * (int)samples)) return;
        }
        else if (payload.Length >= 12 && type == 0x70617261 /* para */)
        {
            int function = BinaryPrimitives.ReadUInt16BigEndian(payload[8..]);
            int parameters = function switch { 0 => 1, 1 => 3, 2 => 4, 3 => 5, 4 => 7, _ => -1 };
            if (parameters > 0 && FitsTag(payload, 12 + 4 * parameters)) return;
        }
        throw new InvalidDataException("Invalid or unsupported RGB ICC transfer curve.");
    }

    private static bool FitsTag(ReadOnlySpan<byte> payload, int length) =>
        payload.Length >= length && payload.Length - length <= 3 &&
        payload[length..].IndexOfAnyExcept((byte)0) < 0;

    // Winapi uses the platform default (including stdcall where the Windows DLL ABI uses it).
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr OpenProfile(IntPtr profile, uint length);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr CreateSrgb();
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CloseProfile(IntPtr profile);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint GetColorSpace(IntPtr profile);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int IsMatrixShaper(IntPtr profile);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr CreateTransform(
        IntPtr source, uint sourceFormat, IntPtr target, uint targetFormat, uint intent, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void DoTransform(
        IntPtr transform, IntPtr source, IntPtr target, uint pixels);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void DeleteTransform(IntPtr transform);
}
