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
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using RtlSdrManager.Hardware;
using RtlSdrManager.Interop;

namespace RtlSdrManager.Tests.Fakes;

/// <summary>
/// A scriptable stand-in for one opened device, used in place of the native library.
/// </summary>
/// <remarks>
/// Tests hold this object to script and observe the device; the managed device under test
/// holds the <see cref="IRtlSdrDevice"/> returned by <see cref="Connect"/>, which owns
/// closing it. The split mirrors production, where the managed device holds a wrapper around
/// the handle, and it keeps the object a test holds from being disposable: the managed device
/// closes it, not the test.
/// <para>
/// It models what the managed code relies on and no more: state that reads back what was
/// written, a failure code that can be injected into any call, and a log of every call so a
/// test can check what reached the device and in what order. Where it imitates a native
/// behavior, that is an assumption about the native library, checked against its source; the
/// hardware harness remains the authority on it. The behaviors imitated:
/// </para>
/// <list type="bullet">
/// <item>The callback runs on the thread that called <see cref="ReadAsync"/>.</item>
/// <item>A cancel acts only on a running reading: 0 then, -2 when nothing is running, the
/// reading has not started running yet, or it is already canceling.</item>
/// <item>A failed tune drops the stored center frequency to 0, and so does a failure of the
/// calls that re-tune internally: frequency correction, crystals, offset tuning, direct
/// sampling, and on R820T/R828D tuners the bandwidth. A sample rate change re-tunes there too
/// and ignores the result (see <see cref="SampleRateRetuneFails"/>).</item>
/// <item>A rejected gain is forgotten (the device reports 0); switching to manual gain leaves
/// the reported gain as it was.</item>
/// <item>Values stored before the steps that can fail, so a failed write still reads back:
/// frequency correction, sample rate, crystals, offset tuning, direct sampling.</item>
/// <item>An unchanged frequency correction answers -2; offset tuning is refused with -2 on
/// R820T/R828D tuners and with -3 while direct sampling is on.</item>
/// </list>
/// <para>
/// <para>
/// Asynchronous reading is driven by the test. <see cref="ReadAsync"/> blocks on the worker
/// thread like the native call does, and runs the callback on that thread for each buffer the
/// test hands to <see cref="Deliver"/>. Buffers already queued are delivered before a cancel
/// is honored, which is how the native library behaves with transfers already in flight.
/// </para>
/// </remarks>
internal sealed class FakeRtlSdrDevice
{
    /// <summary>
    /// Upper bound on every wait, so a bug fails a test instead of hanging it.
    /// </summary>
    public static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The R820T/R828D gain table in tenths of a dB, as the native library reports it.
    /// </summary>
    public static readonly int[] R82xxGains =
    [
        0, 9, 14, 27, 37, 77, 87, 125, 144, 157,
        166, 197, 207, 229, 254, 280, 297, 328,
        338, 364, 372, 386, 402, 421, 434, 439,
        445, 480, 496
    ];

    /// <summary>
    /// Guards every field below, and is the monitor the reading thread waits on. A plain
    /// object rather than a <see cref="Lock"/>, because <see cref="Monitor.Wait(object)"/>
    /// needs a monitor and a <see cref="Lock"/> is not one.
    /// </summary>
    private readonly object _sync = new();

    private readonly List<string> _calls = [];
    private readonly Dictionary<string, int> _failures = [];
    private readonly Queue<PendingBuffer> _pending = new();

    private bool _closed;
    private bool _readingActive;
    private bool _cancelRequested;
    private bool _ignoreCancel;
    private bool _released;
    private bool _holdReadingStart;
    private bool _readingStartHeld;
    private bool _holdReadingEnd;
    private bool _readingEndHeld;
    private int? _endCode;

    #region Device state

    /// <summary>The tuner the device reports.</summary>
    public TunerTypes TunerType { get; set; } = TunerTypes.R820T;

    /// <summary>The gain table the device reports, in tenths of a dB.</summary>
    public int[] Gains { get; set; } = R82xxGains;

    /// <summary>Overrides the answer to the gain count query (a null buffer) when set.</summary>
    public int? GainCountResult { get; set; }

