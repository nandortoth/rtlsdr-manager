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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using RtlSdrManager.Interop;

namespace RtlSdrManager.Tests.Fakes;

/// <summary>
/// What the fake library reports about one attached device.
/// </summary>
/// <param name="Serial">Serial number.</param>
/// <param name="Manufacturer">Manufacturer string.</param>
/// <param name="Product">Product string.</param>
/// <param name="Name">Device name, or null when the library reports none.</param>
internal sealed record FakeDeviceDescription(string Serial, string Manufacturer, string Product, string? Name);

/// <summary>
/// A scriptable stand-in for the native library's enumeration and opening calls.
/// </summary>
internal sealed class FakeRtlSdrLibrary : IRtlSdrLibrary
{
    /// <summary>
    /// Device names as native UTF-8 strings, allocated once per distinct name and kept for the
    /// life of the test run, the way the native library keeps its own.
    /// </summary>
    private static readonly ConcurrentDictionary<string, IntPtr> NativeNames = new();

    /// <summary>The devices the library reports, by position.</summary>
    public List<FakeDeviceDescription> Devices { get; } = [];

    /// <summary>What reading a device's USB strings returns.</summary>
    public int UsbStringsResult { get; set; }

    /// <summary>Thrown by <see cref="Open"/> when set.</summary>
    public Exception? OpenException { get; set; }

    /// <summary>Creates the device returned by <see cref="Open"/>, given its index.</summary>
    public Func<uint, FakeRtlSdrDevice> DeviceFactory { get; set; } = _ => new FakeRtlSdrDevice();

    /// <summary>Every device opened, in order.</summary>
    public List<FakeRtlSdrDevice> OpenedDevices { get; } = [];

    /// <summary>The indices passed to <see cref="Open"/>, in order.</summary>
    public List<uint> OpenedIndices { get; } = [];

    /// <summary>Add a device with a generic description and the given serial number.</summary>
    /// <param name="serial">Serial number.</param>
    /// <returns>This library, for chaining.</returns>
    public FakeRtlSdrLibrary WithDevice(string serial)
    {
        Devices.Add(new FakeDeviceDescription(serial, "Realtek", "RTL2838UHIDIR", "Generic RTL2832U OEM"));
        return this;
    }

    public uint GetDeviceCount() => (uint)Devices.Count;

    public IntPtr GetDeviceName(uint index)
    {
        string? name = index < Devices.Count ? Devices[(int)index].Name : null;
        return name == null ? IntPtr.Zero : NativeNames.GetOrAdd(name, Marshal.StringToCoTaskMemUTF8);
    }

    public int GetDeviceUsbStrings(uint index, byte[]? manufacturer, byte[]? product, byte[]? serial)
    {
        if (UsbStringsResult != 0)
        {
            return UsbStringsResult;
        }

        FakeDeviceDescription device = Devices[(int)index];
        Write(device.Manufacturer, manufacturer);
        Write(device.Product, product);
        Write(device.Serial, serial);
        return 0;
    }

    public IRtlSdrDevice Open(uint index)
    {
        OpenedIndices.Add(index);
        if (OpenException != null)
        {
            throw OpenException;
        }

        FakeRtlSdrDevice device = DeviceFactory(index);
        OpenedDevices.Add(device);
        return device.Connect();
    }

    /// <summary>
    /// Write a string into a zero-filled native buffer, leaving the terminating NUL.
    /// </summary>
    private static void Write(string value, byte[]? buffer)
    {
        if (buffer == null)
        {
            return;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(value);
        Array.Copy(bytes, buffer, Math.Min(bytes.Length, buffer.Length - 1));
    }
}
