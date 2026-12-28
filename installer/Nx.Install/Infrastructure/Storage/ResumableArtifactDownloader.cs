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
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.Install.Presentation;
using Nx.UI.Core.Updates;

namespace Nx.Install.Infrastructure.Storage;

/// <summary>Resilient <see cref="IArtifactDownloader"/> supporting retries, HTTP <c>Range</c> resume, and SHA-256 verification.</summary>
public sealed class ResumableArtifactDownloader : IArtifactDownloader
{
    private const int MaxDownloadAttempts = 3;
    private readonly HttpClient _httpClient;

    /// <summary>Initializes a new <see cref="ResumableArtifactDownloader"/>.</summary>
    public ResumableArtifactDownloader(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
    }

    /// <inheritdoc />
    public async Task DownloadAndVerifyAsync(
        BrandInstallProfile brand,
        ReleaseArtifactEntry artifact,
        string destinationPath,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brand);
        ArgumentNullException.ThrowIfNull(artifact);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        string partPath = destinationPath + ".part";
        Exception? lastFailure = null;

        for (int attempt = 1; attempt <= MaxDownloadAttempts; attempt++)
        {
            try
            {
                await this.DownloadAttemptAsync(brand, artifact, partPath, progress, cancellationToken).ConfigureAwait(false);
                lastFailure = null;
                break;
            }
            catch (Exception ex) when (attempt < MaxDownloadAttempts && (ex is HttpRequestException or IOException))
            {
                lastFailure = ex;
                progress?.Report(new InstallProgress(InstallStrings.RetryingDownload(attempt + 1, MaxDownloadAttempts), 0.15));
                await Task.Delay(400 * attempt, cancellationToken).ConfigureAwait(false);
            }
        }

        if (lastFailure is not null)
        {
            throw lastFailure;
        }

        FileInfo info = new(partPath);
        if (info.Length != artifact.SizeBytes)
        {
            TryDeleteFile(partPath);
            throw new InvalidOperationException($"Downloaded archive size ({info.Length}) does not match expected size ({artifact.SizeBytes}).");
        }

        if (!string.IsNullOrWhiteSpace(artifact.Sha256))
        {
            FileStream verifyStream = new(partPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            await using (verifyStream.ConfigureAwait(false))
            {
                string actualSha = await ReleaseManifestVerifier.ComputeSha256HexAsync(verifyStream, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(actualSha, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(partPath);
                    throw new InvalidOperationException("Downloaded archive SHA-256 verification failed.");
                }
            }
        }

        File.Move(partPath, destinationPath, overwrite: true);
    }

    private async Task DownloadAttemptAsync(
        BrandInstallProfile brand,
        ReleaseArtifactEntry artifact,
        string partPath,
        IProgress<InstallProgress>? progress,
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

        using HttpResponseMessage response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();

        bool append = response.StatusCode == HttpStatusCode.PartialContent && existingBytes > 0;
        long downloaded = append ? existingBytes : 0;
        long totalBytes = artifact.SizeBytes > 0
            ? artifact.SizeBytes
            : (response.Content.Headers.ContentLength ?? 0) + downloaded;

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
                int read;
                while ((read = await remote.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await local.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    downloaded += read;
                    sessionBytes += read;
                    if (totalBytes > 0)
                    {
                        double elapsedSec = Math.Max(Stopwatch.GetElapsedTime(startTimestamp).TotalSeconds, 0.05d);
                        double speedMb = sessionBytes / (1024d * 1024d) / elapsedSec;
                        double fraction = 0.15 + (0.65 * Math.Clamp((double)downloaded / totalBytes, 0d, 1d));
                        string detail = InstallStrings.DownloadDetail(
                            downloaded / (1024d * 1024d),
                            totalBytes / (1024d * 1024d),
                            speedMb);
                        progress?.Report(new InstallProgress(
                            InstallStrings.Downloading(brand.DisplayName, string.Empty).Trim(),
                            fraction,
                            detail));
                    }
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
