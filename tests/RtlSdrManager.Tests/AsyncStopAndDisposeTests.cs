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
using System.Threading;
using System.Threading.Tasks;
using RtlSdrManager.Exceptions;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// Ending an asynchronous reading: requested stops, readings that end on their own, a stop
/// that times out, and disposing a device while it reads.
/// </summary>
public class AsyncStopAndDisposeTests
{
    private const string CancelAsync = nameof(FakeRtlSdrDevice.CancelAsync);

    /// <summary>Short enough to keep the timeout tests fast, long enough to be unambiguous.</summary>
    private static readonly TimeSpan ShortStopTimeout = TimeSpan.FromMilliseconds(200);

    private static byte[] Counter(int length) => [.. Enumerable.Range(0, length).Select(i => (byte)i)];

    #region Requested stops

    [Fact]
    public void Stop_WhenNothingIsRunning_IsHarmless()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);

        device.StopReadSamplesAsync();

        Assert.Empty(fake.Calls);
    }

    [Fact]
    public void Stop_EndsTheReading_AndReleasesTheBuffer()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StartReadSamplesAsync();
        fake.WaitForReading();

        device.StopReadSamplesAsync();

        Assert.False(fake.IsReading);
        Assert.True(fake.CountOf(CancelAsync) >= 1);
        Assert.Null(device.AsyncReadException);
        Assert.Throws<InvalidOperationException>(() => device.AsyncBuffer);
    }

    [Fact]
    public void Stop_InRawMode_ReleasesTheChannel()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.UseRawBufferMode = true;
        device.StartReadSamplesAsync();
        fake.Deliver(Counter(512), Counter(512));

        device.StopReadSamplesAsync();

        Assert.Throws<InvalidOperationException>(() => device.GetRawSamplesFromAsyncBuffer());
    }

    [Fact]
    public void Stop_NonzeroCodesFromARequestedStop_AreNotAnError()
    {
        // After a requested stop the reading commonly ends with -5, for transfers that had
        // already completed when the cancel came. That is not a failure.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.CanceledReadResult = -5);
        device.StartReadSamplesAsync();
        fake.WaitForReading();

        device.StopReadSamplesAsync();

        Assert.Null(device.AsyncReadException);
    }

    [Fact]
    public async Task Stop_RightAfterStart_BeforeTheDeviceIsStreaming_StillStopsTheReading()
    {
        // The device ignores a cancel until its reading is running, so a stop that landed in
        // that window used to be lost: the stop timed out, and from Dispose the device was left
        // open and streaming. Held here so the first cancel always lands in it.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.HoldReadingStart = true);
        device.StopJoinTimeout = TimeSpan.FromSeconds(3);
        try
        {
            device.StartReadSamplesAsync();
            fake.WaitForHeldReadingStart();

            Task stop = Task.Run(device.StopReadSamplesAsync);
            TestDevices.WaitUntil(() => fake.CountOf(CancelAsync) >= 1, "a cancel before the reading runs");
            fake.HoldReadingStart = false;

            await stop.WaitAsync(FakeRtlSdrDevice.WaitLimit);
            Assert.False(fake.IsReading);
            Assert.Null(device.AsyncReadException);
        }
        finally
        {
            fake.HoldReadingStart = false;
            fake.Release();
        }
    }

    #endregion

    #region Readings that end on their own

    [Fact]
    public void ReadingEndingOnItsOwn_IsRecorded_AndThrownByStop()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StartReadSamplesAsync();

        fake.EndReading(-1);
        TestDevices.WaitUntil(() => device.AsyncReadException != null, "the error to be recorded");

        var error = Assert.IsType<RtlSdrLibraryExecutionException>(device.AsyncReadException);
        TestDevices.AssertMessageContains(error, "stopped unexpectedly", "Error code: -1, device index: 0.");
        var thrown = Assert.Throws<RtlSdrManagedDeviceException>(device.StopReadSamplesAsync);
        Assert.Same(error, thrown.InnerException);
    }

    [Fact]
    public void ReadingTheDeviceRefusesToStart_IsRecorded_AndThrownByStop()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        fake.Fail(nameof(FakeRtlSdrDevice.ReadAsync), -3);

        device.StartReadSamplesAsync();
        TestDevices.WaitUntil(() => device.AsyncReadException != null, "the error to be recorded");

        TestDevices.AssertMessageContains(device.AsyncReadException!, "Error code: -3, device index: 0.");
        Assert.Throws<RtlSdrManagedDeviceException>(device.StopReadSamplesAsync);
    }

    [Fact]
    public void ReadingThatEnded_StillCountsAsRunning_UntilStopped()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StartReadSamplesAsync();
        fake.EndReading(-1);
        TestDevices.WaitUntil(() => device.AsyncReadException != null, "the error to be recorded");

        Assert.Throws<RtlSdrLibraryExecutionException>(() => device.StartReadSamplesAsync());
        Assert.Equal(1, fake.ReadingsStarted);
    }

    [Fact]
    public void RecordedError_SurvivesStop_AndIsClearedByTheNextStart()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StartReadSamplesAsync();
        fake.EndReading(-1);
        TestDevices.WaitUntil(() => device.AsyncReadException != null, "the error to be recorded");
        Assert.Throws<RtlSdrManagedDeviceException>(device.StopReadSamplesAsync);

        Assert.NotNull(device.AsyncReadException);

        device.StartReadSamplesAsync();
        Assert.Null(device.AsyncReadException);
        fake.WaitForReading();
        device.StopReadSamplesAsync();
    }

    #endregion

    #region A stop that times out

    [Fact]
    public void Stop_ThatTimesOut_Throws_AndLeavesTheReadingIntact_SoItCanBeRetried()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.IgnoreCancel = true);
        device.StopJoinTimeout = ShortStopTimeout;
        try
        {
            device.StartReadSamplesAsync();
            fake.WaitForReading();

            var exception = Assert.Throws<RtlSdrLibraryExecutionException>(device.StopReadSamplesAsync);

            TestDevices.AssertMessageContains(exception, "did not stop in time", "Error code: 0, device index: 0.");

            // The library still treats the reading as running: its buffer is still there, and a
            // new reading is refused rather than started on top of it.
            Assert.NotNull(device.AsyncBuffer);
            Assert.Throws<RtlSdrLibraryExecutionException>(() => device.StartReadSamplesAsync());

            fake.IgnoreCancel = false;
            device.StopReadSamplesAsync();
            Assert.False(fake.IsReading);
            Assert.Throws<InvalidOperationException>(() => device.AsyncBuffer);
        }
        finally
        {
            fake.Release();
        }
    }

    [Fact]
    public void Dispose_AfterAStopTimesOut_LeavesTheDeviceOpen_AndTheCallbackSafe()
    {
        // Interop rule: never release the device or the callback's handle while the native
        // reading may still call back. Freeing either under a live callback would crash.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.IgnoreCancel = true);
        device.StopJoinTimeout = ShortStopTimeout;
        int raised = 0;
        device.SamplesAvailable += (_, _) => raised++;
        try
        {
            device.StartReadSamplesAsync();
            fake.WaitForReading();

            device.Dispose();

            Assert.Equal(0, fake.CountOf("Dispose"));
            var error = Assert.IsType<RtlSdrLibraryExecutionException>(device.AsyncReadException);
            TestDevices.AssertMessageContains(error, "did not stop in time");

            // A late buffer still reaches the callback, which must ignore it: the reading was
            // asked to stop. Deliver also throws if anything escapes the callback.
            fake.Deliver(Counter(4));
            Assert.Equal(0, raised);
            Assert.Equal(0u, device.DroppedSamplesCount);
            Assert.Throws<ObjectDisposedException>(() => device.StartReadSamplesAsync());
        }
        finally
        {
            fake.Release();
            fake.WaitForReadingToEnd();
        }
    }

    #endregion

    #region Disposing while reading

    [Fact]
    public void Dispose_WhileReading_StopsTheReading_ThenClosesTheDevice()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StartReadSamplesAsync();
        fake.WaitForReading();

        device.Dispose();

        Assert.False(fake.IsReading);
        Assert.Equal(1, fake.CloseCount);
        Assert.False(fake.ClosedWhileReading);
        IReadOnlyList<string> names = fake.CallNames;
        Assert.True(IndexOf(names, CancelAsync) < IndexOf(names, "Dispose"), string.Join(", ", names));
    }

    [Fact]
    public void Dispose_WithARecordedError_DoesNotThrow_AndKeepsTheOriginalError()
    {
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.MaxAsyncBufferSize = 4;
        device.StartReadSamplesAsync();
        fake.Deliver(Counter(4), Counter(6));
        Exception? original = device.AsyncReadException;
        Assert.NotNull(original);

        device.Dispose();

        Assert.Same(original, device.AsyncReadException);
        Assert.Equal(1, fake.CloseCount);
    }

    [Fact]
    public async Task DisposingTwiceAtOnce_TheSecondReturnsOnlyOnceTheDeviceIsClosed()
    {
        // For example a direct Dispose racing the manager closing the same device. The second
        // used to return while the first was still stopping the reading, so reopening the
        // device straight away could find it still in use.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake,
            f => f.IgnoreCancel = true);

        // Long enough never to expire here: Release() below is what ends the first disposal's
        // wait, so the test does not depend on how quickly the thread pool runs anything.
        device.StopJoinTimeout = TimeSpan.FromSeconds(30);
        try
        {
            device.StartReadSamplesAsync();
            fake.WaitForReading();
            Task first = Task.Run(device.Dispose);
            TestDevices.WaitUntil(() => fake.CountOf(CancelAsync) >= 1, "the first disposal to start stopping");

            Task<int> second = Task.Run(() =>
            {
                device.Dispose();
                return fake.CountOf("Dispose");
            });

            // Nothing has closed the device yet, so the second must still be waiting.
            Assert.NotSame(second, await Task.WhenAny(second, Task.Delay(300)));

            fake.Release();
            int closesSeenWhenTheSecondReturned = await second.WaitAsync(FakeRtlSdrDevice.WaitLimit);
            await first.WaitAsync(FakeRtlSdrDevice.WaitLimit);

            Assert.Equal(1, closesSeenWhenTheSecondReturned);
        }
        finally
        {
            fake.Release();
        }

        Assert.Equal(1, fake.CountOf("Dispose"));
        Assert.Null(device.AsyncReadException);
    }

    [Fact]
    public void Dispose_FromItsOwnHandler_ReturnsAtOnce_AndTheDeviceIsClosedWhenTheReadingEnds()
    {
        // The handler runs on the reading thread, and disposing waits for the reading to end:
        // it used to wait for itself for the whole stop timeout, then leave the device open.
        // With a 30 s timeout, a blocking handler would also exceed Deliver's own limit.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StopJoinTimeout = TimeSpan.FromSeconds(30);
        bool returned = false;
        device.SamplesAvailable += (_, _) =>
        {
            device.Dispose();
            returned = true;
        };
        device.StartReadSamplesAsync();

        fake.Deliver(Counter(4));

        Assert.True(returned);
        fake.WaitForReadingToEnd();
        TestDevices.WaitUntil(() => fake.CountOf("Dispose") == 1, "the device to be closed");
        Assert.False(fake.ClosedWhileReading);
        Assert.Null(device.AsyncReadException);
        Assert.Throws<ObjectDisposedException>(() => device.StartReadSamplesAsync());
    }

    [Fact]
    public void Stop_FromItsOwnHandler_ReturnsAtOnce_AndTheReadingEnds()
    {
        // The same as disposing: stopping used to wait for the reading thread from on it, for
        // the whole timeout, and then throw.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StopJoinTimeout = TimeSpan.FromSeconds(30);
        bool returned = false;
        EventHandler<SamplesAvailableEventArgs> stopInHandler = (_, _) =>
        {
            device.StopReadSamplesAsync();
            returned = true;
        };
        device.SamplesAvailable += stopInHandler;
        device.StartReadSamplesAsync();

        fake.Deliver(Counter(4));

        Assert.True(returned);
        fake.WaitForReadingToEnd();
        TestDevices.WaitUntil(() => IsReleased(device), "the reading to be released");
        Assert.Null(device.AsyncReadException);

        // The device is usable again: a new reading starts.
        device.SamplesAvailable -= stopInHandler;
        device.StartReadSamplesAsync();
        fake.WaitForReading();
        Assert.Equal(2, fake.ReadingsStarted);
    }

    [Fact]
    public async Task Dispose_FromTheHandler_WhileAnotherThreadDisposes_DoesNotWaitForItself()
    {
        // The other thread's disposal waits for the reading thread, which is in the handler. If
        // the handler's own Dispose then waited for that disposal, each would wait for the
        // other until the stop timeout, and the device would be left open.
        using RtlSdrManagedDevice device = TestDevices.Create(out FakeRtlSdrDevice fake);
        device.StopJoinTimeout = TimeSpan.FromSeconds(30);
        using var inHandler = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        device.SamplesAvailable += (_, _) =>
        {
            inHandler.Set();
            proceed.Wait(FakeRtlSdrDevice.WaitLimit);
            device.Dispose();
        };
        device.StartReadSamplesAsync();
        Task delivery = Task.Run(() => fake.Deliver(Counter(4)));
        Assert.True(inHandler.Wait(FakeRtlSdrDevice.WaitLimit));

        Task other = Task.Run(device.Dispose);
        TestDevices.WaitUntil(() => fake.CountOf(CancelAsync) >= 1, "the other thread to start stopping");
        proceed.Set();

        await delivery.WaitAsync(FakeRtlSdrDevice.WaitLimit);
        await other.WaitAsync(FakeRtlSdrDevice.WaitLimit);

        Assert.Equal(1, fake.CountOf("Dispose"));
        Assert.False(fake.ClosedWhileReading);
        Assert.Null(device.AsyncReadException);
    }

    private static bool IsReleased(RtlSdrManagedDevice device)
    {
        try
        {
            _ = device.AsyncBuffer;
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    #endregion

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++)
        {
            if (names[i] == name)
            {
                return i;
            }
        }

        return -1;
    }
}
