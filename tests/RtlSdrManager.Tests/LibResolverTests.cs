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
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using RtlSdrManager.Interop;
using RtlSdrManager.Tests.Fakes;
using Xunit;

namespace RtlSdrManager.Tests;

/// <summary>
/// How the native library is found: the environment variable, the runtime's own search, and
/// each platform's install locations. Every platform's decisions run here on any platform.
/// </summary>
public class LibResolverTests
{
    // Absolute on every platform: the resolver resolves the configured path before using it,
    // and on Windows a rooted path without a drive letter resolves to one on the current drive.
    private static readonly string Configured = Path.GetFullPath("/builds/fixed.dylib");

    private static readonly IntPtr ConfiguredHandle = new(0x1001);
    private static readonly IntPtr DefaultHandle = new(0x2002);
    private static readonly IntPtr FallbackHandle = new(0x3003);

    private static IntPtr Resolve(FakeNativeLibraryLoader loader, OSPlatform? platform, string library = "librtlsdr") =>
        LibResolver.Resolve(library, typeof(LibResolver).Assembly, null, platform, loader);

    #region The environment variable

    [Fact]
    public void ConfiguredPath_ThatLoads_IsUsed_AndNothingElseIsTried()
    {
        var loader = new FakeNativeLibraryLoader { LibraryPathVariable = Configured, DefaultHandle = DefaultHandle };
        loader.ExistingFiles.Add(Configured);
        loader.Loadable[Configured] = ConfiguredHandle;

        Assert.Equal(ConfiguredHandle, Resolve(loader, OSPlatform.OSX));
        Assert.Equal([Configured], loader.LoadAttempts);
        Assert.Empty(loader.Freed);
    }

    [Fact]
    public void ConfiguredPath_ThatDoesNotExist_Fails_InsteadOfFallingBack()
    {
        // It used to fall through to the installed library silently, so a run meant for one
        // build quietly measured another.
        var loader = new FakeNativeLibraryLoader { LibraryPathVariable = Configured, DefaultHandle = DefaultHandle };

        var exception = Assert.Throws<DllNotFoundException>(() => Resolve(loader, OSPlatform.OSX));

        TestDevices.AssertMessageContains(exception, $"RTLSDR_LIBRARY_PATH is set to '{Configured}'",
            "there is no file there", "unset the variable");
        Assert.Empty(loader.LoadAttempts);
    }

    [Fact]
    public void ConfiguredPath_ThatDoesNotLoad_Fails_WithTheReason()
    {
        var loader = new FakeNativeLibraryLoader { LibraryPathVariable = Configured, DefaultHandle = DefaultHandle };
        loader.ExistingFiles.Add(Configured);

        var exception = Assert.Throws<DllNotFoundException>(() => Resolve(loader, OSPlatform.OSX));

        TestDevices.AssertMessageContains(exception, "could not be loaded as librtlsdr",
            "dlopen failed: not a mach-o file.", "unset the variable");
        Assert.Same(loader.LoadFailure, exception.InnerException);
        Assert.Equal([Configured], loader.LoadAttempts);
    }

    [Fact]
    public void ConfiguredPath_ThatIsNotAValidImage_Fails_WithTheReason()
    {
        var invalid = new BadImageFormatException("wrong architecture");
        var loader = new FakeNativeLibraryLoader { LibraryPathVariable = Configured, LoadFailure = invalid };
        loader.ExistingFiles.Add(Configured);

        var exception = Assert.Throws<DllNotFoundException>(() => Resolve(loader, OSPlatform.Linux));

        TestDevices.AssertMessageContains(exception, "wrong architecture");
        Assert.Same(invalid, exception.InnerException);
    }

    [Fact]
    public void RelativeConfiguredPath_IsResolvedAgainstTheCurrentDirectory()
    {
        // A bare name would otherwise pass the existence check here and then be searched for
        // by the system loader, which finds the installed copy instead.
        string fullPath = Path.GetFullPath("librtlsdr.so");
        var loader = new FakeNativeLibraryLoader { LibraryPathVariable = "librtlsdr.so" };
        loader.ExistingFiles.Add(fullPath);
        loader.Loadable[fullPath] = ConfiguredHandle;

        Assert.Equal(ConfiguredHandle, Resolve(loader, OSPlatform.Linux));
        Assert.Equal([fullPath], loader.LoadAttempts);
    }

    [Fact]
    public void RelativeConfiguredPath_ThatDoesNotExist_NamesWhereItLooked()
    {
        var loader = new FakeNativeLibraryLoader { LibraryPathVariable = "librtlsdr.so" };

        var exception = Assert.Throws<DllNotFoundException>(() => Resolve(loader, OSPlatform.Linux));

        TestDevices.AssertMessageContains(exception, $"which resolves to '{Path.GetFullPath("librtlsdr.so")}'");
    }

