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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RtlSdrManager.Exceptions;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// The device manager's own logic: enumeration, friendly names, opening and closing.
/// </summary>
public class DeviceManagerTests
{
    private static RtlSdrDeviceManager CreateManager(out FakeRtlSdrLibrary library, int deviceCount = 2)
    {
        library = new FakeRtlSdrLibrary();
        for (int i = 0; i < deviceCount; i++)
        {
            library.WithDevice($"0000000{i + 1}");
        }

        return new RtlSdrDeviceManager(library);
    }

    /// <summary>
    /// Clean up after a test that may leave an open in progress. Bounded, so that if the
    /// waiting in CloseAllManagedDevice is broken the test fails on its own assertions instead
    /// of hanging here; the call is then left to finish, or not, on its own thread.
    /// </summary>
    private static async Task CloseAllWithinTheLimitAsync(RtlSdrDeviceManager manager) =>
        _ = await Task.WhenAny(Task.Run(manager.CloseAllManagedDevice), Task.Delay(FakeRtlSdrDevice.WaitLimit));

    #region Enumeration

    [Fact]
    public void Enumeration_ReportsEveryDevice_WithItsStrings()
    {
        var library = new FakeRtlSdrLibrary();
        library.Devices.Add(new FakeDeviceDescription("SN1", "Realtek", "RTL2838UHIDIR", "Generic RTL2832U OEM"));
        library.Devices.Add(new FakeDeviceDescription("SN2", "Nooelec", "NESDR SMArt", "Realtek RTL2832U"));

        var manager = new RtlSdrDeviceManager(library);

        Assert.Equal(2, manager.CountDevices);
        Assert.Equal(new DeviceInfo(0, "SN1", "Realtek", "RTL2838UHIDIR", "Generic RTL2832U OEM"),
            manager.Devices[0]);
        Assert.Equal(new DeviceInfo(1, "SN2", "Nooelec", "NESDR SMArt", "Realtek RTL2832U"),
            manager.Devices[1]);
    }

    [Fact]
    public void Enumeration_ReportsAMissingNameAsEmpty()
    {
        var library = new FakeRtlSdrLibrary();
        library.Devices.Add(new FakeDeviceDescription("SN1", "Realtek", "RTL2838UHIDIR", null));

        var manager = new RtlSdrDeviceManager(library);

        Assert.Equal(string.Empty, manager.Devices[0].Name);
    }

    [Fact]
    public void Enumeration_WithNoDevices_IsEmpty()
    {
        RtlSdrDeviceManager manager = CreateManager(out _, deviceCount: 0);

        Assert.Equal(0, manager.CountDevices);
        Assert.Empty(manager.Devices);
        Assert.Equal(0, manager.CountManagedDevices);
    }

    [Fact]
    public void Enumeration_FailingToReadUsbStrings_Throws()
    {
        var library = new FakeRtlSdrLibrary { UsbStringsResult = -1 }.WithDevice("SN1");

        var exception = Assert.Throws<RtlSdrLibraryExecutionException>(
            () => new RtlSdrDeviceManager(library));

        TestDevices.AssertMessageContains(exception, "USB strings", "Error code: -1, device index: 0.");
    }

