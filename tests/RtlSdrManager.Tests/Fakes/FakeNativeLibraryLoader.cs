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
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using RtlSdrManager.Interop;

namespace RtlSdrManager.Tests.Fakes;

/// <summary>
/// A scripted environment and native loader, so the resolver's decisions can be checked for
/// every platform without loading anything.
/// </summary>
internal sealed class FakeNativeLibraryLoader : INativeLibraryLoader
{
    /// <summary>The value of RTLSDR_LIBRARY_PATH, or null when unset.</summary>
    public string? LibraryPathVariable { get; set; }

    /// <summary>Paths that exist as files.</summary>
    public HashSet<string> ExistingFiles { get; } = [];

    /// <summary>Paths and bare names that load, with the handle each returns.</summary>
    public Dictionary<string, IntPtr> Loadable { get; } = [];

    /// <summary>The handle the runtime's standard resolution finds, or null when it finds none.</summary>
    public IntPtr? DefaultHandle { get; set; }

    /// <summary>What <see cref="Load"/> throws for a path that does not load.</summary>
    public Exception LoadFailure { get; set; } =
        new DllNotFoundException("dlopen failed: not a mach-o file.");

    /// <summary>Every attempt to load, in order: paths, or "default" for the standard resolution.</summary>
    public List<string> LoadAttempts { get; } = [];

    /// <summary>Loaded libraries that are not librtlsdr: they export none of its functions.</summary>
    public HashSet<IntPtr> ForeignLibraries { get; } = [];

    /// <summary>Libraries released, in order.</summary>
    public List<IntPtr> Freed { get; } = [];

    public string? GetEnvironmentVariable(string name) =>
        name == LibResolver.LibraryPathVariable ? LibraryPathVariable : null;

    public bool FileExists(string path) => ExistingFiles.Contains(path);

    public bool TryLoad(string path, out IntPtr handle)
    {
        LoadAttempts.Add(path);
        return Loadable.TryGetValue(path, out handle);
    }

    public bool TryLoadDefault(string libraryName, Assembly assembly, DllImportSearchPath? searchPath,
        out IntPtr handle)
    {
        LoadAttempts.Add("default");
        handle = DefaultHandle ?? IntPtr.Zero;
        return DefaultHandle != null;
    }

    public IntPtr Load(string path)
    {
        LoadAttempts.Add(path);
        return Loadable.TryGetValue(path, out IntPtr handle) ? handle : throw LoadFailure;
    }

    public bool HasExport(IntPtr handle, string name) => !ForeignLibraries.Contains(handle);

    public void Free(IntPtr handle) => Freed.Add(handle);
}
