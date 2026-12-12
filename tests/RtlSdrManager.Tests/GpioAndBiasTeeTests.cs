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
/// The bias tee, and the generic GPIO that only the KerberosSDR fork provides.
/// </summary>
public class GpioAndBiasTeeTests
{
    private const string SetGpio = nameof(FakeRtlSdrDevice.SetGpio);

    #region Bias tee

    [Theory]
    [InlineData(BiasTeeModes.Enabled, "SetBiasTee(1)")]
    [InlineData(BiasTeeModes.Disabled, "SetBiasTee(0)")]
    public void SetBiasTee_WritesTheMode(BiasTeeModes mode, string expectedCall)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.SetBiasTee(mode);

        Assert.Equal([expectedCall], fake.Calls);
    }

    [Fact]
    public void SetBiasTee_RejectedByTheDevice_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetBiasTee), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.SetBiasTee(BiasTeeModes.Enabled));

        TestDevices.AssertMessageContains(exception, "Bias Tee", "Error code: -1, device index: 0.");
    }

    [Fact]
    public void SetBiasTeeGpio_WritesThePinAndMode_OnAnyTuner()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.E4000);

        device.SetBiasTeeGPIO(3, BiasTeeModes.Enabled);

        Assert.Equal(["SetBiasTeeGpio(3, 1)"], fake.Calls);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(8)]
    public void SetBiasTeeGpio_PinOutOfRange_IsRejected_WithoutTouchingTheDevice(int gpio)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => device.SetBiasTeeGPIO(gpio, BiasTeeModes.Disabled));

        Assert.Equal("gpio", exception.ParamName);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public void SetBiasTeeGpio_RejectedByTheDevice_Throws_NamingThePin()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetBiasTeeGpio), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.SetBiasTeeGPIO(3, BiasTeeModes.Enabled));

        TestDevices.AssertMessageContains(exception, "Error code: -1, GPIO: 3, device index: 0.");
    }

    #endregion

    #region Generic GPIO (KerberosSDR)

    [Fact]
    public void SetGpio_WithoutKerberosMode_Throws_CurrentExceptionType()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.SetGPIO(2, GPIOModes.Enabled));

        TestDevices.AssertMessageContains(exception, "KerberosSDR mode is enabled");
        Assert.Equal(0, fake.CountOf(SetGpio));
    }

    [Fact]
    public void SetGpio_OnATunerOtherThanTheR820T_Throws_CurrentExceptionType()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.R828D);
        device.KerberosSDRMode = KerberosSDRModes.Enabled;

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.SetGPIO(2, GPIOModes.Enabled));

        TestDevices.AssertMessageContains(exception, "if R820T is used", "Tuner Type: R828D");
        Assert.Equal(0, fake.CountOf(SetGpio));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(8)]
    public void SetGpio_PinOutOfRange_Throws_CurrentExceptionType(int gpio)
    {
        // Known inconsistency, to be changed in 0.9.0: SetBiasTeeGPIO reports a bad pin as
        // ArgumentOutOfRangeException, this method as a device failure.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.KerberosSDRMode = KerberosSDRModes.Enabled;

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.SetGPIO(gpio, GPIOModes.Enabled));

        TestDevices.AssertMessageContains(exception, "Wrong GPIO is used", $"GPIO: {gpio}");
        Assert.Equal(0, fake.CountOf(SetGpio));
    }

    [Fact]
    public void SetGpio_WritesTheModeAndPin()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.KerberosSDRMode = KerberosSDRModes.Enabled;

        device.SetGPIO(2, GPIOModes.Enabled);

        // The native call takes the mode first, then the pin.
        Assert.Contains("SetGpio(1, 2)", fake.Calls);
    }

    [Fact]
    public void SetGpio_RejectedByTheDevice_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.KerberosSDRMode = KerberosSDRModes.Enabled;
        fake.Fail(SetGpio, -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.SetGPIO(2, GPIOModes.Enabled));

        TestDevices.AssertMessageContains(exception, "GPIO status", "Error code: -1, GPIO: 2, device index: 0.");
    }

    #endregion
}
