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
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// Synchronous reading with <see cref="RtlSdrManagedDevice.ReadSamples"/>.
/// </summary>
public class SyncReadingTests
{
    private const string ReadSync = nameof(FakeRtlSdrDevice.ReadSync);

    [Fact]
    public void ReadSamples_RequestsTwoBytesPerSample_AndPairsThemInOrder()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        List<IQData> samples = device.ReadSamples(256);

        Assert.Equal(["ReadSync(512)"], fake.Calls);
        Assert.Equal(256, samples.Count);
        for (int k = 0; k < samples.Count; k++)
        {
            Assert.Equal(new IQData(2 * k % 256, (2 * k + 1) % 256), samples[k]);
        }
    }

    [Fact]
    public void ReadSamples_Zero_ReturnsNothing_WithoutTouchingTheDevice()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        Assert.Empty(device.ReadSamples(0));
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public void ReadSamples_Negative_IsRejected()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => device.ReadSamples(-1));

        Assert.Equal("requestedSamples", exception.ParamName);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public void ReadSamples_TooManyForTheByteCount_IsRejected()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => device.ReadSamples((int.MaxValue / 2) + 1));

        TestDevices.AssertMessageContains(exception, "would overflow");
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public void ReadSamples_Overflow_IsReportedAsSuch()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(ReadSync, -8);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.ReadSamples(256));

        TestDevices.AssertMessageContains(exception, "overflow, device provided more data",
            "Error code: -8, requested bytes: 512, device index: 0.");
    }

    [Fact]
    public void ReadSamples_FailedRead_Throws_WithTheCode()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(ReadSync, -1);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.ReadSamples(256));

        TestDevices.AssertMessageContains(exception, "Error code: -1, requested bytes: 512, device index: 0.");
        Assert.DoesNotContain("overflow", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadSamples_ShortRead_Throws_WithBothCounts()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _, f => f.SyncReportedBytes = 510);

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.ReadSamples(256));

        TestDevices.AssertMessageContains(exception, "requested bytes: 512", "received bytes: 510");
    }
}
