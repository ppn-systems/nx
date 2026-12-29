// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.Shell.Updates;
using Nx.UI.Components.Services;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Updates;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Updates;

[Collection("Headless")]
public sealed class AppUpdateViewModelTests
{
    [Fact]
    public void AppUpdateViewModel_TracksBannerVisibilityAndMandatoryProtocolMismatch()
    {
        FakeAppUpdateService service = new();
        LocalizationService loc = new();
        using AppUpdateViewModel vm = new(loc, service);

        Assert.False(vm.IsBannerVisible);
        Assert.True(vm.IsCheckVisible);

        service.Publish(new AppUpdateSnapshot(
            AppUpdateStatus.Available,
            "1.0.0",
            "1.1.0",
            "https://github.com/ppn-systems/nx/releases/tag/v1.1.0",
            0d,
            IsMandatory: false,
            CanAutoInstall: true,
            ErrorMessage: null));

        Assert.True(vm.IsBannerVisible);
        Assert.True(vm.IsDownloadVisible);
        vm.DismissBannerCommand.Execute(null);
        Assert.False(vm.IsBannerVisible);

        // Polling the same version keeps the banner dismissed, while a newer version surfaces it again.
        service.Publish(new AppUpdateSnapshot(
            AppUpdateStatus.Available,
            "1.0.0",
            "1.1.0",
            "https://github.com/ppn-systems/nx/releases/tag/v1.1.0",
            0d,
            IsMandatory: false,
            CanAutoInstall: true,
            ErrorMessage: null));
        Assert.False(vm.IsBannerVisible);

        service.Publish(new AppUpdateSnapshot(
            AppUpdateStatus.Available,
            "1.0.0",
            "1.2.0",
            "https://github.com/ppn-systems/nx/releases/tag/v1.2.0",
            0d,
            IsMandatory: false,
            CanAutoInstall: true,
            ErrorMessage: null));
        Assert.True(vm.IsBannerVisible);

        vm.DismissBannerCommand.Execute(null);
        Assert.False(vm.IsBannerVisible);

        service.NotifyProtocolVersionMismatch();
        Assert.True(vm.Snapshot.IsMandatory);
        Assert.True(vm.IsBannerVisible);
    }

    [Fact]
    public async Task AppShellViewModel_ShowsBannerOnChooseServerAndPollsPeriodically()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        FakeAppUpdateService service = new();
        ImmediateDispatcher dispatcher = new();
        AppShellViewModel shell = ShowcaseShellFactory.Create(
            dispatcher,
            time: time,
            startInWorkspace: false,
            appUpdateService: service);

        try
        {
            Assert.True(shell.IsShowingChooseServer);
            Assert.False(shell.IsUpdateBannerVisible);

            service.Publish(new AppUpdateSnapshot(
                AppUpdateStatus.Available,
                "1.0.0",
                "1.3.0",
                "https://github.com/ppn-systems/nx/releases/tag/v1.3.0",
                0d,
                IsMandatory: false,
                CanAutoInstall: true,
                ErrorMessage: null));
            Assert.True(shell.IsUpdateBannerVisible);

            shell.Settings.IsOpen = true;
            Assert.False(shell.IsUpdateBannerVisible);

            shell.Settings.IsOpen = false;
            Assert.True(shell.IsUpdateBannerVisible);

            Assert.Equal(0, service.BackgroundCheckCount);
            time.Advance(AppUpdateViewModel.PeriodicCheckInterval);
            Assert.Equal(1, service.BackgroundCheckCount);

            // Advancing time while bringing the window back to the front also triggers a catch-up check.
            time.Advance(AppUpdateViewModel.PeriodicCheckInterval);
            Assert.Equal(2, service.BackgroundCheckCount);
        }
        finally
        {
            await shell.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(AppUpdateStatus.Available, true)]
    [InlineData(AppUpdateStatus.ReadyToInstall, true)]
    [InlineData(AppUpdateStatus.UpToDate, false)]
    public async Task UpdateCard_OffersTheReleaseNotes_OfAnOfferedVersion(AppUpdateStatus status, bool offered)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        FakeAppUpdateService service = new();
        List<Uri> opened = [];

        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = ShowcaseShellFactory.Create(new ImmediateDispatcher(), time: time, startInWorkspace: false, appUpdateService: service);
                ExternalUriLauncher.LaunchOverride = uri =>
                {
                    opened.Add(uri);
                    return Task.FromResult(true);
                };
                try
                {
                    GeneralSettingsView view = new() { DataContext = shell.Settings };
                    Window window = HeadlessWindows.Track(new Window { Width = 700, Height = 900, Content = view }).Themed();
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    Button notes = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ReleaseNotesButton");
                    Assert.False(notes.IsVisible);

                    service.Publish(new AppUpdateSnapshot(status, "1.0.0", "1.3.0", "https://example.test/notes", 0d, IsMandatory: false, CanAutoInstall: true, ErrorMessage: null));
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(offered, notes.IsVisible);
                    if (offered)
                    {
                        ViewPictures.Save(window, "release-notes-desktop");
                        window.Width = 390;
                        ViewPictures.Save(window, "release-notes-phone");
                        Assert.Equal(shell.Settings.L.SettingsUpdateReleaseNotes, notes.Content);
                        notes.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Dispatcher.UIThread.RunJobs();
                    }

                    window.Close();
                }
                finally
                {
                    ExternalUriLauncher.LaunchOverride = null;
                    await shell.DisposeAsync().ConfigureAwait(true);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(offered ? ["https://example.test/notes"] : [], opened.Select(u => u.AbsoluteUri));
    }