    [Fact]
    public void RefreshDevices_PicksUpNewDevices_AndLeavesOpenedOnesAlone()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library, deviceCount: 1);
        manager.OpenManagedDevice(0, "first");

        library.WithDevice("SN-NEW");
        manager.RefreshDevices();

        Assert.Equal(2, manager.CountDevices);
        Assert.Equal("SN-NEW", manager.Devices[1].Serial);
        Assert.Equal(1, manager.CountManagedDevices);
        Assert.Equal(0, library.OpenedDevices[0].CloseCount);

        manager.CloseAllManagedDevice();
    }

    #endregion

    #region Opening

    [Fact]
    public void OpenManagedDevice_OpensTheIndexedDevice_UnderItsFriendlyName()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);

        manager.OpenManagedDevice(1, "second");

        Assert.Equal([1u], library.OpenedIndices);
        Assert.Equal(1, manager.CountManagedDevices);
        Assert.Equal(manager.Devices[1], manager["second"].DeviceInfo);

        manager.CloseAllManagedDevice();
    }

    [Fact]
    public void OpenManagedDevice_NullName_Throws()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);

        var exception = Assert.Throws<ArgumentNullException>(() => manager.OpenManagedDevice(0, null!));

        Assert.Equal("friendlyName", exception.ParamName);
        Assert.Empty(library.OpenedIndices);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void OpenManagedDevice_EmptyName_Throws(string friendlyName)
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);

        var exception = Assert.Throws<ArgumentException>(() => manager.OpenManagedDevice(0, friendlyName));

        Assert.Equal("friendlyName", exception.ParamName);
        Assert.Empty(library.OpenedIndices);
    }

    [Fact]
    public void OpenManagedDevice_DuplicateName_Throws_WithoutOpeningAgain()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        manager.OpenManagedDevice(0, "radio");

        var exception = Assert.Throws<ArgumentException>(() => manager.OpenManagedDevice(1, "radio"));

        TestDevices.AssertMessageContains(exception, "'radio' already exists");
        Assert.Equal([0u], library.OpenedIndices);

        manager.CloseAllManagedDevice();
    }

    [Fact]
    public void OpenManagedDevice_UnknownIndex_Throws_AndListsTheKnownOnes()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);

        var exception = Assert.Throws<RtlSdrDeviceException>(() => manager.OpenManagedDevice(5, "radio"));

        TestDevices.AssertMessageContains(exception, "index 5 does not exist", "Available device indices: 0, 1.");
        Assert.Empty(library.OpenedIndices);
    }

    [Fact]
    public void OpenManagedDevice_OpenFailure_RegistersNothing_AndFreesTheName()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        library.OpenException = new RtlSdrLibraryExecutionException("busy");

        Assert.Throws<RtlSdrLibraryExecutionException>(() => manager.OpenManagedDevice(0, "radio"));
        Assert.Equal(0, manager.CountManagedDevices);

        library.OpenException = null;
        manager.OpenManagedDevice(0, "radio");
        Assert.Equal(1, manager.CountManagedDevices);

        manager.CloseAllManagedDevice();
    }

    [Fact]
    public async Task OpeningADevice_DoesNotBlockTheManager_AndHoldsItsName()
    {
        // Opening takes a while on real hardware. Holding the manager's lock throughout used
        // to block anything else touching the manager, including a SamplesAvailable handler of
        // another device, which stalls that device's transfers.
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        using var entered = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        library.DeviceFactory = index =>
        {
            if (index == 1)
            {
                entered.Set();
                proceed.Wait(FakeRtlSdrDevice.WaitLimit);
            }

            return new FakeRtlSdrDevice();
        };
        manager.OpenManagedDevice(0, "first");

        try
        {
            Task opening = Task.Run(() => manager.OpenManagedDevice(1, "second"));
            Assert.True(entered.Wait(FakeRtlSdrDevice.WaitLimit));

            // While "second" is being opened, the manager still answers.
            await Task.Run(() =>
            {
                Assert.Equal(1, manager.CountManagedDevices);
                Assert.Equal("00000001", manager["first"].DeviceInfo.Serial);
                Assert.Single(manager);
            }).WaitAsync(FakeRtlSdrDevice.WaitLimit);

            // And the name being opened is already taken.
            Assert.Throws<ArgumentException>(() => manager.OpenManagedDevice(0, "second"));

            proceed.Set();
            await opening.WaitAsync(FakeRtlSdrDevice.WaitLimit);
            Assert.Equal(2, manager.CountManagedDevices);
        }
        finally
        {
            proceed.Set();
            await CloseAllWithinTheLimitAsync(manager);
        }
    }

    [Fact]
    public async Task CloseAllManagedDevice_WaitsForAnOpenInProgress_AndClosesItToo()
    {
        // The open happens outside the manager's lock, so this used to miss a device still
        // being opened, which then ended up open and listed after it returned.
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        using var entered = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        library.DeviceFactory = index =>
        {
            if (index == 1)
            {
                entered.Set();
                proceed.Wait(FakeRtlSdrDevice.WaitLimit);
            }

            return new FakeRtlSdrDevice();
        };
        manager.OpenManagedDevice(0, "first");

        try
        {
            Task opening = Task.Run(() => manager.OpenManagedDevice(1, "second"));
            Assert.True(entered.Wait(FakeRtlSdrDevice.WaitLimit));

            Task closing = Task.Run(manager.CloseAllManagedDevice);

            // The open has not finished, so closing must still be waiting for it.
            Assert.NotSame(closing, await Task.WhenAny(closing, Task.Delay(300)));

            proceed.Set();
            await opening.WaitAsync(FakeRtlSdrDevice.WaitLimit);
            await closing.WaitAsync(FakeRtlSdrDevice.WaitLimit);

            Assert.Equal(0, manager.CountManagedDevices);
            Assert.All(library.OpenedDevices, fake => Assert.Equal(1, fake.CountOf("Dispose")));
        }
        finally
        {
            proceed.Set();
        }
    }

    [Fact]
    public async Task CloseAllManagedDevice_DoesNotWaitForAnOpenThatStartedAfterIt()
    {
        // Otherwise a steady stream of new opens could keep it waiting forever.
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        using var earlierEntered = new ManualResetEventSlim();
        using var earlierProceed = new ManualResetEventSlim();
        using var laterEntered = new ManualResetEventSlim();
        using var laterProceed = new ManualResetEventSlim();
        library.DeviceFactory = index =>
        {
            if (index == 0)
            {
                earlierEntered.Set();
                earlierProceed.Wait(FakeRtlSdrDevice.WaitLimit);
            }
            else
            {
                // Longer than the test waits for closing, so a closing that waited for this
                // open could not finish before the test gives up on it.
                laterEntered.Set();
                laterProceed.Wait(TimeSpan.FromSeconds(30));
            }

            return new FakeRtlSdrDevice();
        };

        try
        {
            Task earlier = Task.Run(() => manager.OpenManagedDevice(0, "earlier"));
            Assert.True(earlierEntered.Wait(FakeRtlSdrDevice.WaitLimit));

            // On a thread of its own, so the test can see when it is waiting for the earlier
            // open: nothing else holds the manager's lock, so a waiting state means it has
            // taken its list of opens in progress and is waiting for them.
            var closing = new Thread(manager.CloseAllManagedDevice) { IsBackground = true };
            closing.Start();
            TestDevices.WaitUntil(() => closing.ThreadState.HasFlag(ThreadState.WaitSleepJoin),
                "closing to wait for the earlier open");

            // The later open is under way, its name reserved, before the earlier one finishes.
            Task later = Task.Run(() => manager.OpenManagedDevice(1, "later"));
            Assert.True(laterEntered.Wait(FakeRtlSdrDevice.WaitLimit));
            earlierProceed.Set();

            // Closing finishes although the later open is still in progress.
            Assert.True(closing.Join(FakeRtlSdrDevice.WaitLimit));
            await earlier.WaitAsync(FakeRtlSdrDevice.WaitLimit);
            Assert.False(later.IsCompleted);

            laterProceed.Set();
            await later.WaitAsync(FakeRtlSdrDevice.WaitLimit);
            // It was not part of that close, so it ends up open and listed.
            Assert.Equal(1, manager.CountManagedDevices);
            Assert.Equal(1u, manager["later"].DeviceInfo.Index);
        }
        finally
        {
            earlierProceed.Set();
            laterProceed.Set();
            await CloseAllWithinTheLimitAsync(manager);
        }
    }

    [Fact]
    public void CloseAllManagedDevice_FromAHandler_ClosesItsOwnDeviceWhenTheReadingEnds()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library, deviceCount: 1);
        manager.OpenManagedDevice(0, "radio");
        RtlSdrManagedDevice device = manager["radio"];
        FakeRtlSdrDevice fake = library.OpenedDevices[0];
        device.StopJoinTimeout = TimeSpan.FromSeconds(30);
        device.SamplesAvailable += (_, _) => manager.CloseAllManagedDevice();
        device.StartReadSamplesAsync();

        // Returns within its own limit only if the handler did not wait for its own reading.
        fake.Deliver(new byte[4]);

        fake.WaitForReadingToEnd();
        TestDevices.WaitUntil(() => fake.CountOf("Dispose") == 1, "the device to be closed");
        Assert.Equal(0, manager.CountManagedDevices);
    }

    [Fact]
    public async Task CloseAllManagedDevice_FromAHandler_DoesNotWaitForAnOpenInProgress()
    {
        // Waiting there would stall the handler's device for as long as the open takes.
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        using var entered = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        FakeRtlSdrDevice? first = null;
        library.DeviceFactory = index =>
        {
            if (index == 1)
            {
                entered.Set();
                proceed.Wait(TimeSpan.FromSeconds(30));
                return new FakeRtlSdrDevice();
            }

            return first = new FakeRtlSdrDevice();
        };
        manager.OpenManagedDevice(0, "radio");
        RtlSdrManagedDevice device = manager["radio"];
        device.StopJoinTimeout = TimeSpan.FromSeconds(30);
        device.SamplesAvailable += (_, _) => manager.CloseAllManagedDevice();
        device.StartReadSamplesAsync();

        try
        {
            Task opening = Task.Run(() => manager.OpenManagedDevice(1, "second"));
            Assert.True(entered.Wait(FakeRtlSdrDevice.WaitLimit));

            // Within Deliver's own limit only if closing did not wait for the open.
            first!.Deliver(new byte[4]);
            TestDevices.WaitUntil(() => first.CountOf("Dispose") == 1, "the handler's device to be closed");

            // The device still being opened then stays open, as documented.
            proceed.Set();
            await opening.WaitAsync(FakeRtlSdrDevice.WaitLimit);
            Assert.Equal(1u, manager["second"].DeviceInfo.Index);
        }
        finally
        {
            proceed.Set();
            await CloseAllWithinTheLimitAsync(manager);
        }
    }

    [Fact]
    public void OpenManagedDeviceBySerial_OpensTheDeviceWithThatSerial()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);

        manager.OpenManagedDeviceBySerial("00000002", "radio");

        Assert.Equal([1u], library.OpenedIndices);
        Assert.Equal("00000002", manager["radio"].DeviceInfo.Serial);

        manager.CloseAllManagedDevice();
    }

    #endregion

    #region Lookup, enumeration and closing

    [Fact]
    public void Indexer_UnknownName_Throws()
    {
        RtlSdrDeviceManager manager = CreateManager(out _);

        var exception = Assert.Throws<ArgumentException>(() => manager["missing"]);

        Assert.Equal("friendlyName", exception.ParamName);
        TestDevices.AssertMessageContains(exception, "No managed device with the friendly name 'missing'");
    }

    [Fact]
    public void Indexer_NullOrEmptyName_Throws()
    {
        RtlSdrDeviceManager manager = CreateManager(out _);

        Assert.Throws<ArgumentNullException>(() => manager[null!]);
        Assert.Throws<ArgumentException>(() => manager[" "]);
    }

    [Fact]
    public void Enumerator_YieldsTheOpenedDevices()
    {
        RtlSdrDeviceManager manager = CreateManager(out _);
        manager.OpenManagedDevice(0, "first");
        manager.OpenManagedDevice(1, "second");

        Assert.Equal([0u, 1u], manager.Select(device => device.DeviceInfo.Index).Order());

        manager.CloseAllManagedDevice();
    }

    [Fact]
    public void CloseManagedDevice_ClosesTheDevice_AndForgetsTheName()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        manager.OpenManagedDevice(0, "radio");

        manager.CloseManagedDevice("radio");

        Assert.Equal(1, library.OpenedDevices[0].CloseCount);
        Assert.Equal(0, manager.CountManagedDevices);
        Assert.Throws<ArgumentException>(() => manager["radio"]);
    }

    [Fact]
    public void CloseManagedDevice_InvalidOrUnknownName_Throws()
    {
        RtlSdrDeviceManager manager = CreateManager(out _);

        Assert.Throws<ArgumentNullException>(() => manager.CloseManagedDevice(null!));
        Assert.Throws<ArgumentException>(() => manager.CloseManagedDevice(""));
        Assert.Throws<ArgumentException>(() => manager.CloseManagedDevice("missing"));
    }

    [Fact]
    public async Task CloseManagedDevice_ForADeviceStillBeingOpened_SaysSo_AndLeavesTheOpenAlone()
    {
        // Not open yet, so not closed and not waited for, but "does not exist" would be
        // confusing about a device another thread is opening at this very moment.
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        using var entered = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        library.DeviceFactory = _ =>
        {
            entered.Set();
            proceed.Wait(FakeRtlSdrDevice.WaitLimit);
            return new FakeRtlSdrDevice();
        };

        try
        {
            Task opening = Task.Run(() => manager.OpenManagedDevice(0, "radio"));
            Assert.True(entered.Wait(FakeRtlSdrDevice.WaitLimit));

            var exception = Assert.Throws<ArgumentException>(() => manager.CloseManagedDevice("radio"));
            TestDevices.AssertMessageContains(exception, "'radio' is still being opened by another thread",
                "once OpenManagedDevice has returned");

            proceed.Set();
            await opening.WaitAsync(FakeRtlSdrDevice.WaitLimit);
            manager.CloseManagedDevice("radio");
            Assert.Equal(1, library.OpenedDevices[0].CountOf("Dispose"));
        }
        finally
        {
            proceed.Set();
            await CloseAllWithinTheLimitAsync(manager);
        }
    }

    [Fact]
    public void CloseManagedDevice_ForAnOpenThatFailed_SaysItDoesNotExist()
    {
        // A failed open must not leave its name looking as if it were still being opened.
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        library.DeviceFactory = _ => throw new InvalidOperationException("open failed");
        Assert.ThrowsAny<Exception>(() => manager.OpenManagedDevice(0, "radio"));

        var exception = Assert.Throws<ArgumentException>(() => manager.CloseManagedDevice("radio"));

        TestDevices.AssertMessageContains(exception, "No managed device with the friendly name 'radio' exists.");
    }

    [Fact]
    public void CloseAllManagedDevice_ClosesEveryDevice()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        manager.OpenManagedDevice(0, "first");
        manager.OpenManagedDevice(1, "second");

        manager.CloseAllManagedDevice();

        Assert.Equal(0, manager.CountManagedDevices);
        Assert.All(library.OpenedDevices, device => Assert.Equal(1, device.CloseCount));
    }

    [Fact]
    public void DisposingADeviceDirectly_RemovesIt_AndFreesItsName()
    {
        // The disposed device used to stay listed, with its name taken by a device that could
        // no longer be used.
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        manager.OpenManagedDevice(0, "radio");
        RtlSdrManagedDevice device = manager["radio"];

        device.Dispose();

        Assert.Equal(0, manager.CountManagedDevices);
        Assert.Empty(manager);
        Assert.Throws<ArgumentException>(() => manager["radio"]);
        Assert.Equal(1, library.OpenedDevices[0].CloseCount);

        manager.OpenManagedDevice(0, "radio");
        Assert.NotSame(device, manager["radio"]);

        manager.CloseAllManagedDevice();
    }

    [Fact]
    public void DisposingEachDevice_WhileEnumerating_Works()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        manager.OpenManagedDevice(0, "first");
        manager.OpenManagedDevice(1, "second");

        foreach (RtlSdrManagedDevice device in manager)
        {
            device.Dispose();
        }

        Assert.Equal(0, manager.CountManagedDevices);
        Assert.All(library.OpenedDevices, fake => Assert.Equal(1, fake.CloseCount));
    }

    [Fact]
    public void CloseManagedDevice_AfterTheDeviceWasDisposed_Throws()
    {
        // Disposing freed the name, so closing it is closing a name that is not in use.
        RtlSdrDeviceManager manager = CreateManager(out _);
        manager.OpenManagedDevice(0, "radio");
        manager["radio"].Dispose();

        var exception = Assert.Throws<ArgumentException>(() => manager.CloseManagedDevice("radio"));

        TestDevices.AssertMessageContains(exception, "No managed device with the friendly name 'radio'");
    }

    [Fact]
    public void ALateRemoval_DoesNotRemoveANewDeviceOpenedUnderTheSameName()
    {
        // The race this guards against: one thread disposes a device and is about to remove
        // it, while another closes that name and opens a new device under it. Replayed here
        // without timing, by running the old device's removal after the name was reused.
        RtlSdrDeviceManager manager = CreateManager(out _);
        manager.OpenManagedDevice(0, "radio");
        Action lateRemoval = manager["radio"].OnDisposed!;
        manager.CloseManagedDevice("radio");
        manager.OpenManagedDevice(0, "radio");
        RtlSdrManagedDevice current = manager["radio"];

        lateRemoval();

        Assert.Same(current, manager["radio"]);

        manager.CloseAllManagedDevice();
    }

    [Fact]
    public void CloseAllManagedDevice_SkipsDevicesAlreadyDisposed()
    {
        RtlSdrDeviceManager manager = CreateManager(out FakeRtlSdrLibrary library);
        manager.OpenManagedDevice(0, "first");
        manager.OpenManagedDevice(1, "second");
        manager["first"].Dispose();

        manager.CloseAllManagedDevice();

        // Counted from the calls: the fake's close count ignores a second close.
        Assert.Equal(0, manager.CountManagedDevices);
        Assert.All(library.OpenedDevices, fake => Assert.Equal(1, fake.CountOf("Dispose")));
    }

    #endregion
}
