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
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using RtlSdrManager.Exceptions;
using RtlSdrManager.Interop;

namespace RtlSdrManager;

/// <summary>
/// Class for managing RTL-SDR devices.
/// </summary>
/// <remarks>
/// Enumerates the RTL-SDR devices attached to the system and opens them as managed devices.
/// A supported native driver must be installed on the system; see the project README for
/// the per-platform installation instructions.
/// <para>
/// A managed device stays listed until it is closed through <see cref="CloseManagedDevice"/>
/// or <see cref="CloseAllManagedDevice"/>, or disposed directly. Disposing it, from any
/// thread, removes it from the manager and frees its friendly name for reuse.
/// </para>
/// <para>
/// The manager can be used from several threads: devices can be opened, looked up,
/// enumerated, closed and disposed concurrently. A single managed device is not safe to use
/// from several threads at once; see <see cref="RtlSdrManagedDevice"/>.
/// </para>
/// </remarks>
/// <inheritdoc />
public class RtlSdrDeviceManager : IEnumerable<RtlSdrManagedDevice>
{
    #region Fields

    /// <summary>
    /// The singleton, created on first use. A failed creation is not remembered, so a later
    /// access can succeed once its cause is gone.
    /// </summary>
    private static readonly RetryingLazy<RtlSdrDeviceManager> Singleton = new(() => new RtlSdrDeviceManager());

    /// <summary>
    /// Dictionary for the managed (opened) RTL-SDR devices.
    /// </summary>
    private readonly Dictionary<string, RtlSdrManagedDevice> _managedDevices;

    /// <summary>
    /// Guards <see cref="_managedDevices"/>. A device removes itself when it is disposed, and
    /// that can happen on any thread, so the dictionary must not be touched without it.
    /// Never hold it while disposing a device: stopping a reading waits for the callback
    /// thread, whose handlers may call back into the manager.
    /// <para>
    /// A plain object rather than a <see cref="Lock"/>, because
    /// <see cref="CloseAllManagedDevice"/> waits on it for opens in progress, and
    /// <see cref="Monitor.Wait(object)"/> needs a monitor.
    /// </para>
    /// </summary>
    private readonly object _managedDevicesLock = new();

    /// <summary>
    /// Devices being opened right now, by friendly name, each with a token of its own, guarded
    /// by <see cref="_managedDevicesLock"/>.
    /// </summary>
    /// <remarks>
    /// Opening a device takes long enough to matter, so it happens outside the lock with the
    /// name reserved here. Holding the lock throughout would block anything else that touches
    /// the manager meanwhile, including a <see cref="RtlSdrManagedDevice.SamplesAvailable"/>
    /// handler on another device, which runs on that device's transfer thread and would
    /// stall it.
    /// <para>
    /// The token identifies one open, so <see cref="CloseAllManagedDevice"/> can wait for the
    /// opens that were in progress when it was called without being confused by a name that
    /// finishes opening and is immediately opened again.
    /// </para>
    /// </remarks>
    private readonly Dictionary<string, object> _opensInProgress = [];

    /// <summary>
    /// The native library that devices are enumerated and opened through.
    /// </summary>
    /// <remarks>
    /// Always <see cref="NativeRtlSdrLibrary"/> outside the unit tests, which substitute a fake.
    /// </remarks>
    private readonly IRtlSdrLibrary _library;

    #endregion

    #region Constructor and Indexer

    /// <summary>
    /// Create a new RtlSdrDeviceManager instance for RTL-SDR devices.
    /// </summary>
    private RtlSdrDeviceManager() : this(NativeRtlSdrLibrary.Instance)
    {
    }

    /// <summary>
    /// Create a manager working through the given native library.
    /// </summary>
    /// <param name="library">The native library to enumerate and open devices through.</param>
    /// <remarks>
    /// Exists for the unit tests, which pass a fake. Everything else uses <see cref="Instance"/>.
    /// </remarks>
    internal RtlSdrDeviceManager(IRtlSdrLibrary library)
    {
        _library = library;

        // Initialize the dictionary for the managed devices.
        _managedDevices = new Dictionary<string, RtlSdrManagedDevice>();

        // Enumerate the RTL-SDR devices on the system.
        Devices = GetAllDeviceInfo();
    }

