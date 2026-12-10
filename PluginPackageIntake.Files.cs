// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PaintClone;

internal static partial class PluginPackageIntake
{
    // FileAttributes on Unix does not distinguish a regular file from a FIFO. Never
    // open a potentially blocking special file for data before checking its type.
    internal static FileStream OpenRegularRead(string path)
    {
        path = Path.GetFullPath(path);
        RequireDirectories(Path.GetDirectoryName(path) ?? throw new InvalidDataException("Missing package folder."));
        if (OperatingSystem.IsLinux()) return OpenLinuxRegular(path);
        if (OperatingSystem.IsWindows()) return OpenWindowsRegular(path);
        throw new PlatformNotSupportedException("Verified plugin files require Windows or Linux.");
    }

    private static FileStream OpenWindowsRegular(string path)
    {
        // Open the leaf itself, not its reparse target. Deny concurrent writers/deletion
        // while the exact bytes are read. Confirm the file type on the handle we retain.
        const uint genericRead = 0x80000000, shareRead = 1, openExisting = 3;
        const uint openReparsePoint = 0x00200000, sequentialScan = 0x08000000;
        var file = CreateFileW(path, genericRead, shareRead, IntPtr.Zero, openExisting, openReparsePoint | sequentialScan, IntPtr.Zero);
        if (file.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            file.Dispose();
            if (error == 2) throw new FileNotFoundException("Package file not found.", path);
            if (error == 3) throw new DirectoryNotFoundException("Package folder not found.");
            throw new IOException("Cannot open package file.", new Win32Exception(error));
        }
        try
        {
            if (GetFileType(file) != 1 || !GetFileInformationByHandleEx(file, 9, out var tag, 8) ||
                (tag.Attributes & (FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint)) != 0)
                throw new InvalidDataException("Plugin files must be regular files, not links or devices.");
            return new FileStream(file, FileAccess.Read);
        }
        catch { file.Dispose(); throw; }
    }

    private static FileStream OpenLinuxRegular(string path)
    {
        // Stable Linux UAPI: obtain a path-only descriptor without opening a FIFO or
        // device for data. Pin that inode, inspect its type, then reopen the pinned
        // descriptor for data through procfs. Fail closed where this is unavailable.
        int noFollow = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 or Architecture.X86 => 1 << 17,
            Architecture.Arm64 or Architecture.Arm => 1 << 15,
            _ => throw new PlatformNotSupportedException("Unsupported Linux architecture for plugin files.")
        };
        const int pathOnly = 1 << 21, closeOnExec = 1 << 19;
        int fd = LinuxOpen(path, pathOnly | closeOnExec | noFollow);
        if (fd < 0) throw new IOException("Cannot inspect package file.", new Win32Exception(Marshal.GetLastPInvokeError()));
        using var pinned = new SafeFileHandle((IntPtr)fd, ownsHandle: true);
        const int emptyPath = 0x1000;
        const uint type = 1;
        if (LinuxStatx(pinned, "", emptyPath, type, out var status) != 0 ||
            (status.Mask & type) == 0 || (status.Mode & 0xf000) != 0x8000)
            throw new InvalidDataException("Plugin files must be regular files, not links or special entries.");
        // This is a kernel-issued descriptor for our own process, never a package-supplied path.
        var result = new FileStream("/proc/self/fd/" + fd.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FileMode.Open, FileAccess.Read, FileShare.Read);
        GC.KeepAlive(pinned);
        return result;
    }

    internal static void CopyZoneIdentifier(string source, string target, ref long bytesLeft, byte[] buffer)
    {
        if (!OperatingSystem.IsWindows()) return;
        // A stream copy must not strip Windows' downloaded-file marker. Copy only that
        // well-known alternate stream; unknown or oversized zone metadata fails closed.
        FileStream marker;
        try { marker = OpenWindowsRegular(source + ":Zone.Identifier"); }
        catch (FileNotFoundException) { return; }
        catch (IOException error) when (error.InnerException is Win32Exception native &&
            native.NativeErrorCode is 1 or 50 or 87 or 123 && VolumeHasNoNamedStreams(source)) { return; }
        using (marker)
        {
            long length = marker.Length;
            if (length > 64 * 1024 || length > bytesLeft)
                throw new InvalidDataException("A package download marker exceeds the size limit.");
            using var output = new FileStream(target + ":Zone.Identifier", FileMode.CreateNew, FileAccess.Write, FileShare.None);
            CopyExact(marker, output, length, ref bytesLeft, buffer);
        }
    }

    // FAT/exFAT and some other volumes cannot hold an alternate stream. Only ignore
    // an unsupported-stream error when the OS confirms that fact for this source.
    private static bool VolumeHasNoNamedStreams(string path)
    {
        using var source = OpenWindowsRegular(path);
        return GetVolumeInformationByHandleW(source.SafeFileHandle, IntPtr.Zero, 0, out _, out _,
            out uint flags, IntPtr.Zero, 0) && (flags & 0x00040000) == 0; // FILE_NAMED_STREAMS
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationByHandleW(SafeFileHandle file, IntPtr volumeName,
        uint volumeNameChars, out uint serial, out uint maxComponent, out uint flags, IntPtr filesystemName, uint filesystemNameChars);

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTag { internal FileAttributes Attributes; internal uint ReparseTag; }
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Statx { [FieldOffset(0)] internal uint Mask; [FieldOffset(28)] internal ushort Mode; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetFileType(SafeFileHandle file);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int info, out AttributeTag tag, uint size);
    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int LinuxOpen([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int LinuxStatx(SafeFileHandle fd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, out Statx status);
}
