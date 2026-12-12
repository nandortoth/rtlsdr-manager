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
using System.Reflection;
using System.Runtime.InteropServices;

namespace RtlSdrManager.Interop;

/// <summary>
/// What <see cref="LibResolver"/> asks of the environment and the runtime's native loader.
/// </summary>
/// <remarks>
/// A seam, so the resolver's decisions can be tested on any platform without loading
/// anything: which locations it tries, in what order, and what it does when the configured
/// path is wrong. The production implementation forwards each call unchanged and must stay a
/// pass-through.
/// </remarks>
internal interface INativeLibraryLoader
{
    /// <summary>
    /// Read an environment variable.
    /// </summary>
    /// <param name="name">Name of the variable.</param>
    /// <returns>Its value, or null when it is not set.</returns>
    string? GetEnvironmentVariable(string name);

    /// <summary>
    /// Check whether a file exists at the path.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>True when a file exists there.</returns>
    bool FileExists(string path);

    /// <summary>
    /// Try to load a native library from a path or bare name.
    /// </summary>
    /// <param name="path">The path or name.</param>
    /// <param name="handle">The loaded library, when it loaded.</param>
    /// <returns>True when it loaded.</returns>
    bool TryLoad(string path, out IntPtr handle);

    /// <summary>
    /// Try the runtime's standard resolution for a library imported by an assembly.
    /// </summary>
    /// <param name="libraryName">The library name as imported.</param>
    /// <param name="assembly">The importing assembly.</param>
    /// <param name="searchPath">The search path the import asked for.</param>
    /// <param name="handle">The loaded library, when it loaded.</param>
    /// <returns>True when it loaded.</returns>
    bool TryLoadDefault(string libraryName, Assembly assembly, DllImportSearchPath? searchPath,
        out IntPtr handle);

    /// <summary>
    /// Load a native library from a path, throwing with the reason when it cannot.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The loaded library.</returns>
    /// <exception cref="DllNotFoundException">Thrown when the library cannot be loaded.</exception>
    /// <exception cref="BadImageFormatException">Thrown when the file is not a valid library.</exception>
    IntPtr Load(string path);

    /// <summary>
    /// Check whether a loaded library exports a function.
    /// </summary>
    /// <param name="handle">The loaded library.</param>
    /// <param name="name">The function's name.</param>
    /// <returns>True when the library exports it.</returns>
    bool HasExport(IntPtr handle, string name);

    /// <summary>
    /// Release a loaded library.
    /// </summary>
    /// <param name="handle">The loaded library.</param>
    void Free(IntPtr handle);
}
