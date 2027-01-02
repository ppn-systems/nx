// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Releases;
using Nx.Releases.Branding;
using Nx.Shell.Updates;
using Nx.UI.Core.Updates;
using Nx.UI.Tests.Fixtures.Disk;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class DesktopAppUpdateServiceTests : IDisposable
{
    private readonly ReleaseChannel _channel = new();
    private readonly HttpClient _client;
    private readonly DesktopAppUpdateService _service;
    private readonly List<AppUpdateSnapshot> _snapshots = [];
    private readonly TempFolder _temp = new("nx-updates-");

    public DesktopAppUpdateServiceTests()
    {
        _client = new HttpClient(_channel);
        _service = new DesktopAppUpdateService(httpClient: _client, stagingDirOverride: _temp.Path);
        _service.SnapshotChanged += _snapshots.Add;
    }

    public void Dispose()
    {
        _client.Dispose();
        _channel.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task FailedCheck_IsShownOnlyToWhoAsked()
    {
        _channel.ManifestJson = "{}";

        await this.CheckAsync(userInitiated: false).ConfigureAwait(true);
        Assert.Equal(AppUpdateStatus.Idle, _service.Current.Status);
        Assert.Null(_service.Current.ErrorMessage);

        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        Assert.Equal(AppUpdateStatus.Failed, _service.Current.Status);
        Assert.Contains("schemaVersion", _service.Current.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnreachableChannel_FailsWithItsReasonAndABackgroundCheckKeepsTheOffer()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        _channel.ManifestJson = null;

        await this.CheckAsync(userInitiated: false).ConfigureAwait(true);
        Assert.Equal(AppUpdateStatus.Available, _service.Current.Status);

        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        Assert.Equal(AppUpdateStatus.Failed, _service.Current.Status);
        Assert.Contains("503", _service.Current.ErrorMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, AppUpdateStatus.UpToDate)]
    [InlineData(false, false, AppUpdateStatus.Idle)]
    [InlineData(true, true, AppUpdateStatus.Failed)]
    public async Task NewestReleaseWithoutThisBrand_IsNoFailureUnlessTheServerRefusesTheApp(bool userInitiated, bool refused, AppUpdateStatus expected)
    {
        _channel.ManifestMissing = true;
        if (refused)
        {
            _service.NotifyProtocolVersionMismatch();
        }

        await this.CheckAsync(userInitiated).ConfigureAwait(true);

        Assert.Equal(expected, _service.Current.Status);
        Assert.Equal(refused, _service.Current.ErrorMessage is not null);
    }

    [Fact]
    public async Task ReleaseThatIsNotNewer_IsUpToDate()
    {
        _channel.Publish("0.0.0");

        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.UpToDate, _service.Current.Status);
        Assert.Equal(OperatingSystem.IsWindows(), _service.Current.CanAutoInstall);
    }

    [Fact]
    public async Task Download_ReportsProgressAndANewerReleaseDropsTheStagedOne()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        _snapshots.Clear();

        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Contains(_snapshots, static s => s.Status == AppUpdateStatus.Downloading && s.DownloadProgress is > 0 and < 1);
        Assert.Equal(AppUpdateStatus.ReadyToInstall, _service.Current.Status);

        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        Assert.Equal(AppUpdateStatus.ReadyToInstall, _service.Current.Status);

        _channel.Publish("100.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        Assert.Equal(AppUpdateStatus.Available, _service.Current.Status);
        Assert.Equal("100.0.0", _service.Current.AvailableVersion);
    }

    [Fact]
    public async Task Download_KeepsOnlyTheNewArchiveInTheStagingFolder()
    {
        _ = Directory.CreateDirectory(_temp.Path);
        await File.WriteAllTextAsync(_temp.File("earlier.zip"), "old").ConfigureAwait(true);
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);

        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);

        string staged = Assert.Single(Directory.GetFiles(_temp.Path));
        Assert.Equal(ReleaseChannel.Archive, await File.ReadAllBytesAsync(staged).ConfigureAwait(true));
    }

    [Fact]
    public void ApplyCommand_IsWhatTheInstallerReads_AndNamesNoInstallFolder()
    {
        ProcessStartInfo start = DesktopAppUpdateService.BuildApplyStartInfo("setup.exe", "/data/my updates/a.zip", 42, "99.0.0");

        Assert.Equal(
            "--apply-staged --staged-zip \"/data/my updates/a.zip\" --wait-pid 42 --version \"99.0.0\"",
            start.Arguments);
        Assert.Equal(Environment.SystemDirectory, start.WorkingDirectory);
        Assert.Equal("setup.exe", start.FileName);
    }

    [Fact]
    public async Task DownloadThatDoesNotVerify_Fails()
    {
        _channel.Publish("99.0.0", sha256: new string('a', 64));
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);

        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.Failed, _service.Current.Status);
        Assert.Contains("SHA-256", _service.Current.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherWireVersion_MakesTheOfferMandatory()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        Assert.False(_service.Current.IsMandatory);

        _service.NotifyProtocolVersionMismatch();

        Assert.True(_service.Current.IsMandatory);
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        Assert.True(_service.Current.IsMandatory);
    }

    [Fact]
    public async Task AnotherWireVersionBeforeAnyCheck_ChecksAtOnce()
    {
        _channel.Publish("99.0.0");
        TaskCompletionSource<AppUpdateSnapshot> offered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _service.SnapshotChanged += snapshot =>
        {
            if (snapshot.Status == AppUpdateStatus.Available)
            {
                _ = offered.TrySetResult(snapshot);
            }
        };

        _service.NotifyProtocolVersionMismatch();

        AppUpdateSnapshot found = await offered.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        Assert.True(found.IsMandatory);
    }

    [Fact]
    public async Task CheckDuringADownload_DoesNothingSoThatNoSecondDownloadStarts()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        _snapshots.Clear();
        Task? check = null;
        _service.SnapshotChanged += snapshot =>
        {
            if (snapshot.Status == AppUpdateStatus.Downloading)
            {
                check ??= this.CheckAsync(userInitiated: true);
            }
        };

        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);
        await check!.ConfigureAwait(true);

        // The check that offered it and the press's own question; the check during the download asked nothing.
        Assert.Equal(2, _channel.ManifestRequests);
        Assert.DoesNotContain(_snapshots, static s => s.Status == AppUpdateStatus.Checking);
    }

    [Fact]
    public async Task AnotherWireVersionWithAReleaseReadyToInstall_MakesItMandatoryWithoutAskingTheChannel()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);
        _channel.ManifestJson = null;

        _service.NotifyProtocolVersionMismatch();

        Assert.Equal(AppUpdateStatus.ReadyToInstall, _service.Current.Status);
        Assert.True(_service.Current.IsMandatory);
        Assert.Equal(2, _channel.ManifestRequests);
    }

    [Fact]
    public async Task CancelledCheck_IsNotReportedAsAFailure()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _service.CheckForUpdatesAsync(userInitiated: true, cancelled.Token)).ConfigureAwait(true);

        Assert.NotEqual(AppUpdateStatus.Failed, _service.Current.Status);
    }

    [Fact]
    public async Task CancelledDownload_IsNotReportedAsAFailure()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _service.DownloadUpdateAsync(cancelled.Token)).ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.Available, _service.Current.Status);
    }

    [Theory]
    [InlineData(true, AppUpdateStatus.Failed)]
    [InlineData(false, AppUpdateStatus.Idle)]
    public async Task ChannelThatTimesOut_EndsLikeAnyFailedCheck(bool userInitiated, AppUpdateStatus expected)
    {
        _channel.BeforeManifest = static () => Task.FromException(new TaskCanceledException("The request timed out."));

        await this.CheckAsync(userInitiated).ConfigureAwait(true);

        Assert.Equal(expected, _service.Current.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledCheck_PutsTheEarlierStateBack(bool mismatchWhileChecking)
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        AppUpdateSnapshot offered = _service.Current;
        using CancellationTokenSource cancelled = new();
        _channel.BeforeManifest = async () =>
        {
            if (mismatchWhileChecking)
            {
                _service.NotifyProtocolVersionMismatch();
            }

            await cancelled.CancelAsync().ConfigureAwait(false);
            cancelled.Token.ThrowIfCancellationRequested();
        };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _service.CheckForUpdatesAsync(userInitiated: true, cancelled.Token)).ConfigureAwait(true);

        Assert.Equal(offered with { IsMandatory = mismatchWhileChecking }, _service.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckThatFinishesAfterADownload_LeavesItReadyToInstall(bool nowBelowMinimum)
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        _channel.BeforeManifest = async () =>
        {
            await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(false);
            _channel.Publish("99.0.0", minimum: nowBelowMinimum ? "99.0.0" : null);
        };

        await this.CheckAsync(userInitiated: false).ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.ReadyToInstall, _service.Current.Status);
        Assert.Equal(nowBelowMinimum, _service.Current.IsMandatory);
    }

    [Fact]
    public async Task CheckThatFinishesDuringADownload_LeavesItDownloading()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        TaskCompletionSource archive = new();
        _channel.ArchiveHeld = archive.Task;
        Task? download = null;
        _channel.BeforeManifest = () =>
        {
            download = _service.DownloadUpdateAsync(CancellationToken.None);
            return Task.CompletedTask;
        };

        await this.CheckAsync(userInitiated: false).ConfigureAwait(true);
        AppUpdateStatus afterCheck = _service.Current.Status;
        archive.SetResult();
        await download!.ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.Downloading, afterCheck);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckThatEndsBadlyAfterADownload_LeavesItReadyToInstall(bool cancelled)
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        using CancellationTokenSource cts = new();
        _channel.BeforeManifest = async () =>
        {
            await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(false);
            _channel.ManifestJson = null;
            if (cancelled)
            {
                await cts.CancelAsync().ConfigureAwait(false);
                cts.Token.ThrowIfCancellationRequested();
            }
        };

        try
        {
            await _service.CheckForUpdatesAsync(userInitiated: true, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancelled)
        {
        }

        Assert.Equal(AppUpdateStatus.ReadyToInstall, _service.Current.Status);
    }

    [Fact]
    public async Task DownloadThatStallsEveryTime_FailsAndCanBeStartedAgain()
    {
        _channel.Publish("99.0.0");
        ManualTimeProvider clock = new();
        using StallingServer archive = new(ReleaseChannel.Archive, clock) { StallsLeft = 3 };
        _channel.ArchiveServer = archive;
        DesktopAppUpdateService service = new(httpClient: _client, timeProvider: clock, stagingDirOverride: _temp.Path);
        await service.CheckForUpdatesAsync(userInitiated: true, CancellationToken.None).ConfigureAwait(true);

        await service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(AppUpdateStatus.Failed, service.Current.Status);

        await service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(AppUpdateStatus.ReadyToInstall, service.Current.Status);
    }

    [Fact]
    public async Task BackgroundCheckWithAStagedRelease_StillOffersANewerOne()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);
        _channel.Publish("100.0.0");

        await this.CheckAsync(userInitiated: false).ConfigureAwait(true);

        Assert.Equal("100.0.0", _service.Current.AvailableVersion);
        Assert.Equal(AppUpdateStatus.Available, _service.Current.Status);
    }

    [Fact]
    public async Task WireMismatchDuringACheck_MakesTheOfferItFindsMandatory()
    {
        _channel.Publish("99.0.0");
        _channel.BeforeManifest = () =>
        {
            _service.NotifyProtocolVersionMismatch();
            return Task.CompletedTask;
        };

        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);

        Assert.True(_service.Current.IsMandatory);
    }

    [Fact]
    public async Task WireMismatchDuringADownload_LeavesTheDownloadedReleaseMandatory()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        _service.SnapshotChanged += snapshot =>
        {
            if (snapshot is { Status: AppUpdateStatus.Downloading, IsMandatory: false })
            {
                _service.NotifyProtocolVersionMismatch();
            }
        };

        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.ReadyToInstall, _service.Current.Status);
        Assert.True(_service.Current.IsMandatory);
    }

    [Fact]
    public async Task Press_TakesTheReleaseTheChannelHasByThen_AndNeverAsksForTheOfferedOne()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        _channel.Publish("100.0.0");
        string newest = _channel.Address;

        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.ReadyToInstall, _service.Current.Status);
        Assert.Equal("100.0.0", _service.Current.AvailableVersion);
        Assert.Equal([newest], _channel.ArchiveRequests);
    }

    [Theory]
    [InlineData("unreachable")]
    [InlineData("unreadable")]
    [InlineData("older")]
    [InlineData("no artifact for this device")]
    public async Task PressThatLearnsNothingNewer_TakesTheOfferedRelease_WithoutAnError(string answer)
    {
        _channel.Publish("99.0.0");
        string offered = _channel.Address;
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        switch (answer)
        {
            case "unreachable":
                _channel.ManifestJson = null;
                break;
            case "unreadable":
                _channel.ManifestJson = "<html>";
                break;
            case "older":
                _channel.Publish("98.0.0");
                break;
            default:
                _channel.Publish("100.0.0", targets: ["android-apk"]);
                break;
        }

        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.ReadyToInstall, _service.Current.Status);
        Assert.Equal("99.0.0", _service.Current.AvailableVersion);
        Assert.Equal([offered], _channel.ArchiveRequests);
        Assert.All(_snapshots, static s => Assert.Null(s.ErrorMessage));
    }

    [Fact]
    public async Task ChannelThatDoesNotAnswerAPress_IsLeftAfterFiveSeconds()
    {
        ManualTimeProvider clock = new();
        DesktopAppUpdateService service = new(httpClient: _client, timeProvider: clock, stagingDirOverride: _temp.Path);
        _channel.Publish("99.0.0");
        string offered = _channel.Address;
        await service.CheckForUpdatesAsync(userInitiated: true, CancellationToken.None).ConfigureAwait(true);
        _channel.Publish("100.0.0");
        _channel.Silent = true;

        Task download = service.DownloadUpdateAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromMilliseconds(4999));
        Assert.False(download.IsCompleted);
        Assert.Empty(_channel.ArchiveRequests);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await download.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.ReadyToInstall, service.Current.Status);
        Assert.Equal("99.0.0", service.Current.AvailableVersion);
        Assert.Equal([offered], _channel.ArchiveRequests);
    }

    [Fact]
    public async Task PressCancelledWhileItAsks_EndsLikeACancelledDownload()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        _channel.Silent = true;
        using CancellationTokenSource cancelled = new();

        Task download = _service.DownloadUpdateAsync(cancelled.Token);
        await cancelled.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => download.WaitAsync(TimeSpan.FromSeconds(30))).ConfigureAwait(true);
        Assert.Equal(AppUpdateStatus.Available, _service.Current.Status);
        Assert.Empty(_channel.ArchiveRequests);
    }

    [Theory]
    [InlineData(true, "100.0.0")]
    [InlineData(false, "99.0.0")]
    public async Task PressTakesANewerReleaseOnlyWithTheReleaseKeysSignature(bool releaseKey, string taken)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using ECDsa other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        DesktopAppUpdateService service = new(
            httpClient: _client,
            stagingDirOverride: _temp.Path,
            releasePublicKeyOverride: Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        _channel.Publish("99.0.0", signWith: key);
        string offered = _channel.Address;
        await service.CheckForUpdatesAsync(userInitiated: true, CancellationToken.None).ConfigureAwait(true);
        _channel.Publish("100.0.0", signWith: releaseKey ? key : other);
        string newest = _channel.Address;

        await service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.ReadyToInstall, service.Current.Status);
        Assert.Equal(taken, service.Current.AvailableVersion);
        Assert.Equal([releaseKey ? newest : offered], _channel.ArchiveRequests);
    }

    [Fact]
    public async Task SecondPressWhileTheFirstAsks_StartsNothing()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        TaskCompletionSource answer = new();
        _channel.BeforeManifest = () => answer.Task;

        Task first = _service.DownloadUpdateAsync(CancellationToken.None);
        Task second = _service.DownloadUpdateAsync(CancellationToken.None);
        Assert.True(second.IsCompletedSuccessfully);
        answer.SetResult();
        await first.ConfigureAwait(true);

        Assert.Equal(2, _channel.ManifestRequests);
        _ = Assert.Single(_channel.ArchiveRequests);
        Assert.Equal(AppUpdateStatus.ReadyToInstall, _service.Current.Status);
    }

    [Fact]
    public async Task MandatoryMark_SurvivesTheNewerReleaseAPressTakes()
    {
        _channel.Publish("99.0.0", minimum: "99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        Assert.True(_service.Current.IsMandatory);
        _channel.Publish("100.0.0");

        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("100.0.0", _service.Current.AvailableVersion);
        Assert.True(_service.Current.IsMandatory);
    }

    // The check was sent before the press and answers after it, with what the channel held then.
    [Fact]
    public async Task CheckThatEndsAfterAFailedPress_DoesNotBringBackTheOlderRelease()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        TaskCompletionSource answer = new();
        _channel.BeforeManifest = async () =>
        {
            await answer.Task.ConfigureAwait(false);
            _channel.Publish("99.0.0");
        };
        Task check = this.CheckAsync(userInitiated: false);
        _channel.Publish("100.0.0", sha256: new string('a', 64));

        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);
        answer.SetResult();
        await check.ConfigureAwait(true);

        Assert.Equal("100.0.0", _service.Current.AvailableVersion);
        Assert.Equal(AppUpdateStatus.Failed, _service.Current.Status);
    }

    [Theory]
    [InlineData(true, false, false, "beside")]
    [InlineData(false, true, true, "own")]
    [InlineData(false, false, true, "other")]
    public void SetupProgram_IsTheOneBesideTheApp_ElseACopyTheMsiPlacedInEitherProgramFiles(
        bool beside, bool own, bool other, string found)
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-find-" + Guid.NewGuid().ToString("N"));
        string app = Path.Combine(root, "pf", ClientBrand.AssemblyName);
        string otherProgramFiles = Path.Combine(root, "pf86");
        Dictionary<string, (string Path, bool There)> places = new()
        {
            ["beside"] = (Path.Combine(app, ClientBrand.InstallerExecutableFileName), beside),
            ["own"] = (SetupIn(Path.Combine(root, "pf")), own),
            ["other"] = (SetupIn(otherProgramFiles), other),
        };
        _ = Directory.CreateDirectory(app);
        try
        {
            foreach ((string path, bool there) in places.Values)
            {
                if (there)
                {
                    _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path, "x");
                }
            }

            Assert.Equal(places[found].Path, DesktopAppUpdateService.FindInstalledSetup(app, otherProgramFiles));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        static string SetupIn(string programFiles) =>
            Path.Combine(programFiles, ClientBrand.AssemblyName + " Setup", ClientBrand.InstallerExecutableFileName);
    }

    [Fact]
    public void SetupProgram_InTheOtherProgramFiles_IsTakenWhenNoneLiesBesideTheApp()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-take-" + Guid.NewGuid().ToString("N"));
        string other = Path.Combine(root, "pf86");
        string placed = Path.Combine(other, ClientBrand.AssemblyName + " Setup", ClientBrand.InstallerExecutableFileName);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(placed)!);
        try
        {
            File.WriteAllText(placed, "x");
            DesktopAppUpdateService service = new(
                httpClient: _client,
                installDirOverride: Path.Combine(root, "pf", ClientBrand.AssemblyName),
                otherProgramFilesOverride: other);

            Assert.Equal(placed, service.TakeInstalledSetup());
            Assert.NotEqual(AppUpdateStatus.Failed, service.Current.Status);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // Only Windows applies an update; elsewhere nothing is started.
    [Fact]
    public async Task Apply_StartsTheInstallerBesideTheApp_AndAsksTheAppToShutDown()
    {
        string app = _temp.File("app");
        string setup = Path.Combine(app, ClientBrand.InstallerExecutableFileName);
        _ = Directory.CreateDirectory(app);
        await File.WriteAllTextAsync(setup, "x").ConfigureAwait(true);
        List<ProcessStartInfo> started = [];
        int shutdowns = 0;
        DesktopAppUpdateService service = new(
            requestShutdown: () => shutdowns++,
            httpClient: _client,
            installDirOverride: app,
            processLauncher: start =>
            {
                started.Add(start);
                return true;
            },
            stagingDirOverride: _temp.File("downloads"));
        _channel.Publish("99.0.0");
        await service.CheckForUpdatesAsync(userInitiated: true, CancellationToken.None).ConfigureAwait(true);
        await service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);

        bool applied = await service.ApplyUpdateAndRestartAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(OperatingSystem.IsWindows(), applied);
        Assert.Equal(applied ? 1 : 0, shutdowns);
        Assert.Equal(applied ? [setup] : [], started.Select(static s => s.FileName));
    }

    [Fact]
    public async Task SnapshotPublishedByASubscriber_ReachesEveryOtherSubscriberAfterTheOneItAnswers()
    {
        _channel.Publish("99.0.0");
        List<bool> mandatory = [];
        _service.SnapshotChanged += snapshot =>
        {
            if (snapshot is { Status: AppUpdateStatus.Available, IsMandatory: false })
            {
                _service.NotifyProtocolVersionMismatch();
            }
        };
        _service.SnapshotChanged += snapshot =>
        {
            if (snapshot.Status == AppUpdateStatus.Available)
            {
                mandatory.Add(snapshot.IsMandatory);
            }
        };

        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);

        Assert.Equal([false, true], mandatory);
    }

    [Fact]
    public async Task Subscribers_AreCalledOutsideTheLock()
    {
        _channel.Publish("99.0.0");
        List<bool> answered = [];
        _service.SnapshotChanged += _ =>
        {
            Thread reader = new(() => _ = _service.Current) { IsBackground = true };
            reader.Start();
            answered.Add(reader.Join(TimeSpan.FromSeconds(30)));
        };

        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);

        Assert.DoesNotContain(false, answered);
        Assert.NotEmpty(answered);
    }

    [Fact]
    public async Task SubscriberThatThrows_DoesNotSilenceLaterSnapshots()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        _service.SnapshotChanged += Throw;
        _ = Assert.Throws<InvalidOperationException>(_service.NotifyProtocolVersionMismatch);
        _service.SnapshotChanged -= Throw;
        _snapshots.Clear();

        _service.NotifyProtocolVersionMismatch();

        Assert.True(Assert.Single(_snapshots).IsMandatory);

        static void Throw(AppUpdateSnapshot snapshot) => throw new InvalidOperationException("subscriber");
    }

    [Fact]
    public async Task SubscriberThatThrowsWhenADownloadStarts_LeavesItFailedAndNotDownloading()
    {
        _channel.Publish("99.0.0");
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        _service.SnapshotChanged += ThrowOnDownloading;

        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.DownloadUpdateAsync(CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(AppUpdateStatus.Failed, _service.Current.Status);
        Assert.Equal("subscriber", _service.Current.ErrorMessage);
        Assert.Empty(_channel.ArchiveRequests);

        // The button that checks is back, and the next press downloads.
        _service.SnapshotChanged -= ThrowOnDownloading;
        await this.CheckAsync(userInitiated: true).ConfigureAwait(true);
        await _service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(AppUpdateStatus.ReadyToInstall, _service.Current.Status);

        static void ThrowOnDownloading(AppUpdateSnapshot snapshot)
        {
            if (snapshot.Status == AppUpdateStatus.Downloading)
            {
                throw new InvalidOperationException("subscriber");
            }
        }
    }

    [Fact]
    public void Change_RunsUnderTheLockSoThatNothingComesBetweenReadingAndSetting()
    {
        ProbeService service = new(_client);
        Thread other = new(() => service.Change(static s => s with { IsMandatory = true })) { IsBackground = true };

        service.Change(current =>
        {
            other.Start();
            Assert.False(other.Join(TimeSpan.FromMilliseconds(200)));
            return current with { Status = AppUpdateStatus.Downloading };
        });

        Assert.True(other.Join(TimeSpan.FromSeconds(30)));
        Assert.Equal(AppUpdateStatus.Downloading, service.Current.Status);
        Assert.True(service.Current.IsMandatory);
    }

    private Task CheckAsync(bool userInitiated) => _service.CheckForUpdatesAsync(userInitiated, CancellationToken.None);

    private sealed class ProbeService(HttpClient client) : ManifestUpdateService(client)
    {
        public void Change(Func<AppUpdateSnapshot, AppUpdateSnapshot> change) => this.Publish(change);

        public override Task DownloadUpdateAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        protected override ReleaseArtifactEntry? SelectArtifact(ReleaseChannelManifest manifest) => null;

        protected override AppUpdateSnapshot Adopt(
            ReleaseChannelManifest manifest,
            ReleaseArtifactEntry artifact,
            AppUpdateSnapshot previous,
            AppUpdateSnapshot available) => available;
    }

    private sealed class ReleaseChannel : HttpMessageHandler
    {
        public static readonly byte[] Archive = Encoding.UTF8.GetBytes(new string('z', 8000));

        public HttpMessageHandler? ArchiveServer { get; set; }

        public string? ManifestJson { get; set; }

        public bool ManifestMissing { get; set; }

        public int ManifestRequests { get; private set; }

        public Func<Task>? BeforeManifest { get; set; }

        public Task ArchiveHeld { get; set; } = Task.CompletedTask;

        /// <summary>The address of every archive asked for.</summary>
        public List<string> ArchiveRequests { get; } = [];

        /// <summary>While set, a request for the manifest gets no answer.</summary>
        public bool Silent { get; set; }

        /// <summary>The archive's address of the release published last.</summary>
        public string Address { get; private set; } = string.Empty;

        public void Publish(
            string version,
            string? sha256 = null,
            string? minimum = null,
            ECDsa? signWith = null,
            string[]? targets = null)
        {
            string fileName = $"service-test-{Guid.NewGuid():N}.zip";
            ReleaseArtifactEntry artifact = new()
            {
                Url = "https://releases.example.com/" + fileName,
                Sha256 = sha256 ?? Convert.ToHexStringLower(SHA256.HashData(Archive)),
                SizeBytes = Archive.Length,
                FileName = fileName,
            };
            ReleaseChannelManifest manifest = new()
            {
                SchemaVersion = 1,
                Brand = ClientBrand.Slug,
                Version = version,
                MinimumSupportedVersion = minimum ?? string.Empty,
            };
            foreach (string target in targets ?? ["win-x64", "win-arm64"])
            {
                manifest.Artifacts[target] = artifact;
            }

            if (signWith is not null)
            {
                manifest.Signature = Convert.ToBase64String(signWith.SignData(
                    ReleaseManifestVerifier.ComputeCanonicalPayloadBytes(manifest),
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.Rfc3279DerSequence));
            }

            this.ManifestJson = JsonSerializer.Serialize(manifest, ReleaseChannelManifestJsonContext.Default.ReleaseChannelManifest);
            this.Address = artifact.Url;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(".zip", StringComparison.Ordinal))
            {
                this.ArchiveRequests.Add(request.RequestUri.AbsoluteUri);
                await this.ArchiveHeld.ConfigureAwait(false);
                using ArtifactServer server = new(Archive);
                using HttpMessageInvoker invoker = new(this.ArchiveServer ?? server, disposeHandler: false);
                return await invoker.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }

            this.ManifestRequests++;
            if (this.Silent)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            }

            if (this.BeforeManifest is { } before)
            {
                this.BeforeManifest = null;
                await before().ConfigureAwait(false);
            }

            return this.ManifestJson is null
                ? new HttpResponseMessage(this.ManifestMissing ? HttpStatusCode.NotFound : HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(this.ManifestJson) };
        }
    }
}
