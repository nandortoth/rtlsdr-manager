# Changelog

All notable changes to this project will be documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.9.1] - 2026-12-13

### Fixed
- The native library is now found on Ubuntu 24.04 and Fedora, which install it as
  `librtlsdr.so.2` and have no `librtlsdr.so.0`. Before, it was found there only with the
  development package installed, or with `RTLSDR_LIBRARY_PATH` set, and applications depending
  on the runtime package alone reported it missing

## [0.9.0] - 2026-12-12

### Changed
- **BREAKING**: disposing a device opened through `RtlSdrDeviceManager` now removes it from
  the manager, and its friendly name can be used again. Before, the disposed device stayed
  listed: it was still counted, returned by the indexer and enumerated, and opening another
  device under its name failed. Two consequences: `CloseManagedDevice` for a device you have
  already disposed now throws `ArgumentException`, as for any name not in use, and a disposed
  device can no longer be looked up by name, so keep your own reference to it if you need its
  `AsyncReadException` afterward. Disposing from another thread is safe for the manager, and
  so is disposing devices while enumerating it. The manager as a whole can now be used from
  several threads: devices can be opened, looked up, enumerated, closed and disposed
  concurrently, and `CloseAllManagedDevice` also waits for and closes a device another thread
  is still opening when it is called, except when called from a `SamplesAvailable` handler.
  `CloseManagedDevice` does not wait for such a device, which is not open yet: it throws
  `ArgumentException` as before, now saying the device is still being opened
- **BREAKING**: mistakes in using the KerberosSDR features are now reported as usage errors
  instead of device failures, since the device is never asked. Disabling `KerberosSDRMode`
  after enabling it, and setting `FrequencyDitheringMode` or calling `SetGPIO` without
  KerberosSDR mode or on a tuner other than the R820T, now throw `InvalidOperationException`
  rather than `RtlSdrLibraryExecutionException`. Setting `FrequencyDitheringMode` to anything
  but `Disabled` or `Enabled` throws `ArgumentOutOfRangeException`, as does `SetGPIO` with a
  pin outside 0 to 7, which is now checked first, the same way `SetBiasTeeGPIO` does
- **BREAKING**: reading `TunerBandwidth` in manual selection mode before a bandwidth has been
  set throws `InvalidOperationException`, like the other properties with nothing set yet. It
  used to report 0 Hz, which was not what the device was using: switching to manual mode does
  not change the device's bandwidth. Selecting manual mode while already in it keeps the
  bandwidth that was set
- **BREAKING**: enabling `OffsetTuningMode` on an R820T or R828D tuner, or changing it while
  direct sampling is active, throws `InvalidOperationException` before the device is asked. The
  device always refuses these, which used to surface as `RtlSdrLibraryExecutionException` with
  a bare error code. Disabling it on those tuners, where it is never on, now does nothing
  instead of throwing, and a value other than `Disabled` or `Enabled` throws
  `ArgumentOutOfRangeException`
- **BREAKING**: when `RTLSDR_LIBRARY_PATH` is set but names a file that does not exist or
  cannot be loaded, the first use of `RtlSdrDeviceManager.Instance` now throws
  `DllNotFoundException` naming the path and the reason. It used to fall back to the installed
  library without a word, so a mistyped path quietly ran a different library than the one
  intended. A relative path is resolved against the current directory, once, so every native
  function uses the same file for the life of the process; a file that loads but is not
  librtlsdr is refused as well. An empty or blank value still counts as unset. The variable is
  now described in the README
- The way the native library is located is now covered by unit tests for every platform, on any
  platform, including the order of the install locations tried on macOS, Linux and Windows.
  Those locations and their order are unchanged
- The README's links to the guides and other repository files are absolute, so they work on
  the NuGet package page, where relative links were broken. The Upgrade Notes gain the missing
  entry for upgrading to 0.8.0 from 0.7.x
- When no device is attached, the hardware scripts say so and ask for one to be plugged in,
  instead of reporting that the device is not delivering. Contributor tooling only
- The release gate checks that nothing outside the native adapters calls the native library,
  and reports line coverage per file after the unit tests, as information rather than a
  threshold. The hardware tools report a native library that cannot be loaded, or a file that
  is not librtlsdr, with exit code 5 rather than dying with the exit code of a native crash,
  which the gate and `HwStress` would read as the native use-after-free; the scripts stop on it
  with advice about the library rather than the dongle. Contributor tooling only; nothing
  changes for consumers
- Every call into the native library now goes through an internal interface, so the unit tests
  can substitute a fake device and cover the device and manager logic without hardware. The
  production implementation forwards each call unchanged, with the same arguments, order and
  return codes. Verified by the unit tests and by the hardware harness, whose 73 check outcomes
  are identical before and after. Nothing changes for consumers
- The unit tests now cover the device and manager logic through that interface: a fake device
  that records every call, injects error codes, and drives asynchronous readings buffer by
  buffer on its own thread, imitating the device's own answers where they matter (a cancel
  that finds no running reading is refused, a rejected tune or gain is forgotten, offset
  tuning is refused on R82xx tuners). They cover every device error path, both reading modes,
  overruns, a stop that times out or arrives before the reading runs, and disposal, and the
  suite grows from 141 to 422 tests; line coverage of the library rises from about 20% to over
  90%. Contributor tooling only; nothing changes for consumers

### Fixed
- Stopping an asynchronous reading immediately after starting it could fail: the device
  ignores a stop until its reading is actually running, so a stop that arrived first was lost.
  `StopReadSamplesAsync` then waited its full timeout and threw, and `Dispose` left the device
  open and streaming. The stop is now repeated until the reading ends
- After the device rejected a write, several properties reported a value it was not using:
  `TunerGain` read 0.0 dB, `SampleRate` the rejected rate, `CenterFrequency` 0 Hz while direct
  sampling was active, and `FrequencyCorrection` the rejected correction. Each now throws
  `InvalidOperationException` until a write succeeds. A failure of any setting that makes the
  device re-apply the center frequency counts as a rejected `CenterFrequency` write:
  `DirectSamplingMode`, `FrequencyCorrection`, `CrystalFrequency`, `OffsetTuningMode` and tuner
  bandwidth changes, and on R820T/R828D tuners a `SampleRate` change after which the device no
  longer holds the frequency, which the device itself does not report
- `TunerGain` kept reporting the last gain set after `TunerGainMode = Manual` was selected
  again, although the R820T and R828D change their gain when manual mode is selected. Selecting
  manual mode now forgets the gain, so reading it throws until one is set
- Setting a `FrequencyCorrection` the device had just rejected reported success without applying
  anything, because the device answers "unchanged" for the value it holds. It now throws,
  explaining to set a different value first
- Disposing the same device from two threads at once, for example directly while
  `CloseManagedDevice` closes it, could record a spurious `AsyncReadException` or throw. Only
  the first disposal now does the work, and the other waits until the device is closed, for at
  most the stop timeout, so a device can be opened again as soon as either returns. A device
  whose reading cannot be stopped is left open, as before
