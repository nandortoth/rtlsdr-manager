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
using System.Linq;
using RtlSdrManager.Interop;

namespace RtlSdrManager.Tests.Fakes;

/// <summary>
/// A file descriptor table in memory, standing in for the C runtime, so the suppressor's
/// handling of each failing call can be checked without touching the real console.
/// </summary>
/// <remarks>
/// It tracks which descriptors are open and what stdout and stderr currently point at, so a
/// test can assert the end state directly: nothing left open, nothing left redirected.
/// </remarks>
internal sealed class FakeFileDescriptors : IFileDescriptors
{
    /// <summary>What a descriptor refers to.</summary>
    public const string Console = "console";

    /// <summary>What a descriptor refers to.</summary>
    public const string NullDevice = "null device";

    private readonly Dictionary<int, string> _open = new() { [1] = Console, [2] = Console };
    private int _next = 10;

    /// <summary>Every call made, formatted as <c>Name(arg, arg)</c>, in order.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>When set, duplicating this descriptor fails.</summary>
    public int? FailDuplicateOf { get; set; }

    /// <summary>When true, opening the null device fails.</summary>
    public bool FailOpenNullDevice { get; set; }

    /// <summary>When set, replacing this target descriptor throws, as an unloadable runtime would.</summary>
    public int? ThrowOnReplaceOf { get; set; }

    /// <summary>What stdout refers to now.</summary>
    public string Stdout => _open[1];

    /// <summary>What stderr refers to now.</summary>
    public string Stderr => _open[2];

    /// <summary>Descriptors open other than stdin, stdout and stderr: anything here leaked.</summary>
    public IReadOnlyList<int> ExtraOpen => [.. _open.Keys.Where(fd => fd > 2).Order()];

    public int FlushAll()
    {
        Calls.Add("FlushAll()");
        return 0;
    }

    public int Duplicate(int fd)
    {
        Calls.Add($"Duplicate({fd})");
        if (fd == FailDuplicateOf || !_open.TryGetValue(fd, out string? target))
        {
            return -1;
        }

        int duplicate = _next++;
        _open[duplicate] = target;
        return duplicate;
    }

    public int Replace(int source, int target)
    {
        Calls.Add($"Replace({source}, {target})");
        if (target == ThrowOnReplaceOf)
        {
            ThrowOnReplaceOf = null;
            throw new DllNotFoundException("The C runtime could not be loaded.");
        }

        if (!_open.TryGetValue(source, out string? what))
        {
            return -1;
        }

        _open[target] = what;
        return target;
    }

    public int OpenNullDevice()
    {
        Calls.Add("OpenNullDevice()");
        if (FailOpenNullDevice)
        {
            return -1;
        }

        int fd = _next++;
        _open[fd] = NullDevice;
        return fd;
    }

    public int Close(int fd)
    {
        Calls.Add($"Close({fd})");
        return _open.Remove(fd) ? 0 : -1;
    }
}
