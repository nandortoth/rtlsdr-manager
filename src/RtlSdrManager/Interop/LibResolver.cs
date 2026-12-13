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
//
// The source code uses "rtl-sdr" that was released under  GPLv2 license.
// The original work that may be used under the terms of that license,
// please see https://github.com/steve-m/librtlsdr.
//
//   rtl-sdr, turns your Realtek RTL2832 based DVB dongle into a SDR receiver
//   Copyright (C) 2012-2013 by Steve Markgraf <steve@steve-m.de>
//   Copyright (C) 2012 by Dimitri Stolnikov <horiz0n@gmx.net>
//
//   This program is free software: you can redistribute it and/or modify
//   it under the terms of the GNU General Public License as published by
//   the Free Software Foundation, either version 2 of the License, or
//   (at your option) any later version.
//
//   This program is distributed in the hope that it will be useful,
//   but WITHOUT ANY WARRANTY; without even the implied warranty of
//   MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//   GNU General Public License for more details.
//
//   You should have received a copy of the GNU General Public License
//   along with this program.  If not, see http://www.gnu.org/licenses.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace RtlSdrManager.Interop;

/// <summary>
/// Handles cross-platform native library resolution for librtlsdr.
/// </summary>
/// <remarks>
/// The order: the path in <see cref="LibraryPathVariable"/> when it is set, otherwise the
/// runtime's standard resolution, then a fixed list of install locations for the platform.
/// <para>
/// A set variable is final. If its path does not exist or does not load, resolution fails
/// with the reason rather than falling back to an installed copy: someone who set it meant
/// that library, and a silent fallback runs a different one while looking like a success.
/// </para>
/// </remarks>
internal static class LibResolver
{
    private const string LibraryName = "librtlsdr";

    /// <summary>
    /// The environment variable naming a specific library file to load instead of the
    /// installed one.
    /// </summary>
    internal const string LibraryPathVariable = "RTLSDR_LIBRARY_PATH";

    /// <summary>
    /// Registers the custom DLL import resolver for the assembly.
    /// Call this once during initialization.
    /// </summary>
    public static void Register(Assembly assembly) =>
        NativeLibrary.SetDllImportResolver(assembly,
            new OnceResolver(CurrentPlatform(), SystemLoader.Instance).Resolve);

    /// <summary>
    /// Resolves librtlsdr once and answers every later request with the same library.
    /// </summary>
    /// <remarks>
    /// The runtime asks the resolver again for each native function, the first time that
    /// function is called, not once per library. Resolving afresh each time would re-read
    /// <see cref="LibraryPathVariable"/> and resolve a relative path against whatever the
    /// current directory is by then, so functions of one session could fail late, or bind to
    /// different files. Only a library that loaded is kept: a failure is reported again and
    /// retried on the next request, so correcting the cause can still take effect.
    /// </remarks>
    /// <param name="platform">The platform whose install locations to try, or null for none.</param>
    /// <param name="loader">The environment and loader to use.</param>
    internal sealed class OnceResolver(OSPlatform? platform, INativeLibraryLoader loader)
    {
        /// <summary>
        /// Serializes resolution, so concurrent first calls load the library once.
        /// </summary>
        private readonly Lock _resolveLock = new();

        /// <summary>
        /// The library once loaded, or zero until then.
        /// </summary>
        private IntPtr _handle;

        /// <summary>
        /// Resolve a library import; see <see cref="LibResolver.Resolve"/>.
        /// </summary>
        /// <param name="libraryName">The library being imported.</param>
        /// <param name="assembly">The importing assembly.</param>
        /// <param name="searchPath">The search path the import asked for.</param>
        /// <returns>The loaded library, or zero to let the runtime report it as not found.</returns>
        public IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
        {
            // Another library must never be answered with librtlsdr's handle.
            if (libraryName != LibraryName)
            {
                return IntPtr.Zero;
            }

            lock (_resolveLock)
            {
                if (_handle == IntPtr.Zero)
                {
                    _handle = LibResolver.Resolve(libraryName, assembly, searchPath, platform, loader);
                }

                return _handle;
            }
        }
    }