    /// <summary>Overrides the answer to the gain table query (a buffer) when set.</summary>
    public int? GainFillResult { get; set; }

    /// <summary>Center frequency in Hz; 0 until one is set.</summary>
    public uint CenterFrequency { get; set; }

    /// <summary>Sample rate in Hz; 0 until one is set.</summary>
    public uint SampleRate { get; set; }

    /// <summary>Crystal frequency of the RTL2832, in Hz.</summary>
    public uint RtlCrystal { get; set; } = 28_800_000;

    /// <summary>Crystal frequency of the tuner, in Hz.</summary>
    public uint TunerCrystal { get; set; } = 28_800_000;

    /// <summary>Direct sampling mode: 0 disabled, 1 I-ADC, 2 Q-ADC.</summary>
    public int DirectSampling { get; set; }

    /// <summary>Offset tuning mode.</summary>
    public int OffsetTuning { get; set; }

    /// <summary>Frequency correction in ppm.</summary>
    public int FrequencyCorrection { get; set; }

    /// <summary>Tuner gain in tenths of a dB.</summary>
    public int TunerGain { get; set; }

    /// <summary>
    /// Bytes a synchronous read returns, given the number requested. Defaults to a counter
    /// that wraps at 256, so the order of the bytes is checkable.
    /// </summary>
    public Func<int, byte[]> SyncData { get; set; } =
        length => Enumerable.Range(0, length).Select(i => (byte)i).ToArray();

    /// <summary>Overrides the number of bytes a synchronous read reports when set.</summary>
    public int? SyncReportedBytes { get; set; }

    /// <summary>
    /// What <see cref="ReadAsync"/> returns after honoring a cancel. The device commonly
    /// returns -5 here, for transfers that had already completed when the cancel came.
    /// </summary>
    public int CanceledReadResult { get; set; }

    /// <summary>
    /// When true, a cancel is recorded but not honored, so the reading keeps running: the
    /// device a stop cannot end. Setting it back to false lets a pending cancel take effect.
    /// </summary>
    public bool IgnoreCancel
    {
        get
        {
            lock (_sync)
            {
                return _ignoreCancel;
            }
        }
        set
        {
            lock (_sync)
            {
                _ignoreCancel = value;
                Monitor.PulseAll(_sync);
            }
        }
    }

    /// <summary>
    /// When true, <see cref="ReadAsync"/> waits on entry, before the reading counts as
    /// running, until this is set back to false: the window between a reading being started
    /// and the device actually streaming. A cancel sent in that window is lost, as it is on
    /// the device.
    /// </summary>
    public bool HoldReadingStart
    {
        get
        {
            lock (_sync)
            {
                return _holdReadingStart;
            }
        }
        set
        {
            lock (_sync)
            {
                _holdReadingStart = value;
                Monitor.PulseAll(_sync);
            }
        }
    }

    /// <summary>
    /// When true, <see cref="ReadAsync"/> waits before returning, once the reading has been
    /// canceled or has ended, until this is set back to false: the window in which the native
    /// reading has stopped delivering but has not returned to its thread yet.
    /// </summary>
    public bool HoldReadingEnd
    {
        get
        {
            lock (_sync)
            {
                return _holdReadingEnd;
            }
        }
        set
        {
            lock (_sync)
            {
                _holdReadingEnd = value;
                Monitor.PulseAll(_sync);
            }
        }
    }

    /// <summary>
    /// When true, <see cref="ReadAsync"/> throws instead of reading, as an unexpected failure
    /// in the native call would.
    /// </summary>
    public bool ReadAsyncThrows { get; set; }

    /// <summary>
    /// When true, a sample rate change on an R820T/R828D tuner loses the center frequency
    /// while reporting success, as the device does when its internal re-tune fails.
    /// </summary>
    public bool SampleRateRetuneFails { get; set; }

    /// <summary>True for the R820T and R828D tuners, whose bandwidth changes re-tune.</summary>
    private bool IsR82xx => TunerType is TunerTypes.R820T or TunerTypes.R828D;

