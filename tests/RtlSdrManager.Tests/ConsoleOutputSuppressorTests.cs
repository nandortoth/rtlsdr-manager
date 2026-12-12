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

using RtlSdrManager.Interop;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// How the suppressor handles each file descriptor call failing, against a descriptor table in
/// memory. The behavior tests exercise the real console; these cover what it cannot be made to
/// do on demand. Whatever fails, nothing may be left open and nothing left redirected.
/// </summary>
public class ConsoleOutputSuppressorTests
{
    [Fact]
    public void Suppression_RedirectsBothStreams_AndDisposeRestoresThem()
    {
        var descriptors = new FakeFileDescriptors();

        using (new ConsoleOutputSuppressor(descriptors))
        {
            Assert.Equal(FakeFileDescriptors.NullDevice, descriptors.Stdout);
            Assert.Equal(FakeFileDescriptors.NullDevice, descriptors.Stderr);
        }

        Assert.Equal(FakeFileDescriptors.Console, descriptors.Stdout);
        Assert.Equal(FakeFileDescriptors.Console, descriptors.Stderr);
        Assert.Empty(descriptors.ExtraOpen);
    }

    [Fact]
    public void Suppression_FlushesBeforeRedirecting_AndBeforeRestoring()
    {
        var descriptors = new FakeFileDescriptors();

        using (new ConsoleOutputSuppressor(descriptors))
        {
            Assert.Equal("FlushAll()", descriptors.Calls[0]);
            descriptors.Calls.Clear();
        }

        Assert.Equal("FlushAll()", descriptors.Calls[0]);
    }

    [Fact]
    public void NullDeviceFailingToOpen_ClosesBothDuplicates_AndRedirectsNothing()
    {
        // Running out of descriptors is the likely cause, so leaking the duplicates here would
        // make things worse; they used to leak on every scope.
        var descriptors = new FakeFileDescriptors { FailOpenNullDevice = true };

        using (new ConsoleOutputSuppressor(descriptors))
        {
            Assert.Equal(FakeFileDescriptors.Console, descriptors.Stdout);
            Assert.Empty(descriptors.ExtraOpen);
        }

        Assert.Equal(FakeFileDescriptors.Console, descriptors.Stdout);
        Assert.Equal(FakeFileDescriptors.Console, descriptors.Stderr);
        Assert.Empty(descriptors.ExtraOpen);
    }

    [Fact]
    public void StdoutFailingToDuplicate_RedirectsNothing()
    {
        // Without a duplicate there is nothing to restore to, and the console used to be left
        // pointing at the null device for good.
        var descriptors = new FakeFileDescriptors { FailDuplicateOf = 1 };

        using (new ConsoleOutputSuppressor(descriptors))
        {
            Assert.Equal(FakeFileDescriptors.Console, descriptors.Stdout);
            Assert.Equal(FakeFileDescriptors.Console, descriptors.Stderr);
        }

        Assert.DoesNotContain("OpenNullDevice()", descriptors.Calls);
        Assert.Empty(descriptors.ExtraOpen);
    }

    [Fact]
    public void StderrFailingToDuplicate_ClosesTheStdoutDuplicate_AndRedirectsNothing()
    {
        var descriptors = new FakeFileDescriptors { FailDuplicateOf = 2 };

        using (new ConsoleOutputSuppressor(descriptors))
        {
            Assert.Equal(FakeFileDescriptors.Console, descriptors.Stdout);
            Assert.Equal(FakeFileDescriptors.Console, descriptors.Stderr);
        }

        Assert.DoesNotContain("OpenNullDevice()", descriptors.Calls);
        Assert.Empty(descriptors.ExtraOpen);
    }

    [Fact]
    public void ACallThrowingMidway_PutsBackWhatWasRedirected_AndClosesEverything()
    {
        // Stdout has been redirected by the time redirecting stderr throws.
        var descriptors = new FakeFileDescriptors { ThrowOnReplaceOf = 2 };

        using (new ConsoleOutputSuppressor(descriptors))
        {
            Assert.Equal(FakeFileDescriptors.Console, descriptors.Stdout);
            Assert.Equal(FakeFileDescriptors.Console, descriptors.Stderr);
            Assert.Empty(descriptors.ExtraOpen);
        }

        Assert.Empty(descriptors.ExtraOpen);
    }

    [Fact]
    public void Dispose_Twice_DoesNotCloseAnythingAgain()
    {
        // By the second call the duplicates' numbers may belong to something else.
        var descriptors = new FakeFileDescriptors();
        var suppressor = new ConsoleOutputSuppressor(descriptors);
        suppressor.Dispose();
        descriptors.Calls.Clear();

        suppressor.Dispose();

        Assert.Empty(descriptors.Calls);
    }

    [Fact]
    public void UnsupportedPlatform_DoesNothing()
    {
        using var suppressor = new ConsoleOutputSuppressor(descriptors: null);
    }
}