    /// <summary>
    /// Find and load librtlsdr, or report why the configured one cannot be used.
    /// </summary>
    /// <param name="libraryName">The library being imported.</param>
    /// <param name="assembly">The importing assembly.</param>
    /// <param name="searchPath">The search path the import asked for.</param>
    /// <param name="platform">The platform whose install locations to try, or null for none.</param>
    /// <param name="loader">The environment and loader to use.</param>
    /// <returns>The loaded library, or zero to let the runtime report it as not found.</returns>
    /// <exception cref="DllNotFoundException">
    /// Thrown when <see cref="LibraryPathVariable"/> is set but its path cannot be used. The
    /// runtime passes it on to the caller of the first native function, unchanged.
    /// </exception>
    /// <remarks>
    /// The platform and loader are parameters so the unit tests can run every platform's
    /// decisions on any one of them.
    /// </remarks>
    internal static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath,
        OSPlatform? platform, INativeLibraryLoader loader)
    {
        // Only handle librtlsdr
        if (libraryName != LibraryName)
        {
            return IntPtr.Zero;
        }

        // 1. The environment variable override, which is final when set. Whitespace counts
        // as unset: it cannot be a path anyone meant.
        string? configuredPath = loader.GetEnvironmentVariable(LibraryPathVariable);
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return LoadConfigured(configuredPath, loader);
        }

        // 2. Try standard resolution
        if (loader.TryLoadDefault(libraryName, assembly, searchPath, out IntPtr handle))
        {
            return handle;
        }

        // 3. Platform-specific fallback paths
        if (platform is not OSPlatform knownPlatform)
        {
            return IntPtr.Zero;
        }

        FallbackLocations fallbacks = GetFallbackLocations(knownPlatform);
        foreach (string path in fallbacks.Paths)
        {
            if ((!fallbacks.MustExist || loader.FileExists(path)) && loader.TryLoad(path, out handle))
            {
                return handle;
            }
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// A function every librtlsdr exports, checked to tell librtlsdr from another library.
    /// </summary>
    /// <remarks>
    /// The first one the device manager calls, so a library without it could not have been
    /// used anyway.
    /// </remarks>
    private const string ProbeExport = "rtlsdr_get_device_count";

    /// <summary>
    /// Load the library the environment variable names, or explain why it cannot be.
    /// </summary>
    private static IntPtr LoadConfigured(string configuredPath, INativeLibraryLoader loader)
    {
        const string Remedy = "Correct the path, or unset the variable to use the installed librtlsdr.";

        // Resolved against the current directory first. The existence check would use it, but
        // the native loader treats a bare file name as a name to search the system for, so
        // "librtlsdr.so" would pass the check here and then quietly load the installed copy.
        string path = Path.GetFullPath(configuredPath);
        string setTo = path == configuredPath
            ? $"{LibraryPathVariable} is set to '{configuredPath}'"
            : $"{LibraryPathVariable} is set to '{configuredPath}', which resolves to '{path}'";

        if (!loader.FileExists(path))
        {
            throw new DllNotFoundException($"{setTo}, but there is no file there. {Remedy}");
        }

        IntPtr handle;
        try
        {
            handle = loader.Load(path);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            // The loader's message carries the operating system's reason, which is the part
            // that tells a wrong architecture from a corrupt or unrelated file.
            throw new DllNotFoundException(
                $"{setTo}, but that file could not be loaded as librtlsdr: " +
                $"{ex.Message.TrimEnd('.')}. {Remedy}", ex);
        }

        // A file that loads can still be some other library. Without this the failure would
        // surface as a missing entry point on the first call, far from its cause.
        if (!loader.HasExport(handle, ProbeExport))
        {
            loader.Free(handle);
            throw new DllNotFoundException(
                $"{setTo}, but that file is not librtlsdr: it does not provide {ProbeExport}. {Remedy}");
        }

        return handle;
    }

    /// <summary>
    /// The platform whose install locations apply here, or null on any other.
    /// </summary>
    private static OSPlatform? CurrentPlatform()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            return OSPlatform.OSX;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            return OSPlatform.Linux;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return OSPlatform.Windows;
        }

        return null;
    }

    /// <summary>
    /// Where librtlsdr is commonly installed on a platform, in the order to try.
    /// </summary>
    /// <param name="platform">The platform.</param>
    /// <returns>The locations, and whether each must exist as a file before it is tried.</returns>
    internal static FallbackLocations GetFallbackLocations(OSPlatform platform)
    {
        if (platform == OSPlatform.OSX)
        {
            return new FallbackLocations(
            [
                "/opt/homebrew/lib/librtlsdr.dylib",   // Apple Silicon
                "/opt/homebrew/lib/librtlsdr.0.dylib",
                "/usr/local/lib/librtlsdr.dylib",      // Intel Mac
                "/usr/local/lib/librtlsdr.0.dylib"
            ], MustExist: true);
        }

        if (platform == OSPlatform.Linux)
        {
            // Each directory is tried for the unversioned name a development package installs,
            // then the runtime library's own name. That name is librtlsdr.so.0 on most
            // distributions; the 2.0.1 release names it librtlsdr.so.2, with identical exports,
            // and Ubuntu 24.04 and Fedora ship it that way, with no .so.0 at all.
            return new FallbackLocations(
            [
                "/usr/lib/librtlsdr.so",
                "/usr/lib/librtlsdr.so.0",
                "/usr/lib/librtlsdr.so.2",
                "/usr/local/lib/librtlsdr.so",
                "/usr/local/lib/librtlsdr.so.0",
                "/usr/local/lib/librtlsdr.so.2",
                "/usr/lib64/librtlsdr.so",                       // RedHat/Fedora x86_64
                "/usr/lib64/librtlsdr.so.0",
                "/usr/lib64/librtlsdr.so.2",
                "/usr/lib/x86_64-linux-gnu/librtlsdr.so",        // Debian/Ubuntu x86_64
                "/usr/lib/x86_64-linux-gnu/librtlsdr.so.0",
                "/usr/lib/x86_64-linux-gnu/librtlsdr.so.2",
                "/usr/lib/aarch64-linux-gnu/librtlsdr.so",       // Debian/Ubuntu aarch64
                "/usr/lib/aarch64-linux-gnu/librtlsdr.so.0",
                "/usr/lib/aarch64-linux-gnu/librtlsdr.so.2",
                "/usr/lib/arm-linux-gnueabihf/librtlsdr.so",     // Debian/Ubuntu armhf (RPi 32-bit)
                "/usr/lib/arm-linux-gnueabihf/librtlsdr.so.0",
                "/usr/lib/arm-linux-gnueabihf/librtlsdr.so.2",
                "/lib/librtlsdr.so",                             // Alpine/minimal distros
                "/lib/librtlsdr.so.0",
                "/lib/librtlsdr.so.2",
                "/usr/local/lib64/librtlsdr.so",                 // RedHat/Fedora/SUSE local
                "/usr/local/lib64/librtlsdr.so.0",
                "/usr/local/lib64/librtlsdr.so.2"
            ], MustExist: true);
        }

        if (platform == OSPlatform.Windows)
        {
            // Bare names are left to the system's own search, so they cannot be checked for
            // existence first.
            return new FallbackLocations(
            [
                "rtlsdr.dll",
                "librtlsdr.dll",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "rtl-sdr",
                    "rtlsdr.dll"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    "rtl-sdr",
                    "rtlsdr.dll")
            ], MustExist: false);
        }

        return new FallbackLocations([], MustExist: false);
    }

    /// <summary>
    /// Install locations to try, in order.
    /// </summary>
    /// <param name="Paths">The locations.</param>
    /// <param name="MustExist">Whether each must exist as a file before it is tried.</param>
    internal readonly record struct FallbackLocations(IReadOnlyList<string> Paths, bool MustExist);

    /// <summary>
    /// The real environment and the runtime's native loader.
    /// </summary>
    private sealed class SystemLoader : INativeLibraryLoader
    {
        public static SystemLoader Instance { get; } = new();

        public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);

        public bool FileExists(string path) => File.Exists(path);

        public bool TryLoad(string path, out IntPtr handle) => NativeLibrary.TryLoad(path, out handle);

        public bool TryLoadDefault(string libraryName, Assembly assembly, DllImportSearchPath? searchPath,
            out IntPtr handle) =>
            NativeLibrary.TryLoad(libraryName, assembly, searchPath, out handle);

        public IntPtr Load(string path) => NativeLibrary.Load(path);

        public bool HasExport(IntPtr handle, string name) => NativeLibrary.TryGetExport(handle, name, out _);

        public void Free(IntPtr handle) => NativeLibrary.Free(handle);
    }
}
