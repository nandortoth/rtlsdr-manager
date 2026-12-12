// RTL-SDR Manager Library for .NET
// Copyright (C) 2018-2026 Nandor Toth <dev@nandortoth.com>
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see http://www.gnu.org/licenses.

using System;
using System.Runtime.InteropServices;

namespace RtlSdrManager.Interop;

/// <summary>
/// Utility class to temporarily suppress console output (stdout and stderr) at the native level.
/// This is useful for suppressing diagnostic messages from the native librtlsdr library.
/// </summary>
/// <remarks>
/// Suppression is best effort: if any step fails, the console is left as it was and output is
/// simply not suppressed. Whatever the outcome, no descriptor this class opened is left open,
/// and the console is never left redirected.
/// </remarks>
internal sealed partial class ConsoleOutputSuppressor : IDisposable
{
    /// <summary>
    /// Descriptor of the standard output stream.
    /// </summary>
    private const int StandardOutput = 1;

    /// <summary>
    /// Descriptor of the standard error stream.
    /// </summary>
    private const int StandardError = 2;

    /// <summary>
    /// The file descriptor calls, or null when suppression is not active.
    /// </summary>
    private IFileDescriptors? _descriptors;

    /// <summary>
    /// Duplicate of the original stdout, restored on dispose.
    /// </summary>
    private readonly int _oldStdout = -1;

    /// <summary>
    /// Duplicate of the original stderr, restored on dispose.
    /// </summary>
    private readonly int _oldStderr = -1;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConsoleOutputSuppressor"/> class.
    /// Redirects native stdout and stderr to /dev/null (Unix) or NUL (Windows).
    /// </summary>
    public ConsoleOutputSuppressor() : this(ForCurrentPlatform())
    {
    }

    /// <summary>
    /// Redirect stdout and stderr to the null device through the given calls.
    /// </summary>
    /// <param name="descriptors">The calls to use, or null where suppression is unsupported.</param>
    /// <remarks>
    /// Separate from the public constructor so the unit tests can make each call fail.
    /// </remarks>
    internal ConsoleOutputSuppressor(IFileDescriptors? descriptors)
    {
        if (descriptors == null)
        {
            return;
        }

        int oldStdout = -1;
        int oldStderr = -1;
        int nullDevice = -1;

        try
        {
            // Flush first, so output written before the scope is not swallowed by it.
            _ = descriptors.FlushAll();

            // Keep duplicates of the originals so they can be put back. Without both there
            // would be nothing to restore to, so stop before redirecting anything.
            oldStdout = descriptors.Duplicate(StandardOutput);
            if (oldStdout < 0)
            {
                return;
            }

            oldStderr = descriptors.Duplicate(StandardError);
            if (oldStderr < 0)
            {
                _ = descriptors.Close(oldStdout);
                return;
            }

            // Running out of descriptors is the likely reason this fails, which is exactly when
            // leaking the two duplicates would hurt most.
            nullDevice = descriptors.OpenNullDevice();
            if (nullDevice < 0)
            {
                _ = descriptors.Close(oldStdout);
                _ = descriptors.Close(oldStderr);
                return;
            }

            _ = descriptors.Replace(nullDevice, StandardOutput);
            _ = descriptors.Replace(nullDevice, StandardError);
            _ = descriptors.Close(nullDevice);
        }
        catch
        {
            // A call threw, most likely because the C runtime could not be loaded. Put back
            // whatever was redirected and close whatever was opened, then continue without
            // suppression.
            Abandon(descriptors, oldStdout, oldStderr, nullDevice);
            return;
        }

        _oldStdout = oldStdout;
        _oldStderr = oldStderr;
        _descriptors = descriptors;
    }

    /// <summary>
    /// Restores the original stdout and stderr file descriptors. Safe to call more than once.
    /// </summary>
    public void Dispose()
    {
        // Cleared first, so a second call cannot close the duplicates again: by then their
        // numbers may belong to descriptors something else has opened.
        IFileDescriptors? descriptors = _descriptors;
        _descriptors = null;
        if (descriptors == null)
        {
            return;
        }

        try
        {
            _ = descriptors.FlushAll();  // Flush all streams before restoring
            _ = descriptors.Replace(_oldStdout, StandardOutput);  // Restore stdout
            _ = descriptors.Replace(_oldStderr, StandardError);  // Restore stderr
            _ = descriptors.Close(_oldStdout);
            _ = descriptors.Close(_oldStderr);
        }
        catch
        {
            // Silently fail - best effort restoration
        }
    }

