// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Updates;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Updates;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class DesktopAppUpdateServiceTests : IDisposable
{
    private readonly ReleaseChannel _channel = new();
    private readonly HttpClient _client;
    private readonly DesktopAppUpdateService _service;
    private readonly List<AppUpdateSnapshot> _snapshots = [];

    public DesktopAppUpdateServiceTests()
    {
        _client = new HttpClient(_channel);
        _service = new DesktopAppUpdateService(httpClient: _client);
        _service.SnapshotChanged += _snapshots.Add;
    }

    public void Dispose()
    {
        _client.Dispose();
        _channel.Dispose();
        string staging = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            ClientBrand.AssemblyName,
            ".staging");
        foreach (string file in _channel.FileNames)
        {
            string path = Path.Combine(staging, file);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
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
        Assert.Contains("404", _service.Current.ErrorMessage, StringComparison.Ordinal);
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

        Assert.Equal(1, _channel.ManifestRequests);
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
        Assert.Equal(1, _channel.ManifestRequests);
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

        Assert.NotEqual(AppUpdateStatus.Failed, _service.Current.Status);
    }

    [Fact]
    public async Task MissingSetupProgram_IsRecoveredFromTheInstallerArtifactNotTheArchive()
    {
        byte[] setup = Encoding.UTF8.GetBytes("setup program");
        ReleaseChannelManifest manifest = new() { SchemaVersion = 1, Brand = ClientBrand.Slug, Version = "99.0.0" };
        foreach ((string key, byte[] bytes) in new[] { ("win-x64", "archive"u8.ToArray()), ("win-x64-install", setup) })
        {
            manifest.Artifacts[key] = new ReleaseArtifactEntry
            {
                Url = "https://releases.example.com/" + key,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
                SizeBytes = bytes.Length,
            };
        }

        manifest.Artifacts["win-arm64"] = manifest.Artifacts["win-x64"];
        manifest.Artifacts["win-arm64-install"] = manifest.Artifacts["win-x64-install"];
        using ArtifactServer server = new(setup);
        using HttpClient client = new(server);
        DesktopAppUpdateService service = new(httpClient: client);
        string root = Path.Combine(Path.GetTempPath(), "nx-setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(root, "setup.exe");

            Assert.True(await service.TryDownloadSetupExecutableAsync(manifest, path, CancellationToken.None).ConfigureAwait(true));

            Assert.Equal(setup, await File.ReadAllBytesAsync(path).ConfigureAwait(true));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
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
        private static readonly byte[] s_archive = Encoding.UTF8.GetBytes(new string('z', 2000));

        public string? ManifestJson { get; set; }

        public List<string> FileNames { get; } = [];

        public int ManifestRequests { get; private set; }

        public void Publish(string version, string? sha256 = null)
        {
            string fileName = $"service-test-{Guid.NewGuid():N}.zip";
            this.FileNames.Add(fileName);
            ReleaseArtifactEntry artifact = new()
            {
                Url = "https://releases.example.com/" + fileName,
                Sha256 = sha256 ?? Convert.ToHexStringLower(SHA256.HashData(s_archive)),
                SizeBytes = s_archive.Length,
                FileName = fileName,
            };
            ReleaseChannelManifest manifest = new()
            {
                SchemaVersion = 1,
                Brand = ClientBrand.Slug,
                Version = version,
            };
            manifest.Artifacts["win-x64"] = artifact;
            manifest.Artifacts["win-arm64"] = artifact;
            this.ManifestJson = JsonSerializer.Serialize(manifest, ReleaseChannelManifestJsonContext.Default.ReleaseChannelManifest);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(".zip", StringComparison.Ordinal))
            {
                using ArtifactServer server = new(s_archive);
                using HttpMessageInvoker invoker = new(server, disposeHandler: false);
                return invoker.SendAsync(request, cancellationToken);
            }

            this.ManifestRequests++;
            return Task.FromResult(this.ManifestJson is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(this.ManifestJson) });
        }
    }
}
