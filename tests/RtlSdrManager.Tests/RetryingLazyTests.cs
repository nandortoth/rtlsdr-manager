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
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// The holder behind <see cref="RtlSdrDeviceManager.Instance"/>: created once, and a failed
/// creation is tried again rather than remembered.
/// </summary>
public class RetryingLazyTests
{
    [Fact]
    public void Value_IsCreatedOnce()
    {
        int calls = 0;
        var lazy = new RetryingLazy<object>(() =>
        {
            calls++;
            return new object();
        });

        object first = lazy.Value;
        object second = lazy.Value;

        Assert.Same(first, second);
        Assert.Equal(1, calls);
        Assert.True(lazy.IsValueCreated);
    }

    [Fact]
    public void Value_IsNotCreatedUntilRead()
    {
        var lazy = new RetryingLazy<object>(() => new object());

        Assert.False(lazy.IsValueCreated);
    }

    [Fact]
    public void FailedCreation_IsThrown_AndTriedAgainNextTime()
    {
        // Lazy<T> rethrows the first failure forever; a manager whose first access came before
        // the driver was installed could never be created in that process.
        var failure = new DllNotFoundException("not installed yet");
        int calls = 0;
        var created = new object();
        var lazy = new RetryingLazy<object>(() =>
        {
            calls++;
            return calls == 1 ? throw failure : created;
        });

        var exception = Assert.Throws<DllNotFoundException>(() => lazy.Value);
        Assert.Same(failure, exception);
        Assert.False(lazy.IsValueCreated);

        Assert.Same(created, lazy.Value);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ConcurrentFirstAccess_CreatesOnce()
    {
        int calls = 0;
        using var start = new ManualResetEventSlim();
        var lazy = new RetryingLazy<object>(() =>
        {
            Interlocked.Increment(ref calls);

            // Hold the creation open, so the other threads arrive while it is in progress.
            Thread.Sleep(50);
            return new object();
        });

        Task<object>[] readers = [.. Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            start.Wait();
            return lazy.Value;
        }))];
        start.Set();
        object[] values = await Task.WhenAll(readers).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, calls);
        Assert.Single(values.Distinct());
    }
}
