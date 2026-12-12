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

using RtlSdrManager.Exceptions;
using RtlSdrManager.Modes;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// What opening a managed device does to the device, and what it leaves behind on failure.
/// </summary>
public class DeviceConstructionTests
{
    [Fact]
    public void Construction_WritesTheDefaultConfiguration_InOrder()
    {
        var fake = new FakeRtlSdrDevice();
        var library = new FakeRtlSdrLibrary { DeviceFactory = _ => fake };

        using var device = new RtlSdrManagedDevice(TestDevices.Info, library);

        // Gain mode automatic, digital AGC off, test mode off, automatic bandwidth.
        Assert.Equal(
            ["SetTunerGainMode(0)", "SetAgcMode(0)", "SetTestMode(0)", "SetTunerBandwidth(0)"],
            fake.Calls);
    }

    [Fact]
    public void Construction_OpensTheDeviceAtItsIndex()
    {
        var library = new FakeRtlSdrLibrary();

        using var device = new RtlSdrManagedDevice(TestDevices.Info with { Index = 3 }, library);

        Assert.Equal([3u], library.OpenedIndices);
        Assert.Equal(3u, device.DeviceInfo.Index);
    }

    [Fact]
    public void Construction_ReportsTheDefaults()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _);

        Assert.Equal(TestDevices.Info, device.DeviceInfo);
        Assert.Equal(TunerGainModes.AGC, device.TunerGainMode);
        Assert.Equal(AGCModes.Disabled, device.AGCMode);
        Assert.Equal(TestModes.Disabled, device.TestMode);
        Assert.Equal(TunerBandwidthSelectionModes.Automatic, device.TunerBandwidthSelectionMode);
        Assert.Equal(KerberosSDRModes.Disabled, device.KerberosSDRMode);
        Assert.Equal(FrequencyDitheringModes.NotSet, device.FrequencyDitheringMode);
        Assert.Equal(16384u * 4, device.MaxAsyncBufferSize);
        Assert.False(device.DropSamplesOnFullBuffer);
        Assert.False(device.UseRawBufferMode);
        Assert.Equal(RtlSdrManagedDevice.DefaultTransferBufferCount, device.TransferBufferCount);
        Assert.Equal(0u, device.DroppedSamplesCount);
        Assert.Null(device.AsyncReadException);
    }

    [Fact]
    public void OpenFailure_Propagates()
    {
        var failure = new RtlSdrLibraryExecutionException("Failed to open RTL-SDR device at index 0.");
        var library = new FakeRtlSdrLibrary { OpenException = failure };

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => new RtlSdrManagedDevice(TestDevices.Info, library));

        Assert.Same(failure, exception);
    }

    [Theory]
    [InlineData(nameof(FakeRtlSdrDevice.SetTunerGainMode))]
    [InlineData(nameof(FakeRtlSdrDevice.SetAgcMode))]
    [InlineData(nameof(FakeRtlSdrDevice.SetTestMode))]
    [InlineData(nameof(FakeRtlSdrDevice.SetTunerBandwidth))]
    public void SetupFailureAfterOpening_ClosesTheDevice_AndRethrows(string failingStep)
    {
        // Nothing else holds the device at this point, so a device left open here would stay
        // open until garbage collection, and an immediate retry would find it busy.
        var fake = new FakeRtlSdrDevice();
        fake.Fail(failingStep, -1);
        var library = new FakeRtlSdrLibrary { DeviceFactory = _ => fake };

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => new RtlSdrManagedDevice(TestDevices.Info, library));

        TestDevices.AssertMessageContains(exception, "Error code: -1, device index: 0.");
        Assert.Equal(1, fake.CloseCount);
    }

    [Fact]
    public void SetupFailure_NamesTheDeviceThatFailed()
    {
        // The device index used to be stored after the setup, so a failure there reported 0
        // whichever device it was.
        var fake = new FakeRtlSdrDevice();
        fake.Fail(nameof(FakeRtlSdrDevice.SetAgcMode), -1);
        var library = new FakeRtlSdrLibrary { DeviceFactory = _ => fake };

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => new RtlSdrManagedDevice(TestDevices.Info with { Index = 3 }, library));

        TestDevices.AssertMessageContains(exception, "device index: 3.");
    }
}