    /// <summary>
    /// A failed internal re-tune: the device drops its stored frequency to 0.
    /// </summary>
    /// <param name="failure">The code to return.</param>
    /// <returns>The code, for returning straight on.</returns>
    private int LoseFrequency(int failure)
    {
        CenterFrequency = 0;
        return failure;
    }

    #endregion

    #region Observation

    /// <summary>Number of times the device was closed.</summary>
    public int CloseCount { get; private set; }

    /// <summary>
    /// True if the device was closed while an asynchronous reading was still running, which
    /// on a real device frees what a pending callback is about to use (Interop Rule 3).
    /// </summary>
    public bool ClosedWhileReading { get; private set; }

    /// <summary>Number of asynchronous readings that have begun.</summary>
    public int ReadingsStarted { get; private set; }

    /// <summary>Managed thread id of the most recent asynchronous reading.</summary>
    public int ReadingThreadId { get; private set; }

    /// <summary>Buffer count passed to the most recent asynchronous reading.</summary>
    public uint LastBufferCount { get; private set; }

    /// <summary>Buffer length passed to the most recent asynchronous reading.</summary>
    public uint LastBufferLength { get; private set; }

    /// <summary>True while an asynchronous reading is inside <see cref="ReadAsync"/>.</summary>
    public bool IsReading
    {
        get
        {
            lock (_sync)
            {
                return _readingActive;
            }
        }
    }

    /// <summary>Every call made, formatted as <c>Name(arg, arg)</c>, in order.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_sync)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>The names of the calls made, without arguments, in order.</summary>
    public IReadOnlyList<string> CallNames => [.. Calls.Select(call => call[..call.IndexOf('(')])];

    /// <summary>Number of times the named call was made.</summary>
    /// <param name="name">Name of the call.</param>
    /// <returns>The count.</returns>
    public int CountOf(string name) => CallNames.Count(callName => callName == name);

    /// <summary>Forget the calls made so far.</summary>
    public void ClearCalls()
    {
        lock (_sync)
        {
            _calls.Clear();
        }
    }

    /// <summary>Make every later call of the named member return the given code.</summary>
    /// <param name="name">Name of the member, as it appears in <see cref="Calls"/>.</param>
    /// <param name="code">The code to return.</param>
    public void Fail(string name, int code)
    {
        lock (_sync)
        {
            _failures[name] = code;
        }
    }

    /// <summary>Stop injecting a failure into the named member.</summary>
    /// <param name="name">Name of the member.</param>
    public void Succeed(string name)
    {
        lock (_sync)
        {
            _failures.Remove(name);
        }
    }

    #endregion

    #region Driving asynchronous reading

    /// <summary>
    /// Wait until an asynchronous reading is running.
    /// </summary>
    /// <exception cref="TimeoutException">Thrown when none starts in time.</exception>
    public void WaitForReading() => WaitUntil(() => _readingActive, "no reading started");

    /// <summary>
    /// Wait until a reading is being held at its start by <see cref="HoldReadingStart"/>.
    /// </summary>
    /// <exception cref="TimeoutException">Thrown when none arrives in time.</exception>
    public void WaitForHeldReadingStart() => WaitUntil(() => _readingStartHeld, "no reading reached its start");

    /// <summary>
    /// Wait until a reading is being held at its end by <see cref="HoldReadingEnd"/>.
    /// </summary>
    /// <exception cref="TimeoutException">Thrown when none arrives in time.</exception>
    public void WaitForHeldReadingEnd() => WaitUntil(() => _readingEndHeld, "no reading reached its end");

    /// <summary>
    /// Wait until no asynchronous reading is running.
    /// </summary>
    /// <exception cref="TimeoutException">Thrown when the reading does not end in time.</exception>
    public void WaitForReadingToEnd() => WaitUntil(() => !_readingActive, "the reading did not end");

