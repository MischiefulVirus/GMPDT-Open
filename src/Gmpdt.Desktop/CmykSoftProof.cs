// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace PaintClone;

/// <summary>Optional Little CMS soft proof. The editor's working and preview space is sRGB.</summary>
internal static class CmykSoftProof
{
    internal const int MaxProfileBytes = CmykPrintProfile.MaxBytes;
    private const uint Rgb8 = (4u << 16) | (3u << 3) | 1u;
    private const uint SoftProofing = 0x4000;
    private const uint RelativeColorimetric = 1;
    private const uint AbsoluteColorimetric = 3;

    internal static byte[] ReadProfile(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length < 132 || input.Length > MaxProfileBytes)
            throw new InvalidDataException("Choose a CMYK printer ICC profile smaller than 16 MB.");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        return bytes;
    }

    internal static void ValidateProfile(ReadOnlySpan<byte> profile) => CmykPrintProfile.Validate(profile);

    internal delegate void PrintRow(ReadOnlySpan<byte> rgb, Span<byte> cmyk);

    // The transform and the pinned profile remain live only inside the supplied callback.
    internal static unsafe void WithPrintConverter(CmykPrintProfile profile, Action<PrintRow> use)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(use);
        const uint Cmyk8 = (6u << 16) | (4u << 3) | 1u;
        const uint BlackPointCompensation = 0x2000;
        var library = OpenLibrary();
        IntPtr printer = IntPtr.Zero, srgb = IntPtr.Zero, transform = IntPtr.Zero;
        try
        {
            var close = Symbol<CloseProfile>("cmsCloseProfile");
            var delete = Symbol<DeleteTransform>("cmsDeleteTransform");
            fixed (byte* data = profile.Data)
            {
                try
                {
                    printer = Symbol<OpenProfile>("cmsOpenProfileFromMem")((IntPtr)data, (uint)profile.Data.Length);
                    if (printer == IntPtr.Zero) throw new InvalidDataException("Little CMS could not open this CMYK printer profile.");
                    srgb = Symbol<CreateSrgb>("cmsCreate_sRGBProfile")();
                    if (srgb == IntPtr.Zero) throw new InvalidOperationException("Could not open the sRGB working profile.");
                    transform = Symbol<CreatePrintTransform>("cmsCreateTransform")(srgb, Rgb8, printer, Cmyk8,
                        RelativeColorimetric, BlackPointCompensation);
                    if (transform == IntPtr.Zero)
                        throw new InvalidDataException("This printer profile cannot convert from sRGB to CMYK.");
                    var convert = Symbol<Transform>("cmsDoTransform");
                    use(ConvertRow);

                    void ConvertRow(ReadOnlySpan<byte> rgb, Span<byte> cmyk)
                    {
                        if (transform == IntPtr.Zero) throw new ObjectDisposedException(nameof(PrintRow));
                        if (rgb.IsEmpty || rgb.Length % 3 != 0 || cmyk.Length != (long)(rgb.Length / 3) * 4)
                            throw new ArgumentException("Expected packed RGB and CMYK rows of matching pixel counts.");
                        fixed (byte* source = rgb, target = cmyk)
                            convert(transform, (IntPtr)source, (IntPtr)target, (uint)(rgb.Length / 3));
                    }
                }
                finally
                {
                    if (transform != IntPtr.Zero) { delete(transform); transform = IntPtr.Zero; }
                    if (srgb != IntPtr.Zero) close(srgb);
                    if (printer != IntPtr.Zero) close(printer);
                }
            }
        }
        catch (EntryPointNotFoundException ex)
        {
            throw new InvalidOperationException("The installed Little CMS library does not support this CMYK conversion.", ex);
        }
        finally { NativeLibrary.Free(library); }

        T Symbol<T>(string name) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
    }

    private static IntPtr OpenLibrary()
    {
        var name = OperatingSystem.IsWindows() ? "lcms2.dll" : "liblcms2.so.2";
        if (!NativeLibrary.TryLoad(name, typeof(CmykSoftProof).Assembly, DllImportSearchPath.SafeDirectories, out var handle))
            throw new InvalidOperationException("ICC-based CMYK features require Little CMS 2. Install the optional lcms2 system library and try again.");
        return handle;
    }

    // RGB is interleaved, opaque sRGB, with the input already composited onto white.
    internal static unsafe byte[] Convert(byte[] rgb, byte[] profile, bool simulatePaper)
    {
        ArgumentNullException.ThrowIfNull(rgb);
        ArgumentNullException.ThrowIfNull(profile);
        if (rgb.Length == 0 || rgb.Length % 3 != 0)
            throw new ArgumentException("Expected packed RGB pixels.", nameof(rgb));
        ValidateProfile(profile);

        var library = OpenLibrary();
        IntPtr printer = IntPtr.Zero, srgb = IntPtr.Zero, transform = IntPtr.Zero;
        try
        {
            var close = Symbol<CloseProfile>("cmsCloseProfile");
            var delete = Symbol<DeleteTransform>("cmsDeleteTransform");
            fixed (byte* data = profile)
            {
                try
                {
                    printer = Symbol<OpenProfile>("cmsOpenProfileFromMem")((IntPtr)data, (uint)profile.Length);
                    if (printer == IntPtr.Zero) throw new InvalidDataException("Little CMS could not read this ICC profile.");
                    srgb = Symbol<CreateSrgb>("cmsCreate_sRGBProfile")();
                    if (srgb == IntPtr.Zero) throw new InvalidOperationException("Could not open the sRGB display profile.");
                    transform = Symbol<CreateProofingTransform>("cmsCreateProofingTransform")(srgb, Rgb8, srgb, Rgb8,
                        printer, RelativeColorimetric, simulatePaper ? AbsoluteColorimetric : RelativeColorimetric, SoftProofing);
                    if (transform == IntPtr.Zero)
                        throw new InvalidDataException("This ICC profile cannot be used for a CMYK soft proof.");

                    var result = new byte[rgb.Length];
                    fixed (byte* source = rgb, target = result)
                        Symbol<Transform>("cmsDoTransform")(transform, (IntPtr)source, (IntPtr)target, (uint)rgb.Length / 3);
                    return result;
                }
                finally
                {
                    if (transform != IntPtr.Zero) delete(transform);
                    if (srgb != IntPtr.Zero) close(srgb);
                    if (printer != IntPtr.Zero) close(printer);
                }
            }
        }
        catch (EntryPointNotFoundException ex)
        {
            throw new InvalidOperationException("The installed Little CMS library does not support ICC proofing.", ex);
        }
        finally { NativeLibrary.Free(library); }

        T Symbol<T>(string name) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr OpenProfile(IntPtr data, uint length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CreateSrgb();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CloseProfile(IntPtr profile);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CreatePrintTransform(
        IntPtr input, uint inputFormat, IntPtr output, uint outputFormat, uint intent, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CreateProofingTransform(
        IntPtr input, uint inputFormat, IntPtr output, uint outputFormat, IntPtr proof, uint intent, uint proofIntent, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Transform(IntPtr transform, IntPtr input, IntPtr output, uint pixels);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DeleteTransform(IntPtr transform);
}
