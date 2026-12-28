// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Updates;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class VerifiedArtifactDownloaderTests : IDisposable
{
    private static readonly byte[] s_payload = [.. Enumerable.Range(0, 4000).Select(static i => (byte)(i % 251))];

    private readonly string _root = Directory.CreateTempSubdirectory("nx-download-").FullName;

    private string Destination => Path.Combine(_root, "release.zip");

    private string PartPath => this.Destination + ".part";

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task FreshDownload_IsKeptUnderItsFinalNameAndReportsItsProgress()
    {
        using ArtifactServer server = new(s_payload);
        List<ArtifactDownloadProgress> reports = [];

        await this.DownloadAsync(server, Artifact(), reports.Add).ConfigureAwait(true);

        Assert.Equal(s_payload, await File.ReadAllBytesAsync(this.Destination).ConfigureAwait(true));
        Assert.False(File.Exists(this.PartPath));
        Assert.Equal([null], server.RangeStarts);
        Assert.True(reports.Count > 1);
        Assert.Equal(s_payload.Length, reports[^1].DownloadedBytes);
        Assert.All(reports, static r => Assert.Equal(4000, r.TotalBytes));
        Assert.All(reports, static r => Assert.True(r.BytesPerSecond > 0));
    }

    [Fact]
    public async Task PartFile_IsResumedWithARangeRequest()
    {
        await File.WriteAllBytesAsync(this.PartPath, s_payload[..1500]).ConfigureAwait(true);
        using ArtifactServer server = new(s_payload);
        List<ArtifactDownloadProgress> reports = [];

        await this.DownloadAsync(server, Artifact(), reports.Add).ConfigureAwait(true);

        Assert.Equal([1500L], server.RangeStarts);
        Assert.True(reports[0].DownloadedBytes > 1500);
        Assert.Equal(s_payload, await File.ReadAllBytesAsync(this.Destination).ConfigureAwait(true));
    }

    [Fact]
    public async Task CompletePartFile_IsNotAskedForARange()
    {
        // A crash before the rename leaves this; a real server answers 416 to a range that starts at the end.
        await File.WriteAllBytesAsync(this.PartPath, s_payload).ConfigureAwait(true);
        using ArtifactServer server = new(s_payload);

        await this.DownloadAsync(server, Artifact()).ConfigureAwait(true);

        Assert.Equal([null], server.RangeStarts);
        Assert.Equal(s_payload, await File.ReadAllBytesAsync(this.Destination).ConfigureAwait(true));
    }

    [Fact]
    public async Task ServerThatTimesOut_IsRetriedAndThenReportedAsAFailedRequest()
    {
        using TimingOutHandler server = new();

        _ = await Assert.ThrowsAsync<HttpRequestException>(() => this.DownloadAsync(server, Artifact())).ConfigureAwait(true);

        Assert.Equal(3, server.Requests);
    }

    [Fact]
    public async Task BodyThatStopsSending_IsResumedFromThePartFile()
    {
        ManualTimeProvider clock = new();
        using StallingServer server = new(s_payload, clock) { StallsLeft = 1 };

        await this.DownloadAsync(server, Artifact(), timeProvider: clock).ConfigureAwait(true);

        Assert.Equal([null, 1000L], server.RangeStarts);
        Assert.Equal(s_payload, await File.ReadAllBytesAsync(this.Destination).ConfigureAwait(true));
    }

    [Fact]
    public async Task SlowBodyThatKeepsSending_Finishes()
    {
        ManualTimeProvider clock = new();
        using StallingServer server = new(s_payload, clock) { Gap = TimeSpan.FromSeconds(29) };

        await this.DownloadAsync(server, Artifact(), timeProvider: clock).ConfigureAwait(true);

        Assert.Equal([null], server.RangeStarts);
    }

    [Fact]
    public async Task CancellationDuringASilentRead_StaysACancellation()
    {
        ManualTimeProvider clock = new();
        using CancellationTokenSource cts = new();
        int silences = 0;
        using StallingServer server = new(s_payload, clock)
        {
            StallsLeft = 3,
            OnSilence = () =>
            {
                // The caller gives up during the last attempt.
                if (++silences == 3)
                {
                    cts.Cancel();
                }
            },
        };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => this.DownloadAsync(server, Artifact(), timeProvider: clock, cancellationToken: cts.Token)).ConfigureAwait(true);
    }

    [Fact]
    public async Task CancellationWhileWaitingForTheLastAnswer_StaysACancellation()
    {
        using CancellationTokenSource cts = new();
        using TimingOutHandler server = new()
        {
            OnRequest = requests =>
            {
                if (requests == 3)
                {
                    cts.Cancel();
                }
            },
        };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => this.DownloadAsync(server, Artifact(), cancellationToken: cts.Token)).ConfigureAwait(true);
    }

    [Fact]
    public async Task ServerThatIgnoresTheRange_StartsTheFileAgain()
    {
        await File.WriteAllBytesAsync(this.PartPath, s_payload[..1500]).ConfigureAwait(true);
        using ArtifactServer server = new(s_payload) { IgnoreRange = true };

        await this.DownloadAsync(server, Artifact()).ConfigureAwait(true);

        Assert.Equal(s_payload, await File.ReadAllBytesAsync(this.Destination).ConfigureAwait(true));
    }

    [Fact]
    public async Task PartFileLongerThanTheArtifact_IsThrownAway()
    {
        await File.WriteAllBytesAsync(this.PartPath, new byte[5000]).ConfigureAwait(true);
        using ArtifactServer server = new(s_payload);

        await this.DownloadAsync(server, Artifact()).ConfigureAwait(true);

        Assert.Equal([null], server.RangeStarts);
        Assert.Equal(s_payload, await File.ReadAllBytesAsync(this.Destination).ConfigureAwait(true));
    }

    [Fact]
    public async Task WrongHash_LeavesNoFile()
    {
        using ArtifactServer server = new(s_payload);
        ReleaseArtifactEntry artifact = Artifact();
        artifact.Sha256 = new string('a', 64);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => this.DownloadAsync(server, artifact)).ConfigureAwait(true);

        Assert.False(File.Exists(this.Destination));
        Assert.False(File.Exists(this.PartPath));
    }

    [Theory]
    [InlineData(3999)]
    [InlineData(4001)]
    public async Task WrongSize_LeavesNoFile(long declaredSize)
    {
        using ArtifactServer server = new(s_payload);
        ReleaseArtifactEntry artifact = Artifact();
        artifact.SizeBytes = declaredSize;

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => this.DownloadAsync(server, artifact)).ConfigureAwait(true);

        Assert.Contains("size", ex.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(this.Destination));
        Assert.False(File.Exists(this.PartPath));
    }

    [Theory]
    [InlineData("", 4000)]
    [InlineData("abc", 4000)]
    [InlineData(null, 0)]
    public async Task ArtifactWithoutAHashOrASize_IsRefusedBeforeAnyRequest(string? sha256, long size)
    {
        using ArtifactServer server = new(s_payload);
        ReleaseArtifactEntry artifact = Artifact();
        artifact.Sha256 = sha256 ?? artifact.Sha256;
        artifact.SizeBytes = size;

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => this.DownloadAsync(server, artifact)).ConfigureAwait(true);

        Assert.Empty(server.RangeStarts);
        Assert.False(File.Exists(this.Destination));
    }

    [Fact]
    public async Task ConnectionLostInTheMiddle_IsRetriedFromWhereItStopped()
    {
        using ArtifactServer server = new(s_payload) { FailuresLeft = 1 };
        List<(int Attempt, int Attempts)> retries = [];

        await this.DownloadAsync(server, Artifact(), onRetry: (attempt, attempts) => retries.Add((attempt, attempts))).ConfigureAwait(true);

        Assert.Equal([(2, 3)], retries);
        Assert.Equal([null, 1000L], server.RangeStarts);
        Assert.Equal(s_payload, await File.ReadAllBytesAsync(this.Destination).ConfigureAwait(true));
    }

    [Fact]
    public async Task ConnectionLostEveryTime_GivesUpAfterThreeAttempts()
    {
        using ArtifactServer server = new(s_payload) { FailuresLeft = int.MaxValue };

        _ = await Assert.ThrowsAsync<IOException>(() => this.DownloadAsync(server, Artifact())).ConfigureAwait(true);

        Assert.Equal(3, server.RangeStarts.Count);
        Assert.False(File.Exists(this.Destination));
    }

    [Fact]
    public async Task Cancellation_StopsAndKeepsOnlyThePartFile()
    {
        using ArtifactServer server = new(s_payload);
        using CancellationTokenSource cts = new();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => this.DownloadAsync(server, Artifact(), _ => cts.Cancel(), cancellationToken: cts.Token)).ConfigureAwait(true);

        Assert.False(File.Exists(this.Destination));
        Assert.InRange(new FileInfo(this.PartPath).Length, 1, s_payload.Length - 1);
        _ = Assert.Single(server.RangeStarts);
    }

    private static ReleaseArtifactEntry Artifact() => new()
    {
        Url = "https://releases.example.com/release.zip",
        Sha256 = Convert.ToHexStringLower(SHA256.HashData(s_payload)),
        SizeBytes = s_payload.Length,
        FileName = "release.zip",
    };

    private async Task DownloadAsync(
        HttpMessageHandler server,
        ReleaseArtifactEntry artifact,
        Action<ArtifactDownloadProgress>? onProgress = null,
        Action<int, int>? onRetry = null,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        using HttpClient client = new(server, disposeHandler: false);
        await VerifiedArtifactDownloader
            .DownloadAsync(client, artifact, this.Destination, onProgress, onRetry, timeProvider, cancellationToken)
            .ConfigureAwait(true);
    }
}