- Stopping or disposing a device from its own `SamplesAvailable` handler blocked the thread
  delivering the samples for the whole stop timeout, five seconds by default, stalling the
  transfers. Stopping then threw, and disposing left the device open for the rest of the
  process. Both now return at once, and the reading thread finishes the stop, or closes the
  device, as soon as the handler returns. The same holds from another device's handler: the
  device is closed, or its reading released, by its own reading thread once its reading has
  ended, so two devices whose handlers stop or dispose each other no longer wait on each other.
  `StartReadSamplesAsync` called from an ordinary thread right after such a stop waits for the
  reading to end instead of failing
- An unexpected exception on the reading thread ended it unhandled, terminating the process. It
  is now recorded and readable through `AsyncReadException`, like any other reading error
- `FrequencyDitheringMode` always read back as `NotSet`: setting it reached the device but the
  value was never stored. It now reads back what was last set successfully
- Opening a device whose initial configuration failed left the device open, because nothing
  else held it, until garbage collection got to it; retrying straight away could find it busy.
  It is now closed before the error is reported. The error also named device index 0 whichever
  device had failed, and now names the right one
- An asynchronous reading reported its buffer full one step early: samples that would have
  filled it exactly to `MaxAsyncBufferSize` were treated as an overrun, so the buffer could
  never hold its stated maximum. Exactly `MaxAsyncBufferSize` samples now fit, and an overrun
  is declared only beyond it
- `RtlSdrDeviceManager.Instance` remembered a failed first access for the rest of the process:
  if the native driver was missing at that moment, every later access rethrew the same error,
  even after it had been installed. A failed creation is no longer remembered, and the next
  access tries again
- Suppressing console output leaked two file descriptors every time it could not open the null
  device, which is most likely when descriptors are running out. And if the console streams
  could not be duplicated, it redirected them anyway with nothing to restore them from, so
  console output stayed hidden for the rest of the process. Suppression is now skipped in both
  cases, with nothing left open and nothing left redirected
- Setting `FrequencyDitheringMode` without KerberosSDR mode on a device whose tuner is not
  recognized reported the unrecognized tuner instead of the missing KerberosSDR mode, because
  composing the message read the tuner type
- The direct sampling guide switched back to the tuner in a way that throws on real hardware:
  turning direct sampling off re-applies the current HF frequency, which the tuner refuses. The
  example now expects that and then sets a frequency the tuner supports. The direct sampling,
  frequency correction, manual gain and KerberosSDR guides also describe the 0.9.0 behavior they
  are affected by

## [0.8.2] - 2026-10-10

### Security
- The source-linking package used while building is updated from 8.0.0 to 10.0.401, past a
  reported vulnerability (CVE-2026-62900) for which no patched 8.x release exists. It runs only
  at build time and is not shipped in the package, so nothing changes for consumers

### Changed
- The README's guidance on unplugging a device mid-reading is corrected, along with the
  package release notes. It promised the underlying error with 2.0.3 or later, but that only
  holds when the platform reports the disconnect as a failure; on macOS it may be reported as a
  canceled transfer, and then the reading simply stops delivering samples with no error. The
  README now says so and suggests watching for samples to stop arriving
- The Known Limitations section no longer suggests Windows is less exposed: the same crash is
  reported from Windows in steve-m/librtlsdr#91. It links the proposed upstream fix,
  steve-m/librtlsdr#93, and notes that a process streaming once is also exposed if the device
  fails mid-reading, since that ends the reading the same way
- The native patch in `patches/` is now steve-m/librtlsdr#93, replacing the fix this project
  submitted upstream as #90. Both stop the use-after-free on macOS; #93 also covers the
  device-lost path and never frees a transfer the USB layer may still complete, so #90 was
  closed in its favor. The release gate's hardware step builds its native library from this
  patch, so it now verifies against #93. Contributor tooling only; nothing in the package
  changes

### Fixed
- `tools/HwStress` counted a cycle as completed even when its reading received no samples, so a
  device that had stopped delivering produced clean runs: 200 such cycles took 21 minutes and
  passed. Every cycle must now receive samples, and three empty cycles in a row end the run as
  starved, reported apart from completed, crashed and stalled runs and exiting 3. Contributor
  tooling only; nothing in the package changes
- `tools/test-compare.sh` read each health check through whichever library happened to be
  selected: the opening check through the installed one and later checks through the build
  just measured. Either can be the defective build, and a probe that died printed a blank line.
  It now requires `--health-library` for every check, refuses a library path that does not
  exist, stops at the first unhealthy check, and reports a starved run as a failure when the
  device was healthy and as inconclusive when it was not. A health probe that dies now says so
  in every script
- `tools/test-degrade.sh` added a whole batch to its cycle count even when the batch ended
  early, overstating how long the device lasted. It now counts the cycles that ran
- `tools/HwVerify`'s check that the `SamplesAvailable` event is raised could fail on a correct
  build. It read the event count once, as soon as samples were in the buffer, but the buffer
  fills before the event is raised, so a read in between saw no event. It now waits for the
  event under the same deadline as the samples. Contributor tooling only
- `tools/test-compare.sh` printed only each build's summary line, so a native crash that left
  no crash report could not be told from any other failed run. It now prints every run's own
  line, with its exit code or the fault a managed exception reported
- The contributor guide recommended the `reopen` pattern for proving the cancel defect fixed.
  Measured, `restart` detects the defect far more readily and barely wears a dongle, while
  `reopen` wears one out within a few hundred cycles; the guide and the pattern descriptions
  now say so. `tools/HwStress` and `tools/test-stress.sh` default to `restart` for the same
  reason: their default of 500 `reopen` cycles could wear a dongle out partway through a run

## [0.8.1] - 2026-09-06

### Changed
- The guidance for asynchronous reading was wrong and has been corrected across the README,
  the package release notes and the XML documentation. It recommended closing and reopening
  the device between readings; that does not avoid the underlying defect, because closing is
  one of the two ways it manifests. Ending a reading is the hazard, so the supported shape is
  one reading per process with `CenterFrequency` retuned while it runs. The defect is in the
  native library and a fix has been submitted upstream
- The asynchronous samples now hand work off the callback thread instead of doing it there.
  `Demo1` and `Demo5` printed to the console inside the `SamplesAvailable` handler, which runs
  on the driver's callback thread where slow work stalls the transfer pipeline; both now queue
  the batch and print from their own loop, and `Demo5` shows pooled buffers being returned by
  whoever dequeues them. The README's event-based snippet is corrected the same way. Measured
  at 2 MSPS neither shape dropped samples, so this is about the example being right rather than
  a fix to observed behavior
- `Demo1` no longer indexes five samples without checking that five arrived, which could throw
  from inside a native callback
- `tools/HwVerify` now exits nonzero when a group of checks could not run, where it previously
  printed a warning and exited zero. A run that verified almost nothing no longer reads as a
  clean one, so a passing release check means what it says. Contributor tooling only; nothing
  in the package changes

### Added
- Trim and Native AOT compatibility. The library can now be used from AOT-published and
  trimmed applications without trim warnings, and trimming consumers get a smaller output.
  Nothing changes for anyone else
