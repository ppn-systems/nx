// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Application;
using Nx.Install.Domain;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class MachineInstallerTests : IDisposable
{
    private readonly InstallerMachine _machine = new();
    private readonly List<InstallProgress> _reports = [];
    private readonly List<string> _deletedAtRestart = [];

    public void Dispose() => _machine.Dispose();

    [Fact]
    public async Task Install_PlacesTheNewestStableRelease_RegistersItAndLeavesNoWorkFolder()
    {
        _ = _machine.Publish("2.0.0-rc.1", prerelease: true);
        _ = _machine.Publish("1.0.0");

        await this.RunAsync(new InstallCommand(InstallOperation.Install) { DesktopShortcut = false }).ConfigureAwait(true);

        Assert.Equal(
            [_machine.Brand.InstallerExecutableFileName + "=running installer", _machine.Brand.ExecutableFileName + "=app 1.0.0"],
            _machine.InstalledFiles().Where(f => !f.StartsWith("old", StringComparison.Ordinal)).OrderByDescending(f => f.Contains("installer", StringComparison.Ordinal)));
        InstallLocations at = _machine.Locations;
        Assert.Contains($"register {_machine.Brand.Slug} 1.0.0 {at.InstallDirectory} {at.ApplicationPath} {at.InstallerPath}", _machine.Calls);
        Assert.Contains($"shortcuts {at.ApplicationPath} menu=True desktop=False", _machine.Calls);
        Assert.Contains($"stop {at.InstallDirectory} but {_machine.Brand.InstallerExecutableFileName}", _machine.Calls);
        Assert.False(Directory.Exists(at.WorkDirectory));
        Assert.Contains(_reports, static r => r is { Stage: InstallStage.Downloading, DoneBytes: > 0 });
        Assert.Equal(_reports.Select(static r => r.Stage).Distinct().Order(), _reports.Select(static r => r.Stage).Distinct());
    }

    [Fact]
    public async Task Install_OfANewerRelease_KeepsTheInstallerOfThePackage()
    {
        _ = _machine.Publish("2.0.0");

        await this.RunAsync(new InstallCommand(InstallOperation.Install)).ConfigureAwait(true);

        Assert.Equal("installer 2.0.0", await File.ReadAllTextAsync(_machine.Locations.InstallerPath).ConfigureAwait(true));
    }

    [Fact]
    public async Task Install_OfAnOlderVersionAskedFor_DoesNotTakeTheInstallerBack()
    {
        _ = _machine.Publish("2.0.0");
        _ = _machine.Publish("0.9.0");
        _machine.Installed("2.0.0");

        await this.RunAsync(new InstallCommand(InstallOperation.Install) { TargetVersion = "v0.9.0" }).ConfigureAwait(true);

        Assert.Equal("app 0.9.0", await File.ReadAllTextAsync(_machine.Locations.ApplicationPath).ConfigureAwait(true));
        Assert.Equal("running installer", await File.ReadAllTextAsync(_machine.Locations.InstallerPath).ConfigureAwait(true));
        Assert.DoesNotContain(_machine.InstalledFiles(), static f => f.StartsWith("old-only", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Download_ThatIsNotThePublishedOne_LeavesTheInstallationAsItWas()
    {
        _ = _machine.Publish("1.1.0");
        _machine.Releases[0] = _machine.Releases[0] with
        {
            Artifact = new() { Url = _machine.Releases[0].Artifact.Url, Sha256 = new string('a', 64), SizeBytes = _machine.Releases[0].Artifact.SizeBytes },
        };
        _machine.Installed();
        string[] before = _machine.InstalledFiles();

        InstallFailedException refused = await this.FailsAsync(new InstallCommand(InstallOperation.Install)).ConfigureAwait(true);

        Assert.Equal(InstallFailure.ArchiveRejected, refused.Failure);
        Assert.Equal(before, _machine.InstalledFiles());
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("longer")]
    [InlineData("missing")]
    public async Task ApplyStaged_WithAnArchiveThatIsNotThePublishedOne_IsRefused(string how)
    {
        byte[] zip = _machine.Publish("1.1.0");
        _machine.Installed();
        _machine.Related.Add("{OLD}");
        string[] before = _machine.InstalledFiles();
        string staged = Path.Combine(_machine.Root, "staged.zip");
        if (how != "missing")
        {
            byte[] other = how == "longer" ? [.. zip, 0] : [.. zip];
            other[how == "longer" ? ^1 : zip.Length / 2] ^= 1;
            await File.WriteAllBytesAsync(staged, other).ConfigureAwait(true);
        }

        InstallFailedException refused = await this.FailsAsync(Staged(staged, "1.1.0")).ConfigureAwait(true);

        Assert.Equal(InstallFailure.ArchiveRejected, refused.Failure);
        Assert.Equal(before, _machine.InstalledFiles());
        Assert.DoesNotContain("uninstall msi {OLD}", _machine.Calls);
    }

    [Fact]
    public async Task ApplyStaged_WithThePublishedArchive_UpdatesAndKeepsTheShortcuts()
    {
        string staged = Path.Combine(_machine.Root, "staged.zip");
        await File.WriteAllBytesAsync(staged, _machine.Publish("1.1.0")).ConfigureAwait(true);
        _machine.Installed();

        await this.RunAsync(Staged(staged, "1.1.0") with { WaitPid = 77 }).ConfigureAwait(true);

        Assert.Equal("app 1.1.0", await File.ReadAllTextAsync(_machine.Locations.ApplicationPath).ConfigureAwait(true));
        Assert.Contains("wait 77", _machine.Calls);
        Assert.DoesNotContain(_machine.Calls, static c => c.StartsWith("shortcuts", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ApplyStaged_ThatArrivesFromAPerUserInstallation_CreatesTheShortcuts()
    {
        string staged = Path.Combine(_machine.Root, "staged.zip");
        await File.WriteAllBytesAsync(staged, _machine.Publish("1.1.0")).ConfigureAwait(true);

        await this.RunAsync(Staged(staged, "1.1.0")).ConfigureAwait(true);

        Assert.Contains(_machine.Calls, static c => c.StartsWith("shortcuts", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ApplyStaged_WithoutAVersion_IsRefused()
    {
        string staged = Path.Combine(_machine.Root, "staged.zip");
        await File.WriteAllBytesAsync(staged, _machine.Publish("1.1.0")).ConfigureAwait(true);

        InstallFailedException refused = await this.FailsAsync(Staged(staged, version: null)).ConfigureAwait(true);

        Assert.Equal(InstallFailure.VersionNotOffered, refused.Failure);
    }

    [Theory]
    [InlineData("other.txt", "x")]
    [InlineData("../../../escaped.txt", "x")]
    public async Task Archive_WithoutTheAppOrLeavingItsFolder_LeavesTheInstallationAsItWas(string entry, string text)
    {
        // The app is there too, so that only the check of the entry refuses the one that leaves the folder.
        byte[] zip = entry == "other.txt"
            ? InstallerMachine.Zip((entry, text))
            : InstallerMachine.Zip((_machine.Brand.ExecutableFileName, "app"), (entry, text));
        _ = _machine.Publish("1.1.0");
        _machine.Releases[0] = _machine.Releases[0] with
        {
            Artifact = new()
            {
                Url = _machine.Releases[0].Artifact.Url,
                Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(zip)),
                SizeBytes = zip.Length,
            },
        };
        _machine.Archives["1.1.0"] = zip;
        _machine.Installed();
        string[] before = _machine.InstalledFiles();

        _ = await Assert.ThrowsAnyAsync<Exception>(() => this.RunAsync(new InstallCommand(InstallOperation.Install))).ConfigureAwait(true);

        Assert.Equal(before, _machine.InstalledFiles());
        Assert.Empty(Directory.GetFiles(_machine.Root, "escaped.txt", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task NewVersionThatDoesNotStart_IsReplacedByTheEarlierOneAndNotRegistered()
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        string[] before = _machine.InstalledFiles();
        List<string[]> whileStarting = [];

        InstallFailedException failed = await Assert.ThrowsAsync<InstallFailedException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            _ =>
            {
                whileStarting.Add(_machine.InstalledFiles());
                return Task.FromResult(false);
            })).ConfigureAwait(true);

        Assert.Equal(InstallFailure.DidNotStart, failed.Failure);
        Assert.Contains(_machine.Brand.ExecutableFileName + "=app 1.1.0", Assert.Single(whileStarting));
        Assert.Equal(before, _machine.InstalledFiles());
        Assert.DoesNotContain(_machine.Calls, static c => c.StartsWith("register", StringComparison.Ordinal));
        Assert.Equal(2, _machine.Calls.Count(static c => c.StartsWith("stop ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task CancelBeforeTheFilesAreTouched_ChangesNothing()
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        string[] before = _machine.InstalledFiles();
        using CancellationTokenSource cancel = new();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            tryStart: null,
            cancel.Token,
            report =>
            {
                if (report.Stage == InstallStage.Extracting)
                {
                    cancel.Cancel();
                }
            })).ConfigureAwait(true);

        Assert.Equal(before, _machine.InstalledFiles());
        Assert.DoesNotContain(_machine.Calls, static c => c.StartsWith("stop ", StringComparison.Ordinal));
        Assert.False(Directory.Exists(_machine.Locations.WorkDirectory));
    }

    [Fact]
    public async Task CancelWhileTheFilesArePlaced_IsNotTakenAnyMore()
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        using CancellationTokenSource cancel = new();

        await this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            static _ => Task.FromResult(true),
            cancel.Token,
            report =>
            {
                if (report.Stage == InstallStage.Placing)
                {
                    cancel.Cancel();
                }
            }).ConfigureAwait(true);

        Assert.Equal("app 1.1.0", await File.ReadAllTextAsync(_machine.Locations.ApplicationPath).ConfigureAwait(true));
    }

    [Fact]
    public async Task MoveThatFailsHalfway_LosesNothing()
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        _ = _machine.Write(Path.Combine(_machine.Locations.InstallDirectory, "data", "deep.bin"), "deep");
        string[] before = _machine.InstalledFiles();
        int moved = 0;

        _ = await Assert.ThrowsAsync<IOException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            moving: _ =>
            {
                if (++moved == 2)
                {
                    throw new IOException("held open");
                }
            })).ConfigureAwait(true);

        Assert.Equal(before, _machine.InstalledFiles());
        Assert.False(File.Exists(_machine.Locations.BackupMarkerPath));
        Assert.False(Directory.Exists(_machine.Locations.BackupDirectory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarlierFullMsiThatIsRemoved_IsStillThereAfterAFailure(bool msiexecFails)
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        string[] before = _machine.InstalledFiles();
        _machine.Related.Add("{OLD}");
        _machine.WhenUninstallingMsi = () =>
        {
            Directory.Delete(_machine.Locations.InstallDirectory, recursive: true);
            if (msiexecFails)
            {
                throw new InvalidOperationException("1618");
            }
        };

        _ = await Assert.ThrowsAnyAsync<Exception>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            static _ => Task.FromResult(false))).ConfigureAwait(true);

        Assert.Equal(before, _machine.InstalledFiles());
        Assert.Contains(_machine.Calls, static c => c.StartsWith("shortcuts", StringComparison.Ordinal));
        Assert.Contains(_reports, static r => r.Stage == InstallStage.RemovingEarlier);
    }

    [Fact]
    public async Task CancelWhileAnEarlierMsiIsRemoved_IsNotTaken()
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        _machine.Related.Add("{OLD}");
        using CancellationTokenSource cancel = new();
        _machine.WhenUninstallingMsi = () =>
        {
            File.Delete(_machine.Locations.ApplicationPath);
            cancel.Cancel();
        };

        await this.RunAsync(new InstallCommand(InstallOperation.Install), tryStart: null, cancel.Token).ConfigureAwait(true);

        Assert.Equal("app 1.1.0", await File.ReadAllTextAsync(_machine.Locations.ApplicationPath).ConfigureAwait(true));
    }

    [Fact]
    public async Task FileThatCannotBePutBack_KeepsTheCopy_WhichTheNextRunPutsBack()
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        string[] before = _machine.InstalledFiles();
        string copy = Path.Combine(_machine.Locations.BackupDirectory, "old-only.dll");
        FileStream? held = null;

        InstallFailedException failed = await Assert.ThrowsAsync<InstallFailedException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            _ =>
            {
                held = new FileStream(copy, FileMode.Open, FileAccess.Read, FileShare.None);
                return Task.FromResult(false);
            })).ConfigureAwait(true);

        Assert.Equal((InstallFailure.NotRestored, _machine.Locations.BackupDirectory), (failed.Failure, failed.Message));
        await held!.DisposeAsync().ConfigureAwait(true);
        Assert.True(File.Exists(copy));
        Assert.True(File.Exists(_machine.Locations.BackupMarkerPath));

        // The next run, which fails too: what it leaves is the installation of before both.
        _ = await Assert.ThrowsAsync<InstallFailedException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            static _ => Task.FromResult(false))).ConfigureAwait(true);

        Assert.Equal(before, _machine.InstalledFiles());
        Assert.False(File.Exists(_machine.Locations.BackupMarkerPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HalfAnInstallationLeftByAPowerLoss_IsPutBackByTheNextRun_AndACopyNeverFinishedIsNot(bool finished)
    {
        _ = _machine.Publish("1.1.0");
        _ = _machine.Write(_machine.Locations.ApplicationPath, "half");
        _ = _machine.Write(Path.Combine(_machine.Locations.BackupDirectory, _machine.Brand.ExecutableFileName), "app 1.0.0");
        if (finished)
        {
            _ = _machine.Write(_machine.Locations.BackupMarkerPath, string.Empty);
        }

        _ = await Assert.ThrowsAsync<InstallFailedException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            static _ => Task.FromResult(false))).ConfigureAwait(true);

        Assert.Equal(finished ? "app 1.0.0" : "half", await File.ReadAllTextAsync(_machine.Locations.ApplicationPath).ConfigureAwait(true));
    }

    [Fact]
    public async Task MarkerWithoutItsCopy_TakesNothingAway()
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        string[] before = _machine.InstalledFiles();
        _ = _machine.Write(_machine.Locations.BackupMarkerPath, string.Empty);

        _ = await Assert.ThrowsAsync<InstallFailedException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            static _ => Task.FromResult(false))).ConfigureAwait(true);

        Assert.Equal(before, _machine.InstalledFiles());
    }

    [Theory]
    [InlineData(InstallOperation.Install)]
    [InlineData(InstallOperation.Uninstall)]
    public async Task SecondRunAtTheSameTime_IsRefusedAndTouchesNothing(InstallOperation second)
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        string[] before = _machine.InstalledFiles();
        InstallFailure? refused = null;

        _ = await Assert.ThrowsAsync<InstallFailedException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            async _ =>
            {
                refused = (await this.FailsAsync(new InstallCommand(second)).ConfigureAwait(false)).Failure;
                Assert.True(Directory.Exists(_machine.Locations.BackupDirectory));
                return false;
            })).ConfigureAwait(true);

        Assert.Equal(InstallFailure.AlreadyRunning, refused);
        Assert.Equal(before, _machine.InstalledFiles());
        Assert.False(File.Exists(_machine.Locations.LockPath));
    }

    [Fact]
    public async Task OlderVersionChosenInTheInstalledInstaller_KeepsThatInstaller()
    {
        _ = _machine.Publish("0.9.0");
        _machine.Installed("2.0.0");

        await this.RunAsync(
            new InstallCommand(InstallOperation.Install) { TargetVersion = "0.9.0" },
            selfPath: _machine.Locations.InstallerPath).ConfigureAwait(true);

        Assert.Equal("installer 2.0.0", await File.ReadAllTextAsync(_machine.Locations.InstallerPath).ConfigureAwait(true));
    }

    [Fact]
    public async Task InstallerDownloadedIntoTheStagingFolder_IsNotKept()
    {
        _ = _machine.Publish("1.0.0");
        string staged = _machine.Write(
            Path.Combine(_machine.Locations.UserDataDirectory, "updates", _machine.Brand.InstallerExecutableFileName),
            "anyone could have written this");

        await this.RunAsync(new InstallCommand(InstallOperation.Install), selfPath: staged).ConfigureAwait(true);

        Assert.Equal("installer 1.0.0", await File.ReadAllTextAsync(_machine.Locations.InstallerPath).ConfigureAwait(true));
    }

    [Fact]
    public async Task Uninstall_WhenWindowsInstallerFails_LeavesTheEntryAndTheInstaller()
    {
        _machine.Installed();
        _machine.Related.Add("{SETUP}");
        _machine.WhenUninstallingMsi = static () => throw new InvalidOperationException("1618");

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Uninstall),
            selfPath: _machine.Locations.InstallerPath)).ConfigureAwait(true);

        Assert.True(File.Exists(_machine.Locations.InstallerPath));
        Assert.DoesNotContain(_machine.Calls, static c => c.StartsWith("remove ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Install_RemovesAnEarlierFullMsiOfTheBrandButNotTheOneThatPlacedTheInstaller()
    {
        _ = _machine.Publish("1.0.0");
        _machine.Related.AddRange(["{OLD}", "{SETUP}"]);
        _machine.SetupProduct = "{setup}";

        await this.RunAsync(new InstallCommand(InstallOperation.Install)).ConfigureAwait(true);

        Assert.Contains($"related {MsiIdentity.UpgradeCode(_machine.Brand.Slug)}", _machine.Calls);
        Assert.Equal(["uninstall msi {OLD}", "register", "uninstall msi {SETUP}"], this.RemovalsAndRegistration());
    }

    // The MSI is a 32-bit package, so a 64-bit installer finds its code in the other view only.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Install_KeepsTheMsiWhoseCodeIsInEitherRegistryView(bool otherView)
    {
        _ = _machine.Publish("1.0.0");
        _machine.Related.AddRange(["{OLD}", "{SETUP}"]);
        _machine.SetupProduct = otherView ? null : "{SETUP}";
        _machine.OtherViewSetupProduct = otherView ? "{SETUP}" : null;

        await this.RunAsync(new InstallCommand(InstallOperation.Install)).ConfigureAwait(true);

        Assert.Equal(["uninstall msi {OLD}", "register", "uninstall msi {SETUP}"], this.RemovalsAndRegistration());
    }

    [Theory]
    [InlineData(InstallOperation.Install)]
    [InlineData(InstallOperation.ApplyStaged)]
    public async Task Success_RemovesTheMsiAndItsSetupFolders_AfterTheAppIsRegistered(InstallOperation operation)
    {
        string staged = Path.Combine(_machine.Root, "staged.zip");
        await File.WriteAllBytesAsync(staged, _machine.Publish("1.1.0")).ConfigureAwait(true);
        this.PlacedByTheMsi();
        _machine.Related.Add("{ANOTHER}");
        _machine.SetupProduct = "{SETUP}";
        _machine.OtherViewSetupProduct = "{ANOTHER}";

        await this.RunAsync(operation == InstallOperation.Install ? new InstallCommand(operation) : Staged(staged, "1.1.0")).ConfigureAwait(true);

        Assert.Equal(["register", "uninstall msi {SETUP}", "uninstall msi {ANOTHER}"], this.RemovalsAndRegistration());
        Assert.False(Directory.Exists(_machine.Locations.SetupDirectory));
        Assert.False(Directory.Exists(_machine.Locations.OtherSetupDirectory));
        Assert.True(File.Exists(_machine.Locations.InstallerPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCancelledRun_KeepsTheMsiAndItsSetupFolder(bool cancelled)
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        this.PlacedByTheMsi();
        using CancellationTokenSource cancel = new();

        _ = await Assert.ThrowsAnyAsync<Exception>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            static _ => Task.FromResult(false),
            cancel.Token,
            report =>
            {
                if (cancelled && report.Stage == InstallStage.Extracting)
                {
                    cancel.Cancel();
                }
            },
            selfPath: _machine.Locations.SetupInstallerPath)).ConfigureAwait(true);

        Assert.DoesNotContain(_machine.Calls, static c => c.StartsWith("uninstall msi", StringComparison.Ordinal));
        Assert.True(File.Exists(_machine.Locations.SetupInstallerPath));
    }

    [Fact]
    public async Task WithoutAnInstallerBesideTheApp_TheMsiStays()
    {
        byte[] zip = InstallerMachine.Zip((_machine.Brand.ExecutableFileName, "app"));
        _ = _machine.Publish("1.1.0");
        _machine.Releases[0] = _machine.Releases[0] with
        {
            Artifact = new()
            {
                Url = _machine.Releases[0].Artifact.Url,
                Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(zip)),
                SizeBytes = zip.Length,
            },
        };
        _machine.Archives["1.1.0"] = zip;
        this.PlacedByTheMsi();

        // A download in the staging folder is not kept, and this archive brings no installer of its own.
        string staged = _machine.Write(
            Path.Combine(_machine.Locations.UserDataDirectory, "updates", _machine.Brand.InstallerExecutableFileName), "download");
        await this.RunAsync(new InstallCommand(InstallOperation.Install), selfPath: staged).ConfigureAwait(true);

        Assert.False(File.Exists(_machine.Locations.InstallerPath));
        Assert.DoesNotContain(_machine.Calls, static c => c.StartsWith("uninstall msi", StringComparison.Ordinal));
        Assert.True(File.Exists(_machine.Locations.SetupInstallerPath));
    }

    [Fact]
    public async Task WindowsInstallerThatFailsAfterTheInstallation_LeavesItASuccess()
    {
        _ = _machine.Publish("1.1.0");
        this.PlacedByTheMsi();
        _machine.WhenUninstallingMsi = static () => throw new InvalidOperationException("1618");

        await this.RunAsync(new InstallCommand(InstallOperation.Install)).ConfigureAwait(true);

        Assert.Equal("app 1.1.0", await File.ReadAllTextAsync(_machine.Locations.ApplicationPath).ConfigureAwait(true));
        Assert.Contains("uninstall msi {SETUP}", _machine.Calls);
        Assert.False(Directory.Exists(_machine.Locations.WorkDirectory));
    }

    [Theory]
    [InlineData(InstallOperation.Install)]
    [InlineData(InstallOperation.Uninstall)]
    public async Task InstallerOfTheSetupFolder_LeavesProgramFilesBeforeWindowsInstallerRemovesIt(InstallOperation operation)
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        this.PlacedByTheMsi();
        string self = _machine.Locations.OtherSetupInstallerPath!;
        bool? stillThere = null;
        _machine.WhenUninstallingMsi = () => stillThere = File.Exists(self);

        await this.RunAsync(new InstallCommand(operation), selfPath: self).ConfigureAwait(true);

        Assert.False(stillThere);
        this.AssertParked("msi installer");
    }

    [Theory]
    [InlineData(InstallOperation.Install)]
    [InlineData(InstallOperation.Uninstall)]
    public async Task RunningImageInTheAppsFolder_IsParked_AndNoWorkFolderStays(InstallOperation operation)
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();

        await this.RunAsync(new InstallCommand(operation), selfPath: _machine.Locations.InstallerPath).ConfigureAwait(true);

        this.AssertParked("installer 1.0.0");
        Assert.False(Directory.Exists(_machine.Locations.WorkDirectory));
    }

    // Another volume: the move throws, or copies and leaves the running program where it is.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImageThatCannotBeParked_GoesToTheWorkFolder(bool copies)
    {
        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        List<string> moved = [];

        await this.RunAsync(
            new InstallCommand(InstallOperation.Uninstall),
            selfPath: _machine.Locations.InstallerPath,
            moveImage: (from, to) =>
            {
                if (to.StartsWith(_machine.Locations.ParkingDirectory!, StringComparison.Ordinal))
                {
                    if (!copies)
                    {
                        throw new IOException("another volume");
                    }

                    File.Copy(from, to);
                    return;
                }

                File.Move(from, to);
                moved.Add(to);
            }).ConfigureAwait(true);

        Assert.StartsWith(_machine.Locations.WorkDirectory, Assert.Single(moved), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(_machine.Locations.ParkingDirectory!));
        Assert.Empty(_deletedAtRestart);
    }

    // Only Windows refuses to delete a program that runs, so only there is something left for the restart.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunningProgram_IsDeletedAtTheRestart_WhereverItCouldBeMoved(bool parked)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        _ = _machine.Publish("1.1.0");
        _machine.Installed();
        string self = _machine.Locations.InstallerPath;
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), self, overwrite: true);
        using Process running = Process.Start(new ProcessStartInfo(self, "/d /c pause")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        try
        {
            await this.RunAsync(
                new InstallCommand(InstallOperation.Install),
                selfPath: self,
                moveImage: (from, to) =>
                {
                    if (!parked && to.StartsWith(_machine.Locations.ParkingDirectory!, StringComparison.Ordinal))
                    {
                        throw new IOException("another volume");
                    }

                    File.Move(from, to);
                }).ConfigureAwait(true);

            string root = parked ? _machine.Locations.ParkingDirectory! : _machine.Locations.WorkDirectory;
            Assert.Contains(_deletedAtRestart, p => p.StartsWith(root, StringComparison.Ordinal) && p.EndsWith(".exe", StringComparison.Ordinal));
            Assert.Equal(!parked, Directory.Exists(_machine.Locations.WorkDirectory));
        }
        finally
        {
            running.Kill();
            await running.WaitForExitAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Uninstall_RemovesBothFoldersEveryEntryAndTheMsi_AndLeavesTheData()
    {
        _machine.Installed();
        _ = _machine.Write(_machine.Locations.SetupInstallerPath, "msi installer");
        _ = _machine.Write(_machine.Locations.OtherSetupInstallerPath!, "msi installer");
        string data = _machine.Write(Path.Combine(_machine.Locations.UserDataDirectory, "chat.db"), "data");
        _machine.Related.Add("{SETUP}");
        _machine.SetupProduct = "{SETUP}";
        string self = _machine.Locations.InstallerPath;
        bool? stillThereForWindowsInstaller = null;
        _machine.WhenUninstallingMsi = () => stillThereForWindowsInstaller = File.Exists(self);

        await this.RunAsync(new InstallCommand(InstallOperation.Uninstall), selfPath: self).ConfigureAwait(true);

        Assert.True(stillThereForWindowsInstaller);
        Assert.Equal($"remove machine entry {_machine.Brand.Slug}", _machine.Calls[^1]);
        _ = Assert.Single(_machine.Calls, static c => c.StartsWith("remove machine entry", StringComparison.Ordinal));
        Assert.False(Directory.Exists(_machine.Locations.InstallDirectory));
        Assert.False(Directory.Exists(_machine.Locations.SetupDirectory));
        Assert.False(Directory.Exists(_machine.Locations.OtherSetupDirectory));
        Assert.False(Directory.Exists(_machine.Locations.WorkDirectory));
        Assert.True(File.Exists(data));
        Assert.Contains("remove shortcuts allUsers=True", _machine.Calls);
        Assert.Contains($"remove machine entry {_machine.Brand.Slug}", _machine.Calls);
        Assert.Contains("uninstall msi {SETUP}", _machine.Calls);
    }

    // What the MSI leaves: its product and the installer in the setup folder of either Program Files.
    private void PlacedByTheMsi()
    {
        _ = _machine.Write(_machine.Locations.SetupInstallerPath, "msi installer");
        _ = _machine.Write(_machine.Locations.OtherSetupInstallerPath!, "msi installer");
        _machine.Related.Add("{SETUP}");
        _machine.SetupProduct = "{SETUP}";
    }

    private List<string> RemovalsAndRegistration() =>
        [.. _machine.Calls
            .Where(static c => c.StartsWith("uninstall msi", StringComparison.Ordinal) || c.StartsWith("register", StringComparison.Ordinal))
            .Select(static c => c.StartsWith("register", StringComparison.Ordinal) ? "register" : c)];

    private void AssertParked(string image)
    {
        string parked = Assert.Single(Directory.GetFiles(_machine.Locations.ParkingDirectory!, "*", SearchOption.AllDirectories));
        Assert.Equal(image, File.ReadAllText(parked));
        Assert.Equal([parked, Path.GetDirectoryName(parked)!], _deletedAtRestart);
    }

    private static InstallCommand Staged(string path, string? version) =>
        new(InstallOperation.ApplyStaged) { StagedZipPath = path, TargetVersion = version };

    private async Task<InstallFailedException> FailsAsync(InstallCommand command) =>
        await Assert.ThrowsAsync<InstallFailedException>(() => this.RunAsync(command)).ConfigureAwait(false);

    private async Task RunAsync(
        InstallCommand command,
        Func<CancellationToken, Task<bool>>? tryStart = null,
        CancellationToken cancellationToken = default,
        Action<InstallProgress>? onReport = null,
        string? selfPath = null,
        Action<string>? moving = null,
        Action<string, string>? moveImage = null)
    {
        using ArchiveHandler handler = new(_machine);
        using HttpClient client = new(handler);
        MachineInstaller installer = new(
            _machine.Brand,
            _machine.Locations,
            _machine,
            client,
            _machine,
            _machine,
            _machine,
            _machine,
            _deletedAtRestart.Add,
            selfPath ?? _machine.Write("Downloads/setup.exe", "running installer"))
        {
            Moving = moving ?? (static _ => { }),
            MoveImage = moveImage ?? File.Move,
        };
        await installer.RunAsync(command, new Recorder(_reports, onReport), tryStart, cancellationToken).ConfigureAwait(false);
    }

    private sealed class Recorder(List<InstallProgress> reports, Action<InstallProgress>? onReport) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress value)
        {
            reports.Add(value);
            onReport?.Invoke(value);
        }
    }

    private sealed class ArchiveHandler(InstallerMachine machine) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string version = Path.GetFileNameWithoutExtension(request.RequestUri!.AbsolutePath);
            using ArtifactServer server = new(machine.Archives[version]);
            using HttpMessageInvoker invoker = new(server, disposeHandler: false);
            return await invoker.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
    }
}
