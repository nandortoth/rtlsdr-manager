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
using System.Linq;
using RtlSdrManager.Exceptions;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// The device manager's own logic: enumeration, friendly names, opening and closing.
/// </summary>
public class DeviceManagerTests
{
    private static RtlSdrDeviceManager CreateManager(out FakeRtlSdrLibrary library, int deviceCount = 2)
    {
        library = new FakeRtlSdrLibrary();
        for (int i = 0; i < deviceCount; i++)
        {
            library.WithDevice($"0000000{i + 1}");
        }

        return new RtlSdrDeviceManager(library);
    }

    #region Enumeration

    [Fact]
    public void Enumeration_ReportsEveryDevice_WithItsStrings()
    {
        var library = new FakeRtlSdrLibrary();
        library.Devices.Add(new FakeDeviceDescription("SN1", "Realtek", "RTL2838UHIDIR", "Generic RTL2832U OEM"));
        library.Devices.Add(new FakeDeviceDescription("SN2", "Nooelec", "NESDR SMArt", "Realtek RTL2832U"));

        var manager = new RtlSdrDeviceManager(library);

        Assert.Equal(2, manager.CountDevices);
        Assert.Equal(new DeviceInfo(0, "SN1", "Realtek", "RTL2838UHIDIR", "Generic RTL2832U OEM"),
            manager.Devices[0]);
        Assert.Equal(new DeviceInfo(1, "SN2", "Nooelec", "NESDR SMArt", "Realtek RTL2832U"),
            manager.Devices[1]);
    }

    [Fact]
    public void Enumeration_ReportsAMissingNameAsEmpty()
    {
        var library = new FakeRtlSdrLibrary();
        library.Devices.Add(new FakeDeviceDescription("SN1", "Realtek", "RTL2838UHIDIR", null));

        var manager = new RtlSdrDeviceManager(library);

        Assert.Equal(string.Empty, manager.Devices[0].Name);
    }

    [Fact]
    public void Enumeration_WithNoDevices_IsEmpty()
    {
        RtlSdrDeviceManager manager = CreateManager(out _, deviceCount: 0);

        Assert.Equal(0, manager.CountDevices);
        Assert.Empty(manager.Devices);
        Assert.Equal(0, manager.CountManagedDevices);
    }

    [Fact]
    public void Enumeration_FailingToReadUsbStrings_Throws()
    {
        var library = new FakeRtlSdrLibrary { UsbStringsResult = -1 }.WithDevice("SN1");

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => new RtlSdrDeviceManager(library));

