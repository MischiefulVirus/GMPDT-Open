// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;

namespace PaintClone;

/// <summary>Optional Little CMS soft proof. The editor's working and preview space is sRGB.</summary>
internal static class CmykSoftProof
{
    internal const int MaxProfileBytes = 16 * 1024 * 1024;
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

    internal static void ValidateProfile(ReadOnlySpan<byte> profile)
    {
        if (profile.Length < 132 || profile.Length > MaxProfileBytes ||
            BinaryPrimitives.ReadUInt32BigEndian(profile) != (uint)profile.Length ||
            !profile.Slice(36, 4).SequenceEqual("acsp"u8) ||
            !profile.Slice(12, 4).SequenceEqual("prtr"u8) ||
            !profile.Slice(16, 4).SequenceEqual("CMYK"u8))
            throw new InvalidDataException("Choose a valid CMYK output ICC profile, not an RGB or device-link profile.");
    }

    // RGB is interleaved, opaque sRGB, with the input already composited onto white.
    internal static unsafe byte[] Convert(byte[] rgb, byte[] profile, bool simulatePaper)
    {
        ArgumentNullException.ThrowIfNull(rgb);
        ArgumentNullException.ThrowIfNull(profile);
        if (rgb.Length == 0 || rgb.Length % 3 != 0)
            throw new ArgumentException("Expected packed RGB pixels.", nameof(rgb));
        ValidateProfile(profile);

        var libraryName = OperatingSystem.IsWindows() ? "lcms2.dll" : "liblcms2.so.2";
        if (!NativeLibrary.TryLoad(libraryName, typeof(CmykSoftProof).Assembly,
            DllImportSearchPath.SafeDirectories, out var library))
            throw new InvalidOperationException("CMYK soft proof requires Little CMS 2. Install the optional lcms2 system library and try again.");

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
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CreateProofingTransform(
        IntPtr input, uint inputFormat, IntPtr output, uint outputFormat, IntPtr proof, uint intent, uint proofIntent, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Transform(IntPtr transform, IntPtr input, IntPtr output, uint pixels);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DeleteTransform(IntPtr transform);
}