    /// <summary>
    /// The file descriptor calls of the current platform, or null where suppression is not
    /// supported.
    /// </summary>
    private static IFileDescriptors? ForCurrentPlatform()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return WindowsDescriptors.Instance;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ||
            RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            return UnixDescriptors.Instance;
        }

        return null;
    }

    /// <summary>
    /// Undo a partly completed redirection after a call threw. Each step is attempted on its
    /// own, so one failure does not prevent the rest.
    /// </summary>
    private static void Abandon(IFileDescriptors descriptors, int oldStdout, int oldStderr, int nullDevice)
    {
        // Pointing a stream back at its own duplicate is harmless when it was never redirected.
        TryRestore(descriptors, oldStdout, StandardOutput);
        TryRestore(descriptors, oldStderr, StandardError);
        TryClose(descriptors, nullDevice);
    }

    /// <summary>
    /// Point a stream back at its duplicate, then close the duplicate; ignore failures.
    /// </summary>
    private static void TryRestore(IFileDescriptors descriptors, int duplicate, int stream)
    {
        if (duplicate < 0)
        {
            return;
        }

        try
        {
            _ = descriptors.Replace(duplicate, stream);
        }
        catch
        {
            // Best effort: nothing more can be done from here.
        }

        TryClose(descriptors, duplicate);
    }

    /// <summary>
    /// Close a descriptor if one was opened; ignore failures.
    /// </summary>
    private static void TryClose(IFileDescriptors descriptors, int fd)
    {
        if (fd < 0)
        {
            return;
        }

        try
        {
            _ = descriptors.Close(fd);
        }
        catch
        {
            // Best effort: nothing more can be done from here.
        }
    }

    /// <summary>
    /// The Windows C runtime's file descriptor calls.
    /// </summary>
    private sealed class WindowsDescriptors : IFileDescriptors
    {
        public static WindowsDescriptors Instance { get; } = new();

        public int FlushAll() => Windows.fflush(IntPtr.Zero);

        public int Duplicate(int fd) => Windows._dup(fd);

        public int Replace(int source, int target) => Windows._dup2(source, target);

        public int OpenNullDevice() => Windows._open("NUL", Windows.O_WRONLY);

        public int Close(int fd) => Windows._close(fd);
    }

    /// <summary>
    /// The POSIX file descriptor calls, for Linux and macOS.
    /// </summary>
    private sealed class UnixDescriptors : IFileDescriptors
    {
        public static UnixDescriptors Instance { get; } = new();

        public int FlushAll() => Unix.fflush(IntPtr.Zero);

        public int Duplicate(int fd) => Unix.dup(fd);

        public int Replace(int source, int target) => Unix.dup2(source, target);

        public int OpenNullDevice() => Unix.open("/dev/null", Unix.O_WRONLY, 0);

        public int Close(int fd) => Unix.close(fd);
    }

    /// <summary>
    /// Native Windows C runtime functions for file descriptor manipulation.
    /// </summary>
    private static partial class Windows
    {
        public const int O_WRONLY = 0x0001;

        [LibraryImport("msvcrt.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        public static partial int _open(string filename, int oflag);

        [LibraryImport("msvcrt.dll", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        public static partial int _dup(int fd);

        [LibraryImport("msvcrt.dll", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        public static partial int _dup2(int fd1, int fd2);

        [LibraryImport("msvcrt.dll", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        public static partial int _close(int fd);

        [LibraryImport("msvcrt.dll", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        public static partial int fflush(IntPtr stream);
    }

    /// <summary>
    /// Native Unix/Linux/macOS POSIX functions for file descriptor manipulation.
    /// </summary>
    private static partial class Unix
    {
        public const int O_WRONLY = 0x0001;

        [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        public static partial int open(string pathname, int flags, int mode);

        [LibraryImport("libc", EntryPoint = "dup", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        public static partial int dup(int oldfd);

        [LibraryImport("libc", EntryPoint = "dup2", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        public static partial int dup2(int oldfd, int newfd);

        [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        public static partial int close(int fd);

        [LibraryImport("libc", EntryPoint = "fflush", SetLastError = true)]
        [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
        public static partial int fflush(IntPtr stream);
    }
}
