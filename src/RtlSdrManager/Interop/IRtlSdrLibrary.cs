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
/// The calls into the native library that need no opened device: enumeration and opening.
/// </summary>
/// <remarks>
/// This is the seam between the managed logic and the native library. Production code uses
/// <see cref="NativeRtlSdrLibrary"/>, which forwards every call unchanged; the unit tests
/// substitute a fake, so the managed logic can be exercised without a device or the native
/// library installed.
/// <para>
/// Implementations must not add logic of their own. Return codes pass through raw, so that
/// everything worth testing stays in the managed classes, where the fake can reach it.
/// </para>
/// </remarks>
internal interface IRtlSdrLibrary
{
    /// <summary>
    /// Get the number of devices present on the system (<c>rtlsdr_get_device_count</c>).
    /// </summary>
    /// <returns>The number of devices.</returns>
    uint GetDeviceCount();

    /// <summary>
    /// Get the name of a device (<c>rtlsdr_get_device_name</c>).
    /// </summary>
    /// <param name="index">Index of the device.</param>
    /// <returns>Pointer to a UTF-8 string owned by the native library, or zero.</returns>
    IntPtr GetDeviceName(uint index);

    /// <summary>
    /// Get the USB strings of a device (<c>rtlsdr_get_device_usb_strings</c>).
    /// </summary>
    /// <param name="index">Index of the device.</param>
    /// <param name="manufacturer">Buffer of 256 bytes for the manufacturer, or null.</param>
    /// <param name="product">Buffer of 256 bytes for the product, or null.</param>
    /// <param name="serial">Buffer of 256 bytes for the serial number, or null.</param>
    /// <returns>0 on success.</returns>
    int GetDeviceUsbStrings(uint index, byte[]? manufacturer, byte[]? product, byte[]? serial);

    /// <summary>
    /// Open a device (<c>rtlsdr_open</c>).
    /// </summary>
    /// <param name="index">Index of the device.</param>
    /// <returns>The opened device; disposing it closes the device.</returns>
    /// <exception cref="Exceptions.RtlSdrLibraryExecutionException">
    /// Thrown when the device cannot be opened.
    /// </exception>
    IRtlSdrDevice Open(uint index);
}