    /// <summary>
    /// Indexer to return the managed (opened) RTL-SDR device which has the given friendly name.
    /// </summary>
    /// <param name="friendlyName">Friendly name of the RTL-SDR device.</param>
    /// <exception cref="ArgumentNullException">Thrown when friendlyName is null.</exception>
    /// <exception cref="ArgumentException">Thrown when friendlyName is empty or whitespace, or when no device with the given friendly name exists.</exception>
    public RtlSdrManagedDevice this[string friendlyName]
    {
        get
        {
            // Validate friendlyName parameter
            if (friendlyName == null)
            {
                throw new ArgumentNullException(nameof(friendlyName), "Friendly name cannot be null.");
            }

            if (string.IsNullOrWhiteSpace(friendlyName))
            {
                throw new ArgumentException("Friendly name cannot be empty or whitespace.", nameof(friendlyName));
            }

            // Check the dictionary because of the key.
            RtlSdrManagedDevice? device;
            lock (_managedDevicesLock)
            {
                _managedDevices.TryGetValue(friendlyName, out device);
            }

            if (device == null)
            {
                throw new ArgumentException(
                    $"No managed device with the friendly name '{friendlyName}' exists.",
                    nameof(friendlyName));
            }

            // Return the selected device.
            return device;
        }
    }

    #endregion

    #region Properties

    /// <summary>
    /// The device manager, created on first access, when it enumerates the attached devices.
    /// </summary>
    /// <remarks>
    /// If creating it fails, for example because the native driver is not installed, the
    /// exception is thrown from this access and the next access tries again. The failure is
    /// not remembered for the rest of the process.
    /// </remarks>
    /// <exception cref="RtlSdrLibraryExecutionException">Thrown when a device's description cannot be read.</exception>
    /// <exception cref="DllNotFoundException">Thrown when the native driver cannot be found.</exception>
    public static RtlSdrDeviceManager Instance => Singleton.Value;

    /// <summary>
    /// Return the amount of the managed devices.
    /// </summary>
    public int CountManagedDevices
    {
        get
        {
            lock (_managedDevicesLock)
            {
                return _managedDevices.Count;
            }
        }
    }

    /// <summary>
    /// Return the amount of the supported RTL-SDR devices on the system.
    /// </summary>
    public int CountDevices => Devices.Count;

    /// <summary>
    /// Return the basic data of the supported RTL-SDR devices on the system.
    /// The list is a snapshot from initialization or from the last <see cref="RefreshDevices"/>
    /// call; a refresh replaces the dictionary instance, so re-read this property instead of
    /// holding on to a previously returned dictionary.
    /// </summary>
    public IReadOnlyDictionary<uint, DeviceInfo> Devices { get; private set; }

    // Console output suppression configuration and implementation
    // CRITICAL: Uses a global singleton suppressor with reference counting to avoid file descriptor
    // corruption when multiple devices are open. Suppression is scoped to operations only.
    private static bool _shouldSuppressConsoleOutput;  // Default: show messages (false)
    private static ConsoleOutputSuppressor? _globalSuppressor;
    private static int _suppressionScopeCount;
    private static readonly Lock SuppressorLock = new();

    /// <summary>
    /// Gets or sets whether diagnostic console output produced by the native driver should be
    /// suppressed during device operations. Default is false (messages are shown).
    /// </summary>
    /// <remarks>
    /// This affects messages like "Found Rafael Micro R820T tuner" and "[R82XX] PLL not locked!",
    /// which the driver writes directly to stdout and stderr.
    /// <para>
    /// Suppression is scoped to individual device operations rather than applied globally, so a
    /// console application can still initialize and write its own output normally.
    /// </para>
    /// </remarks>
    public static bool SuppressLibraryConsoleOutput
    {
        get => _shouldSuppressConsoleOutput;
        set => _shouldSuppressConsoleOutput = value;
    }

