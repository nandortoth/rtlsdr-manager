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
using RtlSdrManager.Hardware;
using RtlSdrManager.Modes;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// Tuner type, reachable ranges, tuner bandwidth, offset tuning and resetting the buffer.
/// </summary>
public class TunerConfigurationTests
{
    private const string SetTunerBandwidth = nameof(FakeRtlSdrDevice.SetTunerBandwidth);

    #region Tuner type and ranges

    [Fact]
    public void TunerType_IsQueriedOnce()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.E4000);

        Assert.Equal(TunerTypes.E4000, device.TunerType);
        Assert.Equal(TunerTypes.E4000, device.TunerType);

        Assert.Equal(1, fake.CountOf(nameof(FakeRtlSdrDevice.GetTunerType)));
    }

    [Fact]
    public void TunerType_Unknown_Throws_AndIsNotCached()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.Unknown);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.TunerType);
        TestDevices.AssertMessageContains(exception, "tuner type of the device isn't known");

        fake.TunerType = TunerTypes.R820T;
        Assert.Equal(TunerTypes.R820T, device.TunerType);
    }

    [Fact]
    public void SupportedFrequencyRanges_AreTheTunersRanges()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _, f => f.TunerType = TunerTypes.FC2580);

        IReadOnlyList<FrequencyRange> ranges = device.SupportedFrequencyRanges;

        Assert.Equal([FrequencyRange.FromMHz(146, 308), FrequencyRange.FromMHz(438, 924)], ranges);
    }

    [Fact]
    public void SupportedFrequencyRanges_WithDirectSampling_AreTheAdcsRange_EvenForAnUnknownTuner()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _,
            f =>
            {
                f.DirectSampling = 1;
                f.TunerType = TunerTypes.Unknown;
            });

        FrequencyRange range = Assert.Single(device.SupportedFrequencyRanges);

        Assert.Equal(new FrequencyRange(Frequency.FromHz(0u), Frequency.FromHz(14_400_000u)), range);
    }

    [Fact]
    public void SupportedFrequencyRanges_ForAnUnknownTuner_Throw()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _, f => f.TunerType = TunerTypes.Unknown);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.SupportedFrequencyRanges);
    }

    #endregion

    #region Tuner bandwidth

    [Fact]
    public void TunerBandwidth_InAutomaticMode_CannotBeReadOrWritten()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        Assert.Throws<InvalidOperationException>(() => device.TunerBandwidth);
        var exception = Assert.Throws<InvalidOperationException>(
            () => device.TunerBandwidth = Frequency.FromMHz(1));

        TestDevices.AssertMessageContains(exception, "Automatic tuner bandwidth selection mode is enabled",
            "Device index: 0.");
        Assert.Equal(0, fake.CountOf(SetTunerBandwidth));
    }

    [Fact]
    public void TunerBandwidthSelectionMode_Manual_DoesNotTouchTheDevice()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;

        Assert.Empty(fake.Calls);
        Assert.Equal(TunerBandwidthSelectionModes.Manual, device.TunerBandwidthSelectionMode);
    }

    [Fact]
    public void TunerBandwidth_InManualModeBeforeAnyIsSet_Throws()
    {
        // It used to report 0 Hz, which the device was not using; the other getters with
        // nothing set yet throw.
        using RtlSdrManagedDevice device = TestDevices.Create(out _);
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;

        var exception = Assert.Throws<InvalidOperationException>(() => device.TunerBandwidth);

        TestDevices.AssertMessageContains(exception, "Set TunerBandwidth first.", "Device index: 0.");
    }

    [Fact]
    public void TunerBandwidth_FirstWriteRejectedByTheDevice_LeavesNothingToRead()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;
        fake.Fail(SetTunerBandwidth, -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.TunerBandwidth = Frequency.FromMHz(1));

        Assert.Throws<InvalidOperationException>(() => device.TunerBandwidth);
    }

    [Fact]
    public void TunerBandwidth_InManualMode_IsWritten_AndReadsBack()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;

        device.TunerBandwidth = Frequency.FromMHz(1);

        Assert.Equal(["SetTunerBandwidth(1000000)"], fake.Calls);
        Assert.Equal(Frequency.FromMHz(1), device.TunerBandwidth);
    }

    [Fact]
    public void TunerBandwidth_RejectedByTheDevice_Throws_AndKeepsTheOldValue()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;
        device.TunerBandwidth = Frequency.FromMHz(1);
        fake.Fail(SetTunerBandwidth, -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.TunerBandwidth = Frequency.FromMHz(2));

        TestDevices.AssertMessageContains(exception, "tuner bandwidth", "Error code: -1, device index: 0.");
        Assert.Equal(Frequency.FromMHz(1), device.TunerBandwidth);
    }

    [Fact]
    public void TunerBandwidthSelectionMode_Automatic_WritesZero()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;

        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Automatic;

        Assert.Equal(["SetTunerBandwidth(0)"], fake.Calls);
        Assert.Equal(TunerBandwidthSelectionModes.Automatic, device.TunerBandwidthSelectionMode);
    }

    [Fact]
    public void TunerBandwidthSelectionMode_Automatic_RejectedByTheDevice_KeepsTheOldMode()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;
        fake.Fail(SetTunerBandwidth, -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Automatic);

        Assert.Equal(TunerBandwidthSelectionModes.Manual, device.TunerBandwidthSelectionMode);
    }

    [Fact]
    public void TunerBandwidthSelectionMode_SelectingManualAgain_KeepsTheBandwidth()
    {
        // Selecting the mode the device is already in changes nothing on the device.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;
        device.TunerBandwidth = Frequency.FromMHz(1);

        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;

        Assert.Equal(Frequency.FromMHz(1), device.TunerBandwidth);
        Assert.Equal(["SetTunerBandwidth(1000000)"], fake.Calls);
    }

    [Fact]
    public void TunerBandwidthSelectionMode_ReturningToManual_ForgetsTheOldBandwidth()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _);
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;
        device.TunerBandwidth = Frequency.FromMHz(1);

        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Automatic;
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;

        Assert.Throws<InvalidOperationException>(() => device.TunerBandwidth);
    }

    #endregion

    #region Offset tuning and buffer reset

    [Fact]
    public void OffsetTuning_IsWritten_AndReadsBack()
    {
        // On a zero-IF tuner, which is where offset tuning applies.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.E4000);

        device.OffsetTuningMode = OffsetTuningModes.Enabled;

        // The tuner and direct sampling are checked first, so the write is not the only call.
        Assert.Equal("SetOffsetTuning(1)", fake.Calls[^1]);
        Assert.Equal(OffsetTuningModes.Enabled, device.OffsetTuningMode);
    }

    [Theory]
    [InlineData(TunerTypes.R820T)]
    [InlineData(TunerTypes.R828D)]
    public void OffsetTuning_EnablingOnAnR82xx_IsAUsageError(TunerTypes tuner)
    {
        // The device always refuses it there, which used to surface as a bare device failure
        // with code -2.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake, f => f.TunerType = tuner);

        var exception = Assert.Throws<InvalidOperationException>(
            () => device.OffsetTuningMode = OffsetTuningModes.Enabled);

        TestDevices.AssertMessageContains(exception, $"not available on the {tuner} tuner", "Device index: 0.");
        Assert.Equal(0, fake.CountOf(nameof(FakeRtlSdrDevice.SetOffsetTuning)));
    }

    [Theory]
    [InlineData(TunerTypes.R820T)]
    [InlineData(TunerTypes.R828D)]
    public void OffsetTuning_DisablingOnAnR82xx_DoesNothing(TunerTypes tuner)
    {
        // Never on for these tuners, so there is nothing to disable; the device would refuse.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake, f => f.TunerType = tuner);

        device.OffsetTuningMode = OffsetTuningModes.Disabled;

        Assert.Equal(0, fake.CountOf(nameof(FakeRtlSdrDevice.SetOffsetTuning)));
    }

    [Fact]
    public void OffsetTuning_EnablingWhileDirectSampling_IsAUsageError()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f =>
            {
                f.TunerType = TunerTypes.E4000;
                f.DirectSampling = 1;
            });

        var exception = Assert.Throws<InvalidOperationException>(
            () => device.OffsetTuningMode = OffsetTuningModes.Enabled);

        TestDevices.AssertMessageContains(exception, "while direct sampling is active");
        Assert.Equal(0, fake.CountOf(nameof(FakeRtlSdrDevice.SetOffsetTuning)));
    }

    [Fact]
    public void OffsetTuning_DisablingWhileDirectSampling_IsAUsageError()
    {
        // Enabling direct sampling leaves offset tuning on, and the device then refuses to turn
        // it off with a bare -3.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f =>
            {
                f.TunerType = TunerTypes.E4000;
                f.OffsetTuning = 1;
                f.DirectSampling = 1;
            });

        var exception = Assert.Throws<InvalidOperationException>(
            () => device.OffsetTuningMode = OffsetTuningModes.Disabled);

        TestDevices.AssertMessageContains(exception, "Disable DirectSamplingMode first");
        Assert.Equal(0, fake.CountOf(nameof(FakeRtlSdrDevice.SetOffsetTuning)));
    }

    [Theory]
    [InlineData(TunerTypes.R820T)]
    [InlineData(TunerTypes.E4000)]
    public void OffsetTuning_UndefinedValues_AreRejectedAsArguments(TunerTypes tuner)
    {
        // On R82xx tuners an undefined value used to be accepted silently as "disable".
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake, f => f.TunerType = tuner);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => device.OffsetTuningMode = (OffsetTuningModes)2);

        Assert.Equal("value", exception.ParamName);
        Assert.Equal(0, fake.CountOf(nameof(FakeRtlSdrDevice.SetOffsetTuning)));
    }

    [Fact]
    public void OffsetTuning_OnAnUnrecognizedTuner_IsLeftToTheDevice()
    {
        // The tuner is asked of the device directly, so an unrecognized one is not refused here.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.Unknown);

        device.OffsetTuningMode = OffsetTuningModes.Enabled;

        Assert.Contains("SetOffsetTuning(1)", fake.Calls);
    }

    [Fact]
    public void OffsetTuning_FailingToRead_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.GetOffsetTuning), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.OffsetTuningMode);

        TestDevices.AssertMessageContains(exception, "reading the offset tuning", "Error code: -1, device index: 0.");
    }

    [Fact]
    public void OffsetTuning_RejectedByTheDevice_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.E4000);
        fake.Fail(nameof(FakeRtlSdrDevice.SetOffsetTuning), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.OffsetTuningMode = OffsetTuningModes.Enabled);

        TestDevices.AssertMessageContains(exception, "setting offset tuning", "Error code: -1, device index: 0.");
    }

    [Fact]
    public void ResetDeviceBuffer_ResetsTheBuffer()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.ResetDeviceBuffer();

        Assert.Equal(["ResetBuffer()"], fake.Calls);
    }

    [Fact]
    public void ResetDeviceBuffer_RejectedByTheDevice_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.ResetBuffer), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(device.ResetDeviceBuffer);

        TestDevices.AssertMessageContains(exception, "resetting buffer", "Error code: -1, device index: 0.");
    }

    #endregion
}
