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
using RtlSdrManager.Exceptions;
using RtlSdrManager.Modes;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// Switching direct sampling, and what it does to the center frequency.
/// </summary>
public class DirectSamplingTests
{
    private const string SetCenterFreq = nameof(FakeRtlSdrDevice.SetCenterFreq);

    [Theory]
    [InlineData(0, DirectSamplingModes.Disabled)]
    [InlineData(1, DirectSamplingModes.InPhaseADCInputEnabled)]
    [InlineData(2, DirectSamplingModes.QuadratureADCInputEnabled)]
    public void DirectSamplingMode_ReadsTheDevice(int raw, DirectSamplingModes expected)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _, f => f.DirectSampling = raw);

        Assert.Equal(expected, device.DirectSamplingMode);
    }

    [Fact]
    public void DirectSamplingMode_FailingToRead_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.GetDirectSampling), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.DirectSamplingMode);

        TestDevices.AssertMessageContains(exception, "reading the direct sampling", "Error code: -1, device index: 0.");
    }

    [Fact]
    public void Enabling_WithAFrequencyBeyondTheAdc_ResetsItToZero()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.CenterFrequency = 100_000_000);

        device.DirectSamplingMode = DirectSamplingModes.InPhaseADCInputEnabled;

        IReadOnlyList<string> calls = fake.Calls;
        int enabled = IndexOf(calls, "SetDirectSampling(1)");
        int reset = IndexOf(calls, "SetCenterFreq(0)");
        Assert.True(enabled >= 0 && reset > enabled, string.Join(", ", calls));
        Assert.Equal(Frequency.FromHz(0u), device.CenterFrequency);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(7_100_000u)]
    [InlineData(14_400_000u)]
    public void Enabling_WithAFrequencyTheAdcReaches_LeavesItAlone(uint hz)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.CenterFrequency = hz);

        device.DirectSamplingMode = DirectSamplingModes.QuadratureADCInputEnabled;

        Assert.Contains("SetDirectSampling(2)", fake.Calls);
        Assert.Equal(0, fake.CountOf(SetCenterFreq));
        Assert.Equal(hz, fake.CenterFrequency);
    }

    [Fact]
    public void Disabling_WritesTheMode_AndLeavesTheFrequencyAlone()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f =>
            {
                f.DirectSampling = 1;
                f.CenterFrequency = 7_100_000;
            });

        device.DirectSamplingMode = DirectSamplingModes.Disabled;

        Assert.Contains("SetDirectSampling(0)", fake.Calls);
        Assert.Equal(0, fake.CountOf(SetCenterFreq));
    }

    [Fact]
    public void Enabling_RejectedByTheDevice_Throws_WithoutTheReapplyNote()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetDirectSampling), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.DirectSamplingMode = DirectSamplingModes.InPhaseADCInputEnabled);

        TestDevices.AssertMessageContains(exception, "direct sampling mode", "Error code: -1, device index: 0.");
        Assert.DoesNotContain("The mode was changed", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, fake.CountOf(SetCenterFreq));
    }

    [Fact]
    public void Disabling_RejectedByTheDevice_ExplainsThatTheModeStillChanged()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.DirectSampling = 1);
        fake.Fail(nameof(FakeRtlSdrDevice.SetDirectSampling), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.DirectSamplingMode = DirectSamplingModes.Disabled);

        TestDevices.AssertMessageContains(exception, "Error code: -1, device index: 0.",
            "The mode was changed", "Set a frequency the tuner supports.");
    }

    [Fact]
    public void ASwitchRejectedByTheDevice_LeavesTheCenterFrequencyUnknown()
    {
        // Switching re-applies the frequency, and a failed attempt resets it on the device.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f =>
            {
                f.DirectSampling = 1;
                f.CenterFrequency = 7_100_000;
            });
        fake.Fail(nameof(FakeRtlSdrDevice.SetDirectSampling), -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.DirectSamplingMode = DirectSamplingModes.Disabled);

        var exception = Assert.Throws<InvalidOperationException>(() => device.CenterFrequency);
        TestDevices.AssertMessageContains(exception, "center frequency the device is using is not known");
    }

    private static int IndexOf(IReadOnlyList<string> calls, string call)
    {
        for (int i = 0; i < calls.Count; i++)
        {
            if (calls[i] == call)
            {
                return i;
            }
        }

        return -1;
    }
}
