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

namespace RtlSdrManager.Interop;

/// <summary>
/// The C runtime's file descriptor calls that <see cref="ConsoleOutputSuppressor"/> needs.
/// </summary>
/// <remarks>
/// A seam, so the suppressor's handling of each failing call can be tested without touching
/// the process's real stdout and stderr. The production implementations forward to the
/// platform's C runtime and must stay pass-throughs: return values are the C runtime's, with a
/// negative value meaning failure.
/// </remarks>
internal interface IFileDescriptors
{
    /// <summary>
    /// Flush every C stdio stream (<c>fflush(NULL)</c>).
    /// </summary>
    /// <returns>0 on success.</returns>
    int FlushAll();

    /// <summary>
    /// Duplicate a descriptor (<c>dup</c>).
    /// </summary>
    /// <param name="fd">The descriptor to duplicate.</param>
    /// <returns>The new descriptor, negative on failure.</returns>
    int Duplicate(int fd);

    /// <summary>
    /// Make <paramref name="target"/> refer to what <paramref name="source"/> refers to (<c>dup2</c>).
    /// </summary>
    /// <param name="source">The descriptor to copy.</param>
    /// <param name="target">The descriptor to replace.</param>
    /// <returns>Negative on failure. On success the value differs by platform, so only its sign
    /// is meaningful.</returns>
    int Replace(int source, int target);

    /// <summary>
    /// Open the platform's null device for writing: <c>/dev/null</c>, or <c>NUL</c> on Windows.
    /// </summary>
    /// <returns>The new descriptor, negative on failure.</returns>
    int OpenNullDevice();

    /// <summary>
    /// Close a descriptor (<c>close</c>).
    /// </summary>
    /// <param name="fd">The descriptor to close.</param>
    /// <returns>0 on success.</returns>
    int Close(int fd);
}