- Worked examples for APIs that had none. `Demo4` re-enumerates with `RefreshDevices()`, opens
  every attached device by serial number and reports the index each one resolved to, and lists
  each device's reachable frequency range alongside its other parameters; `Demo2` sets
  `TransferBufferCount` and reports `DroppedSamplesCount` so falling behind is visible; `Demo1`
  reads `AsyncReadException` on the error path. Every public API added in 0.8.0 now appears in
  a sample
- Hardware tooling for device and native-layer work, none of it part of the NuGet package.
  `tools/HwHealth` reports whether a dongle is still sustaining sample delivery, which matters
  because these devices stop streaming after a few hundred read cycles while still opening,
  and that looks exactly like a code regression. `tools/HwStress` cycles a device to provoke
  crashes and stalls that the verification harness performs too few cycles to catch.
  `tools/build-native.sh` builds a patched `librtlsdr` to measure against, and `patches/`
  carries the fix submitted upstream, so the defect can be reproduced and the fix verified
  from a clean checkout. The `tools/test-*.sh` scripts compose these into the procedures
  documented in `CONTRIBUTING.md`

## [0.8.0] - 2026-08-25

### Added
- `SupportedFrequencyRanges` on `RtlSdrManagedDevice`, and the `TunerCapabilities`,
  `DemodulatorCapabilities` and `FrequencyRange` types behind it, describing what the device
  can currently reach. Reports the tuner's ranges normally and the ADC's while direct sampling
  is active, so it always answers what `CenterFrequency` accepts. Symmetric with
  `SupportedTunerGains`, and useful for building a scanner without hardcoding limits
- `OpenManagedDeviceBySerial()` on `RtlSdrDeviceManager`, opening a device by its serial
  number instead of its index. Device indices are positional and change when devices are
  plugged in or removed, so an index is not a stable way to reach the same physical device
  across restarts or replugs. Serials are matched exactly; if more than one attached device
  carries the requested serial, which is common with unmodified factory values, it throws
  rather than picking one arbitrarily
- `TransferBufferCount` on `RtlSdrManagedDevice`, controlling how many buffers the device
  fills in rotation during an asynchronous reading. The main lever for trading tolerance of a
  slow consumer against worst-case latency; previously fixed at 15 and unreachable. Accepts 1
  to 64, defaults to `DefaultTransferBufferCount`, and is captured when the reading starts.
  Distinct from `MaxAsyncBufferSize`, which sizes the queue the caller reads from
- Hardware verification harness (`tools/HwVerify`) covering the device-dependent behavior the
  unit tests cannot reach: gain table, tuning ranges, direct sampling, console suppression,
  synchronous and asynchronous sample reading, and GPIO validation. Not part of the NuGet
  package; see `CONTRIBUTING.md`

### Fixed
- Direct sampling is usable at last. `CenterFrequency` validated against the tuner's range
  even while direct sampling bypassed the tuner, so every HF frequency was rejected: the
  feature was unreachable on the R820T/R828D, and the examples in `docs/DIRECT_SAMPLING.md`
  threw as written. The range is now the ADC's, 0 Hz to half the RTL2832U's crystal frequency
  (0 -- 14.4 MHz on the usual 28.8 MHz crystal)
- The E4000 accepts exactly `1100` and `1250` MHz, which an asymmetric comparison rejected
  even though both are documented as supported
- `0.0 dB` is now accepted as a tuner gain on the R820T/R828D, where it is the tuner's
  lowest gain step. It was previously treated as an error value, so `SupportedTunerGains`
  reported only 28 of the tuner's 29 gains and `TunerGain = 0.0` threw
  `ArgumentOutOfRangeException`
- `SetMaximumTunerGain()` / `SetMinimumTunerGain()` on a tuner without manual gain control
  (FC2580, or an unrecognized tuner) now throw `RtlSdrLibraryExecutionException` naming the
  cause, instead of a bare "Sequence contains no elements" from LINQ
- `DroppedSamplesCount` could lose a reset or report a partially applied update. The counter
  is incremented on the thread delivering samples while `ResetDroppedSamplesCounter()` writes
  from the caller's, and neither access was atomic. Diagnostic only; no samples were affected
- `GetSamplesFromAsyncBuffer()` given a negative count threw an `ArgumentOutOfRangeException`
  naming `capacity`, an internal detail of the list it was building. It now names `maxCount`
- `SetBiasTeeGPIO()` works on every tuner, not just the R820T. The GPIO pins belong to the
  demodulator, so the restriction was never justified; it also blocked the method on dongles
  whose tuner is not recognized. `SetBiasTee()` was already unrestricted, and is defined as
  this method on pin 0

### Changed
- **BREAKING**: using a disposed `RtlSdrManagedDevice` now throws `ObjectDisposedException`
  instead of failing in ways that ranged from harmless to fatal. Most importantly,
  `StartReadSamplesAsync()` on a disposed device **terminated the process**: it started its
  worker, which handed the released device handle to the reader on a thread with no exception
  handler. Configuring a disposed device (`MaxAsyncBufferSize`, `DropSamplesOnFullBuffer`,
  `UseRawBufferMode`, `TransferBufferCount`), resetting the dropped-sample counter, or calling
  `StopReadSamplesAsync()` all succeeded silently and now throw; `TunerType` no longer answers
  differently depending on whether it was read before disposal; and `AsyncBuffer` /
  `GetRawSamplesFromAsyncBuffer()` say the device is disposed rather than "not initialized yet"
- A disposed device can still be **inspected**, deliberately: `DeviceInfo`, `ToString()`,
  `AsyncReadException`, `DroppedSamplesCount` and the configuration getters keep working, so
  logging and post-mortem paths are safe. `AsyncReadException` in particular is how a failed
  disposal reports its cause
- **BREAKING**: reading `TunerGain`, `CenterFrequency` or `SampleRate` before one has been set
  now throws `InvalidOperationException` instead of `RtlSdrLibraryExecutionException`. All
  three reported a device failure with "Error code: 0" for what is a usage error, and are now
  classified like the other state errors introduced in 0.7.0. While direct sampling is active
  `0` Hz is a real center frequency and is returned rather than treated as an error
- Enabling direct sampling resets the center frequency to `0` Hz when the current one is
  beyond the ADC's reach. Switching mode re-applies the frequency, and the demodulator
  truncates an out-of-range value instead of refusing it, so the device would otherwise
  receive something other than what it reports
- `SetMinimumTunerGain()` selects `0.0` dB on the R820T/R828D instead of `0.9` dB, so
  receivers relying on it get slightly less gain
- The E4000's `1100` to `1250` MHz gap is no longer rejected up front. Its boundaries vary
  between individual devices, so the tuner is asked to tune and reports whether it managed:
  frequencies a given device can reach now work, and one it cannot fails with a message
  explaining the gap rather than a bare error code
- `CenterFrequency` names the tuner's supported ranges when it rejects a frequency, and
  `TunerType` is queried once per device instead of on every frequency change
- **BREAKING**: `SetBiasTeeGPIO()` throws `ArgumentOutOfRangeException` for a pin outside
  `0..7`, instead of `RtlSdrLibraryExecutionException`