    /// <summary>
    /// Hand buffers to the running reading and wait until the callback has processed them all.
    /// </summary>
    /// <param name="buffers">The buffers, delivered in order.</param>
    /// <exception cref="InvalidOperationException">
    /// Thrown when an exception escaped the callback, which in production would terminate
    /// the process.
    /// </exception>
    public void Deliver(params byte[][] buffers)
    {
        WaitForReading();

        var items = buffers.Select(buffer => new PendingBuffer(buffer)).ToList();
        lock (_sync)
        {
            foreach (PendingBuffer item in items)
            {
                _pending.Enqueue(item);
            }

            Monitor.PulseAll(_sync);
        }

        WaitUntil(() => items.All(item => item.Done), "the callback did not process the buffers");

        Exception? escaped = items.Select(item => item.Escaped).FirstOrDefault(ex => ex != null);
        if (escaped != null)
        {
            throw new InvalidOperationException(
                "An exception escaped the callback; in production it would terminate the process.",
                escaped);
        }
    }

    /// <summary>
    /// End the running reading on its own, as a failing device does, with the given code.
    /// </summary>
    /// <param name="code">The code <see cref="ReadAsync"/> returns.</param>
    public void EndReading(int code)
    {
        WaitForReading();
        lock (_sync)
        {
            _endCode = code;
            Monitor.PulseAll(_sync);
        }
    }

    /// <summary>
    /// Let a reading that ignores cancels return, so its thread does not outlive the test.
    /// </summary>
    public void Release()
    {
        lock (_sync)
        {
            _released = true;
            Monitor.PulseAll(_sync);
        }
    }

    #endregion

    #region Device calls, reached through the connection

    public int SetXtalFreq(uint rtlFreq, uint tunerFreq)
    {
        // Stored first; the device then re-applies the sample rate and re-tunes, which is
        // what can fail.
        bool failed = Enter(nameof(SetXtalFreq), out int failure, rtlFreq, tunerFreq);

        RtlCrystal = rtlFreq;
        TunerCrystal = tunerFreq;
        return failed ? LoseFrequency(failure) : 0;
    }

    public int GetXtalFreq(out uint rtlFreq, out uint tunerFreq)
    {
        rtlFreq = 0;
        tunerFreq = 0;
        if (Enter(nameof(GetXtalFreq), out int failure))
        {
            return failure;
        }

        rtlFreq = RtlCrystal;
        tunerFreq = TunerCrystal;
        return 0;
    }

    public int SetCenterFreq(uint freq)
    {
        if (Enter(nameof(SetCenterFreq), out int failure, freq))
        {
            // The device forgets its frequency when a tune fails.
            CenterFrequency = 0;
            return failure;
        }

        CenterFrequency = freq;
        return 0;
    }

    public uint GetCenterFreq()
    {
        Enter(nameof(GetCenterFreq), out _);
        return CenterFrequency;
    }

    public int SetFreqCorrection(int ppm)
    {
        bool failed = Enter(nameof(SetFreqCorrection), out int failure, ppm);

        // The device reports an unchanged value as -2 rather than as success, before anything
        // else, and stores a new value before the steps that can fail: after a failure it
        // already holds the value, and setting it again answers -2.
        if (FrequencyCorrection == ppm)
        {
            return -2;
        }

        FrequencyCorrection = ppm;
        return failed ? LoseFrequency(failure) : 0;
    }

    public int GetFreqCorrection() =>
        Enter(nameof(GetFreqCorrection), out int failure) ? failure : FrequencyCorrection;

    public int SetTunerBandwidth(uint bw)
    {
        if (!Enter(nameof(SetTunerBandwidth), out int failure, bw))
        {
            return 0;
        }

        // On the R82xx tuners a bandwidth change ends by re-tuning, so a failure loses the
        // frequency; on the others it does not re-tune.
        return IsR82xx ? LoseFrequency(failure) : failure;
    }

    public TunerTypes GetTunerType()
    {
        Enter(nameof(GetTunerType), out _);
        return TunerType;
    }

    public int GetTunerGains(int[]? gains)
    {
        if (Enter(nameof(GetTunerGains), out int failure, gains == null ? "null" : "buffer"))
        {
            return failure;
        }

        if (gains == null)
        {
            return GainCountResult ?? Gains.Length;
        }

        if (GainFillResult is int fillResult)
        {
            return fillResult;
        }

        Gains.CopyTo(gains, 0);
        return Gains.Length;
    }

