// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Updates;

/// <summary>How far a <see cref="VerifiedArtifactDownloader"/> transfer has come.</summary>
public readonly record struct ArtifactDownloadProgress(long DownloadedBytes, long TotalBytes, double BytesPerSecond);

/// <summary>Fetches a release artifact with retries and HTTP <c>Range</c> resume, and keeps it only when size and SHA-256 match.</summary>
public static class VerifiedArtifactDownloader
{
    private const int MaxDownloadAttempts = 3;

    // Time without a single byte, not time for the download: a slow line still finishes.
    private static readonly TimeSpan s_stallLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Downloads <paramref name="artifact"/> into <c>&lt;destination&gt;.part</c> and renames it to <paramref name="destinationPath"/>
    /// once it is verified. An artifact without a size or a SHA-256 digest is refused before anything is requested.
    /// A body that sends nothing for 30 seconds is a failed attempt; <paramref name="timeProvider"/> measures that time.
    /// </summary>
    public static async Task DownloadAsync(
        HttpClient httpClient,
        ReleaseArtifactEntry artifact,
        string destinationPath,
        Action<ArtifactDownloadProgress>? onProgress,
        Action<int, int>? onRetry,
        TimeProvider? timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(artifact);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        if (artifact.SizeBytes <= 0 || !ReleaseManifestVerifier.IsValidSha256Hex(artifact.Sha256))
        {
            throw new InvalidOperationException("The release artifact has no size or SHA-256 digest.");
        }

        string partPath = destinationPath + ".part";
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await DownloadAttemptAsync(httpClient, artifact, partPath, onProgress, timeProvider ?? TimeProvider.System, cancellationToken).ConfigureAwait(false);
                break;
            }
            catch (Exception ex) when (attempt < MaxDownloadAttempts && (ex is HttpRequestException or IOException))
            {
                onRetry?.Invoke(attempt + 1, MaxDownloadAttempts);
                await Task.Delay(400 * attempt, cancellationToken).ConfigureAwait(false);
            }
        }

        long length = new FileInfo(partPath).Length;
        if (length != artifact.SizeBytes)
        {
            TryDeleteFile(partPath);
            throw new InvalidOperationException($"Downloaded file size ({length}) does not match expected size ({artifact.SizeBytes}).");
        }

        FileStream verifyStream = new(partPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        string actualSha;
        await using (verifyStream.ConfigureAwait(false))
        {
            actualSha = await ReleaseManifestVerifier.ComputeSha256HexAsync(verifyStream, cancellationToken).ConfigureAwait(false);
        }

        if (!string.Equals(actualSha, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteFile(partPath);
            throw new InvalidOperationException("Downloaded file SHA-256 verification failed.");
        }

        File.Move(partPath, destinationPath, overwrite: true);
    }

    private static async Task DownloadAttemptAsync(
        HttpClient httpClient,
        ReleaseArtifactEntry artifact,
        string partPath,
        Action<ArtifactDownloadProgress>? onProgress,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        long existingBytes = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        if (existingBytes > artifact.SizeBytes)
        {
            TryDeleteFile(partPath);
            existingBytes = 0;
        }

        using HttpRequestMessage request = new(HttpMethod.Get, artifact.Url);
        if (existingBytes > 0 && existingBytes < artifact.SizeBytes)
        {
            request.Headers.Range = new RangeHeaderValue(existingBytes, to: null);
        }

        HttpResponseMessage answer;
        try
        {
            answer = await httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("The download server did not answer in time.", ex);
        }

        using HttpResponseMessage response = answer;
        _ = response.EnsureSuccessStatusCode();

        bool append = response.StatusCode == HttpStatusCode.PartialContent && existingBytes > 0;
        long downloaded = append ? existingBytes : 0;

        Stream remote = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (remote.ConfigureAwait(false))
        {
            FileMode mode = append ? FileMode.Append : FileMode.Create;
            FileStream local = new(partPath, mode, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await using (local.ConfigureAwait(false))
            {
                byte[] buffer = new byte[81920];
                long startTimestamp = Stopwatch.GetTimestamp();
                long sessionBytes = 0;
                using CancellationTokenSource stalled = new(Timeout.InfiniteTimeSpan, timeProvider);
                using CancellationTokenSource reading = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stalled.Token);
                while (true)
                {
                    int read;
                    stalled.CancelAfter(s_stallLimit);
                    try
                    {
                        read = await remote.ReadAsync(buffer, reading.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        throw new HttpRequestException("The download stopped sending data.", ex);
                    }

                    if (read == 0)
                    {
                        break;
                    }

                    // Writing to a slow disk is not the server's silence.
                    stalled.CancelAfter(Timeout.InfiniteTimeSpan);
                    await local.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    downloaded += read;
                    sessionBytes += read;
                    double elapsedSeconds = Math.Max(Stopwatch.GetElapsedTime(startTimestamp).TotalSeconds, 0.05d);
                    onProgress?.Invoke(new ArtifactDownloadProgress(downloaded, artifact.SizeBytes, sessionBytes / elapsedSeconds));
                }
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
