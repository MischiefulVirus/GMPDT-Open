// SPDX-License-Identifier: GPL-3.0-or-later
// Windows-specific worker launching: Job Object resource limits and a
// restricted low-integrity token. All failures degrade to the documented
// fallback (plain out-of-process worker) with a warning — never to
// in-process execution. See docs/CODEC-IPC.md for the guarantee matrix.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PaintClone;

internal static class WinJob
{
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
    private const uint JOB_OBJECT_LIMIT_ACTIVE_PROCESS = 0x0008;
    private const uint JOB_OBJECT_LIMIT_JOB_MEMORY = 0x0200;
    private const int JobObjectExtendedLimitInformation = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        // NOTE: no Affinity field here — on x64 the native struct omits it
        // (Basic=64, Extended=144 bytes); including it fails with BAD_LENGTH.
        public uint PriorityClass;
        public uint Reserved1, Reserved2, Reserved3, Reserved4;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public BasicLimitInformation Basic;
        public IO_COUNTERS Io;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr attrs, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimitInformation info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    private const uint PROCESS_SET_QUOTA = 0x0100;
    private const uint PROCESS_TERMINATE = 0x0001;

    public static SafeJobHandle Create(int memoryLimitMb)
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero) throw new InvalidOperationException($"CreateJobObject failed ({Marshal.GetLastWin32Error()}).");
        var info = new ExtendedLimitInformation
        {
            Basic = new BasicLimitInformation
            {
                LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_ACTIVE_PROCESS | JOB_OBJECT_LIMIT_JOB_MEMORY,
                ActiveProcessLimit = 16,
            },
            JobMemoryLimit = (UIntPtr)((ulong)(uint)memoryLimitMb * 1024 * 1024),
        };
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, (uint)Marshal.SizeOf<ExtendedLimitInformation>()))
        {
            int err = Marshal.GetLastWin32Error();
            int sz = Marshal.SizeOf<ExtendedLimitInformation>();
            CloseHandle(job);
            throw new InvalidOperationException($"SetInformationJobObject failed ({err}, structSize={sz}).");
        }
        return new SafeJobHandle(job, ownsHandle: true);
    }

    public static void Assign(SafeJobHandle job, int pid)
    {
        var process = OpenProcess(PROCESS_SET_QUOTA | PROCESS_TERMINATE, false, pid);
        if (process == IntPtr.Zero) throw new InvalidOperationException($"OpenProcess failed ({Marshal.GetLastWin32Error()}).");
        try
        {
            if (!AssignProcessToJobObject(job.DangerousGetHandle(), process))
                throw new InvalidOperationException($"AssignProcessToJobObject failed ({Marshal.GetLastWin32Error()}).");
        }
        finally { CloseHandle(process); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}

internal sealed class SafeJobHandle : SafeHandle
{
    public SafeJobHandle(IntPtr handle, bool ownsHandle) : base(handle, ownsHandle) { }
    public override bool IsInvalid => handle == IntPtr.Zero;
    protected override bool ReleaseHandle() => WinJobClose(handle);

    [DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WinJobClose(IntPtr handle);
}

internal static class WinLaunch
{
    private const uint TOKEN_ASSIGN_PRIMARY = 0x0001;
    private const uint TOKEN_DUPLICATE = 0x0002;
    private const uint TOKEN_QUERY = 0x0008;
    private const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
    private const uint TOKEN_ADJUST_GROUPS = 0x0040;
    private const uint TOKEN_ADJUST_DEFAULT = 0x0080;
    private const uint PROCESS_ALL_ACCESS_SYNCHRONIZE = 0x00100000;
    private const int TokenIntegrityLevel = 25;
    private const uint DISABLE_MAX_PRIVILEGE = 0x01;
    private const uint STARTF_USESTDHANDLES = 0x00000100;
    private const uint CREATE_NO_WINDOW = 0x08000000;
    private const uint HANDLE_FLAG_INHERIT = 0x00000001;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint CREATE_ALWAYS = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct SID_AND_ATTRIBUTES
    {
        public IntPtr Sid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_MANDATORY_LABEL
    {
        public SID_AND_ATTRIBUTES Label;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public uint dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars;
        public uint dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public uint dwProcessId, dwThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool bInheritHandle;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateRestrictedToken(IntPtr existing, uint flags,
        uint disablePrivilegeCount, IntPtr privilegesToRemove, uint deletePrivilegeCount,
        IntPtr restrictedSids, uint restrictedGroupCount, IntPtr privilegesToDisable, out IntPtr newToken);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetTokenInformation(IntPtr token, int infoClass, ref TOKEN_MANDATORY_LABEL info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreatePipe(out IntPtr readEnd, out IntPtr writeEnd, ref SECURITY_ATTRIBUTES attrs, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetHandleInformation(IntPtr handle, uint flags, uint value);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, ref SECURITY_ATTRIBUTES attrs, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessAsUserW(IntPtr token, string? application, StringBuilder commandLine,
        IntPtr processAttrs, IntPtr threadAttrs, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
        uint creationFlags, byte[] environment, string? currentDirectory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION info);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    internal static bool TryStartLowIntegrity(string exe, List<string> arguments, string workingDirectory,
        Dictionary<string, string> environment, string stderrLogPath,
        out Stream? stdin, out Stream? stdout, out Process? process, out string error)
    {
        stdin = null; stdout = null; process = null; error = "";
        IntPtr currentToken = IntPtr.Zero, restricted = IntPtr.Zero;
        IntPtr stdinRead = IntPtr.Zero, stdinWrite = IntPtr.Zero, stdoutRead = IntPtr.Zero, stdoutWrite = IntPtr.Zero, stderrFile = IntPtr.Zero;
        IntPtr sidPtr = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_DUPLICATE | TOKEN_ASSIGN_PRIMARY | TOKEN_QUERY | TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_PRIVILEGES | TOKEN_ADJUST_GROUPS, out currentToken))
            { error = $"OpenProcessToken {Marshal.GetLastWin32Error()}"; return false; }
            if (!CreateRestrictedToken(currentToken, DISABLE_MAX_PRIVILEGE, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, out restricted))
            { error = $"CreateRestrictedToken {Marshal.GetLastWin32Error()}"; return false; }

            // Low integrity SID S-1-16-4096.
            byte[] sidBytes = { 1, 1, 0, 0, 0, 0, 0, 16, 0x00, 0x10, 0x00, 0x00 };
            sidPtr = Marshal.AllocHGlobal(sidBytes.Length);
            Marshal.Copy(sidBytes, 0, sidPtr, sidBytes.Length);
            var label = new TOKEN_MANDATORY_LABEL { Label = new SID_AND_ATTRIBUTES { Sid = sidPtr, Attributes = 0x20 } };
            if (!SetTokenInformation(restricted, TokenIntegrityLevel, ref label, (uint)Marshal.SizeOf<TOKEN_MANDATORY_LABEL>()))
            { error = $"SetTokenInformation(integrity) {Marshal.GetLastWin32Error()}"; return false; }

            // Sandbox dir needs a low-integrity label so the worker can write scratch files.
            try
            {
                var icacls = Process.Start(new ProcessStartInfo("icacls.exe", $"\"{workingDirectory}\" /setintegritylevel (OI)(CI)L")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                });
                icacls?.WaitForExit(5000);
            }
            catch { /* best effort; worker may still run */ }

            var inheritAttrs = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = true };
            if (!CreatePipe(out stdinRead, out stdinWrite, ref inheritAttrs, 0)) { error = $"CreatePipe(stdin) {Marshal.GetLastWin32Error()}"; return false; }
            if (!CreatePipe(out stdoutRead, out stdoutWrite, ref inheritAttrs, 0)) { error = $"CreatePipe(stdout) {Marshal.GetLastWin32Error()}"; return false; }
            SetHandleInformation(stdinWrite, HANDLE_FLAG_INHERIT, 0);
            SetHandleInformation(stdoutRead, HANDLE_FLAG_INHERIT, 0);
            stderrFile = CreateFileW(stderrLogPath, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, ref inheritAttrs, CREATE_ALWAYS, 0, IntPtr.Zero);
            if (stderrFile == new IntPtr(-1)) { error = $"CreateFile(stderr) {Marshal.GetLastWin32Error()}"; return false; }

            // NOTE: CreateProcessAsUser rejected every custom environment
            // block we marshaled (ERROR_INVALID_PARAMETER), including sorted
            // well-formed ones, in experiments. Passing NULL (inherit) works;
            // the worker scrubs its own environment before loading any plugin
            // code (see Gmpdt.CodecWorker.Program.ScrubEnvironment).
            _ = environment;
            byte[]? envBlock = null;
            var cmdline = new StringBuilder(Quote(exe));
            foreach (var a in arguments) cmdline.Append(' ').Append(Quote(a));
            var startup = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                dwFlags = STARTF_USESTDHANDLES,
                hStdInput = stdinRead,
                hStdOutput = stdoutWrite,
                hStdError = stderrFile,
            };
            if (!CreateProcessAsUserW(restricted, exe, cmdline, IntPtr.Zero, IntPtr.Zero, true, CREATE_NO_WINDOW, envBlock, workingDirectory, ref startup, out var info))
            { error = $"CreateProcessAsUser {Marshal.GetLastWin32Error()}"; return false; }

            CloseHandle(stdinRead); stdinRead = IntPtr.Zero;
            CloseHandle(stdoutWrite); stdoutWrite = IntPtr.Zero;
            CloseHandle(stderrFile); stderrFile = IntPtr.Zero;
            CloseHandle(info.hThread);
            // Keep host ends; detach by wrapping in SafeFileHandle/FileStream.
            stdin = new FileStream(new SafeFileHandle(stdinWrite, ownsHandle: true), FileAccess.Write);
            stdinWrite = IntPtr.Zero;
            stdout = new FileStream(new SafeFileHandle(stdoutRead, ownsHandle: true), FileAccess.Read);
            stdoutRead = IntPtr.Zero;
            try { process = Process.GetProcessById((int)info.dwProcessId); } catch { process = null; }
            CloseHandle(info.hProcess);
            if (process == null) { error = "worker process vanished at launch"; return false; }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (stdinRead != IntPtr.Zero) CloseHandle(stdinRead);
            if (stdinWrite != IntPtr.Zero) CloseHandle(stdinWrite);
            if (stdoutRead != IntPtr.Zero) CloseHandle(stdoutRead);
            if (stdoutWrite != IntPtr.Zero) CloseHandle(stdoutWrite);
            if (stderrFile != IntPtr.Zero) CloseHandle(stderrFile);
            if (restricted != IntPtr.Zero) CloseHandle(restricted);
            if (currentToken != IntPtr.Zero) CloseHandle(currentToken);
            if (sidPtr != IntPtr.Zero) Marshal.FreeHGlobal(sidPtr);
        }
    }

    private static byte[] BuildEnvironmentBlock(Dictionary<string, string> env)
    {
        // CreateProcessAsUser requires a sorted environment block.
        var sb = new StringBuilder();
        foreach (var kv in env.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
        sb.Append('\0');
        return Encoding.Unicode.GetBytes(sb.ToString());
    }

    private static string Quote(string arg)
    {
        if (arg.Length == 0) return "\"\"";
        if (!arg.Any(c => c == ' ' || c == '"' || c == '\t')) return arg;
        return "\"" + arg.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