    public int SetTunerGain(int gain)
    {
        if (Enter(nameof(SetTunerGain), out int failure, gain))
        {
            // Like the center frequency, the device forgets its gain when a write fails.
            TunerGain = 0;
            return failure;
        }

        TunerGain = gain;
        return 0;
    }

    public int GetTunerGain() => Enter(nameof(GetTunerGain), out int failure) ? failure : TunerGain;

    public int SetTunerGainMode(int manual) =>
        Enter(nameof(SetTunerGainMode), out int failure, manual) ? failure : 0;

    public int SetAgcMode(int on) => Enter(nameof(SetAgcMode), out int failure, on) ? failure : 0;

    public int SetDirectSampling(int on)
    {
        // The mode is stored whether or not the re-tune that follows succeeds.
        bool failed = Enter(nameof(SetDirectSampling), out int failure, on);

        DirectSampling = on;
        return failed ? LoseFrequency(failure) : 0;
    }

    public int GetDirectSampling() =>
        Enter(nameof(GetDirectSampling), out int failure) ? failure : DirectSampling;

    public int SetOffsetTuning(int on)
    {
        bool failed = Enter(nameof(SetOffsetTuning), out int failure, on);

        // The device refuses offset tuning on the R82xx tuners, and while direct sampling is
        // on, in that order.
        if (IsR82xx)
        {
            return -2;
        }

        if (DirectSampling != 0)
        {
            return -3;
        }

        // Stored before the steps that can fail, the last of which re-tunes.
        OffsetTuning = on;
        return failed ? LoseFrequency(failure) : 0;
    }

    public int GetOffsetTuning() => Enter(nameof(GetOffsetTuning), out int failure) ? failure : OffsetTuning;

    public int SetSampleRate(uint rate)
    {
        // The device stores a rate it accepts before the register writes that can fail, so
        // after such a failure it reports the new rate. (It refuses a rate outside its ranges
        // before storing anything, but the library never sends one.)
        bool failed = Enter(nameof(SetSampleRate), out int failure, rate);

        SampleRate = rate;

        // On the R82xx tuners the device re-applies the bandwidth, which re-tunes, and ignores
        // whether that worked: the frequency can be lost while the call reports success.
        if (SampleRateRetuneFails && IsR82xx)
        {
            CenterFrequency = 0;
        }

        return failed ? failure : 0;
    }

    public uint GetSampleRate()
    {
        Enter(nameof(GetSampleRate), out _);
        return SampleRate;
    }

    public int SetTestMode(int on) => Enter(nameof(SetTestMode), out int failure, on) ? failure : 0;

    public int ResetBuffer() => Enter(nameof(ResetBuffer), out int failure) ? failure : 0;

    public int ReadSync(IntPtr buf, int len, out int nRead)
    {
        nRead = 0;
        if (Enter(nameof(ReadSync), out int failure, len))
        {
            return failure;
        }

        byte[] data = SyncData(len);
        int count = Math.Min(len, data.Length);
        Marshal.Copy(data, 0, buf, count);
        nRead = SyncReportedBytes ?? count;
        return 0;
    }