    /// <summary>
    /// Current suppression scope count. Internal accessor for unit tests.
    /// An aligned int read is atomic, so no lock is needed.
    /// </summary>
    internal static int ActiveSuppressionScopeCount => Volatile.Read(ref _suppressionScopeCount);

    /// <summary>
    /// Tries to enter a suppression scope. If configured, creates or reuses the global suppressor.
    /// Uses reference counting to handle nested/parallel scopes safely.
    /// The configuration flag is read inside the lock and the decision is returned to the
    /// caller, so a scope which entered always exits exactly once, even if the flag is
    /// toggled while the scope is active.
    /// </summary>
    /// <returns>True if the scope was entered (and must be exited); otherwise false.</returns>
    private static bool TryEnterSuppressionScope()
    {
        // Fast path: with suppression disabled (the default), do not touch the global lock.
        // Every device property setter enters a scope, so locking here would serialize
        // configuration across devices/threads for no reason.
        if (!Volatile.Read(ref _shouldSuppressConsoleOutput))
        {
            return false;
        }

        lock (SuppressorLock)
        {
            if (!_shouldSuppressConsoleOutput)
            {
                return false;  // Re-check under the lock: the flag may have changed
            }

            _suppressionScopeCount++;
            if (_suppressionScopeCount == 1)
            {
                // First scope: create the global suppressor singleton
                _globalSuppressor = new ConsoleOutputSuppressor();
            }

            return true;
        }
    }

    /// <summary>
    /// Exits a suppression scope. When the last scope exits, disposes the global suppressor.
    /// Must be called only when the matching TryEnterSuppressionScope returned true;
    /// it intentionally does not consult the configuration flag, so the reference count
    /// stays balanced even if the flag is toggled while a scope is active.
    /// </summary>
    private static void ExitSuppressionScope()
    {
        lock (SuppressorLock)
        {
            _suppressionScopeCount--;
            if (_suppressionScopeCount == 0)
            {
                // Last scope exited: dispose suppressor, restore stdout/stderr
                _globalSuppressor?.Dispose();
                _globalSuppressor = null;
            }
        }
    }

    /// <summary>
    /// Helper class for scoped console output suppression using RAII pattern.
    /// Automatically enters suppression scope on creation and exits on disposal.
    /// The enter decision is captured at creation, so enter and exit stay paired
    /// even if SuppressLibraryConsoleOutput is toggled while the scope is active.
    /// Internal visibility allows RtlSdrManagedDevice to use it for property setters.
    /// </summary>
    internal sealed class SuppressionScope : IDisposable
    {
        private readonly bool _entered;

        public SuppressionScope()
        {
            _entered = TryEnterSuppressionScope();
        }

