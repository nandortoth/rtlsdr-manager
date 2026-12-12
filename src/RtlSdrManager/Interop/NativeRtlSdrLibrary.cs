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

namespace RtlSdrManager.Interop;

/// <summary>
/// The production <see cref="IRtlSdrLibrary"/>: forwards every call to <see cref="LibRtlSdr"/>.
/// </summary>
/// <remarks>
/// Stateless, so a single instance serves the whole process. Keep it a pass-through: any
/// logic added here is logic the unit tests cannot reach.
/// </remarks>
internal sealed class NativeRtlSdrLibrary : IRtlSdrLibrary
{
    /// <summary>
    /// The single instance.
    /// </summary>
    public static NativeRtlSdrLibrary Instance { get; } = new();

    /// <summary>
    /// Use <see cref="Instance"/>.
    /// </summary>
    private NativeRtlSdrLibrary()
    {
    }

    /// <inheritdoc />
    public uint GetDeviceCount() => LibRtlSdr.rtlsdr_get_device_count();

    /// <inheritdoc />
    public IntPtr GetDeviceName(uint index) => LibRtlSdr.rtlsdr_get_device_name(index);

    /// <inheritdoc />
    public int GetDeviceUsbStrings(uint index, byte[]? manufacturer, byte[]? product, byte[]? serial) =>
        LibRtlSdr.rtlsdr_get_device_usb_strings(index, manufacturer, product, serial);

    /// <inheritdoc />
    public IRtlSdrDevice Open(uint index) => new NativeRtlSdrDevice(LibRtlSdr.OpenDevice(index));
}
