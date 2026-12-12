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

namespace RtlSdrManager;

/// <summary>
/// A value created on first use, once, by one thread at a time; unlike <see cref="Lazy{T}"/>,
/// a creation that fails is not remembered, so the next access tries again.
/// </summary>
/// <typeparam name="T">Type of the value.</typeparam>
/// <remarks>
/// <see cref="Lazy{T}"/> with a factory caches the factory's exception and rethrows it on
/// every later access. For the device manager that turned a passing condition, such as the
/// native library not being installed yet, into a failure for the rest of the process.
/// <para>
/// <see cref="LazyThreadSafetyMode.PublicationOnly"/> also retries, but lets several threads
/// run the factory at once. The manager's factory enumerates the attached devices, which is
/// not something to do concurrently, so creation here is serialized instead.
/// </para>
/// </remarks>
/// <param name="factory">Creates the value; may throw, in which case nothing is stored.</param>
internal sealed class RetryingLazy<T>(Func<T> factory) where T : class
{
    /// <summary>
    /// Serializes creation.
    /// </summary>
    private readonly Lock _creationLock = new();

    /// <summary>
    /// The value, once created successfully.
    /// </summary>
    private T? _value;

    /// <summary>
    /// The value, created on first access.
    /// </summary>
    /// <exception cref="Exception">Whatever the factory throws; the next access tries again.</exception>
    public T Value
    {
        get
        {
            // Fast path once created: no lock.
            T? value = Volatile.Read(ref _value);
            if (value != null)
            {
                return value;
            }

            lock (_creationLock)
            {
                // Another thread may have created it while this one waited for the lock.
                value = _value;
                if (value == null)
                {
                    // Stored only when the factory returns, so a failure leaves nothing behind.
                    value = factory();
                    Volatile.Write(ref _value, value);
                }

                return value;
            }
        }
    }

    /// <summary>
    /// True once the value has been created successfully.
    /// </summary>
    public bool IsValueCreated => Volatile.Read(ref _value) != null;
}