    [Fact]
    public void ConfiguredPath_ThatIsAnotherLibrary_Fails_AndIsReleased()
    {
        // Pointing it at, say, the USB library used to load fine and then fail on the first
        // call with a missing entry point, far from the cause.
        var loader = new FakeNativeLibraryLoader { LibraryPathVariable = Configured };
        loader.ExistingFiles.Add(Configured);
        loader.Loadable[Configured] = ConfiguredHandle;
        loader.ForeignLibraries.Add(ConfiguredHandle);

        var exception = Assert.Throws<DllNotFoundException>(() => Resolve(loader, OSPlatform.OSX));

        TestDevices.AssertMessageContains(exception, "is not librtlsdr", "rtlsdr_get_device_count");
        Assert.Equal([ConfiguredHandle], loader.Freed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void UnsetEmptyOrBlankVariable_IsIgnored(string? value)
    {
        var loader = new FakeNativeLibraryLoader { LibraryPathVariable = value, DefaultHandle = DefaultHandle };

        Assert.Equal(DefaultHandle, Resolve(loader, OSPlatform.OSX));
        Assert.Equal(["default"], loader.LoadAttempts);
    }

    #endregion

    #region Resolving once

    [Fact]
    public void Resolver_LoadsTheLibraryOnce_ForEveryNativeFunction()
    {
        // The runtime asks again for each native function. Resolving afresh would re-read the
        // variable and re-resolve a relative path against the current directory each time.
        var loader = new FakeNativeLibraryLoader { DefaultHandle = DefaultHandle };
        var resolver = new LibResolver.OnceResolver(OSPlatform.OSX, loader);

        Assert.Equal(DefaultHandle, resolver.Resolve("librtlsdr", typeof(LibResolver).Assembly, null));
        Assert.Equal(DefaultHandle, resolver.Resolve("librtlsdr", typeof(LibResolver).Assembly, null));

        Assert.Equal(["default"], loader.LoadAttempts);
    }

    [Fact]
    public void Resolver_DoesNotRememberAFailure()
    {
        var loader = new FakeNativeLibraryLoader { LibraryPathVariable = Configured };
        var resolver = new LibResolver.OnceResolver(OSPlatform.OSX, loader);
        Assert.Throws<DllNotFoundException>(
            () => resolver.Resolve("librtlsdr", typeof(LibResolver).Assembly, null));

        loader.ExistingFiles.Add(Configured);
        loader.Loadable[Configured] = ConfiguredHandle;

        Assert.Equal(ConfiguredHandle, resolver.Resolve("librtlsdr", typeof(LibResolver).Assembly, null));
    }

    [Fact]
    public void Resolver_NeverAnswersAnotherLibraryWithTheCachedOne()
    {
        var loader = new FakeNativeLibraryLoader { DefaultHandle = DefaultHandle };
        var resolver = new LibResolver.OnceResolver(OSPlatform.OSX, loader);
        resolver.Resolve("librtlsdr", typeof(LibResolver).Assembly, null);

        Assert.Equal(IntPtr.Zero, resolver.Resolve("libc", typeof(LibResolver).Assembly, null));
    }

    #endregion

    #region Standard resolution and the install locations

    [Fact]
    public void OtherLibraries_AreLeftToTheRuntime()
    {
        var loader = new FakeNativeLibraryLoader { LibraryPathVariable = Configured };

        Assert.Equal(IntPtr.Zero, Resolve(loader, OSPlatform.OSX, library: "libc"));
        Assert.Empty(loader.LoadAttempts);
    }

    [Fact]
    public void StandardResolution_ComesBeforeTheInstallLocations()
    {
        var loader = new FakeNativeLibraryLoader { DefaultHandle = DefaultHandle };
        loader.ExistingFiles.Add("/opt/homebrew/lib/librtlsdr.dylib");
        loader.Loadable["/opt/homebrew/lib/librtlsdr.dylib"] = FallbackHandle;

        Assert.Equal(DefaultHandle, Resolve(loader, OSPlatform.OSX));
        Assert.Equal(["default"], loader.LoadAttempts);
    }

    [Fact]
    public void InstallLocations_AreTriedInOrder_AndTheFirstThatLoadsWins()
    {
        var loader = new FakeNativeLibraryLoader();
        loader.ExistingFiles.UnionWith(["/opt/homebrew/lib/librtlsdr.0.dylib", "/usr/local/lib/librtlsdr.dylib"]);
        loader.Loadable["/usr/local/lib/librtlsdr.dylib"] = FallbackHandle;

        Assert.Equal(FallbackHandle, Resolve(loader, OSPlatform.OSX));

        // Missing files are skipped without an attempt; the existing one that fails to load is
        // tried and passed over.
        Assert.Equal(["default", "/opt/homebrew/lib/librtlsdr.0.dylib", "/usr/local/lib/librtlsdr.dylib"],
            loader.LoadAttempts);
    }

    [Fact]
    public void OnWindows_BareNamesAreTried_WithoutCheckingForAFile()
    {
        var loader = new FakeNativeLibraryLoader();
        loader.Loadable["librtlsdr.dll"] = FallbackHandle;

        Assert.Equal(FallbackHandle, Resolve(loader, OSPlatform.Windows));
        Assert.Equal(["default", "rtlsdr.dll", "librtlsdr.dll"], loader.LoadAttempts);
    }

    [Fact]
    public void OnLinux_ASystemWithOnlySoname2_FindsIt()
    {
        // Ubuntu 24.04 and Fedora install the runtime library only under this name; without a
        // development package the standard resolution finds nothing.
        const string Soname2 = "/usr/lib/aarch64-linux-gnu/librtlsdr.so.2";
        var loader = new FakeNativeLibraryLoader();
        loader.ExistingFiles.Add(Soname2);
        loader.Loadable[Soname2] = FallbackHandle;

        Assert.Equal(FallbackHandle, Resolve(loader, OSPlatform.Linux));
        Assert.Equal(["default", Soname2], loader.LoadAttempts);
    }

    [Fact]
    public void NothingFound_ReturnsZero_SoTheRuntimeReportsItMissing()
    {
        var loader = new FakeNativeLibraryLoader();

        Assert.Equal(IntPtr.Zero, Resolve(loader, OSPlatform.Linux));
    }

    [Fact]
    public void UnknownPlatform_TriesOnlyTheStandardResolution()
    {
        var loader = new FakeNativeLibraryLoader();

        Assert.Equal(IntPtr.Zero, Resolve(loader, OSPlatform.FreeBSD));
        Assert.Equal(IntPtr.Zero, Resolve(loader, platform: null));
        Assert.Equal(["default", "default"], loader.LoadAttempts);
    }

    #endregion

    #region The install locations per platform

    [Fact]
    public void MacOsLocations_CoverHomebrewOnBothArchitectures()
    {
        LibResolver.FallbackLocations locations = LibResolver.GetFallbackLocations(OSPlatform.OSX);

        Assert.True(locations.MustExist);
        Assert.Equal(
        [
            "/opt/homebrew/lib/librtlsdr.dylib", "/opt/homebrew/lib/librtlsdr.0.dylib",
            "/usr/local/lib/librtlsdr.dylib", "/usr/local/lib/librtlsdr.0.dylib"
        ], locations.Paths);
    }

    [Fact]
    public void LinuxLocations_CoverTheCommonDistributionLayouts()
    {
        LibResolver.FallbackLocations locations = LibResolver.GetFallbackLocations(OSPlatform.Linux);

        Assert.True(locations.MustExist);
        Assert.Equal(24, locations.Paths.Count);
        Assert.Equal("/usr/lib/librtlsdr.so", locations.Paths[0]);
        Assert.Contains("/usr/lib/x86_64-linux-gnu/librtlsdr.so.0", locations.Paths);
        Assert.Contains("/usr/lib/aarch64-linux-gnu/librtlsdr.so.0", locations.Paths);
        Assert.Contains("/usr/lib/arm-linux-gnueabihf/librtlsdr.so.0", locations.Paths);
        Assert.Contains("/usr/lib/x86_64-linux-gnu/librtlsdr.so.2", locations.Paths);
        Assert.Contains("/usr/lib/aarch64-linux-gnu/librtlsdr.so.2", locations.Paths);
        Assert.Contains("/usr/lib/arm-linux-gnueabihf/librtlsdr.so.2", locations.Paths);
        Assert.All(locations.Paths, path => Assert.StartsWith("/", path, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/usr/lib")]
    [InlineData("/usr/local/lib")]
    [InlineData("/usr/lib64")]
    [InlineData("/usr/lib/x86_64-linux-gnu")]
    [InlineData("/usr/lib/aarch64-linux-gnu")]
    [InlineData("/usr/lib/arm-linux-gnueabihf")]
    [InlineData("/lib")]
    [InlineData("/usr/local/lib64")]
    public void LinuxLocations_TryTheUsualNamesBeforeSoname2_InEachDirectory(string directory)
    {
        // A system with more than one of these names resolves to the same file it did before
        // librtlsdr.so.2 was added.
        IReadOnlyList<string> paths = LibResolver.GetFallbackLocations(OSPlatform.Linux).Paths;

        int unversioned = IndexOf(paths, $"{directory}/librtlsdr.so");
        int soname0 = IndexOf(paths, $"{directory}/librtlsdr.so.0");
        int soname2 = IndexOf(paths, $"{directory}/librtlsdr.so.2");

        Assert.True(unversioned < soname0, $"{directory}: librtlsdr.so must come before librtlsdr.so.0");
        Assert.True(soname0 < soname2, $"{directory}: librtlsdr.so.0 must come before librtlsdr.so.2");

        static int IndexOf(IReadOnlyList<string> paths, string path)
        {
            for (int i = 0; i < paths.Count; i++)
            {
                if (paths[i] == path)
                {
                    return i;
                }
            }

            Assert.Fail($"{path} is not among the Linux install locations");
            return -1;
        }
    }

    [Fact]
    public void WindowsLocations_AreBareNamesThenProgramFiles()
    {
        LibResolver.FallbackLocations locations = LibResolver.GetFallbackLocations(OSPlatform.Windows);

        Assert.False(locations.MustExist);
        Assert.Equal(
        [
            "rtlsdr.dll",
            "librtlsdr.dll",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "rtl-sdr", "rtlsdr.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "rtl-sdr", "rtlsdr.dll")
        ], locations.Paths);
    }

    #endregion
}