    [Fact]
    public async Task InFrontAgain_ChecksOnlyWhenTheLastCheckIsAnIntervalOld()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        FakeAppUpdateService service = new();
        AppShellViewModel shell = ShowcaseShellFactory.Create(
            new ImmediateDispatcher(),
            time: time,
            startInWorkspace: false,
            appUpdateService: service);
        await using (shell.ConfigureAwait(true))
        {
            shell.SetAppInFront(true);
            Assert.Equal(0, service.BackgroundCheckCount);

            // A sleeping device: the clock moves on and no timer runs.
            time.AdjustTime(time.GetUtcNow() + AppUpdateViewModel.PeriodicCheckInterval);
            shell.SetAppInFront(false);
            Assert.Equal(0, service.BackgroundCheckCount);

            shell.SetAppInFront(true);
            shell.SetAppInFront(true);
            Assert.Equal(1, service.BackgroundCheckCount);
        }
    }

    [Fact]
    public async Task DisposedShell_ChecksNoMore()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        FakeAppUpdateService service = new();
        AppShellViewModel shell = ShowcaseShellFactory.Create(
            new ImmediateDispatcher(),
            time: time,
            startInWorkspace: false,
            appUpdateService: service);
        await shell.DisposeAsync().ConfigureAwait(true);

        time.Advance(AppUpdateViewModel.PeriodicCheckInterval);

        Assert.Equal(0, service.BackgroundCheckCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopAppUpdateService_StagesVerifiedZipAndSelfHealsMissingSetupExe(bool setupCopy)
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-selfheal-" + Guid.NewGuid().ToString("N"));
        string installDir = Path.Combine(root, ClientBrand.AssemblyName);
        string stagingDir = Path.Combine(root, "updates");
        string copy = Path.Combine(root, ClientBrand.AssemblyName + " Setup", ClientBrand.InstallerExecutableFileName);
        string staged = Path.Combine(stagingDir, ClientBrand.InstallerExecutableFileName);
        _ = Directory.CreateDirectory(installDir);
        if (setupCopy)
        {
            _ = Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            await File.WriteAllTextAsync(copy, "setup copy").ConfigureAwait(true);
        }

        try
        {
            byte[] payload = Encoding.UTF8.GetBytes("fake-desktop-zip");
            string sha = Convert.ToHexStringLower(SHA256.HashData(payload));
            string zipUrl = "https://releases.example.com/desktop-99.0.0.zip";

            byte[] setupPayload = Encoding.UTF8.GetBytes("fake-setup-exe");
            string setupSha = Convert.ToHexStringLower(SHA256.HashData(setupPayload));
            string setupUrl = "https://releases.example.com/Nx-99.0.0-Install.exe";

            string manifestUrl = $"{ClientBrand.ReleaseBaseUrl.TrimEnd('/')}/{ClientBrand.Slug}-latest.json";

            ReleaseChannelManifest manifest = new()
            {
                SchemaVersion = 1,
                Brand = ClientBrand.Slug,
                Channel = "stable",
                Version = "99.0.0",
                MinimumSupportedVersion = "99.0.0",
                Artifacts = new Dictionary<string, ReleaseArtifactEntry>(StringComparer.OrdinalIgnoreCase)
                {
                    ["win-x64"] = new ReleaseArtifactEntry
                    {
                        Url = zipUrl,
                        Sha256 = sha,
                        SizeBytes = payload.Length,
                        FileName = "desktop-99.0.0.zip",
                    },
                    ["win-arm64"] = new ReleaseArtifactEntry
                    {
                        Url = zipUrl,
                        Sha256 = sha,
                        SizeBytes = payload.Length,
                        FileName = "desktop-99.0.0.zip",
                    },
                    ["win-x64-install"] = new ReleaseArtifactEntry
                    {
                        Url = setupUrl,
                        Sha256 = setupSha,
                        SizeBytes = setupPayload.Length,
                        FileName = ClientBrand.InstallerExecutableFileName,
                    },
                    ["win-arm64-install"] = new ReleaseArtifactEntry
                    {
                        Url = setupUrl,
                        Sha256 = setupSha,
                        SizeBytes = setupPayload.Length,
                        FileName = ClientBrand.InstallerExecutableFileName,
                    },
                },
            };

            string manifestJson = JsonSerializer.Serialize(manifest, ReleaseChannelManifestJsonContext.Default.ReleaseChannelManifest);
            using StubHttpHandler handler = new(manifestUrl, manifestJson, zipUrl, payload, setupUrl, setupPayload);
            using HttpClient httpClient = new(handler);

            ProcessStartInfo? launched = null;
            bool shutdownRequested = false;
            DesktopAppUpdateService service = new(
                requestShutdown: () => shutdownRequested = true,
                httpClient,
                installDirOverride: installDir,
                processLauncher: info =>
                {
                    launched = info;
                    return true;
                },
                stagingDirOverride: stagingDir);

            await service.CheckForUpdatesAsync(userInitiated: true, CancellationToken.None).ConfigureAwait(true);

            Assert.Equal(AppUpdateStatus.Available, service.Current.Status);
            Assert.Equal("99.0.0", service.Current.AvailableVersion);
            Assert.True(service.Current.IsMandatory);

            await service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);
            Assert.Equal(AppUpdateStatus.ReadyToInstall, service.Current.Status);
            Assert.Equal(1d, service.Current.DownloadProgress);

            // A subsequent periodic background check for the same version must not reset ReadyToInstall.
            await service.CheckForUpdatesAsync(userInitiated: false, CancellationToken.None).ConfigureAwait(true);
            Assert.Equal(AppUpdateStatus.ReadyToInstall, service.Current.Status);
            Assert.Equal(1d, service.Current.DownloadProgress);

            if (OperatingSystem.IsWindows())
            {
                bool applied = await service.ApplyUpdateAndRestartAsync(CancellationToken.None).ConfigureAwait(true);
                Assert.True(applied);
                Assert.True(shutdownRequested);
                Assert.NotNull(launched);
                Assert.Equal(setupCopy ? copy : staged, launched.FileName);
                Assert.Equal(!setupCopy, File.Exists(staged));
                if (!setupCopy)
                {
                    Assert.Equal(setupPayload, await File.ReadAllBytesAsync(staged).ConfigureAwait(true));
                }

                Assert.Empty(Directory.GetFileSystemEntries(installDir));
                Assert.StartsWith("--apply-staged --staged-zip ", launched.Arguments, StringComparison.Ordinal);
                Assert.Contains(stagingDir, launched.Arguments, StringComparison.Ordinal);
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private sealed class FakeAppUpdateService : IAppUpdateService
    {
        public int BackgroundCheckCount { get; private set; }

        public AppUpdateSnapshot Current { get; private set; } = AppUpdateSnapshot.Initial("1.0.0");

        public event Action<AppUpdateSnapshot>? SnapshotChanged;

        public Task CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken)
        {
            if (!userInitiated)
            {
                this.BackgroundCheckCount++;
            }

            return Task.CompletedTask;
        }

        public Task DownloadUpdateAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public void NotifyProtocolVersionMismatch() => this.Publish(this.Current with { IsMandatory = true });

        public void Publish(AppUpdateSnapshot snapshot)
        {
            this.Current = snapshot;
            this.SnapshotChanged?.Invoke(snapshot);
        }
    }

    private sealed class ImmediateDispatcher : IUIDispatcher
    {
        public void Post(Action action) => action();
    }

    private sealed class StubHttpHandler(
        string manifestUrl,
        string manifestJson,
        string zipUrl,
        byte[] zipBytes,
        string setupUrl,
        byte[] setupBytes)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri?.ToString() ?? string.Empty;
            if (string.Equals(url, manifestUrl, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifestJson, Encoding.UTF8, "application/json"),
                });
            }

            if (string.Equals(url, zipUrl, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes),
                });
            }

            if (string.Equals(url, setupUrl, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(setupBytes),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