        TestDevices.AssertMessageContains(exception, "USB strings", "Error code: -1, device index: 0.");
    }

    [Fact]
    public void RefreshDevices_PicksUpNewDevices_AndLeavesOpenedOnesAlone()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library, deviceCount: 1);
        manager.OpenManagedDevice(0, "first");

        library.WithDevice("SN-NEW");
        manager.RefreshDevices();

        Assert.Equal(2, manager.CountDevices);
        Assert.Equal("SN-NEW", manager.Devices[1].Serial);
        Assert.Equal(1, manager.CountManagedDevices);
        Assert.Equal(0, library.OpenedDevices[0].CloseCount);

        manager.CloseAllManagedDevice();
    }

    #endregion

    #region Opening

    [Fact]
    public void OpenManagedDevice_OpensTheIndexedDevice_UnderItsFriendlyName()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);

        manager.OpenManagedDevice(1, "second");

        Assert.Equal([1u], library.OpenedIndices);
        Assert.Equal(1, manager.CountManagedDevices);
        Assert.Equal(manager.Devices[1], manager["second"].DeviceInfo);

        manager.CloseAllManagedDevice();
    }

    [Fact]
    public void OpenManagedDevice_NullName_Throws()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);

        var exception = Assert.Throws<ArgumentNullException>(() => manager.OpenManagedDevice(0, null!));

        Assert.Equal("friendlyName", exception.ParamName);
        Assert.Empty(library.OpenedIndices);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void OpenManagedDevice_EmptyName_Throws(string friendlyName)
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);

        var exception = Assert.Throws<ArgumentException>(() => manager.OpenManagedDevice(0, friendlyName));

        Assert.Equal("friendlyName", exception.ParamName);
        Assert.Empty(library.OpenedIndices);
    }

    [Fact]
    public void OpenManagedDevice_DuplicateName_Throws_WithoutOpeningAgain()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        manager.OpenManagedDevice(0, "radio");

        var exception = Assert.Throws<ArgumentException>(() => manager.OpenManagedDevice(1, "radio"));

        TestDevices.AssertMessageContains(exception, "'radio' already exists");
        Assert.Equal([0u], library.OpenedIndices);

        manager.CloseAllManagedDevice();
    }

    [Fact]
    public void OpenManagedDevice_UnknownIndex_Throws_AndListsTheKnownOnes()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);

        var exception = Assert.Throws<RtlSdrDeviceException>(() => manager.OpenManagedDevice(5, "radio"));

        TestDevices.AssertMessageContains(exception, "index 5 does not exist", "Available device indices: 0, 1.");
        Assert.Empty(library.OpenedIndices);
    }

    [Fact]
    public void OpenManagedDevice_OpenFailure_RegistersNothing_AndFreesTheName()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        library.OpenException = new RtlSdrLibraryExecutionException("busy");

        Assert.Throws<RtlSdrLibraryExecutionException>(() => manager.OpenManagedDevice(0, "radio"));
        Assert.Equal(0, manager.CountManagedDevices);

        library.OpenException = null;
        manager.OpenManagedDevice(0, "radio");
        Assert.Equal(1, manager.CountManagedDevices);

        manager.CloseAllManagedDevice();
    }

    [Fact]
    public void OpenManagedDeviceBySerial_OpensTheDeviceWithThatSerial()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);

        manager.OpenManagedDeviceBySerial("00000002", "radio");

        Assert.Equal([1u], library.OpenedIndices);
        Assert.Equal("00000002", manager["radio"].DeviceInfo.Serial);

        manager.CloseAllManagedDevice();
    }

    #endregion

    #region Lookup, enumeration and closing

    [Fact]
    public void Indexer_UnknownName_Throws()
    {
        RtlSdrDeviceManager manager = CreateManager(out _);

        var exception = Assert.Throws<ArgumentException>(() => manager["missing"]);

        Assert.Equal("friendlyName", exception.ParamName);
        TestDevices.AssertMessageContains(exception, "No managed device with the friendly name 'missing'");
    }

    [Fact]
    public void Indexer_NullOrEmptyName_Throws()
    {
        RtlSdrDeviceManager manager = CreateManager(out _);

        Assert.Throws<ArgumentNullException>(() => manager[null!]);
        Assert.Throws<ArgumentException>(() => manager[" "]);
    }

    [Fact]
    public void Enumerator_YieldsTheOpenedDevices()
    {
        RtlSdrDeviceManager manager = CreateManager(out _);
        manager.OpenManagedDevice(0, "first");
        manager.OpenManagedDevice(1, "second");

        Assert.Equal([0u, 1u], manager.Select(device => device.DeviceInfo.Index).Order());

        manager.CloseAllManagedDevice();
    }

    [Fact]
    public void CloseManagedDevice_ClosesTheDevice_AndForgetsTheName()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        manager.OpenManagedDevice(0, "radio");

        manager.CloseManagedDevice("radio");

        Assert.Equal(1, library.OpenedDevices[0].CloseCount);
        Assert.Equal(0, manager.CountManagedDevices);
        Assert.Throws<ArgumentException>(() => manager["radio"]);
    }

    [Fact]
    public void CloseManagedDevice_InvalidOrUnknownName_Throws()
    {
        RtlSdrDeviceManager manager = CreateManager(out _);

        Assert.Throws<ArgumentNullException>(() => manager.CloseManagedDevice(null!));
        Assert.Throws<ArgumentException>(() => manager.CloseManagedDevice(""));
        Assert.Throws<ArgumentException>(() => manager.CloseManagedDevice("missing"));
    }

    [Fact]
    public void CloseAllManagedDevice_ClosesEveryDevice()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        manager.OpenManagedDevice(0, "first");
        manager.OpenManagedDevice(1, "second");

        manager.CloseAllManagedDevice();

        Assert.Equal(0, manager.CountManagedDevices);
        Assert.All(library.OpenedDevices, device => Assert.Equal(1, device.CloseCount));
    }

    [Fact]
    public void DisposingADeviceDirectly_LeavesItRegistered_CurrentBehavior()
    {
        // Known bug, to be fixed in 0.9.0: the manager does not learn that one of its devices
        // was disposed, so the disposed device stays listed and its name stays taken.
        RtlSdrDeviceManager manager = CreateManager(out _);
        manager.OpenManagedDevice(0, "radio");
        RtlSdrManagedDevice device = manager["radio"];

        device.Dispose();

        Assert.Equal(1, manager.CountManagedDevices);
        Assert.Same(device, manager["radio"]);
        Assert.Throws<ArgumentException>(() => manager.OpenManagedDevice(0, "radio"));

        manager.CloseAllManagedDevice();
    }

    #endregion
}
