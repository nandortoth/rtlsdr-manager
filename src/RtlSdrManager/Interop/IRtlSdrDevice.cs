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
/// The calls into the native library for one opened device. Disposing it closes the device.
/// </summary>
/// <remarks>
/// The per-device half of the seam described on <see cref="IRtlSdrLibrary"/>. Each member
/// forwards to the native function it names, with the same arguments and the raw return code,
/// so the meaning of every value is the native one documented in <see cref="LibRtlSdr"/>.
/// <para>
/// Once disposed, every member throws <see cref="ObjectDisposedException"/>. The production
/// implementation gets this from its <see cref="SafeRtlSdrHandle"/>, whose reference counting
/// also keeps the device open until a call already in progress has returned.
/// </para>
/// </remarks>
internal interface IRtlSdrDevice : IDisposable
{
    /// <summary><c>rtlsdr_set_xtal_freq</c>.</summary>
    /// <param name="rtlFreq">Frequency clocking the RTL2832, in Hz.</param>
    /// <param name="tunerFreq">Frequency clocking the tuner, in Hz.</param>
    /// <returns>0 on success.</returns>
    int SetXtalFreq(uint rtlFreq, uint tunerFreq);

    /// <summary><c>rtlsdr_get_xtal_freq</c>.</summary>
    /// <param name="rtlFreq">Frequency clocking the RTL2832, in Hz.</param>
    /// <param name="tunerFreq">Frequency clocking the tuner, in Hz.</param>
    /// <returns>0 on success.</returns>
    int GetXtalFreq(out uint rtlFreq, out uint tunerFreq);

    /// <summary><c>rtlsdr_set_center_freq</c>.</summary>
    /// <param name="freq">Center frequency in Hz.</param>
    /// <returns>0 on success.</returns>
    int SetCenterFreq(uint freq);

    /// <summary><c>rtlsdr_get_center_freq</c>.</summary>
    /// <returns>Center frequency in Hz, 0 on error or when none is set.</returns>
    uint GetCenterFreq();

    /// <summary><c>rtlsdr_set_freq_correction</c>.</summary>
    /// <param name="ppm">Correction in parts per million.</param>
    /// <returns>0 on success, -2 when the value is unchanged.</returns>
    int SetFreqCorrection(int ppm);

    /// <summary><c>rtlsdr_get_freq_correction</c>.</summary>
    /// <returns>Correction in parts per million.</returns>
    int GetFreqCorrection();

    /// <summary><c>rtlsdr_set_tuner_bandwidth</c>.</summary>
    /// <param name="bw">Bandwidth in Hz, 0 for automatic selection.</param>
    /// <returns>0 on success.</returns>
    int SetTunerBandwidth(uint bw);

    /// <summary><c>rtlsdr_get_tuner_type</c>.</summary>
    /// <returns>The tuner type, <see cref="TunerTypes.Unknown"/> on error.</returns>
    TunerTypes GetTunerType();

    /// <summary><c>rtlsdr_get_tuner_gains</c>.</summary>
    /// <param name="gains">Buffer for the gains in tenths of a dB, or null to query the count.</param>
    /// <returns>The number of gains, less than 0 on error.</returns>
    int GetTunerGains(int[]? gains);

    /// <summary><c>rtlsdr_set_tuner_gain</c>.</summary>
    /// <param name="gain">Gain in tenths of a dB.</param>
    /// <returns>0 on success.</returns>
    int SetTunerGain(int gain);

    /// <summary><c>rtlsdr_get_tuner_gain</c>.</summary>
    /// <returns>Gain in tenths of a dB.</returns>
    int GetTunerGain();

    /// <summary><c>rtlsdr_set_tuner_gain_mode</c>.</summary>
    /// <param name="manual">0 for automatic, 1 for manual.</param>
    /// <returns>0 on success.</returns>
    int SetTunerGainMode(int manual);

    /// <summary><c>rtlsdr_set_agc_mode</c>.</summary>
    /// <param name="on">1 to enable, 0 to disable.</param>
    /// <returns>0 on success.</returns>
    int SetAgcMode(int on);