- **BREAKING**: `RtlSdrDeviceManager.Devices` is now `IReadOnlyDictionary<uint, DeviceInfo>`
  rather than `Dictionary<uint, DeviceInfo>`, so the manager's device table can no longer be
  mutated by callers. Affects code that assigned it to a `Dictionary<uint, DeviceInfo>`;
  reading, indexing and enumeration are unchanged
- **BREAKING**: `StartReadSamplesAsync()` now caps a single read at 8388608 samples (16 MiB)
  and the memory across all transfer buffers at 256 MiB. The previous limit existed only to
  prevent an arithmetic overflow and allowed a ~4 GB request, which was then allocated once
  per transfer buffer and failed with no useful diagnostic. Counts above the new limits are
  rejected with a message naming both values
- Bias tee documentation now states that the pin stays powered after the device is closed,
  and that GPIO pins 4 and 6 are reserved for the tuner reset and the FC0012 band filter
- `StartReadSamplesAsync()` and `StopReadSamplesAsync()` document a pre-existing macOS
  limitation: starting a second asynchronous reading in the same process can fault inside the
  USB layer, because ending one releases its transfer buffers without waiting for every
  canceled transfer to report. Close the device and open it again between readings, which
  greatly reduces it. Streaming once per device is unaffected, as is `ReadSamples()`, and as
  is retuning while a reading is running

## [0.7.1] - 2026-07-24

