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
using RtlSdrManager.Hardware;
using RtlSdrManager.Modes;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// What a disposed device still answers and what it refuses, as documented on
/// <see cref="RtlSdrManagedDevice"/>.
/// </summary>
/// <remarks>
/// Members that reach the device are refused by the device handle in production; the fake
/// imitates that with the same exception, so those cases test the managed side only. The
/// hardware harness checks the real handle.
/// </remarks>
public class DisposalContractTests
{
    private static RtlSdrManagedDevice CreateDisposed(out FakeRtlSdrDevice fake)
    {
        RtlSdrManagedDevice device = TestDevices.Create(out fake);
        device.Dispose();
        return device;
    }

    [Fact]
    public void Dispose_ClosesTheDeviceOnce_EvenWhenCalledTwice()
    {
        using RtlSdrManagedDevice device = CreateDisposed(out FakeRtlSdrDevice fake);

        device.Dispose();

        // Counted from the calls rather than the fake's own close count, which, like the real
        // handle, ignores a second close and so could not show one.
        Assert.Equal(1, fake.CountOf("Dispose"));
    }

    [Fact]
    public void DescriptionAndOutcome_StayReadable()
    {
        using RtlSdrManagedDevice device = CreateDisposed(out _);

        Assert.Equal(TestDevices.Info, device.DeviceInfo);
        Assert.Contains("Index: 0", device.ToString(), StringComparison.Ordinal);
        Assert.Contains("Serial: 00000001", device.ToString(), StringComparison.Ordinal);
        Assert.Null(device.AsyncReadException);
        Assert.Equal(0u, device.DroppedSamplesCount);
    }

    [Fact]
    public void Configuration_StaysReadable()
    {
        using RtlSdrManagedDevice device = CreateDisposed(out _);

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
    }

    [Fact]
    public void TunerType_IsRefused_EvenWhenItWasReadBefore()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        Assert.Equal(TunerTypes.R820T, device.TunerType);

        device.Dispose();

        Assert.Throws<ObjectDisposedException>(() => device.TunerType);
        Assert.Equal(1, fake.CountOf(nameof(FakeRtlSdrDevice.GetTunerType)));
    }

    [Fact]
    public void ReadingMembers_AreRefused_NamingTheDevice()
    {
        using RtlSdrManagedDevice device = CreateDisposed(out FakeRtlSdrDevice fake);

        AssertRefusedByTheDevice(() => device.StartReadSamplesAsync());
        AssertRefusedByTheDevice(device.StopReadSamplesAsync);
        AssertRefusedByTheDevice(() => device.ReadSamples(256));
        AssertRefusedByTheDevice(() => _ = device.AsyncBuffer);
        AssertRefusedByTheDevice(() => device.GetSamplesFromAsyncBuffer(1));
        AssertRefusedByTheDevice(() => device.GetRawSamplesFromAsyncBuffer());
        AssertRefusedByTheDevice(device.ResetDroppedSamplesCounter);

        // Nothing reached the device after it was closed.
        Assert.Equal(["Dispose()"], fake.Calls);
    }

    [Fact]
    public void ReadingSettings_CannotBeChanged()
    {
        using RtlSdrManagedDevice device = CreateDisposed(out _);

        AssertRefusedByTheDevice(() => device.MaxAsyncBufferSize = 1);
        AssertRefusedByTheDevice(() => device.DropSamplesOnFullBuffer = true);
        AssertRefusedByTheDevice(() => device.UseRawBufferMode = true);
        AssertRefusedByTheDevice(() => device.TransferBufferCount = 4);
    }

    [Fact]
    public void MembersThatReachTheDevice_AreRefused()
    {
        using RtlSdrManagedDevice device = CreateDisposed(out _);

        Assert.Throws<ObjectDisposedException>(() => device.CenterFrequency);
        Assert.Throws<ObjectDisposedException>(() => device.SampleRate = Frequency.FromMHz(2.048));
        Assert.Throws<ObjectDisposedException>(() => device.TunerGainMode = TunerGainModes.Manual);
        Assert.Throws<ObjectDisposedException>(() => device.SetBiasTee(BiasTeeModes.Disabled));
        Assert.Throws<ObjectDisposedException>(device.ResetDeviceBuffer);
    }

    /// <summary>
    /// Assert that the member is refused by the managed device's own guard, which names the
    /// managed device rather than the handle underneath it.
    /// </summary>
    private static void AssertRefusedByTheDevice(Action action)
    {
        var exception = Assert.Throws<ObjectDisposedException>(action);
        Assert.Equal(typeof(RtlSdrManagedDevice).FullName, exception.ObjectName);
    }
}
