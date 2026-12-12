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
/// Center frequency, crystal frequencies, sample rate and frequency correction.
/// </summary>
public class FrequencyConfigurationTests
{
    private const string SetCenterFreq = nameof(FakeRtlSdrDevice.SetCenterFreq);

    #region Center frequency with the tuner in circuit

    [Fact]
    public void CenterFrequency_InRange_IsWritten_AndReadsBack()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.CenterFrequency = Frequency.FromMHz(100);

        Assert.Contains("SetCenterFreq(100000000)", fake.Calls);
        Assert.Equal(Frequency.FromMHz(100), device.CenterFrequency);
    }

    [Theory]
    [InlineData(24_000_000u)]       // R820T lower bound
    [InlineData(1_766_000_000u)]    // R820T upper bound
    public void CenterFrequency_AtTheTunerBounds_IsAccepted(uint hz)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.CenterFrequency = Frequency.FromHz(hz);

        Assert.Equal(hz, fake.CenterFrequency);
    }

    [Theory]
    [InlineData(23_999_999u)]
    [InlineData(1_766_000_001u)]
    public void CenterFrequency_OutsideTheTuner_IsRejected_WithoutTouchingTheDevice(uint hz)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => device.CenterFrequency = Frequency.FromHz(hz));

        Assert.Equal("value", exception.ParamName);
        TestDevices.AssertMessageContains(exception, "Supported: 24 - 1766 MHz.");
        Assert.Equal(0, fake.CountOf(SetCenterFreq));
    }

    [Fact]
    public void CenterFrequency_OnATunerWithTwoBands_RejectsTheGap()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.FC2580);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => device.CenterFrequency = Frequency.FromMHz(400));

        TestDevices.AssertMessageContains(exception, "146 - 308 MHz and 438 - 924 MHz");
        Assert.Equal(0, fake.CountOf(SetCenterFreq));
    }

    [Fact]
    public void CenterFrequency_OnAnUnknownTuner_ThrowsTheTunerTypeError()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.Unknown);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.CenterFrequency = Frequency.FromMHz(100));

        TestDevices.AssertMessageContains(exception, "tuner type of the device isn't known");
        Assert.Equal(0, fake.CountOf(SetCenterFreq));
    }

    [Fact]
    public void CenterFrequency_RejectedByTheDevice_Throws_WithTheCode()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(SetCenterFreq, -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.CenterFrequency = Frequency.FromMHz(100));

        TestDevices.AssertMessageContains(exception, "center frequency", "Error code: -1, device index: 0.");
        Assert.DoesNotContain("could not lock", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CenterFrequency_RejectedInsideAnUnreliableRange_ExplainsWhy()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.E4000);
        fake.Fail(SetCenterFreq, -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.CenterFrequency = Frequency.FromMHz(1150));

        TestDevices.AssertMessageContains(exception,
            "Error code: -1, device index: 0.", "could not lock", "1100 - 1250 MHz");
    }

    [Fact]
    public void CenterFrequency_ReadBeforeAnyIsSet_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _);

        var exception = Assert.Throws<InvalidOperationException>(() => device.CenterFrequency);

        TestDevices.AssertMessageContains(exception, "Set CenterFrequency first.");
    }

    [Fact]
    public void CenterFrequency_ReadAfterAFailedTune_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.CenterFrequency = Frequency.FromMHz(100);
        fake.Fail(SetCenterFreq, -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.CenterFrequency = Frequency.FromMHz(200));

        var exception = Assert.Throws<InvalidOperationException>(() => device.CenterFrequency);
        TestDevices.AssertMessageContains(exception, "center frequency the device is using is not known",
            "Set CenterFrequency again.");
    }

    [Fact]
    public void CenterFrequency_AcceptedAfterARejection_ReadsBackAgain()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(SetCenterFreq, -1);
        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.CenterFrequency = Frequency.FromMHz(200));
        fake.Succeed(SetCenterFreq);

        device.CenterFrequency = Frequency.FromMHz(100);

        Assert.Equal(Frequency.FromMHz(100), device.CenterFrequency);
    }

    #endregion

    #region Center frequency with direct sampling

    [Fact]
    public void CenterFrequency_WithDirectSampling_ZeroIsAValidReading()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _, f => f.DirectSampling = 1);

        Assert.Equal(Frequency.FromHz(0u), device.CenterFrequency);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(7_100_000u)]
    [InlineData(14_400_000u)]       // half the 28.8 MHz crystal, inclusive
    public void CenterFrequency_WithDirectSampling_AcceptsTheAdcRange(uint hz)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.DirectSampling = 1);

        device.CenterFrequency = Frequency.FromHz(hz);

        Assert.Contains($"SetCenterFreq({hz})", fake.Calls);
    }

    [Fact]
    public void CenterFrequency_WithDirectSampling_RejectsBeyondTheAdc()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.DirectSampling = 2);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => device.CenterFrequency = Frequency.FromHz(14_400_001u));

        // Built from the range rather than written out: the range formats with the current
        // culture, so a literal "14.4" would fail where the decimal separator is a comma.
        string adcRange = DemodulatorCapabilities.GetDirectSamplingRange(Frequency.FromMHz(28.8)).ToString();
        TestDevices.AssertMessageContains(exception, "Direct sampling is active", adcRange, "aliasing");
        Assert.Equal(0, fake.CountOf(SetCenterFreq));
    }

    [Fact]
    public void CenterFrequency_WithDirectSampling_DoesNotConsultTheTuner()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f =>
            {
                f.DirectSampling = 1;
                f.TunerType = TunerTypes.Unknown;
            });

        device.CenterFrequency = Frequency.FromMHz(7.1);

        Assert.Equal(0, fake.CountOf(nameof(FakeRtlSdrDevice.GetTunerType)));
        Assert.Equal(7_100_000u, fake.CenterFrequency);
    }

    [Fact]
    public void CenterFrequency_WithDirectSampling_AfterARejection_IsNotReadAsZero()
    {
        // The device resets its frequency to 0 when a tune fails, and with direct sampling on
        // 0 Hz is a valid reading, so the getter used to report it as the frequency in use.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.DirectSampling = 1);
        device.CenterFrequency = Frequency.FromMHz(7.1);
        fake.Fail(SetCenterFreq, -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.CenterFrequency = Frequency.FromMHz(7.2));

        Assert.Throws<InvalidOperationException>(() => device.CenterFrequency);
    }

    [Fact]
    public void CenterFrequency_WithDirectSampling_RejectedByTheDevice_AddsNoTunerExplanation()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f =>
            {
                f.DirectSampling = 1;
                f.TunerType = TunerTypes.E4000;
            });
        fake.Fail(SetCenterFreq, -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.CenterFrequency = Frequency.FromMHz(7.1));

        Assert.DoesNotContain("could not lock", exception.Message, StringComparison.Ordinal);
    }

    #endregion

    #region Center frequency lost by other settings

    // Several settings make the device re-apply the center frequency, and when that fails it
    // drops the frequency to 0, which reads as a valid 0 Hz while direct sampling is on. Each
    // test starts from a known frequency with direct sampling on, so without the fix the
    // getter would report 0 Hz instead of throwing.

    private static RtlSdrManagedDevice CreateTunedWithDirectSampling(out FakeRtlSdrDevice fake,
        TunerTypes tuner = TunerTypes.R820T)
    {
        RtlSdrManagedDevice device = TestDevices.Create(out fake,
            f =>
            {
                f.TunerType = tuner;
                f.DirectSampling = 1;
            });
        device.CenterFrequency = Frequency.FromMHz(7.1);
        return device;
    }

    [Fact]
    public void CenterFrequency_IsUnknown_AfterARejectedFrequencyCorrection()
    {
        using RtlSdrManagedDevice device = CreateTunedWithDirectSampling(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetFreqCorrection), -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.FrequencyCorrection = 10);

        Assert.Throws<InvalidOperationException>(() => device.CenterFrequency);
    }

    [Fact]
    public void CenterFrequencyAndSampleRate_AreUnknown_AfterARejectedCrystalChange()
    {
        using RtlSdrManagedDevice device = CreateTunedWithDirectSampling(out FakeRtlSdrDevice fake);
        device.SampleRate = Frequency.FromMHz(2.048);
        fake.Fail(nameof(FakeRtlSdrDevice.SetXtalFreq), -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() =>
            device.CrystalFrequency = new CrystalFrequency(Frequency.FromMHz(28.8), Frequency.FromMHz(28.8)));

        Assert.Throws<InvalidOperationException>(() => device.CenterFrequency);
        Assert.Throws<InvalidOperationException>(() => device.SampleRate);
    }

    [Fact]
    public void CenterFrequency_IsUnknown_AfterARejectedBandwidth()
    {
        using RtlSdrManagedDevice device = CreateTunedWithDirectSampling(out FakeRtlSdrDevice fake);
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;
        fake.Fail(nameof(FakeRtlSdrDevice.SetTunerBandwidth), -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.TunerBandwidth = Frequency.FromMHz(1));

        Assert.Throws<InvalidOperationException>(() => device.CenterFrequency);
    }

    [Fact]
    public void CenterFrequency_IsUnknown_AfterARejectedReturnToAutomaticBandwidth()
    {
        using RtlSdrManagedDevice device = CreateTunedWithDirectSampling(out FakeRtlSdrDevice fake);
        device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Manual;
        fake.Fail(nameof(FakeRtlSdrDevice.SetTunerBandwidth), -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.TunerBandwidthSelectionMode = TunerBandwidthSelectionModes.Automatic);

        Assert.Throws<InvalidOperationException>(() => device.CenterFrequency);
    }

    [Fact]
    public void CenterFrequency_IsUnknown_AfterARejectedOffsetTuningChange()
    {
        // Offset tuning needs the tuner, so this one runs with direct sampling off.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.TunerType = TunerTypes.E4000);
        device.CenterFrequency = Frequency.FromMHz(100);
        fake.Fail(nameof(FakeRtlSdrDevice.SetOffsetTuning), -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.OffsetTuningMode = OffsetTuningModes.Enabled);

        var exception = Assert.Throws<InvalidOperationException>(() => device.CenterFrequency);
        TestDevices.AssertMessageContains(exception, "center frequency the device is using is not known");
    }

    [Fact]
    public void CenterFrequency_IsUnknown_WhenASampleRateChangeSilentlyLosesIt()
    {
        // On R82xx tuners the device re-tunes while changing the rate and ignores whether that
        // worked, so the change reports success. The rate itself is fine.
        using RtlSdrManagedDevice device = CreateTunedWithDirectSampling(out FakeRtlSdrDevice fake);
        fake.SampleRateRetuneFails = true;

        device.SampleRate = Frequency.FromMHz(2.048);

        Assert.Throws<InvalidOperationException>(() => device.CenterFrequency);
        Assert.Equal(Frequency.FromMHz(2.048), device.SampleRate);
    }

    [Fact]
    public void CenterFrequency_StaysKnown_AfterASampleRateChangeThatKeepsIt()
    {
        using RtlSdrManagedDevice device = CreateTunedWithDirectSampling(out _);

        device.SampleRate = Frequency.FromMHz(2.048);

        Assert.Equal(Frequency.FromMHz(7.1), device.CenterFrequency);
    }

    #endregion

    #region Crystal frequency

    [Fact]
    public void CrystalFrequency_ReadsBothCrystals()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _,
            f =>
            {
                f.RtlCrystal = 28_800_000;
                f.TunerCrystal = 16_000_000;
            });

        CrystalFrequency crystals = device.CrystalFrequency;

        Assert.Equal(Frequency.FromMHz(28.8), crystals.Rtl2832Frequency);
        Assert.Equal(Frequency.FromMHz(16), crystals.TunerFrequency);
    }

    [Fact]
    public void CrystalFrequency_FailingToRead_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.GetXtalFreq), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.CrystalFrequency);

        TestDevices.AssertMessageContains(exception, "reading the crystal", "Error code: -1, device index: 0.");
    }

    [Fact]
    public void CrystalFrequency_AtTheLimit_IsWritten()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.CrystalFrequency = new CrystalFrequency(Frequency.FromMHz(28.8), Frequency.FromMHz(28.8));

        Assert.Contains("SetXtalFreq(28800000, 28800000)", fake.Calls);
    }

    [Theory]
    [InlineData(28_800_001u, 28_800_000u)]
    [InlineData(28_800_000u, 28_800_001u)]
    public void CrystalFrequency_AboveTheLimit_IsRejected_WithoutTouchingTheDevice(uint rtlHz, uint tunerHz)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            device.CrystalFrequency = new CrystalFrequency(Frequency.FromHz(rtlHz), Frequency.FromHz(tunerHz)));

        TestDevices.AssertMessageContains(exception, "cannot be higher than 28.8 MHz");
        Assert.Equal(0, fake.CountOf(nameof(FakeRtlSdrDevice.SetXtalFreq)));
    }

    [Fact]
    public void CrystalFrequency_RejectedByTheDevice_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetXtalFreq), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() =>
            device.CrystalFrequency = new CrystalFrequency(Frequency.FromMHz(28.8), Frequency.FromMHz(28.8)));

        TestDevices.AssertMessageContains(exception, "setting the crystal", "Error code: -1, device index: 0.");
    }

    #endregion

    #region Sample rate

    [Theory]
    [InlineData(225_001u)]
    [InlineData(300_000u)]
    [InlineData(900_001u)]
    [InlineData(2_048_000u)]
    [InlineData(3_200_000u)]
    public void SampleRate_InASupportedRange_IsWritten_AndReadsBack(uint hz)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.SampleRate = Frequency.FromHz(hz);

        Assert.Contains($"SetSampleRate({hz})", fake.Calls);
        Assert.Equal(Frequency.FromHz(hz), device.SampleRate);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(225_000u)]
    [InlineData(300_001u)]
    [InlineData(900_000u)]
    [InlineData(3_200_001u)]
    public void SampleRate_OutsideTheSupportedRanges_IsRejected_WithoutTouchingTheDevice(uint hz)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => device.SampleRate = Frequency.FromHz(hz));

        TestDevices.AssertMessageContains(exception, "225001 - 300000 Hz and 900001 - 3200000 Hz");
        Assert.Equal(0, fake.CountOf(nameof(FakeRtlSdrDevice.SetSampleRate)));
    }

    [Fact]
    public void SampleRate_ReadBeforeAnyIsSet_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _);

        var exception = Assert.Throws<InvalidOperationException>(() => device.SampleRate);

        TestDevices.AssertMessageContains(exception, "Set SampleRate first.");
    }

    [Fact]
    public void SampleRate_AfterARejection_CannotBeRead_UntilSetAgain()
    {
        // The device stores a rate before the writes that can fail, so it used to report a
        // rate it was not using.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.SampleRate = Frequency.FromMHz(2.048);
        fake.Fail(nameof(FakeRtlSdrDevice.SetSampleRate), -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.SampleRate = Frequency.FromMHz(2.4));

        var exception = Assert.Throws<InvalidOperationException>(() => device.SampleRate);
        TestDevices.AssertMessageContains(exception, "rejected the last sample rate", "Set SampleRate again.");

        fake.Succeed(nameof(FakeRtlSdrDevice.SetSampleRate));
        device.SampleRate = Frequency.FromMHz(2.4);
        Assert.Equal(Frequency.FromMHz(2.4), device.SampleRate);
    }

    [Fact]
    public void SampleRate_RejectedByTheDevice_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetSampleRate), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => device.SampleRate = Frequency.FromMHz(2.048));

        TestDevices.AssertMessageContains(exception, "sample rate", "Error code: -1, device index: 0.");
    }

    #endregion

    #region Frequency correction

    [Fact]
    public void FrequencyCorrection_IsWritten_AndReadsBack()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.FrequencyCorrection = 52;

        Assert.Contains("SetFreqCorrection(52)", fake.Calls);
        Assert.Equal(52, device.FrequencyCorrection);
    }

    [Fact]
    public void FrequencyCorrection_SettingTheSameValueAgain_IsNotAnError()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.FrequencyCorrection = 52;

        // The device answers an unchanged value with -2, which must not surface as a failure.
        device.FrequencyCorrection = 52;

        Assert.Equal(2, fake.CountOf(nameof(FakeRtlSdrDevice.SetFreqCorrection)));
    }

    [Fact]
    public void FrequencyCorrection_AfterARejection_CannotBeRead()
    {
        // The device stores the value before the steps that can fail, so it used to report the
        // rejected value as the correction in effect.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetFreqCorrection), -1);

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.FrequencyCorrection = 10);

        var exception = Assert.Throws<InvalidOperationException>(() => device.FrequencyCorrection);
        TestDevices.AssertMessageContains(exception, "rejected the last frequency correction");
    }

    [Fact]
    public void FrequencyCorrection_RetryingTheRejectedValue_Throws_UntilAnotherIsSetFirst()
    {
        // The device answers "unchanged" for the value it holds, so a retry used to report
        // success without the correction ever being applied.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetFreqCorrection), -1);
        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.FrequencyCorrection = 10);
        fake.Succeed(nameof(FakeRtlSdrDevice.SetFreqCorrection));

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.FrequencyCorrection = 10);
        TestDevices.AssertMessageContains(exception, "Set a different value first");

        device.FrequencyCorrection = 11;
        device.FrequencyCorrection = 10;
        Assert.Equal(10, device.FrequencyCorrection);
    }

    [Fact]
    public void FrequencyCorrection_RejectedByTheDevice_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.SetFreqCorrection), -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.FrequencyCorrection = 10);

        TestDevices.AssertMessageContains(exception, "frequency correction", "Error code: -1, device index: 0.");
    }

    #endregion
}
