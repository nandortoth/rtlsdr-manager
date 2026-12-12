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
/// Tuner gain mode, tuner gain, the supported gain table, digital AGC and test mode.
/// </summary>
public class GainConfigurationTests
{
    private const string SetTunerGain = nameof(FakeRtlSdrDevice.SetTunerGain);

    private static RtlSdrManagedDevice CreateManual(out FakeRtlSdrDevice fake,
        Action<FakeRtlSdrDevice>? configure = null)
    {
        RtlSdrManagedDevice device = TestDevices.Create(out fake, configure);
        device.TunerGainMode = TunerGainModes.Manual;
        fake.ClearCalls();
        return device;
    }

    #region Tuner gain mode

    [Fact]
    public void TunerGainMode_Manual_IsWritten_AndReadsBack()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.TunerGainMode = TunerGainModes.Manual;

        Assert.Equal(["SetTunerGainMode(1)"], fake.Calls);
        Assert.Equal(TunerGainModes.Manual, device.TunerGainMode);
    }

    [Fact]
    public void TunerGainMode_RejectedByTheDevice_Throws_AndKeepsTheOldMode()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetTunerGainMode), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.TunerGainMode = TunerGainModes.Manual);

        TestDevices.AssertMessageContains(exception, "tuner gain mode", "Error code: -1, device index: 0.");
        Assert.Equal(TunerGainModes.AGC, device.TunerGainMode);
    }

    #endregion

    #region Tuner gain

    [Fact]
    public void TunerGain_InAgcMode_CannotBeReadOrWritten()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        Assert.Throws<InvalidOperationException>(() => device.TunerGain);
        var exception = Assert.Throws<InvalidOperationException>(() => device.TunerGain = 49.6);

        TestDevices.AssertMessageContains(exception, "AGC tuner gain mode is enabled");
        Assert.Equal(0, fake.CountOf(SetTunerGain));
    }

    [Fact]
    public void TunerGain_ReadBeforeAnyIsSet_Throws()
    {
        using RtlSdrManagedDevice device = CreateManual(out _);

        var exception = Assert.Throws<InvalidOperationException>(() => device.TunerGain);

        TestDevices.AssertMessageContains(exception, "Set TunerGain first.");
    }

    [Fact]
    public void TunerGain_IsWrittenInTenthsOfADb_Rounded_AndReadsBack()
    {
        using RtlSdrManagedDevice device = CreateManual(out FakeRtlSdrDevice fake);

        // 49.6 * 10 is 495.99999... in floating point; a plain cast would write 495.
        device.TunerGain = 49.6;

        Assert.Contains("SetTunerGain(496)", fake.Calls);
        Assert.Equal(49.6, device.TunerGain);
    }

    [Fact]
    public void TunerGain_ZeroOnAnR82xx_IsAValidStep_AndReadsBack()
    {
        using RtlSdrManagedDevice device = CreateManual(out FakeRtlSdrDevice fake);

        device.TunerGain = 0.0;

        Assert.Contains("SetTunerGain(0)", fake.Calls);
        Assert.Equal(0.0, device.TunerGain);
    }

    [Fact]
    public void TunerGain_NotASupportedStep_IsRejected_WithoutTouchingTheDevice()
    {
        using RtlSdrManagedDevice device = CreateManual(out FakeRtlSdrDevice fake);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => device.TunerGain = 5.0);

        Assert.Equal("value", exception.ParamName);
        TestDevices.AssertMessageContains(exception, "see SupportedTunerGains");
        Assert.Equal(0, fake.CountOf(SetTunerGain));
    }

    [Fact]
    public void TunerGain_OnATunerWithoutGainControl_SaysSo()
    {
        using RtlSdrManagedDevice device = CreateManual(out FakeRtlSdrDevice fake, f => f.Gains = [0]);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => device.TunerGain = 0.0);

        TestDevices.AssertMessageContains(exception, "does not support manual gain control");
        Assert.Equal(0, fake.CountOf(SetTunerGain));
    }

    [Fact]
    public void TunerGain_RejectedByTheDevice_Throws_AndIsNotRemembered()
    {
        using RtlSdrManagedDevice device = CreateManual(out FakeRtlSdrDevice fake);
        fake.Fail(SetTunerGain, -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.TunerGain = 49.6);

        TestDevices.AssertMessageContains(exception, "tuner gain", "Error code: -1, device index: 0.");
        Assert.Throws<InvalidOperationException>(() => device.TunerGain);
    }

    [Theory]
    [InlineData(TunerGainModes.AGC)]
    [InlineData(TunerGainModes.Manual)]
    public void TunerGain_AfterSelectingManualModeAgain_CannotBeRead(TunerGainModes via)
    {
        // Selecting manual mode reprograms the gain on R82xx tuners (to their minimum) without
        // changing the gain the device reports, which the getter used to pass on.
        using RtlSdrManagedDevice device = CreateManual(out _);
        device.TunerGain = 49.6;

        device.TunerGainMode = via;
        device.TunerGainMode = TunerGainModes.Manual;

        var exception = Assert.Throws<InvalidOperationException>(() => device.TunerGain);
        TestDevices.AssertMessageContains(exception, "Set TunerGain first.");
    }

    [Fact]
    public void TunerGain_AfterAFailedWrite_CannotBeRead()
    {
        // The device forgets its gain when a write fails and reports 0, which the getter used
        // to pass on as a real 0.0 dB while remembering the earlier, successful value.
        using RtlSdrManagedDevice device = CreateManual(out FakeRtlSdrDevice fake);
        device.TunerGain = 49.6;
        fake.Fail(SetTunerGain, -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.TunerGain = 20.7);

        var exception = Assert.Throws<InvalidOperationException>(() => device.TunerGain);
        TestDevices.AssertMessageContains(exception, "Set TunerGain first.");
    }

    #endregion

    #region Supported gains

    [Fact]
    public void SupportedTunerGains_AreReportedInDb()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _);

        List<double> gains = device.SupportedTunerGains;

        Assert.Equal(FakeRtlSdrDevice.R82xxGains.Length, gains.Count);
        Assert.Equal(0.0, gains[0]);
        Assert.Equal(49.6, gains[^1]);
    }

    [Fact]
    public void SupportedTunerGains_ForATunerWithoutGainControl_AreEmpty()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _, f => f.Gains = [0]);

        Assert.Empty(device.SupportedTunerGains);
    }

    [Fact]
    public void SupportedTunerGains_AreQueriedOnce()
    {
        using RtlSdrManagedDevice device = CreateManual(out FakeRtlSdrDevice fake);

        _ = device.SupportedTunerGains;
        device.TunerGain = 49.6;
        device.SetMinimumTunerGain();

        // Once for the count, once for the table, and never again.
        Assert.Equal(2, fake.CountOf(nameof(FakeRtlSdrDevice.GetTunerGains)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void SupportedTunerGains_FailingToCount_Throws(int countResult)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _, f => f.GainCountResult = countResult);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.SupportedTunerGains);

        TestDevices.AssertMessageContains(exception, "amount of the supported gains",
            $"Error code: {countResult}, device index: 0.");
    }

    [Fact]
    public void SupportedTunerGains_FailingToRead_Throws_AndIsRetriedNextTime()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.GainFillResult = -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.SupportedTunerGains);
        TestDevices.AssertMessageContains(exception, "querying the supported gains", "Error code: -1");

        fake.GainFillResult = null;
        Assert.Equal(FakeRtlSdrDevice.R82xxGains.Length, device.SupportedTunerGains.Count);
    }

    [Fact]
    public void SetMaximumTunerGain_WritesTheHighestStep()
    {
        using RtlSdrManagedDevice device = CreateManual(out FakeRtlSdrDevice fake);

        device.SetMaximumTunerGain();

        Assert.Contains("SetTunerGain(496)", fake.Calls);
    }

    [Fact]
    public void SetMinimumTunerGain_WritesTheLowestStep()
    {
        using RtlSdrManagedDevice device = CreateManual(out FakeRtlSdrDevice fake);

        device.SetMinimumTunerGain();

        Assert.Contains("SetTunerGain(0)", fake.Calls);
    }

    [Fact]
    public void SetMinimumAndMaximumTunerGain_InAgcMode_Throw()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        Assert.Throws<InvalidOperationException>(device.SetMinimumTunerGain);
        Assert.Throws<InvalidOperationException>(device.SetMaximumTunerGain);
        Assert.Equal(0, fake.CountOf(SetTunerGain));
    }

    [Fact]
    public void SetMinimumAndMaximumTunerGain_OnATunerWithoutGainControl_Throw()
    {
        using RtlSdrManagedDevice device = CreateManual(out _, f => f.Gains = [0]);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(device.SetMaximumTunerGain);
        Assert.Throws<RtlSdrLibraryExecutionException>(device.SetMinimumTunerGain);

        TestDevices.AssertMessageContains(exception, "no minimum or maximum");
    }

    #endregion

    #region Digital AGC and test mode

    [Fact]
    public void AgcMode_IsWritten_AndReadsBack()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.AGCMode = AGCModes.Enabled;

        Assert.Equal(["SetAgcMode(1)"], fake.Calls);
        Assert.Equal(AGCModes.Enabled, device.AGCMode);
    }

    [Fact]
    public void AgcMode_RejectedByTheDevice_Throws_AndKeepsTheOldMode()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetAgcMode), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.AGCMode = AGCModes.Enabled);

        TestDevices.AssertMessageContains(exception, "AGC mode", "Error code: -1, device index: 0.");
        Assert.Equal(AGCModes.Disabled, device.AGCMode);
    }

    [Fact]
    public void TestMode_IsWritten_AndReadsBack()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.TestMode = TestModes.Enabled;

        Assert.Equal(["SetTestMode(1)"], fake.Calls);
        Assert.Equal(TestModes.Enabled, device.TestMode);
    }

    [Fact]
    public void TestMode_RejectedByTheDevice_Throws_AndKeepsTheOldMode()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetTestMode), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.TestMode = TestModes.Enabled);

        TestDevices.AssertMessageContains(exception, "test mode", "Error code: -1, device index: 0.");
        Assert.Equal(TestModes.Disabled, device.TestMode);
    }

    #endregion
}