        public void Dispose()
        {
            if (_entered)
            {
                ExitSuppressionScope();
            }
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get fundamental information about the device.
    /// </summary>
    /// <exception cref="RtlSdrLibraryExecutionException"></exception>
    private DeviceInfo GetDeviceInfo(uint deviceIndex)
    {
        // Create buffers, where the results will be stored.
        byte[] serialBuffer = new byte[256];
        byte[] manufacturerBuffer = new byte[256];
        byte[] productBuffer = new byte[256];

        // Get the device name.
        IntPtr nameBufferPtr = _library.GetDeviceName(deviceIndex);
        string? nameBuffer = Marshal.PtrToStringUTF8(nameBufferPtr);

        // Get the other data of the device.
        int returnCode = _library.GetDeviceUsbStrings(deviceIndex,
            manufacturerBuffer, productBuffer, serialBuffer);
        if (returnCode != 0)
        {
            throw new RtlSdrLibraryExecutionException(
                "Problem happened during reading USB strings of the device. " +
                $"Error code: {returnCode}, device index: {deviceIndex}.");
        }

        // Convert byte arrays to strings
        string serial = Encoding.UTF8.GetString(serialBuffer).TrimEnd('\0');
        string manufacturer = Encoding.UTF8.GetString(manufacturerBuffer).TrimEnd('\0');
        string product = Encoding.UTF8.GetString(productBuffer).TrimEnd('\0');

        // If everything is good, fill the device info.
        return new DeviceInfo(deviceIndex, serial, manufacturer, product, nameBuffer ?? string.Empty);
    }

    /// <summary>
    /// Get fundamental information about all the devices on the system.
    /// An empty dictionary is returned when there is no device on the system.
    /// </summary>
    /// <returns>Fundamental information of the devices, keyed by device index.</returns>
    private Dictionary<uint, DeviceInfo> GetAllDeviceInfo()
    {
        // Check the number of the devices on the system.
        uint deviceCount = _library.GetDeviceCount();

        // Create the list, which will contain the devices.
        var devices = new Dictionary<uint, DeviceInfo>();

        // Iterate the devices.
        for (uint i = 0; i < deviceCount; i++)
        {
            // If everything is good, add the device to the list.
            devices.Add(i, GetDeviceInfo(i));
        }

        // Return the list.
        return devices;
    }

    /// <summary>
    /// Re-enumerate the RTL-SDR devices on the system and refresh <see cref="Devices"/>.
    /// Useful when devices are plugged in or removed at runtime.
    /// The refresh does not affect already opened (managed) devices. Note that device
    /// indices are positional: they can change after plugging or unplugging devices.
    /// </summary>
    public void RefreshDevices() => Devices = GetAllDeviceInfo();

    /// <summary>
    /// Open an RTL-SDR device identified by its serial number.
    /// </summary>
    /// <param name="serial">Serial number of the device, matched exactly.</param>
    /// <param name="friendlyName">Friendly name of the device, later this can be used as a reference.</param>
    /// <remarks>
    /// Prefer this over <see cref="OpenManagedDevice"/> whenever the same physical device has
    /// to be reached across restarts or replugs. Device indices are positional and change when
    /// devices are plugged in or removed, so an index that identified a device yesterday can
    /// identify a different one today; a serial number stays with the device.
    /// <para>
    /// The serial is matched against the device list from initialization or the last
    /// <see cref="RefreshDevices"/>. Call <see cref="RefreshDevices"/> first if devices may
    /// have been plugged in or removed since then.
    /// </para>
    /// <para>
    /// Serial numbers are not guaranteed to be unique: many devices ship with the same factory
    /// value until it is changed. If more than one device carries the requested serial, this
    /// throws rather than picking one, since either choice would be arbitrary.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when serial or friendlyName is null.</exception>
    /// <exception cref="ArgumentException">Thrown when serial is empty or whitespace, when friendlyName is empty or whitespace, or when a device with the given friendly name already exists.</exception>
    /// <exception cref="RtlSdrDeviceException">Thrown when no device has the given serial, or when more than one does.</exception>
    /// <exception cref="RtlSdrLibraryExecutionException">Thrown when the device cannot be opened, for example when it is already open or the process lacks permission to access it.</exception>
    public void OpenManagedDeviceBySerial(string serial, string friendlyName)
    {
        // Resolve first, then hand over to the index-based open, which owns friendly name
        // validation, the duplicate name check, console suppression and construction.
        uint index = ResolveSerialToIndex(Devices, serial);

        OpenManagedDevice(index, friendlyName);
    }

    /// <summary>
    /// Find the index of the device carrying the given serial number.
    /// </summary>
    /// <param name="devices">Device list to search.</param>
    /// <param name="serial">Serial number to look for, matched exactly.</param>
    /// <returns>Index of the matching device.</returns>
    /// <remarks>
    /// Static and taking the device list as an argument so it can be exercised without a
    /// device attached, in the same way as the tuner gain and GPIO validation.
    /// <para>
    /// The search deliberately runs over the manager's own device list rather than asking the
    /// device layer to resolve the serial. <see cref="OpenManagedDevice"/> looks its index up
    /// in that same list, so resolving anywhere else could return an index that means one
    /// device to the resolver and another to the open; after a device is unplugged, that would
    /// silently open the wrong one under the requested name.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when serial is null.</exception>
    /// <exception cref="ArgumentException">Thrown when serial is empty or whitespace.</exception>
    /// <exception cref="RtlSdrDeviceException">Thrown when no device has the given serial, or when more than one does.</exception>
    internal static uint ResolveSerialToIndex(IReadOnlyDictionary<uint, DeviceInfo> devices,
        string serial)
    {
        if (serial == null)
        {
            throw new ArgumentNullException(nameof(serial), "Serial number cannot be null.");
        }

        if (string.IsNullOrWhiteSpace(serial))
        {
            throw new ArgumentException("Serial number cannot be empty or whitespace.",
                nameof(serial));
        }

        // Ordinal, because a serial number is an opaque identifier read from the device
        // rather than text: nothing about it makes "ABC" and "abc" the same device.
        uint[] matches = devices
            .Where(entry => string.Equals(entry.Value.Serial, serial, StringComparison.Ordinal))
            .Select(entry => entry.Key)
            .ToArray();

        if (matches.Length == 1)
        {
            return matches[0];
        }

        // Naming the known serials matters more than usual here: the likely cause is a device
        // list that predates a plug or unplug, and the remedy is not obvious from the failure.
        if (matches.Length == 0)
        {
            throw new RtlSdrDeviceException(
                $"No RTL-SDR device has the serial number '{serial}'. " +
                "Call RefreshDevices() if devices have been plugged in or removed. " +
                $"Available serial numbers: {DescribeSerials(devices)}.");
        }

        throw new RtlSdrDeviceException(
            $"{matches.Length} RTL-SDR devices share the serial number '{serial}', " +
            $"at indices {string.Join(", ", matches)}, so it does not identify one device. " +
            "Open the device by index, or give the devices distinct serial numbers.");
    }

    /// <summary>
    /// Describe the serial numbers in a device list, for use in an error message.
    /// </summary>
    /// <param name="devices">Device list to describe.</param>
    /// <returns>Comma separated serial numbers, or a note that the list is empty.</returns>
    private static string DescribeSerials(IReadOnlyDictionary<uint, DeviceInfo> devices) =>
        devices.Count == 0
            ? "none, no devices were found on the system"
            : string.Join(", ", devices.Values.Select(device => $"'{device.Serial}'"));

    /// <summary>
    /// Open RTL-SDR device for further usage.
    /// </summary>
    /// <param name="index">Index of the device.</param>
    /// <param name="friendlyName">Friendly name of the device, later this can be used as a reference.</param>
    /// <exception cref="ArgumentNullException">Thrown when friendlyName is null.</exception>
    /// <exception cref="ArgumentException">Thrown when friendlyName is empty or whitespace, or when a device with the given friendly name already exists.</exception>
    /// <exception cref="RtlSdrDeviceException">Thrown when the device index does not exist.</exception>
    /// <exception cref="RtlSdrLibraryExecutionException">Thrown when the device cannot be opened, for example when it is already open or the process lacks permission to access it.</exception>
    /// <remarks>
    /// The device stays listed under <paramref name="friendlyName"/> until it is closed or
    /// disposed; disposing it frees the name.
    /// </remarks>
    public void OpenManagedDevice(uint index, string friendlyName)
    {
        // Validate friendlyName parameter
        if (friendlyName == null)
        {
            throw new ArgumentNullException(nameof(friendlyName), "Friendly name cannot be null.");
        }

        if (string.IsNullOrWhiteSpace(friendlyName))
        {
            throw new ArgumentException("Friendly name cannot be empty or whitespace.", nameof(friendlyName));
        }

        // Reserve the name under the lock, so it cannot be taken by another open in the
        // meantime, then open the device outside it: see _opensInProgress for why.
        DeviceInfo device;
        lock (_managedDevicesLock)
        {
            // Do we have device with this name?
            if (_managedDevices.ContainsKey(friendlyName) || _opensInProgress.ContainsKey(friendlyName))
            {
                throw new ArgumentException(
                    $"A managed device with the friendly name '{friendlyName}' already exists.",
                    nameof(friendlyName));
            }

            // Check if the device index exists
            if (!Devices.TryGetValue(index, out device))
            {
                throw new RtlSdrDeviceException(
                    $"RTL-SDR device with index {index} does not exist. " +
                    $"Available device indices: {string.Join(", ", Devices.Keys)}.");
            }

            _opensInProgress.Add(friendlyName, new object());
        }

        try
        {
            // Suppress console output during device opening if configured
            // Uses reference-counted global suppressor to prevent file descriptor corruption
            using var suppressionScope = new SuppressionScope();

            // Create a new RtlSdrManagedDevice instance.
            var managedDevice = new RtlSdrManagedDevice(device, _library);

            // Disposing the device directly removes it, so its name does not stay taken by a
            // device that can no longer be used.
            managedDevice.OnDisposed = () => Forget(friendlyName, managedDevice);

            // Add the device to the dictionary, turning the reservation into the entry.
            lock (_managedDevicesLock)
            {
                _opensInProgress.Remove(friendlyName);
                _managedDevices.Add(friendlyName, managedDevice);
                Monitor.PulseAll(_managedDevicesLock);
            }
        }
        catch
        {
            // The device could not be opened: release the name.
            lock (_managedDevicesLock)
            {
                _opensInProgress.Remove(friendlyName);
                Monitor.PulseAll(_managedDevicesLock);
            }

            throw;
        }
    }

    /// <summary>
    /// Remove a device that was disposed, if it is still listed under the name.
    /// </summary>
    /// <param name="friendlyName">The name the device was opened under.</param>
    /// <param name="device">The device that was disposed.</param>
    /// <remarks>
    /// Checks that the name still refers to this very device. Closing through the manager
    /// removes the entry before disposing, so by the time this runs the name may already be
    /// free, or even reused by a newly opened device that must not be removed.
    /// </remarks>
    private void Forget(string friendlyName, RtlSdrManagedDevice device)
    {
        lock (_managedDevicesLock)
        {
            if (_managedDevices.TryGetValue(friendlyName, out RtlSdrManagedDevice? listed) &&
                ReferenceEquals(listed, device))
            {
                _managedDevices.Remove(friendlyName);
            }
        }
    }

    /// <summary>
    /// Close the managed device.
    /// </summary>
    /// <param name="friendlyName">Friendly name of the device.</param>
    /// <exception cref="ArgumentNullException">Thrown when friendlyName is null.</exception>
    /// <exception cref="ArgumentException">Thrown when friendlyName is empty or whitespace, or when no device with the given friendly name exists. That includes a device that was already disposed, since disposing it removed it, and one another thread is still opening.</exception>
    /// <remarks>
    /// When it returns the device is closed, even if another thread was disposing it at the
    /// same time, so it can be opened again straight away; see
    /// <see cref="RtlSdrManagedDevice.Dispose()"/> for the two exceptions, a device that cannot
    /// be stopped and a call from a <see cref="RtlSdrManagedDevice.SamplesAvailable"/> handler.
    /// <para>
    /// A device another thread is still opening is not open yet, so it is not waited for: like
    /// the indexer, this does not see it until <see cref="OpenManagedDevice"/> has returned.
    /// <see cref="CloseAllManagedDevice"/> does wait for it.
    /// </para>
    /// </remarks>
    public void CloseManagedDevice(string friendlyName)
    {
        // Validate friendlyName parameter
        if (friendlyName == null)
        {
            throw new ArgumentNullException(nameof(friendlyName), "Friendly name cannot be null.");
        }

        if (string.IsNullOrWhiteSpace(friendlyName))
        {
            throw new ArgumentException("Friendly name cannot be empty or whitespace.", nameof(friendlyName));
        }

        // Take the device out of the list first, under the lock, and dispose it outside: see
        // the lock for why it must not be held while disposing.
        RtlSdrManagedDevice? device;
        bool beingOpened = false;
        lock (_managedDevicesLock)
        {
            if (_managedDevices.Remove(friendlyName, out device))
            {
                device.OnDisposed = null;
            }
            else
            {
                beingOpened = _opensInProgress.ContainsKey(friendlyName);
            }
        }

        // Named separately, since "does not exist" would be confusing about a device that
        // another thread is opening at this very moment.
        if (beingOpened)
        {
            throw new ArgumentException(
                $"The managed device with the friendly name '{friendlyName}' is still being opened " +
                "by another thread. Close it once OpenManagedDevice has returned.",
                nameof(friendlyName));
        }

        if (device == null)
        {
            throw new ArgumentException(
                $"No managed device with the friendly name '{friendlyName}' exists.",
                nameof(friendlyName));
        }

        // Dispose the managed device (which closes it).
        device.Dispose();
    }

    /// <summary>
    /// Close all the managed devices.
    /// Does nothing when there is no managed (opened) device.
    /// </summary>
    /// <remarks>
    /// A device another thread is still opening when this is called is waited for and closed
    /// as well, so every device opened before the call is closed when it returns. One whose
    /// opening starts after the call is not waited for.
    /// <para>
    /// Called from a <see cref="RtlSdrManagedDevice.SamplesAvailable"/> handler it does not wait
    /// for opens in progress, which would stall the samples being delivered: a device still
    /// being opened then stays open. A device that is reading is closed once its reading has
    /// ended, as <see cref="RtlSdrManagedDevice.Dispose()"/> from a handler does.
    /// </para>
    /// </remarks>
    public void CloseAllManagedDevice()
    {
        // Empty the list first and dispose outside the lock, as CloseManagedDevice does. Doing
        // it by name instead could fail on a device that disposed itself in the meantime.
        RtlSdrManagedDevice[] devices;
        lock (_managedDevicesLock)
        {
            // Opens already in progress finish first, so the devices they open are closed too
            // rather than left open after this returns. Only those: an open that starts while
            // this waits is not waited for, so a stream of new opens cannot hold it forever.
            // Monitor.Wait releases the lock, so the opens can finish meanwhile.
            // Not from a SamplesAvailable handler: that thread delivers a device's samples, and
            // waiting there, for as long as an open takes, would stall the transfers.
            HashSet<object> inProgress = RtlSdrManagedDevice.IsOnAnyReadingThread
                ? []
                : [.. _opensInProgress.Values];
            while (_opensInProgress.Values.Any(inProgress.Contains))
            {
                Monitor.Wait(_managedDevicesLock);
            }

            devices = [.. _managedDevices.Values];
            _managedDevices.Clear();
        }

        // Close all the devices.
        foreach (RtlSdrManagedDevice device in devices)
        {
            device.OnDisposed = null;
            device.Dispose();
        }
    }

    #endregion

    #region Implement IEnumerable

    /// <summary>
    /// Implement IEnumerator interface.
    /// </summary>
    /// <returns>List of managed devices.</returns>
    /// <remarks>
    /// Enumerates the devices listed when enumeration starts, so disposing them while
    /// enumerating is safe, including from other threads.
    /// </remarks>
    /// <inheritdoc />
    public IEnumerator<RtlSdrManagedDevice> GetEnumerator()
    {
        // A snapshot, because the enumeration runs outside the lock: walking the dictionary
        // itself while a device disposed on another thread removes its entry would be an
        // unsynchronized read.
        RtlSdrManagedDevice[] devices;
        lock (_managedDevicesLock)
        {
            devices = [.. _managedDevices.Values];
        }

        return ((IEnumerable<RtlSdrManagedDevice>)devices).GetEnumerator();
    }

    /// <summary>
    /// Implement IEnumerator interface.
    /// </summary>
    /// <returns>Enumerator.</returns>
    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() =>
        GetEnumerator();

    #endregion
}
