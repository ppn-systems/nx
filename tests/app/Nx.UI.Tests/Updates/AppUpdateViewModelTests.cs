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
using Nx.Shell.Updates;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Updates;
using Nx.UI.ViewModels.Settings;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class AppUpdateViewModelTests
{
    [Fact]
    public void AppUpdateViewModel_TracksBannerVisibilityAndMandatoryProtocolMismatch()
    {
        FakeAppUpdateService service = new();
        LocalizationService loc = new();
        AppUpdateViewModel vm = new(loc, service);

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

        service.NotifyProtocolVersionMismatch();
        Assert.True(vm.Snapshot.IsMandatory);
        Assert.True(vm.IsBannerVisible);
    }

    [Fact]
    public async Task DesktopAppUpdateService_StagesVerifiedZipAndSelfHealsMissingSetupExe()
    {
        string installDir = Path.Combine(Path.GetTempPath(), "nx-selfheal-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(installDir);

        try
        {
            byte[] payload = Encoding.UTF8.GetBytes("fake-desktop-zip");
            string sha = Convert.ToHexStringLower(SHA256.HashData(payload));
            string zipUrl = "https://releases.example.com/desktop-99.0.0.zip";

            byte[] setupPayload = Encoding.UTF8.GetBytes("fake-setup-exe");
            string setupSha = Convert.ToHexStringLower(SHA256.HashData(setupPayload));
            string setupUrl = "https://releases.example.com/Nx-99.0.0-Setup.exe";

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
                    ["win-x64-setup"] = new ReleaseArtifactEntry
                    {
                        Url = setupUrl,
                        Sha256 = setupSha,
                        SizeBytes = setupPayload.Length,
                        FileName = ClientBrand.SetupExecutableFileName,
                    },
                    ["win-arm64-setup"] = new ReleaseArtifactEntry
                    {
                        Url = setupUrl,
                        Sha256 = setupSha,
                        SizeBytes = setupPayload.Length,
                        FileName = ClientBrand.SetupExecutableFileName,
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
                });

            await service.CheckForUpdatesAsync(userInitiated: true, CancellationToken.None).ConfigureAwait(true);

            Assert.Equal(AppUpdateStatus.Available, service.Current.Status);
            Assert.Equal("99.0.0", service.Current.AvailableVersion);
            Assert.True(service.Current.IsMandatory);

            await service.DownloadUpdateAsync(CancellationToken.None).ConfigureAwait(true);
            Assert.Equal(AppUpdateStatus.ReadyToInstall, service.Current.Status);
            Assert.Equal(1d, service.Current.DownloadProgress);

            if (OperatingSystem.IsWindows())
            {
                bool applied = await service.ApplyUpdateAndRestartAsync(CancellationToken.None).ConfigureAwait(true);
                Assert.True(applied);
                Assert.True(shutdownRequested);
                Assert.NotNull(launched);
                Assert.True(File.Exists(Path.Combine(installDir, ClientBrand.SetupExecutableFileName)));
                Assert.Contains("--apply-staged", launched.Arguments, StringComparison.Ordinal);
            }
        }
        finally
        {
            if (Directory.Exists(installDir))
            {
                Directory.Delete(installDir, recursive: true);
            }
        }
    }

    private sealed class FakeAppUpdateService : IAppUpdateService
    {
        public AppUpdateSnapshot Current { get; private set; } = AppUpdateSnapshot.Initial("1.0.0");

        public event Action<AppUpdateSnapshot>? SnapshotChanged;

        public Task CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DownloadUpdateAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public void NotifyProtocolVersionMismatch() => this.Publish(this.Current with { IsMandatory = true });

        public void Publish(AppUpdateSnapshot snapshot)
        {
            this.Current = snapshot;
            this.SnapshotChanged?.Invoke(snapshot);
        }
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