### Changed
- `IQData` stores its I/Q components as two `byte` fields internally (2 bytes per sample
  instead of 8) to match the RTL2832U's unsigned 8-bit output. The `I` and `Q` accessors
  remain `int` and record semantics (value equality, `with`, deconstruction) are preserved,
  so this is **not** a breaking change. Memory footprint drops ~4x for the `List<IQData>`
  returned by `ReadSamples` and ~2x for the async `ConcurrentQueue<IQData>` buffer (the
  queue's per-slot bookkeeping caps the async win at ~2x)

## [0.7.0] - 2026-07-21

### Added
- `AsyncReadException` property on `RtlSdrManagedDevice` to observe the error that stopped
  asynchronous reading without stopping it explicitly
- `RefreshDevices()` on `RtlSdrDeviceManager` for re-enumerating the RTL-SDR devices
  at runtime (e.g. after plugging in a device)
- XML documentation file is generated and shipped in the NuGet package, so consumers
  get IntelliSense documentation (including newly documented enum members)
- Unit test project (`tests/RtlSdrManager.Tests`, xunit) covering the hardware-independent
  components: `Frequency`/`CrystalFrequency` conversions and arithmetic, `RawSampleBuffer`,
  `StartReadSamplesAsync` argument validation, and console suppression scope pairing

### Changed
- **BREAKING**: target framework is `net10.0` only; the `net9.0` target was dropped
  (.NET 9 is a Standard Term Support release that reaches end of support on November 10, 2026,
  while .NET 10 is the current LTS release; this reverts the 0.6.2 widening)
- **BREAKING**: state errors now throw `InvalidOperationException` instead of
  `RtlSdrLibraryExecutionException`: reading `AsyncBuffer`, `GetSamplesFromAsyncBuffer`
  or `GetRawSamplesFromAsyncBuffer` before `StartReadSamplesAsync`, and using
  `TunerBandwidth` in automatic mode or `TunerGain` in AGC mode
- **BREAKING**: `CloseAllManagedDevice()` is a no-op when no devices are open
  (previously threw `InvalidOperationException`)
- **BREAKING**: `RtlSdrDeviceManager.Instance` no longer throws when no RTL-SDR device
  is present; check `CountDevices` instead. The manager now also works when a device is
  plugged in only after the application started (previously the "no devices" error was
  cached forever by the singleton)
- `KerberosSDRMode` is now settable after opening a device (`init` → `set`); previously
  the KerberosSDR feature set (`FrequencyDitheringMode`, `SetGPIO`) was unreachable
  because instances are only created internally by the manager
- `StartReadSamplesAsync` now validates its argument: the requested sample count must be
  greater than zero and its byte size (requested samples * 2) must be a multiple of 512,
  otherwise `ArgumentOutOfRangeException` is thrown (previously zero caused a
  `DivideByZeroException` in raw buffer mode)

### Fixed
- Async callback no longer throws managed exceptions across the native boundary,
  which terminated the process (triggered by a full buffer with
  `DropSamplesOnFullBuffer = false` — the default — or by a throwing
  `SamplesAvailable` handler); such errors now stop the reading and surface via
  `StopReadSamplesAsync()` / `AsyncReadException`
- Device instances no longer hold a strong `GCHandle` self-reference for their whole
  lifetime; undisposed devices can now be finalized and the USB handle released
  (the handle now roots the device only while async reading is active)
- `StopReadSamplesAsync` reliably waits for the worker thread (bounded join) and no
  longer masks a captured streaming error with a spurious cancel error
- Toggling `SuppressLibraryConsoleOutput` while an operation is in progress can no
  longer leave stdout/stderr permanently redirected or corrupt the suppression
  reference count (the scope now captures the enter decision)
- `Dispose()` no longer propagates exceptions from stopping async reading
- `ArgumentOutOfRangeException` thrown by the `CenterFrequency`, `CrystalFrequency`,
  `SampleRate` and `TunerGain` setters now carries a proper `ParamName`, actual value and
  message (previously the message was misused as the parameter name)
- Errors from the native asynchronous read (e.g. device failure while streaming) are now
  surfaced via `StopReadSamplesAsync()` / `AsyncReadException` instead of silently ending
  the streaming; a requested stop is recognized and is never reported as an error, even
  though the native read can return a nonzero code on cancellation
- Changing `UseRawBufferMode` while an asynchronous reading is running no longer crashes
  the native callback; the mode is captured at `StartReadSamplesAsync` and changes take
  effect at the next start
- Setting `TunerGain` no longer risks sending an off-by-one gain value to the device
  (`(int)(49.6 * 10)` truncated to 495 instead of 496); the conversion and the validation
  now use rounded tenths of dB
- Corrected the error message of the `TunerBandwidthSelectionMode` setter (said
  "tuner gain mode" instead of "tuner bandwidth")
- Corrected the `DirectSamplingModes` XML documentation (said "Tuner gain modes")

### Removed
- Unused `suppressConsoleOutput` parameter of the internal `OpenDevice` helper and the
  unused generic `ExecuteWithSuppression<T>` overload

## [0.6.3] - 2026-06-26

### Changed
- Synchronous `ReadSamples` now validates its argument: a negative or excessively large
  `requestedSamples` throws `ArgumentOutOfRangeException` (previously an `OverflowException`
  surfaced from buffer allocation); a count of zero returns an empty list without
  performing a device read

### Performance
- Async callback (IQData mode): eliminated the per-callback intermediate `IQData[]`
  allocation and collapsed the two-pass build/enqueue into a single direct-enqueue loop,
  removing sustained GC pressure (~128 KB allocated ~146×/sec at 2.4 MSPS)
- Async callback: skip `SamplesAvailableEventArgs` allocation and sample-count math when
  there are no `SamplesAvailable` subscribers
- Synchronous `ReadSamples`: replaced per-call `GCHandle` pinning + `new byte[]` with a
  `fixed` block and a pooled `ArrayPool<byte>` scratch buffer

### Fixed
- Synchronous `ReadSamples` no longer leaks its scratch buffer when a read error is
  thrown (the pooled buffer is now released via `try/finally`)
- Documentation: corrected the coherent-sampling snippet in `docs/KERBEROS_SDR.md`,
  which called a non-existent `.Length` member on an `IQData` value

## [0.6.2] - 2026-05-24

### Changed
- Multi-target `net9.0` and `net10.0` (was `net10.0` only), so the NuGet package can be consumed from both .NET 9 and .NET 10 projects

## [0.6.1] - 2026-03-19

### Added
- Native library fallback paths for additional Linux distributions
  - RedHat/Fedora/SUSE (`/usr/lib64`, `/usr/local/lib64`)
  - Debian/Ubuntu armhf for 32-bit Raspberry Pi (`/usr/lib/arm-linux-gnueabihf`)
  - Alpine/minimal distros (`/lib`)
  - Versioned `.so.0` variants for all paths (runtime-only package support without `-dev`)

## [0.6.0] - 2026-03-14

### Added
- **Raw buffer mode** for zero-copy sample delivery via `Channel<RawSampleBuffer>`
  - New `RawSampleBuffer` type wrapping pooled `byte[]` buffers from `ArrayPool<byte>`
  - New `UseRawBufferMode` property to opt-in to raw buffer mode (default: `false`)
  - New `GetRawSamplesFromAsyncBuffer()` method returning `RawSampleBuffer?`
  - Bounded `Channel` with configurable capacity derived from `MaxAsyncBufferSize`
  - Backpressure-aware: respects `DropSamplesOnFullBuffer` when channel is full
- Demo5: Raw buffer mode sample application

### Performance
- Raw buffer mode eliminates per-sample `IQData` object allocation in async callback (~144M allocations per 30s at 2.4 MSPS with 2 devices)
- Single `memcpy` per callback replaces per-sample struct construction and queue operations
- `ArrayPool<byte>` reuse eliminates steady-state heap allocation in the native callback path
- `Channel<RawSampleBuffer>` with `SingleWriter`/`SingleReader` for lock-free buffer handoff

## [0.5.3] - 2026-03-07

### Performance
- Pre-allocated `List<IQData>` capacity in synchronous `ReadSamples` to eliminate dynamic resizing
- Batched IQ sample construction in async callback to improve cache locality and reduce lock contention
- Replaced busy-wait spin loop in `GetSamplesFromAsyncBuffer` with single `TryDequeue` and early exit
- Pre-allocated `List<IQData>` capacity in `GetSamplesFromAsyncBuffer`
- Cached supported tuner gains from librtlsdr to avoid repeated P/Invoke calls on every access

### Fixed
- Demo4 now opens all available devices instead of only the first one

## [0.5.2] - 2026-01-17

### Fixed
- Fixed permanent stdout/stderr redirection that broke console applications
  - Console output suppression now uses **scoped suppression** with reference counting
  - Suppression only active during device operations (OpenManagedDevice), stdout restored between operations
  - Allows console applications (Spectre.Console, etc.) to properly initialize and detect terminal capabilities
  - Preserves file descriptor corruption fix from v0.5.1 (global singleton suppressor with reference counting)

### Changed
- **BREAKING**: Default behavior changed - librtlsdr diagnostic messages now shown by default
  - `SuppressLibraryConsoleOutput` defaults to `false` (previously `true`)
  - Applications can set `RtlSdrDeviceManager.SuppressLibraryConsoleOutput = true` to suppress messages
- Console output suppression is now configuration-based (boolean flag) instead of immediately creating global suppressor
- Suppressor lifecycle managed via reference-counted scopes (RAII pattern with `SuppressionScope` helper class)

## [0.5.1] - 2025-11-27

### Changed
- **BREAKING**: Console output suppression now uses global singleton pattern instead of per-device suppression
  - `RtlSdrDeviceManager.SuppressLibraryConsoleOutput` is now a property (not auto-property) that manages global state
  - Removed per-device `SuppressLibraryConsoleOutput` property from `RtlSdrManagedDevice`
  - Changes apply immediately to all open devices
  - Uses `System.Threading.Lock` for thread-safe global suppressor management

### Fixed
- Fixed file descriptor corruption when multiple RTL-SDR devices are opened simultaneously
  - Console output suppression now uses a single global `ConsoleOutputSuppressor` instance
  - Prevents each device from creating its own file descriptor redirections
  - Eliminates crashes and undefined behavior with multiple devices

### Removed
- Per-device console output suppression control (replaced with global control)

## [0.5.0] - 2025-10-23

### Added
- Windows support to native library resolver
- IComparable support to `Frequency` type
- Improved frequency arithmetic with overflow protection
- `build.sh` script for easy building and NuGet package creation
- `runsample.sh` script for running sample applications
- Modern .NET project structure with `src/` and `samples/` folders
- Source Link support for debugging NuGet packages
- Comprehensive XML documentation
- `Frequency` type with strongly-typed unit conversions (Hz, KHz, MHz, GHz)
- `DeviceInfo` as modern record type
- `CrystalFrequency` type for RTL2832 and tuner crystal settings
- Comprehensive `.editorconfig` with 60+ code quality rules
- `.gitattributes` for consistent cross-platform line endings
- [Console output suppression](docs/CONSOLE_OUTPUT_SUPPRESSION.md) for librtlsdr diagnostic messages
- Performance analyzers (CA1827, CA1829, CA1841, CA1851)
- Security analyzers for P/Invoke (CA2101, CA3075, CA5350, CA5351)
- Nullable reference type warnings (CS8600-CS8604, CS8618, CS8625)
- Standard exception constructors for all custom exception types
- Input validation with proper exception types (`ArgumentNullException`, `ArgumentException`)
- Improved [README.md](README.md) with comprehensive documentation and examples
- Cross-platform build support (LF line endings)

### Changed
- **BREAKING**: Migrated from .NET Core 3.1 to .NET 9.0
- **BREAKING**: Namespace reorganization (Modes/, Hardware/, Interop/)
- **BREAKING**: Project restructured into `src/` and `samples/` directories
- Replaced legacy `DllImport` with source-generated `LibraryImport` for better performance
- Split `RtlSdrLibraryWrapper` into `LibRtlSdr` and `LibResolver` for better separation
- Modernized value types (`DeviceInfo`, `Frequency`, `CrystalFrequency`)
- Improved build system with artifact generation
- Exception handling: `IndexOutOfRangeException` replaced with appropriate types
- `OpenManagedDevice`: Now validates device index and friendly name
- `CloseManagedDevice`: Added input validation for friendly name
- `CloseAllManagedDevice`: Changed exception type to `InvalidOperationException`
- Indexer `[string friendlyName]`: Added input validation and proper exception types
- `RtlSdrManagedDevice.Dispose()`: Implemented proper dispose pattern with `Dispose(bool disposing)`
- EditorConfig: Changed line endings from CRLF to LF for cross-platform compatibility
- EditorConfig: Adjusted brace enforcement from warning to suggestion

### Fixed
- Dispose pattern now properly separates managed and unmanaged resource cleanup
- Finalizer no longer accesses potentially disposed managed resources
- `CancellationTokenSource` is now properly disposed in async samples
- Device opening now provides clear error messages for invalid indices
- Demo2: Fixed `CancellationTokenSource` disposal using `using var` declaration

### Removed
- .NET Core 3.1 support (now requires .NET 9.0+)
- Old NuGet package creation scripts (replaced by `build.sh`)
- Legacy Visual Studio project files

### Performance
- LibraryImport provides better P/Invoke performance
- AOT compilation compatibility
- Compile-time safety improvements

## [0.2.1] - 2020-01-10

### Added
- KerberosSDR support for coherent SDR arrays
  - Frequency dithering control for R820T tuners
  - Direct GPIO control for synchronization
- Bias Tee control methods
  - `SetBiasTee()` for GPIO 0
  - `SetBiasTeeGPIO()` for specific GPIO pins on R820T
- `KerberosSDRModes` enumeration
- `GPIOModes` enumeration for GPIO control
- `BiasTeeModes` enumeration

### Changed
- Extended `RtlSdrManagedDevice` with KerberosSDR-specific features
- Improved documentation for advanced features

### Fixed
- Minor documentation issues and typos

## [0.2.0] - 2018-06-10

### Added
- Singleton pattern for `RtlSdrDeviceManager`
- Thread-safe device manager instance

### Fixed
- Critical bug in `DeviceInfo` handling that could cause incorrect device identification
- Improved device enumeration reliability

### Changed
- `RtlSdrDeviceManager` now uses lazy singleton initialization
- Better memory management for device instances

## [0.1.3] - 2018-06-09

### Added
- First public release on NuGet.org
- NuGet package metadata and icon
- Package publishing workflow

### Changed
- Improved package description and tags
- Added proper licensing information to NuGet package

## [0.1.2] - 2018-06-03

### Added
- Crystal frequency control for RTL2832 and tuner IC
  - `CrystalFrequency` property with get/set support
  - Validation for crystal frequency ranges (max 28.8 MHz)
- Tuner bandwidth selection
  - Automatic bandwidth selection mode
  - Manual bandwidth control
  - `TunerBandwidthSelectionModes` enumeration
- Direct sampling support for HF reception
  - I-ADC direct sampling mode
  - Q-ADC direct sampling mode
  - `DirectSamplingModes` enumeration
- Offset tuning mode for zero-IF tuners
  - Improved DC offset handling
  - `OffsetTuningModes` enumeration

### Changed
- Enhanced `RtlSdrManagedDevice` with advanced tuner controls
- Improved frequency handling and validation
- Better support for HF reception scenarios

## [0.1.1] - 2018-05-12

### Added
- Initial public release of RTL-SDR Manager
- Core device management functionality
  - Device enumeration and information retrieval
  - Device opening and closing
  - Multiple device support with friendly names
- Basic device configuration
  - Center frequency control with validation
  - Sample rate configuration
  - Gain control (AGC and manual modes)
  - Frequency correction (PPM)
- Sample reading capabilities
  - Synchronous sample reading
  - Asynchronous sample reading with event support
  - Configurable buffer management
- Tuner support
  - Elonics E4000
  - Rafael Micro R820T/R828D
  - Fitipower FC0012/FC0013
  - FCI FC2580
- Exception handling
  - `RtlSdrDeviceException`
  - `RtlSdrLibraryExecutionException`
  - `RtlSdrManagedDeviceException`
- Comprehensive demo applications
  - Event-based async reading (Demo1)
  - Manual buffer polling (Demo2)
  - Synchronous reading (Demo3)
  - Device information display (Demo4)

### Dependencies
- .NET Core 3.1
- librtlsdr native library

## [0.1.0] - 2018-05-01

### Added
- Initial development version
- Basic P/Invoke wrappers for librtlsdr
- Core architecture design
- Project structure and build system

---

## Version History Summary

| Version | Date       | Key Changes |
|---------|------------|-------------|
| **0.9.1** | 2026-12-13 | Native library found on Ubuntu 24.04 and Fedora (`librtlsdr.so.2`) (non-breaking) |
| **0.9.0** | 2026-12-12 | Disposed devices leave the manager, usage errors reported as such, strict `RTLSDR_LIBRARY_PATH`, many fixes, device logic unit-tested (breaking) |
| **0.8.2** | 2026-10-10 | Build-time dependency security update; stress tooling no longer passes cycles that received no samples (non-breaking) |
| **0.8.1** | 2026-09-06 | Corrected async reading guidance, Trim and Native AOT support, worked examples for the 0.8.0 APIs (non-breaking) |
| **0.8.0** | 2026-08-25 | Direct sampling usable, open by serial, tuner capability ranges, transfer buffer control (breaking) |
| **0.7.1** | 2026-07-24 | `IQData` byte-backed storage (~2-4x less memory, non-breaking) |
| **0.7.0** | 2026-07-21 | Async crash/leak fixes, net10.0-only, hardened stop/dispose, tests, XML docs |
| **0.6.3** | 2026-06-26 | Async/sync hot-path CPU & allocation optimizations |
| **0.6.2** | 2026-05-24 | Multi-target net9.0 and net10.0 for broader consumer compatibility |
| **0.6.1** | 2026-03-19 | Native library paths for additional Linux distributions |
| **0.6.0** | 2026-03-14 | Raw buffer mode for zero-copy sample delivery |
| **0.5.3** | 2026-03-07 | Performance optimizations for sample reading pipeline |
| **0.5.2** | 2026-01-17 | Fixed permanent stdout redirection, scoped suppression |
| **0.5.1** | 2025-11-27 | Fixed multi-device console suppression bug |
| **0.5.0** | 2025-10-23 | .NET migration, modern architecture, Source Link |
| **0.2.1** | 2020-01-10 | KerberosSDR support, Bias Tee control |
| **0.2.0** | 2018-06-10 | Singleton pattern, bug fixes |
| **0.1.3** | 2018-06-09 | First NuGet release |
| **0.1.2** | 2018-06-03 | Crystal frequency, direct sampling, offset tuning |
| **0.1.1** | 2018-05-12 | Initial public release |
| **0.1.0** | 2018-05-01 | Development version |

---

## Upgrade Notes

### Upgrading to 0.9.0 from 0.8.x

None of these changes is caught by the compiler: each shows up only at runtime, as a different
exception or a call that now throws.

**Breaking changes:**

1. **Disposing a device removes it from `RtlSdrDeviceManager`.** Its friendly name is free
   again, so closing it through the manager afterward throws `ArgumentException`, as for any
   name not in use. Close a device one way or the other, not both:

   ```csharp
   // Old (0.8.x): both were allowed, and the disposed device stayed listed
   device.Dispose();
   manager.CloseManagedDevice("radio");   // 0.9.0: throws ArgumentException

   // New (0.9.0): one or the other
   manager.CloseManagedDevice("radio");
   ```

   A disposed device can no longer be looked up by name either. If you need it afterward, for
   example to read its `AsyncReadException`, keep your own reference to it.

2. **Usage mistakes with the KerberosSDR members are usage errors** (previously
   `RtlSdrLibraryExecutionException`). Disabling `KerberosSDRMode` after enabling it, and
   setting `FrequencyDitheringMode` or calling `SetGPIO` without KerberosSDR mode or on a tuner
   other than the R820T, throw `InvalidOperationException`. Setting `FrequencyDitheringMode` to
   anything but `Disabled` or `Enabled`, and `SetGPIO` with a pin outside 0 to 7, throw
   `ArgumentOutOfRangeException`. Update any `catch` clauses accordingly:

   ```csharp
   try
   {
       device.SetGPIO(1, GPIOModes.Enabled);
   }
   catch (InvalidOperationException)
   {
       // KerberosSDR mode is off, or the tuner is not an R820T
   }
   catch (RtlSdrLibraryExecutionException)
   {
       // the device rejected the request, as before
   }
   ```

3. **Reading `TunerBandwidth` right after switching to manual mode throws
   `InvalidOperationException`** until a bandwidth has been set (previously it returned 0 Hz,
   which was not what the device was using).

4. **A bad `RTLSDR_LIBRARY_PATH` is reported instead of ignored.** If it names a file that does
   not exist, does not load, or is not librtlsdr, the first use of
   `RtlSdrDeviceManager.Instance` throws `DllNotFoundException`. Previously the installed library
   was used without a word. Correct the path or unset the variable.

5. **Offset tuning where it cannot work is a usage error** (previously
   `RtlSdrLibraryExecutionException` with error code -2 or -3). Enabling `OffsetTuningMode` on
   an R820T or R828D tuner, or changing it while direct sampling is active, throws
   `InvalidOperationException`; disable direct sampling first. Disabling it on those tuners now
   does nothing, since it is never on there, instead of throwing. A value other than `Disabled`
   or `Enabled` throws `ArgumentOutOfRangeException`.

**Behavior changes to be aware of:**

- **After the device rejects a write, reading the value throws `InvalidOperationException`**
  until a write succeeds. This covers `TunerGain`, `SampleRate`, `CenterFrequency` and
  `FrequencyCorrection`, which used to report a value the device was not using: 0.0 dB, the
  rejected rate, 0 Hz while direct sampling is active, and the rejected correction. Settings
  that make the device re-apply the center frequency count too: when a `FrequencyCorrection`,
  `CrystalFrequency`, `OffsetTuningMode`, `DirectSamplingMode` or tuner bandwidth change fails,
  set `CenterFrequency` again before reading it.
- **Selecting manual gain mode forgets the gain.** Reading `TunerGain` after setting
  `TunerGainMode = Manual` throws until a gain is set, even if one was set before: the R820T and
  R828D change their gain when manual mode is selected, so the earlier value no longer
  describes the device. Set `TunerGain` after selecting manual mode.
- **Setting a `FrequencyCorrection` the device rejected last time throws**, because the device
  does not apply a value it believes it already holds. It used to report success without
  applying anything. Set a different value first, then the one wanted.
- **Exactly `MaxAsyncBufferSize` samples now fit** in the asynchronous buffer; an overrun is
  declared only beyond it. Before, the buffer could never hold its stated maximum.
- **Stopping a reading immediately after starting it works.** It could previously time out and,
  from `Dispose`, leave the device open and streaming.
- **Stopping or disposing from a `SamplesAvailable` handler returns at once,** for the
  handler's own device or another one. The reading ends, or the device is closed, as soon as
  that device's reading has ended; for its own handler, once the handler returns. It used to
  block the reading for the whole stop timeout and then fail, leaving a disposed device open.
  An error captured during the reading is then readable through `AsyncReadException` rather
  than thrown. A consumer taking samples on another thread finds the buffer gone once the
  reading has ended, and `StartReadSamplesAsync` from an ordinary thread waits for that.
- **A second `Dispose` waits.** When another thread is already disposing the device, `Dispose`
  and `CloseManagedDevice` return only once it is closed, for at most the stop timeout, so it
  can be opened again at once. From a `SamplesAvailable` handler they do not wait.
- **The manager can be used from several threads**: devices can be opened, looked up,
  enumerated, closed and disposed concurrently, and `CloseAllManagedDevice` waits for and
  closes a device still being opened when it is called, except from a `SamplesAvailable`
  handler, where it does not wait and that device stays open. `CloseManagedDevice` does not
  wait for a device still being opened, and throws `ArgumentException` saying so. A single
  device is still not safe to use from several threads at once.

### Upgrading to 0.8.0 from 0.7.x

**Breaking changes:**

1. **Using a disposed device throws `ObjectDisposedException`.** Before, it failed in ways that
   ranged from silent to fatal: `StartReadSamplesAsync()` on a disposed device terminated the
   process. Configuring one, resetting its dropped-sample counter or stopping its reading
   succeeded silently and now throw too. A disposed device can still be inspected:
   `DeviceInfo`, `ToString()`, `AsyncReadException`, `DroppedSamplesCount` and the
   configuration getters keep working.

2. **Reading `TunerGain`, `CenterFrequency` or `SampleRate` before one has been set throws
   `InvalidOperationException`** (previously `RtlSdrLibraryExecutionException` with "Error code:
   0"). While direct sampling is active, 0 Hz is a real center frequency and is returned.

   ```csharp
   // Old (0.7.x): catch (RtlSdrLibraryExecutionException) around the first read
   // New (0.8.0): set the value before reading it, or catch the state error
   device.SampleRate = Frequency.FromMHz(2.048);
   Frequency rate = device.SampleRate;
   ```

3. **`SetBiasTeeGPIO()` rejects a pin outside 0 to 7 with `ArgumentOutOfRangeException`**
   (previously `RtlSdrLibraryExecutionException`).

4. **`RtlSdrDeviceManager.Devices` is an `IReadOnlyDictionary<uint, DeviceInfo>`.** Code that
   assigned it to a `Dictionary<uint, DeviceInfo>` must change the declared type; reading,
   indexing and enumeration are unchanged.

   ```csharp
   // Old (0.7.x)
   Dictionary<uint, DeviceInfo> devices = manager.Devices;
   // New (0.8.0)
   IReadOnlyDictionary<uint, DeviceInfo> devices = manager.Devices;
   ```

5. **`StartReadSamplesAsync()` caps a single read at 8388608 samples (16 MiB)**, and the memory
   across all transfer buffers at 256 MiB. Larger requests used to be accepted and then fail
   during allocation; they are now rejected with a message naming both values.

**Behavior changes to be aware of:**

- **Direct sampling works**: `CenterFrequency` accepts the ADC's range, 0 to 14.4 MHz on the
  usual crystal, while it is active. Enabling it resets the center frequency to 0 Hz when the
  current one is beyond the ADC's reach, so set the frequency after switching, not before.
- **`SetMinimumTunerGain()` selects 0.0 dB on the R820T/R828D** instead of 0.9 dB, since 0.0 dB
  is now accepted as the tuner's lowest gain step.
- **The E4000's 1100 to 1250 MHz gap is no longer rejected up front.** The tuner is asked, and a
  frequency a given device cannot reach fails with a message explaining the gap.
- **`SetBiasTeeGPIO()` works on every tuner**, not just the R820T.
- **Asynchronous reading:** 0.8.0 suggested closing and reopening the device between readings.
  That advice was wrong and was corrected in 0.8.1: start one reading per process and retune
  while it runs. See the README's Known Limitations.

### Upgrading to 0.7.0 from 0.6.x

**Breaking changes:**

1. **Target framework is now `net10.0` only.** The `net9.0` target was dropped. Consumers
   must target .NET 10. (.NET 9 is a Standard Term Support release reaching end of support
   on 2026-11-10; .NET 10 is the current LTS.)

2. **`RtlSdrDeviceManager.Instance` no longer throws when no device is present.** Detect the
   absence of devices with `CountDevices` instead of catching an exception:

   ```csharp
   // Old (0.6.x): construction threw RtlSdrDeviceException with no device present
   // New (0.7.0):
   if (RtlSdrDeviceManager.Instance.CountDevices == 0)
   {
       // no RTL-SDR device on the system
   }
   ```

   The manager also recovers when a device is plugged in after startup — call
   `RefreshDevices()` to re-enumerate (the previous behavior cached the "no devices" error
   permanently).

3. **State errors now throw `InvalidOperationException`** (previously
   `RtlSdrLibraryExecutionException`): reading `AsyncBuffer`, `GetSamplesFromAsyncBuffer`, or
   `GetRawSamplesFromAsyncBuffer` before `StartReadSamplesAsync`, and using `TunerBandwidth`
   in automatic mode or `TunerGain` in AGC mode. Update any `catch` clauses accordingly.

4. **`CloseAllManagedDevice()` is now a no-op when no devices are open** (previously threw
   `InvalidOperationException`).

**Behavior changes to be aware of:**

- **Buffer overflow with `DropSamplesOnFullBuffer = false`** no longer throws from the
  native callback (which previously crashed the process). The reading stops and the error
  is thrown from `StopReadSamplesAsync()`; it is also readable via the new
  `AsyncReadException` property until the next `StartReadSamplesAsync()` resets it.

  ```csharp
  try
  {
      device.StopReadSamplesAsync();
  }
  catch (RtlSdrManagedDeviceException ex)
  {
      // ex.InnerException is the error that stopped the reading (e.g. buffer overflow)
  }
  ```

- **`KerberosSDRMode` is now settable** after opening a device, so the KerberosSDR feature
  set (`FrequencyDitheringMode`, `SetGPIO`) is reachable. It still cannot be disabled once
  enabled.

- **`StartReadSamplesAsync` validates its argument:** the requested sample count must be
  greater than zero and its byte size (`requestedSamples * 2`) must be a multiple of 512.

### Upgrading to 0.6.0 from 0.5.x

**No breaking changes.** The new raw buffer mode is opt-in.

To use raw buffer mode for high-throughput applications:

```csharp
device.UseRawBufferMode = true;
device.MaxAsyncBufferSize = 512 * 1024;
device.DropSamplesOnFullBuffer = true;
device.StartReadSamplesAsync(requestedSamples: 131072);

device.SamplesAvailable += (sender, args) =>
{
    var buffer = device.GetRawSamplesFromAsyncBuffer();
    if (buffer == null) return;

    try
    {
        ReadOnlySpan<byte> raw = buffer.Data.AsSpan(0, buffer.ByteLength);
        // Process interleaved I/Q bytes directly: [I0, Q0, I1, Q1, ...]
        for (int i = 0; i < buffer.ByteLength; i += 2)
        {
            byte iSample = raw[i];
            byte qSample = raw[i + 1];
            // ...
        }
    }
    finally
    {
        buffer.Return(); // Return pooled buffer — must be called exactly once
    }
};
```

The existing `IQData`-based API (`GetSamplesFromAsyncBuffer`, `AsyncBuffer`, `ReadSamples`)
continues to work unchanged when `UseRawBufferMode` is `false` (the default).

### Upgrading to 0.5.0 from 0.2.x

**Breaking Changes:**

1. **Framework Requirement**
   ```xml
   <!-- Old -->
   <TargetFramework>netcoreapp3.1</TargetFramework>

   <!-- New -->
   <TargetFramework>net9.0</TargetFramework>
   ```

2. **Namespace Changes**
   ```csharp
   // Old
   using RtlSdrManager.Types;

   // New
   using RtlSdrManager.Modes;  // For enumerations
   using RtlSdrManager.Hardware;  // For hardware types
   ```

3. **Project Structure**
   - Source files moved from `RtlSdrManager/` to `src/RtlSdrManager/`
   - Samples moved from `RtlSdrManagerDemo/` to `samples/RtlSdrManager.Samples/`

4. **Type Changes**
   - `Frequency` is now an immutable record struct
   - Use factory methods: `Frequency.FromMHz()`, `FromKHz()`, etc.

**Migration Example:**

```csharp
// Old (0.2.x)
using RtlSdrManager.Types;

var freq = new Frequency(1090000000);  // Hz
device.CenterFrequency = freq;

// New (0.5.0)
using RtlSdrManager;

var freq = Frequency.FromMHz(1090);  // Clearer intent
device.CenterFrequency = freq;

// Can also use arithmetic
var shifted = freq + Frequency.FromKHz(100);
```

**Console Output Suppression (updated in v0.5.1 and v0.5.2):**

Since v0.5.2, `librtlsdr` diagnostic messages are shown by default. Suppression is controlled via a single global static property and is scoped to individual device operations:

```csharp
// Suppress librtlsdr diagnostic messages globally
RtlSdrDeviceManager.SuppressLibraryConsoleOutput = true;

manager.OpenManagedDevice(0, "my-device");
var device = manager["my-device"];
device.SampleRate = Frequency.FromMHz(2);  // Silent

// Re-enable output
RtlSdrDeviceManager.SuppressLibraryConsoleOutput = false;
```

### Upgrading to 0.2.0 from 0.1.x

- No breaking changes, fully backward compatible
- Recommended to use singleton pattern: `RtlSdrDeviceManager.Instance`
- Legacy instantiation still works but is deprecated

---

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for contribution guidelines.

## License

This project is licensed under the GNU General Public License v3.0 or later.
See [LICENSE.md](LICENSE.md) for details.

---

[0.9.1]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.9.1
[0.9.0]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.9.0
[0.8.2]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.8.2
[0.8.1]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.8.1
[0.8.0]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.8.0
[0.7.1]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.7.1
[0.7.0]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.7.0
[0.6.3]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.6.3
[0.6.2]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.6.2
[0.6.1]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.6.1
[0.6.0]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.6.0
[0.5.3]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.5.3
[0.5.2]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.5.2
[0.5.1]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.5.1
[0.5.0]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.5.0
[0.2.1]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.2.1
[0.2.0]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.2.0
[0.1.3]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.1.3
[0.1.2]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.1.2
[0.1.1]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.1.1
[0.1.0]: https://github.com/nandortoth/rtlsdr-manager/releases/tag/v0.1.0
