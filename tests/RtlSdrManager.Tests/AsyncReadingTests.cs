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
using System.Linq;
using RtlSdrManager.Exceptions;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// Asynchronous reading while it runs: what reaches the device, how samples are delivered in
/// both modes, overruns, and errors raised on the callback thread.
/// </summary>
public class AsyncReadingTests
{
    private const string CancelAsync = nameof(FakeRtlSdrDevice.CancelAsync);

    /// <summary>Bytes counting up from <paramref name="start"/>, wrapping at 256.</summary>
    private static byte[] Counter(int length, int start = 0) =>
        [.. Enumerable.Range(start, length).Select(i => (byte)i)];

    #region Starting

    [Fact]
    public void Start_PassesTheDefaultBufferCountAndLength()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.StartReadSamplesAsync();
        fake.WaitForReading();

        Assert.Equal(RtlSdrManagedDevice.DefaultTransferBufferCount, fake.LastBufferCount);
        Assert.Equal(16384u * 2, fake.LastBufferLength);
    }

    [Fact]
    public void Start_PassesTheConfiguredBufferCountAndLength()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.TransferBufferCount = 4;

        device.StartReadSamplesAsync(8192);
        fake.WaitForReading();

        Assert.Equal(4u, fake.LastBufferCount);
        Assert.Equal(16384u, fake.LastBufferLength);
    }

    [Fact]
    public void Start_WhileReading_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StartReadSamplesAsync();
        fake.WaitForReading();

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(() => device.StartReadSamplesAsync());

        TestDevices.AssertMessageContains(exception, "worker thread is already started", "Device index: 0.");
        Assert.Equal(1, fake.ReadingsStarted);
    }

    [Fact]
    public void Start_WithAnInvalidCount_Throws_BeforeStarting()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        Assert.Throws<ArgumentOutOfRangeException>(() => device.StartReadSamplesAsync(100));

        Assert.Empty(fake.Calls);
        Assert.Throws<InvalidOperationException>(() => device.AsyncBuffer);
    }

    [Fact]
    public void Start_AboveTheTotalLimit_ForTheConfiguredBufferCount_Throws_BeforeStarting()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.TransferBufferCount = 64;

        // 8 Mi samples are 16 MiB per buffer, and 64 of them exceed the 256 MiB limit.
        Assert.Throws<ArgumentOutOfRangeException>(() => device.StartReadSamplesAsync(8 * 1024 * 1024));

        Assert.Empty(fake.Calls);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(65u)]
    public void TransferBufferCount_OutOfRange_IsRejected(uint count)
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _);

        Assert.Throws<ArgumentOutOfRangeException>(() => device.TransferBufferCount = count);

        Assert.Equal(RtlSdrManagedDevice.DefaultTransferBufferCount, device.TransferBufferCount);
    }

    [Fact]
    public void Start_AfterAStop_StartsAFreshReading()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StartReadSamplesAsync();
        fake.Deliver(Counter(4));
        device.StopReadSamplesAsync();

        device.StartReadSamplesAsync();
        fake.Deliver(Counter(2, start: 100));

        Assert.Equal(2, fake.ReadingsStarted);
        Assert.Equal([new IQData(100, 101)], device.AsyncBuffer);
    }

    #endregion

    #region IQData mode

    [Fact]
    public void Samples_ArriveInTheBuffer_InOrder_AcrossDeliveries()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StartReadSamplesAsync();

        fake.Deliver(Counter(4), Counter(4, start: 4));

        Assert.Equal(
            [new IQData(0, 1), new IQData(2, 3), new IQData(4, 5), new IQData(6, 7)],
            device.AsyncBuffer);
    }

    [Fact]
    public void GetSamplesFromAsyncBuffer_TakesAtMostWhatIsThere()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StartReadSamplesAsync();
        fake.Deliver(Counter(6));

        List<IQData> first = device.GetSamplesFromAsyncBuffer(1);
        List<IQData> rest = device.GetSamplesFromAsyncBuffer(10);

        Assert.Equal([new IQData(0, 1)], first);
        Assert.Equal([new IQData(2, 3), new IQData(4, 5)], rest);
        Assert.Empty(device.GetSamplesFromAsyncBuffer(10));
    }

    [Fact]
    public void GetSamplesFromAsyncBuffer_NegativeCount_IsRejected()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _);
        device.StartReadSamplesAsync();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => device.GetSamplesFromAsyncBuffer(-1));

        Assert.Equal("maxCount", exception.ParamName);
    }

    [Fact]
    public void GetSamplesFromAsyncBuffer_BeforeAnyReading_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _);

        var exception = Assert.Throws<InvalidOperationException>(() => device.GetSamplesFromAsyncBuffer(1));

        TestDevices.AssertMessageContains(exception, "StartReadSamplesAsync function must be invoked first");
    }

    [Fact]
    public void SamplesAvailable_IsRaisedOnTheReadingThread_WithTheSampleCount()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        var raised = new List<(object? Sender, int Count, int ThreadId)>();
        device.SamplesAvailable += (sender, e) =>
            raised.Add((sender, e.SampleCount, Environment.CurrentManagedThreadId));
        device.StartReadSamplesAsync();

        fake.Deliver(Counter(512));

        (object? sender, int count, int threadId) = Assert.Single(raised);
        Assert.Same(device, sender);
        Assert.Equal(256, count);
        Assert.Equal(fake.ReadingThreadId, threadId);
        Assert.NotEqual(Environment.CurrentManagedThreadId, threadId);
    }

    [Fact]
    public void Overrun_WithoutDropping_RecordsTheError_AndStopsTheReading()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.MaxAsyncBufferSize = 4;
        device.StartReadSamplesAsync();

        fake.Deliver(Counter(4));               // 2 samples
        fake.Deliver(Counter(6, start: 4));     // 3 more would make 5, beyond the maximum of 4

        Assert.Equal(3u, device.DroppedSamplesCount);
        Assert.Equal(2, device.AsyncBuffer.Count);
        var error = Assert.IsType<RtlSdrManagedDeviceException>(device.AsyncReadException);
        TestDevices.AssertMessageContains(error, "async buffer of the managed device is full", "Device index: 0.");
        Assert.Equal(1, fake.CountOf(CancelAsync));
        fake.WaitForReadingToEnd();

        var thrown = Assert.Throws<RtlSdrManagedDeviceException>(device.StopReadSamplesAsync);
        Assert.Same(error, thrown.InnerException);
    }

    [Fact]
    public void Overrun_IsDeclared_OnlyBeyondTheMaximum()
    {
        // An overrun used to be declared when the buffer would become exactly full, so the
        // maximum could never actually be held.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.MaxAsyncBufferSize = 4;
        device.DropSamplesOnFullBuffer = true;
        device.StartReadSamplesAsync();

        fake.Deliver(Counter(6));   // 3 samples
        fake.Deliver(Counter(2));   // 1 more makes exactly the maximum, which fits

        Assert.Equal(4, device.AsyncBuffer.Count);
        Assert.Equal(0u, device.DroppedSamplesCount);

        fake.Deliver(Counter(2));   // 1 more is beyond it

        Assert.Equal(4, device.AsyncBuffer.Count);
        Assert.Equal(1u, device.DroppedSamplesCount);
    }

    [Fact]
    public void Overrun_WithDropping_CountsTheSamples_AndKeepsReading()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.MaxAsyncBufferSize = 4;
        device.DropSamplesOnFullBuffer = true;
        device.StartReadSamplesAsync();

        fake.Deliver(Counter(4), Counter(6));

        Assert.Equal(3u, device.DroppedSamplesCount);
        Assert.Null(device.AsyncReadException);
        Assert.Equal(0, fake.CountOf(CancelAsync));

        device.GetSamplesFromAsyncBuffer(10);
        fake.Deliver(Counter(4, start: 50));
        Assert.Equal([new IQData(50, 51), new IQData(52, 53)], device.AsyncBuffer);
    }

    [Fact]
    public void ResetDroppedSamplesCounter_ResetsTheCount()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.MaxAsyncBufferSize = 4;
        device.DropSamplesOnFullBuffer = true;
        device.StartReadSamplesAsync();
        fake.Deliver(Counter(4), Counter(6));
        Assert.NotEqual(0u, device.DroppedSamplesCount);

        device.ResetDroppedSamplesCounter();

        Assert.Equal(0u, device.DroppedSamplesCount);
    }

    [Fact]
    public void BuffersArrivingAfterAnError_AreSkipped()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.MaxAsyncBufferSize = 4;
        device.StartReadSamplesAsync();

        // Handed over together, so the third is already in flight when the second fails.
        fake.Deliver(Counter(4), Counter(6), Counter(4));

        Assert.Equal(3u, device.DroppedSamplesCount);
        Assert.Equal(2, device.AsyncBuffer.Count);
        Assert.Throws<RtlSdrManagedDeviceException>(device.StopReadSamplesAsync);
    }

    [Fact]
    public void ThrowingHandler_IsCaptured_NotPropagated_AndStopsTheReading()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        var failure = new InvalidOperationException("handler failed");
        device.SamplesAvailable += (_, _) => throw failure;
        device.StartReadSamplesAsync();

        // Deliver throws if anything escapes the callback.
        fake.Deliver(Counter(4));

        Assert.Same(failure, device.AsyncReadException);
        Assert.Equal(1, fake.CountOf(CancelAsync));
        var thrown = Assert.Throws<RtlSdrManagedDeviceException>(device.StopReadSamplesAsync);
        Assert.Same(failure, thrown.InnerException);
    }

    #endregion

    #region Raw buffer mode

    [Fact]
    public void RawMode_DeliversTheBytes_AsOneBuffer()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.UseRawBufferMode = true;
        var counts = new List<int>();
        device.SamplesAvailable += (_, e) => counts.Add(e.SampleCount);
        device.StartReadSamplesAsync();

        fake.Deliver(Counter(512));

        RawSampleBuffer? buffer = device.GetRawSamplesFromAsyncBuffer();
        Assert.NotNull(buffer);
        Assert.Equal(512, buffer.ByteLength);
        Assert.Equal(256, buffer.SampleCount);
        Assert.Equal(Counter(512), buffer.Data.Take(buffer.ByteLength));
        Assert.Equal([256], counts);
        buffer.Return();

        Assert.Null(device.GetRawSamplesFromAsyncBuffer());
    }

    [Fact]
    public void RawMode_BeforeAnyReading_Throws()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out _);

        var exception = Assert.Throws<InvalidOperationException>(() => device.GetRawSamplesFromAsyncBuffer());

        TestDevices.AssertMessageContains(exception, "Set UseRawBufferMode = true");
    }

    [Fact]
    public void EachMode_RefusesTheOthersAccessor()
    {
        using RtlSdrManagedDevice iqDevice = TestDevices.Create(out _);
        iqDevice.StartReadSamplesAsync();
        Assert.Throws<InvalidOperationException>(() => iqDevice.GetRawSamplesFromAsyncBuffer());

        using RtlSdrManagedDevice rawDevice = TestDevices.Create(out _);
        rawDevice.UseRawBufferMode = true;
        rawDevice.StartReadSamplesAsync();
        Assert.Throws<InvalidOperationException>(() => rawDevice.AsyncBuffer);
    }

    [Fact]
    public void RawMode_ChannelHoldsAtLeastEightBuffers_ThenOverruns()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.UseRawBufferMode = true;
        device.StartReadSamplesAsync();   // 65536 / 16384 is 4, raised to the floor of 8

        fake.Deliver([.. Enumerable.Range(0, 8).Select(_ => Counter(512))]);
        Assert.Null(device.AsyncReadException);

        fake.Deliver(Counter(512));

        Assert.Equal(256u, device.DroppedSamplesCount);
        var error = Assert.IsType<RtlSdrManagedDeviceException>(device.AsyncReadException);
        TestDevices.AssertMessageContains(error, "raw async channel of the managed device is full",
            "Maximum capacity: 8 buffers");
        Assert.Throws<RtlSdrManagedDeviceException>(device.StopReadSamplesAsync);
    }

    [Fact]
    public void RawMode_ChannelCapacity_FollowsTheMaximumBufferSize_AndDropsWhenAsked()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.UseRawBufferMode = true;
        device.DropSamplesOnFullBuffer = true;
        device.MaxAsyncBufferSize = 16384 * 10;
        device.StartReadSamplesAsync();

        fake.Deliver([.. Enumerable.Range(0, 11).Select(_ => Counter(512))]);

        Assert.Equal(256u, device.DroppedSamplesCount);
        Assert.Null(device.AsyncReadException);
    }

    [Fact]
    public void BufferMode_IsCapturedWhenTheReadingStarts()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StartReadSamplesAsync();

        device.UseRawBufferMode = true;
        fake.Deliver(Counter(4));

        Assert.Equal(2, device.AsyncBuffer.Count);
        Assert.Throws<InvalidOperationException>(() => device.GetRawSamplesFromAsyncBuffer());
    }

    #endregion
}
