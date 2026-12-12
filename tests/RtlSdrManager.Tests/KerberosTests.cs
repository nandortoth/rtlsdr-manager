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
using RtlSdrManager.Exceptions;
using RtlSdrManager.Hardware;
using RtlSdrManager.Modes;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// KerberosSDR mode and frequency dithering. The hardware harness cannot cover these, because
/// they need the KerberosSDR fork of the native library, so these tests are their only check.
/// </summary>
public class KerberosTests
{
    private const string SetDithering = nameof(FakeRtlSdrDevice.SetDithering);

    private static RtlSdrManagedDevice CreateKerberos(out FakeRtlSdrDevice fake)
    {
        RtlSdrManagedDevice device = TestDevices.Create(out fake);
        device.KerberosSDRMode = KerberosSDRModes.Enabled;
        return device;
    }

    #region KerberosSDR mode

    [Fact]
    public void KerberosMode_CanBeEnabled_WithoutTouchingTheDevice()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.KerberosSDRMode = KerberosSDRModes.Enabled;
        device.KerberosSDRMode = KerberosSDRModes.Enabled;

        Assert.Equal(KerberosSDRModes.Enabled, device.KerberosSDRMode);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public void KerberosMode_CannotBeDisabledOnceEnabled()
    {
        // A usage error, which used to be reported as a device failure.
        using RtlSdrManagedDevice device = CreateKerberos(out _);

        var exception = Assert.Throws<InvalidOperationException>(
            () => device.KerberosSDRMode = KerberosSDRModes.Disabled);

        TestDevices.AssertMessageContains(exception, "cannot be disabled once it is enabled");
        Assert.Equal(KerberosSDRModes.Enabled, device.KerberosSDRMode);
    }

    #endregion

    #region Frequency dithering

    [Fact]
    public void Dithering_WithoutKerberosMode_IsAUsageError()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        var exception = Assert.Throws<InvalidOperationException>(
            () => device.FrequencyDitheringMode = FrequencyDitheringModes.Disabled);

        TestDevices.AssertMessageContains(exception, "only when KerberosSDRMode is enabled", "Device index: 0.");
        Assert.Equal(0, fake.CountOf(SetDithering));
    }

    [Fact]
    public void Dithering_WithoutKerberosMode_OnAnUnknownTuner_ReportsTheKerberosError()
    {
        // The message used to read the tuner type, so an unrecognized tuner replaced this
        // error with its own.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.Unknown);

        var exception = Assert.Throws<InvalidOperationException>(
            () => device.FrequencyDitheringMode = FrequencyDitheringModes.Disabled);

        TestDevices.AssertMessageContains(exception, "only when KerberosSDRMode is enabled");
        Assert.Equal(0, fake.CountOf(nameof(FakeRtlSdrDevice.GetTunerType)));
    }

    [Fact]
    public void Dithering_OnATunerOtherThanTheR820T_IsAUsageError()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.E4000);
        device.KerberosSDRMode = KerberosSDRModes.Enabled;

        var exception = Assert.Throws<InvalidOperationException>(
            () => device.FrequencyDitheringMode = FrequencyDitheringModes.Disabled);

        TestDevices.AssertMessageContains(exception, "only on an R820T tuner", "Tuner Type: E4000");
        Assert.Equal(0, fake.CountOf(SetDithering));
    }

    [Theory]
    [InlineData(FrequencyDitheringModes.NotSet)]
    [InlineData((FrequencyDitheringModes)7)]
    public void Dithering_ValuesOtherThanDisabledOrEnabled_AreRejectedAsArguments(FrequencyDitheringModes mode)
    {
        // Checked before anything else, so the answer does not depend on the device's state.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => device.FrequencyDitheringMode = mode);

        Assert.Equal("value", exception.ParamName);
        Assert.Equal(mode, exception.ActualValue);
        Assert.Equal(0, fake.CountOf(SetDithering));
    }

    [Theory]
    [InlineData(FrequencyDitheringModes.Disabled, "SetDithering(0)")]
    [InlineData(FrequencyDitheringModes.Enabled, "SetDithering(1)")]
    public void Dithering_IsWritten(FrequencyDitheringModes mode, string expectedCall)
    {
        using RtlSdrManagedDevice device = CreateKerberos(out FakeRtlSdrDevice fake);

        device.FrequencyDitheringMode = mode;

        Assert.Contains(expectedCall, fake.Calls);
    }

    [Theory]
    [InlineData(FrequencyDitheringModes.Disabled)]
    [InlineData(FrequencyDitheringModes.Enabled)]
    public void Dithering_ReadsBackWhatWasSet(FrequencyDitheringModes mode)
    {
        // The setter used to write the device without storing the value, so the getter kept
        // reporting NotSet.
        using RtlSdrManagedDevice device = CreateKerberos(out _);

        device.FrequencyDitheringMode = mode;

        Assert.Equal(mode, device.FrequencyDitheringMode);
    }

    [Fact]
    public void Dithering_RejectedByTheDevice_Throws_AndKeepsTheOldValue()
    {
        using RtlSdrManagedDevice device = CreateKerberos(out FakeRtlSdrDevice fake);
        device.FrequencyDitheringMode = FrequencyDitheringModes.Disabled;
        fake.Fail(SetDithering, -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.FrequencyDitheringMode = FrequencyDitheringModes.Enabled);

        TestDevices.AssertMessageContains(exception, "frequency dithering", "Error code: -1, device index: 0.");
        Assert.Equal(FrequencyDitheringModes.Disabled, device.FrequencyDitheringMode);
    }

    #endregion
}
