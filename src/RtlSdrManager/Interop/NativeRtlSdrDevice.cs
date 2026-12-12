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
using RtlSdrManager.Hardware;

namespace RtlSdrManager.Interop;

/// <summary>
/// The production <see cref="IRtlSdrDevice"/>: forwards every call to <see cref="LibRtlSdr"/>
/// with the device's <see cref="SafeRtlSdrHandle"/>.
/// </summary>
/// <remarks>
/// The handle is what makes a call on a disposed device throw
/// <see cref="ObjectDisposedException"/>, and what keeps the device open until a call already
/// in progress returns, so every call must go through it. Keep this a pass-through: any logic
/// added here is logic the unit tests cannot reach.
/// <para>
/// No finalizer is needed: the handle has its own, which closes the device if this object is
/// never disposed.
/// </para>
/// </remarks>
internal sealed class NativeRtlSdrDevice : IRtlSdrDevice
{
    /// <summary>
    /// Handle of the opened device.
    /// </summary>
    private readonly SafeRtlSdrHandle _handle;

    /// <summary>
    /// Wrap an opened device.
    /// </summary>
    /// <param name="handle">Handle of the opened device; owned by this instance from now on.</param>
    internal NativeRtlSdrDevice(SafeRtlSdrHandle handle)
    {
        _handle = handle;
    }

    /// <inheritdoc />
    public int SetXtalFreq(uint rtlFreq, uint tunerFreq) =>
        LibRtlSdr.rtlsdr_set_xtal_freq(_handle, rtlFreq, tunerFreq);

    /// <inheritdoc />
    public int GetXtalFreq(out uint rtlFreq, out uint tunerFreq) =>
        LibRtlSdr.rtlsdr_get_xtal_freq(_handle, out rtlFreq, out tunerFreq);

    /// <inheritdoc />
    public int SetCenterFreq(uint freq) => LibRtlSdr.rtlsdr_set_center_freq(_handle, freq);

    /// <inheritdoc />
    public uint GetCenterFreq() => LibRtlSdr.rtlsdr_get_center_freq(_handle);

    /// <inheritdoc />
    public int SetFreqCorrection(int ppm) => LibRtlSdr.rtlsdr_set_freq_correction(_handle, ppm);

    /// <inheritdoc />
    public int GetFreqCorrection() => LibRtlSdr.rtlsdr_get_freq_correction(_handle);

    /// <inheritdoc />
    public int SetTunerBandwidth(uint bw) => LibRtlSdr.rtlsdr_set_tuner_bandwidth(_handle, bw);

    /// <inheritdoc />
    public TunerTypes GetTunerType() => LibRtlSdr.rtlsdr_get_tuner_type(_handle);

    /// <inheritdoc />
    /// <remarks>
    /// A null buffer is passed on as a null pointer, which the native function answers with
    /// the number of gains instead of the gains themselves.
    /// </remarks>
    public int GetTunerGains(int[]? gains) => LibRtlSdr.rtlsdr_get_tuner_gains(_handle, gains!);

    /// <inheritdoc />
    public int SetTunerGain(int gain) => LibRtlSdr.rtlsdr_set_tuner_gain(_handle, gain);

    /// <inheritdoc />
    public int GetTunerGain() => LibRtlSdr.rtlsdr_get_tuner_gain(_handle);

    /// <inheritdoc />
    public int SetTunerGainMode(int manual) => LibRtlSdr.rtlsdr_set_tuner_gain_mode(_handle, manual);

    /// <inheritdoc />
    public int SetAgcMode(int on) => LibRtlSdr.rtlsdr_set_agc_mode(_handle, on);

    /// <inheritdoc />
    public int SetDirectSampling(int on) => LibRtlSdr.rtlsdr_set_direct_sampling(_handle, on);

    /// <inheritdoc />
    public int GetDirectSampling() => LibRtlSdr.rtlsdr_get_direct_sampling(_handle);

    /// <inheritdoc />
    public int SetOffsetTuning(int on) => LibRtlSdr.rtlsdr_set_offset_tuning(_handle, on);

    /// <inheritdoc />
    public int GetOffsetTuning() => LibRtlSdr.rtlsdr_get_offset_tuning(_handle);

    /// <inheritdoc />
    public int SetSampleRate(uint rate) => LibRtlSdr.rtlsdr_set_sample_rate(_handle, rate);

    /// <inheritdoc />
    public uint GetSampleRate() => LibRtlSdr.rtlsdr_get_sample_rate(_handle);

    /// <inheritdoc />
    public int SetTestMode(int on) => LibRtlSdr.rtlsdr_set_testmode(_handle, on);

    /// <inheritdoc />
    public int ResetBuffer() => LibRtlSdr.rtlsdr_reset_buffer(_handle);

    /// <inheritdoc />
    public int ReadSync(IntPtr buf, int len, out int nRead) =>
        LibRtlSdr.rtlsdr_read_sync(_handle, buf, len, out nRead);

    /// <inheritdoc />
    public int ReadAsync(LibRtlSdr.RtlSdrReadAsyncDelegate cb, IntPtr ctx, uint bufNum, uint bufLen) =>
        LibRtlSdr.rtlsdr_read_async(_handle, cb, ctx, bufNum, bufLen);

    /// <inheritdoc />
    public int CancelAsync() => LibRtlSdr.rtlsdr_cancel_async(_handle);

    /// <inheritdoc />
    public int SetBiasTee(int on) => LibRtlSdr.rtlsdr_set_bias_tee(_handle, on);

    /// <inheritdoc />
    public int SetBiasTeeGpio(int gpio, int on) => LibRtlSdr.rtlsdr_set_bias_tee_gpio(_handle, gpio, on);

    /// <inheritdoc />
    public int SetGpio(int on, int gpio) => LibRtlSdr.rtlsdr_set_gpio(_handle, on, gpio);

    /// <inheritdoc />
    public int SetDithering(int dither) => LibRtlSdr.rtlsdr_set_dithering(_handle, dither);

    /// <summary>
    /// Close the device by releasing its handle.
    /// </summary>
    public void Dispose() => _handle.Dispose();
}