    public int ReadAsync(LibRtlSdr.RtlSdrReadAsyncDelegate cb, IntPtr ctx, uint bufNum, uint bufLen)
    {
        if (Enter(nameof(ReadAsync), out int failure, bufNum, bufLen))
        {
            return failure;
        }

        if (ReadAsyncThrows)
        {
            throw new InvalidOperationException("The native read failed unexpectedly.");
        }

        lock (_sync)
        {
            // Not yet running: a cancel arriving now finds nothing to cancel.
            _readingStartHeld = _holdReadingStart;
            Monitor.PulseAll(_sync);
            while (_holdReadingStart)
            {
                Monitor.Wait(_sync);
            }

            _readingStartHeld = false;
            _readingActive = true;
            _cancelRequested = false;
            _released = false;
            _endCode = null;
            ReadingsStarted++;
            ReadingThreadId = Environment.CurrentManagedThreadId;
            LastBufferCount = bufNum;
            LastBufferLength = bufLen;
            Monitor.PulseAll(_sync);
        }

        try
        {
            while (true)
            {
                PendingBuffer? next = null;
                int? result = null;

                lock (_sync)
                {
                    while (next == null && result == null)
                    {
                        // Buffers already handed over are delivered before a cancel or an end
                        // is honored, like transfers that were already in flight.
                        if (_pending.Count > 0)
                        {
                            next = _pending.Dequeue();
                        }
                        else if (_endCode is int endCode)
                        {
                            result = endCode;
                        }
                        else if (_released)
                        {
                            result = CanceledReadResult;
                        }
                        else if (_cancelRequested && !_ignoreCancel)
                        {
                            result = CanceledReadResult;
                        }
                        else
                        {
                            Monitor.Wait(_sync);
                        }
                    }
                }

                if (result is int code)
                {
                    lock (_sync)
                    {
                        _readingEndHeld = _holdReadingEnd;
                        Monitor.PulseAll(_sync);
                        while (_holdReadingEnd)
                        {
                            Monitor.Wait(_sync);
                        }

                        _readingEndHeld = false;
                    }

                    return code;
                }

                Invoke(cb, ctx, next!);
            }
        }
        finally
        {
            lock (_sync)
            {
                _readingActive = false;
                Monitor.PulseAll(_sync);
            }
        }
    }

    public int CancelAsync()
    {
        if (Enter(nameof(CancelAsync), out int failure))
        {
            return failure;
        }

        // The device acts on a cancel only while a reading is running, and says so: 0 when it
        // canceled one, -2 when there was nothing running to cancel, including a reading that
        // has been started but is not running yet.
        lock (_sync)
        {
            if (!_readingActive || _cancelRequested)
            {
                return -2;
            }

            _cancelRequested = true;
            Monitor.PulseAll(_sync);
            return 0;
        }
    }

    public int SetBiasTee(int on) => Enter(nameof(SetBiasTee), out int failure, on) ? failure : 0;

    public int SetBiasTeeGpio(int gpio, int on) =>
        Enter(nameof(SetBiasTeeGpio), out int failure, gpio, on) ? failure : 0;

    public int SetGpio(int on, int gpio) => Enter(nameof(SetGpio), out int failure, on, gpio) ? failure : 0;

    public int SetDithering(int dither) =>
        Enter(nameof(SetDithering), out int failure, dither) ? failure : 0;

    /// <summary>
    /// Close the device; logged as <c>Dispose()</c>, the call that closes it. Like the handle
    /// it stands in for, closing twice closes once.
    /// </summary>
    public void Close()
    {
        lock (_sync)
        {
            _calls.Add("Dispose()");
            if (_closed)
            {
                return;
            }

            _closed = true;
            CloseCount++;
            ClosedWhileReading |= _readingActive;
        }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Record a call, refuse it on a closed device, and report an injected failure.
    /// </summary>
    /// <param name="name">Name of the call.</param>
    /// <param name="failure">The injected code, when there is one.</param>
    /// <param name="args">Arguments, for the log.</param>
    /// <returns>True when a failure was injected.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when the device is closed.</exception>
    private bool Enter(string name, out int failure, params object[] args)
    {
        lock (_sync)
        {
            // The real handle refuses every call once released, with this exception.
            ObjectDisposedException.ThrowIf(_closed, typeof(SafeRtlSdrHandle));

            _calls.Add($"{name}({string.Join(", ", args)})");
            return _failures.TryGetValue(name, out failure);
        }
    }

    /// <summary>
    /// Run the callback for one buffer on the reading thread, as the native library does,
    /// capturing anything that escapes it instead of letting it end the test run.
    /// </summary>
    private unsafe void Invoke(LibRtlSdr.RtlSdrReadAsyncDelegate cb, IntPtr ctx, PendingBuffer item)
    {
        try
        {
            fixed (byte* buffer = item.Data)
            {
                cb(buffer, (uint)item.Data.Length, ctx);
            }
        }
        catch (Exception ex)
        {
            item.Escaped = ex;
        }
        finally
        {
            lock (_sync)
            {
                item.Done = true;
                Monitor.PulseAll(_sync);
            }
        }
    }

    /// <summary>
    /// Wait, bounded by <see cref="WaitLimit"/>, until the condition holds.
    /// </summary>
    private void WaitUntil(Func<bool> condition, string failure)
    {
        // A monotonic clock, so a wall-clock adjustment cannot stretch or cut the bound.
        var waited = Stopwatch.StartNew();
        lock (_sync)
        {
            while (!condition())
            {
                TimeSpan remaining = WaitLimit - waited.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    throw new TimeoutException($"Fake device: {failure} within {WaitLimit}.");
                }

                Monitor.Wait(_sync, remaining);
            }
        }
    }

