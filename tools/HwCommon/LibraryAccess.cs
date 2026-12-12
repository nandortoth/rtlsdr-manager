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
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace RtlSdrManager.Tools.Common;

/// <summary>
/// Reaches the device manager, reporting a native library that cannot be loaded as an outcome
/// of its own rather than letting it take the process down.
/// </summary>
/// <remarks>
/// Unhandled, the failure ends the process with exit code 134, the same code the native
/// use-after-free produces, and the scripts and the stress supervisor read that code as a
/// native crash. A missing or unloadable library is a setup mistake, not a finding, so every
/// hardware tool reports it with <see cref="ExitLibraryUnavailable"/> instead.
/// </remarks>
public static class LibraryAccess
{
    /// <summary>
    /// Exit code every hardware tool uses when the native library could not be loaded.
    /// </summary>
    /// <remarks>
    /// Chosen to collide with no tool's other codes, including the stress worker's 3 and 4,
    /// and to stay clear of 134 and 139, which mean the process was killed.
    /// </remarks>
    public const int ExitLibraryUnavailable = 5;

    /// <summary>
    /// Get the device manager, or the reason the native library could not be loaded.
    /// </summary>
    /// <param name="manager">The manager, when the library loaded.</param>
    /// <param name="failure">The reason on one line, when it did not.</param>
    /// <returns>True when the manager is available.</returns>
    /// <remarks>
    /// Only the library failing to load is caught; anything else is a different finding and
    /// propagates as before.
    /// </remarks>
    public static bool TryGetManager([NotNullWhen(true)] out RtlSdrDeviceManager? manager,
        [NotNullWhen(false)] out string? failure)
    {
        try
        {
            manager = RtlSdrDeviceManager.Instance;
            failure = null;
            return true;
        }
        catch (DllNotFoundException ex)
        {
            manager = null;

            // The runtime's own message spans several lines; the tools report on one.
            failure = string.Join(' ', ex.Message
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim()));
            return false;
        }
    }
}
