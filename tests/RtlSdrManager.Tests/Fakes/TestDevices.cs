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
using System.Threading;
using Xunit;

namespace RtlSdrManager.Tests.Fakes;

/// <summary>
/// Creates managed devices backed by a fake, and the assertions the device tests share.
/// </summary>
internal static class TestDevices
{
    /// <summary>
    /// What the device under test reports about itself.
    /// </summary>
    public static readonly DeviceInfo Info =
        new(0, "00000001", "Realtek", "RTL2838UHIDIR", "Generic RTL2832U OEM");

    /// <summary>
    /// Open a managed device on a fake, with the call log cleared after construction so a
    /// test sees only its own calls.
    /// </summary>
    /// <param name="fake">The fake behind the device.</param>
    /// <param name="configure">Applied to the fake before the device is constructed.</param>
    /// <returns>The managed device; the caller disposes it.</returns>
    public static RtlSdrManagedDevice Create(out FakeRtlSdrDevice fake,
        Action<FakeRtlSdrDevice>? configure = null)
    {
        var created = new FakeRtlSdrDevice();
        configure?.Invoke(created);

        var library = new FakeRtlSdrLibrary { DeviceFactory = _ => created };
        var device = new RtlSdrManagedDevice(Info, library);

        created.ClearCalls();
        fake = created;
        return device;
    }

    /// <summary>
    /// Assert that the message contains every fragment, case-sensitively.
    /// </summary>
    /// <param name="exception">The exception to inspect.</param>
    /// <param name="fragments">Text the message must contain.</param>
    public static void AssertMessageContains(Exception exception, params string[] fragments)
    {
        foreach (string fragment in fragments)
        {
            Assert.Contains(fragment, exception.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Wait, bounded, until a condition set by another thread holds.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <param name="description">What is being waited for, for the failure message.</param>
    public static void WaitUntil(Func<bool> condition, string description) =>
        Assert.True(SpinWait.SpinUntil(condition, FakeRtlSdrDevice.WaitLimit),
            $"Timed out waiting for {description}.");
}
