// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Serialization;
using Nx.UI.Core.Storage;

namespace Nx.Shell.Services;

/// <summary>
/// AOT-safe HTTP client exchanging signed tickets with <c>Nx.Sidecar</c> for presigned S3 upload/download URLs
/// and caching immutable object bytes locally keyed strictly by <c>ObjectId</c>.
/// </summary>
public sealed class SidecarStorageHttpClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _cacheDir;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="SidecarStorageHttpClient"/>.</summary>
    public SidecarStorageHttpClient(string scopeKey, HttpClient? httpClient = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        string safeScope = scopeKey.Replace(':', '_').Replace('/', '_').Replace('\\', '_');
        _cacheDir = Path.Combine(ClientStoragePaths.MediaDirectory, safeScope);
    }

    /// <summary>Exchanges an upload ticket for a presigned URL and uploads <paramref name="data"/> directly.</summary>
    public async Task<bool> UploadAsync(
        string sidecarBaseUrl,
        string presignTicket,
        Guid objectId,
        string contentType,
        byte[] data,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sidecarBaseUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(presignTicket);
        ArgumentNullException.ThrowIfNull(data);

        string? presignedUrl = await this.RequestPresignedUrlAsync(sidecarBaseUrl, presignTicket, ct)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(presignedUrl))
        {
            return false;
        }

        using ByteArrayContent content = new(data);
        content.Headers.ContentType = MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? parsed)
            ? parsed
            : new MediaTypeHeaderValue("application/octet-stream");

        using HttpResponseMessage response = await _http
            .PutAsync(new Uri(presignedUrl, UriKind.Absolute), content, ct)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return false;
        }

        await this.WriteCacheAsync(objectId, data, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Returns cached bytes for <paramref name="objectId"/> or downloads via a fresh presigned URL.</summary>
    public async Task<byte[]?> DownloadAsync(
        Guid objectId,
        Func<CancellationToken, Task<(string SidecarBaseUrl, string PresignTicket)?>> ticketFactory,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ticketFactory);

        byte[]? cached = await this.TryReadCacheAsync(objectId, ct).ConfigureAwait(false);
        if (cached is not null)
        {
            return cached;
        }

        (string SidecarBaseUrl, string PresignTicket)? ticketInfo = await ticketFactory(ct).ConfigureAwait(false);
        if (ticketInfo is null)
        {
            return null;
        }

        string? presignedUrl = await this
            .RequestPresignedUrlAsync(ticketInfo.Value.SidecarBaseUrl, ticketInfo.Value.PresignTicket, ct)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(presignedUrl))
        {
            return null;
        }

        using HttpResponseMessage response = await _http
            .GetAsync(new Uri(presignedUrl, UriKind.Absolute), ct)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        byte[] data = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        await this.WriteCacheAsync(objectId, data, ct).ConfigureAwait(false);
        return data;
    }

    private async Task<string?> RequestPresignedUrlAsync(
        string sidecarBaseUrl,
        string presignTicket,
        CancellationToken ct)
    {
        string endpoint = sidecarBaseUrl.TrimEnd('/') + "/storage/presign";
        using HttpResponseMessage response = await _http.PostAsJsonAsync(
            new Uri(endpoint, UriKind.Absolute),
            new SidecarPresignRequest(presignTicket),
            SidecarClientJsonContext.Default.SidecarPresignRequest,
            ct).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        SidecarPresignResponse? payload = await response.Content.ReadFromJsonAsync(
            SidecarClientJsonContext.Default.SidecarPresignResponse,
            ct).ConfigureAwait(false);

        return payload?.Url;
    }

    private async Task<byte[]?> TryReadCacheAsync(Guid objectId, CancellationToken ct)
    {
        string path = Path.Combine(_cacheDir, objectId.ToString("N"));
        if (!File.Exists(path))
        {
            return null;
        }

        return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
    }

    private async Task WriteCacheAsync(Guid objectId, byte[] data, CancellationToken ct)
    {
        _ = Directory.CreateDirectory(_cacheDir);
        string path = Path.Combine(_cacheDir, objectId.ToString("N"));
        await File.WriteAllBytesAsync(path, data, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _http.Dispose();
    }
}
