# Multi-Device Management

## Objective

Demonstrate how to enumerate, identify, and manage multiple RTL-SDR devices simultaneously.

## Scenario

A system has multiple RTL-SDR devices connected and needs to identify, configure, and use them for different purposes (e.g., one for ADS-B reception and another for FM radio).

## Prerequisites

- Multiple RTL-SDR devices connected
- Each device potentially having different characteristics

## Implementation

### Device Enumeration

```csharp
using RtlSdrManager;
using RtlSdrManager.Modes;

var manager = RtlSdrDeviceManager.Instance;

// Get total number of connected devices
var deviceCount = manager.CountDevices;
Console.WriteLine($"Found {deviceCount} RTL-SDR device(s)");

if (deviceCount == 0)
{
    Console.WriteLine("No devices found. Please connect an RTL-SDR device.");
    return;
}

// Enumerate all devices and show their information.
// Devices is a Dictionary<uint, DeviceInfo> keyed by device index.
foreach (var (index, deviceInfo) in manager.Devices)
{
    Console.WriteLine($"\nDevice {index}:");
    Console.WriteLine($"  Manufacturer: {deviceInfo.Manufacturer}");
    Console.WriteLine($"  Product: {deviceInfo.ProductType}");
    Console.WriteLine($"  Serial: {deviceInfo.Serial}");
}
```

### Opening Multiple Devices

```csharp
// Open multiple devices with descriptive names
if (deviceCount >= 2)
{
    manager.OpenManagedDevice(0, "adsb-receiver");
    manager.OpenManagedDevice(1, "fm-radio");

    Console.WriteLine("Opened 2 devices with friendly names");
}

// The manager is enumerable over its managed (open) devices.
Console.WriteLine($"\nOpen devices: {manager.CountManagedDevices}");
foreach (var device in manager)
{
    Console.WriteLine($"  - {device.DeviceInfo.Name} (serial {device.DeviceInfo.Serial})");
}
```

### Device-Specific Configuration

```csharp
// Configure first device for ADS-B reception
var adsbDevice = manager["adsb-receiver"];
adsbDevice.CenterFrequency = Frequency.FromMHz(1090);
adsbDevice.SampleRate = Frequency.FromMHz(2);
adsbDevice.TunerGainMode = TunerGainModes.AGC;
adsbDevice.AGCMode = AGCModes.Enabled;

// Configure second device for FM radio
var fmDevice = manager["fm-radio"];
fmDevice.CenterFrequency = Frequency.FromMHz(100);
fmDevice.SampleRate = Frequency.FromMHz(1.2);
fmDevice.TunerGainMode = TunerGainModes.Manual;
var fmGains = fmDevice.SupportedTunerGains;
fmDevice.TunerGain = fmGains[fmGains.Count / 2]; // dB, chosen from the supported list

Console.WriteLine("Both devices configured for different applications");
```

### Checking Device Capabilities

```csharp
void DisplayDeviceCapabilities(RtlSdrManagedDevice device)
{
    // Fixed properties of the hardware, readable as soon as the device is open.
    // SupportedTunerGains is already expressed in dB.
    Console.WriteLine($"\n{device.DeviceInfo.Name} Capabilities:");
    Console.WriteLine($"  Tuner Type: {device.TunerType}");
    Console.WriteLine($"  Available Gains: {string.Join(", ", device.SupportedTunerGains.Select(g => $"{g:F1} dB"))}");
    Console.WriteLine($"  Frequency Ranges: {string.Join(" and ", device.SupportedFrequencyRanges)}");
}

void DisplayCurrentSettings(RtlSdrManagedDevice device)
{
    // These report what the device was told, so they are only readable once it has been
    // configured. Reading either on a freshly opened device throws InvalidOperationException.
    Console.WriteLine($"  Current Frequency: {device.CenterFrequency}");
    Console.WriteLine($"  Current Sample Rate: {device.SampleRate}");
}

foreach (var device in manager)
{
    DisplayDeviceCapabilities(device);
}
```

### Closing Devices

```csharp
// Close a specific device
manager.CloseManagedDevice("adsb-receiver");
Console.WriteLine("Closed adsb-receiver device");

// Close all devices
manager.CloseAllManagedDevice();
Console.WriteLine("All devices closed");
```

Disposing a device directly closes it too, and since 0.9.0 it also removes it from the
manager, so its friendly name can be used again. Close a device one way or the other, not
both: once it has been disposed its name is no longer in use, and `CloseManagedDevice` throws
for it as for any unknown name.

```csharp
RtlSdrManagedDevice device = manager["adsb-receiver"];
device.Dispose();                                   // closed and no longer listed
manager.OpenManagedDevice(0, "adsb-receiver");      // the name is free again
```

### Device Identification by Serial Number

Device indices are positional: they change when devices are plugged in or removed, so an
index that identified a device yesterday can identify a different one today. A serial number
stays with the device, which makes it the right handle whenever the same physical device has
to be reached across restarts or replugs.

```csharp
// Open a specific physical device, whatever index it currently has
manager.OpenManagedDeviceBySerial("19862104", "target-device");
```

The serial is matched exactly and case-sensitively against the device list from startup or
the last `RefreshDevices()` call. Refresh first if devices may have been plugged in or
removed since:

```csharp
manager.RefreshDevices();
manager.OpenManagedDeviceBySerial("19862104", "target-device");
```

Two failures are worth handling separately, because the remedies differ:

```csharp
try
{
    manager.OpenManagedDeviceBySerial(targetSerial, "target-device");
}
catch (RtlSdrDeviceException ex)
{
    // No device carries that serial, or more than one does. The message lists the
    // serials that were found.
    Console.WriteLine(ex.Message);
}
```

**Serial numbers are not guaranteed to be unique.** Many devices ship with the same factory
value, commonly `00000001`, until it is changed. If more than one attached device carries the
requested serial, `OpenManagedDeviceBySerial` throws instead of picking one, since either
choice would be arbitrary. To use serial-based identification in a multi-device setup, give
the devices distinct serials first with the `rtl_eeprom` utility that ships with the native
driver:

```bash
rtl_eeprom -d 0 -s 19862103
rtl_eeprom -d 1 -s 19862104
```

Replug the devices afterwards for the new serial to be reported.

To inspect what is attached without opening anything, read the enumerated list directly:

```csharp
foreach (var (index, info) in manager.Devices)
{
    Console.WriteLine($"[{index}] {info.Manufacturer} {info.ProductType} serial={info.Serial}");
}
```

## Expected Results

- All connected devices are discovered.
- Device information is accurately retrieved.
- Multiple devices can be operated simultaneously with independent configurations.
- Devices can be identified by serial number for persistent identification across reconnects.

## Notes

- Device indices are 0-based, and positional: prefer `OpenManagedDeviceBySerial` when the same physical device must be reached again later.
- Friendly names make device management more intuitive than using numeric indices.
- `DeviceInfo` provides the device index, name, manufacturer, product type, and serial number.
- Each device operates independently with its own buffer.
- The manager can be used from several threads: devices can be opened, looked up, enumerated, closed and disposed concurrently. `CloseAllManagedDevice` also waits for and closes a device another thread is still opening when it is called, except when called from a `SamplesAvailable` handler, which must not wait. Stopping or disposing any device from a handler returns at once, and the device is closed once its reading has ended. A single device is not safe to use from several threads at once.
- Closing devices properly releases hardware resources.

## See Also

- [Basic Setup](BASIC_SETUP.md) — Device initialization and first sample acquisition
- [Manual Gain Control](MANUAL_GAIN_CONTROL.md) — Configuring tuner gain settings
- [Main README](../README.md) — Library overview and features