    /// <summary><c>rtlsdr_set_direct_sampling</c>.</summary>
    /// <param name="on">0 disabled, 1 I-ADC, 2 Q-ADC.</param>
    /// <returns>0 on success.</returns>
    int SetDirectSampling(int on);

    /// <summary><c>rtlsdr_get_direct_sampling</c>.</summary>
    /// <returns>The mode, less than 0 on error.</returns>
    int GetDirectSampling();

    /// <summary><c>rtlsdr_set_offset_tuning</c>.</summary>
    /// <param name="on">1 to enable, 0 to disable.</param>
    /// <returns>0 on success.</returns>
    int SetOffsetTuning(int on);

    /// <summary><c>rtlsdr_get_offset_tuning</c>.</summary>
    /// <returns>The mode, less than 0 on error.</returns>
    int GetOffsetTuning();

    /// <summary><c>rtlsdr_set_sample_rate</c>.</summary>
    /// <param name="rate">Sample rate in Hz.</param>
    /// <returns>0 on success.</returns>
    int SetSampleRate(uint rate);

    /// <summary><c>rtlsdr_get_sample_rate</c>.</summary>
    /// <returns>Sample rate in Hz, 0 on error or when none is set.</returns>
    uint GetSampleRate();

    /// <summary><c>rtlsdr_set_testmode</c>.</summary>
    /// <param name="on">1 to enable, 0 to disable.</param>
    /// <returns>0 on success.</returns>
    int SetTestMode(int on);

    /// <summary><c>rtlsdr_reset_buffer</c>.</summary>
    /// <returns>0 on success.</returns>
    int ResetBuffer();

    /// <summary><c>rtlsdr_read_sync</c>.</summary>
    /// <param name="buf">Pinned buffer receiving the bytes.</param>
    /// <param name="len">Number of bytes requested.</param>
    /// <param name="nRead">Number of bytes received.</param>
    /// <returns>0 on success.</returns>
    int ReadSync(IntPtr buf, int len, out int nRead);

    /// <summary><c>rtlsdr_read_async</c>. Blocks until the reading is canceled or fails.</summary>
    /// <param name="cb">
    /// Callback receiving the samples. The caller must keep the delegate alive for the whole
    /// reading: the native side holds only a function pointer to it.
    /// </param>
    /// <param name="ctx">Context passed back to the callback.</param>
    /// <param name="bufNum">Number of transfer buffers.</param>
    /// <param name="bufLen">Length of each transfer buffer, in bytes.</param>
    /// <returns>0 on success.</returns>
    int ReadAsync(LibRtlSdr.RtlSdrReadAsyncDelegate cb, IntPtr ctx, uint bufNum, uint bufLen);

    /// <summary><c>rtlsdr_cancel_async</c>.</summary>
    /// <returns>0 on success; a nonzero code is not necessarily an error.</returns>
    int CancelAsync();

    /// <summary><c>rtlsdr_set_bias_tee</c>.</summary>
    /// <param name="on">1 to enable, 0 to disable.</param>
    /// <returns>0 on success.</returns>
    int SetBiasTee(int on);

    /// <summary><c>rtlsdr_set_bias_tee_gpio</c>.</summary>
    /// <param name="gpio">GPIO pin.</param>
    /// <param name="on">1 to enable, 0 to disable.</param>
    /// <returns>0 on success.</returns>
    int SetBiasTeeGpio(int gpio, int on);

    /// <summary><c>rtlsdr_set_gpio</c>, available only in the KerberosSDR fork.</summary>
    /// <param name="on">1 to enable, 0 to disable.</param>
    /// <param name="gpio">GPIO pin.</param>
    /// <returns>0 on success.</returns>
    int SetGpio(int on, int gpio);

    /// <summary><c>rtlsdr_set_dithering</c>, available only in the KerberosSDR fork.</summary>
    /// <param name="dither">1 to enable, 0 to disable.</param>
    /// <returns>0 on success.</returns>
    int SetDithering(int dither);
}