    /// <summary>
    /// Create the connection the managed device under test is given in place of a real one.
    /// </summary>
    /// <returns>A connection forwarding every call to this fake.</returns>
    public IRtlSdrDevice Connect() => new Connection(this);

    /// <summary>
    /// What the managed device under test holds: forwards every call to the fake, and closes
    /// it when disposed.
    /// </summary>
    private sealed class Connection(FakeRtlSdrDevice fake) : IRtlSdrDevice
    {
        public int SetXtalFreq(uint rtlFreq, uint tunerFreq) => fake.SetXtalFreq(rtlFreq, tunerFreq);
        public int GetXtalFreq(out uint rtlFreq, out uint tunerFreq) => fake.GetXtalFreq(out rtlFreq, out tunerFreq);
        public int SetCenterFreq(uint freq) => fake.SetCenterFreq(freq);
        public uint GetCenterFreq() => fake.GetCenterFreq();
        public int SetFreqCorrection(int ppm) => fake.SetFreqCorrection(ppm);
        public int GetFreqCorrection() => fake.GetFreqCorrection();
        public int SetTunerBandwidth(uint bw) => fake.SetTunerBandwidth(bw);
        public TunerTypes GetTunerType() => fake.GetTunerType();
        public int GetTunerGains(int[]? gains) => fake.GetTunerGains(gains);
        public int SetTunerGain(int gain) => fake.SetTunerGain(gain);
        public int GetTunerGain() => fake.GetTunerGain();
        public int SetTunerGainMode(int manual) => fake.SetTunerGainMode(manual);
        public int SetAgcMode(int on) => fake.SetAgcMode(on);
        public int SetDirectSampling(int on) => fake.SetDirectSampling(on);
        public int GetDirectSampling() => fake.GetDirectSampling();
        public int SetOffsetTuning(int on) => fake.SetOffsetTuning(on);
        public int GetOffsetTuning() => fake.GetOffsetTuning();
        public int SetSampleRate(uint rate) => fake.SetSampleRate(rate);
        public uint GetSampleRate() => fake.GetSampleRate();
        public int SetTestMode(int on) => fake.SetTestMode(on);
        public int ResetBuffer() => fake.ResetBuffer();
        public int ReadSync(IntPtr buf, int len, out int nRead) => fake.ReadSync(buf, len, out nRead);

        public int ReadAsync(LibRtlSdr.RtlSdrReadAsyncDelegate cb, IntPtr ctx, uint bufNum, uint bufLen) =>
            fake.ReadAsync(cb, ctx, bufNum, bufLen);

        public int CancelAsync() => fake.CancelAsync();
        public int SetBiasTee(int on) => fake.SetBiasTee(on);
        public int SetBiasTeeGpio(int gpio, int on) => fake.SetBiasTeeGpio(gpio, on);
        public int SetGpio(int on, int gpio) => fake.SetGpio(on, gpio);
        public int SetDithering(int dither) => fake.SetDithering(dither);
        public void Dispose() => fake.Close();
    }

    /// <summary>
    /// A buffer handed to the reading, and what became of it.
    /// </summary>
    private sealed class PendingBuffer(byte[] data)
    {
        public byte[] Data { get; } = data;

        public bool Done { get; set; }

        public Exception? Escaped { get; set; }
    }

    #endregion
}
