// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Serialization;
using Nx.UI.Storage;

namespace Nx.Shell.Services.Storage;

/// <summary>
/// AOT-safe HTTP client exchanging signed tickets with <c>Nx.Sidecar</c> for presigned S3 upload/download URLs
/// and caching immutable object bytes locally keyed strictly by <c>ObjectId</c>.
/// </summary>
public sealed class SidecarStorageHttpClient : IDisposable
{
    private readonly HttpClient _http;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="SidecarStorageHttpClient"/>.</summary>
    public SidecarStorageHttpClient(string scopeKey, HttpClient? httpClient = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        this.Cache = new MediaDiskCache(scopeKey);
    }

    /// <summary>Per-scope on-disk media cache keyed by object id.</summary>
    public MediaDiskCache Cache { get; }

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

        SidecarPresignResponse? presigned = await this.RequestPresignAsync(sidecarBaseUrl, presignTicket, ct)
            .ConfigureAwait(false);
        string? presignedUrl = presigned?.Url;
        if (string.IsNullOrWhiteSpace(presignedUrl))
        {
            return false;
        }

        // The sidecar signs the server-normalized content type into the URL; the PUT must send exactly that value.
        string signedContentType = string.IsNullOrWhiteSpace(presigned?.ContentType) ? contentType : presigned.ContentType;
        using ByteArrayContent content = new(data);
        content.Headers.ContentType = MediaTypeHeaderValue.TryParse(signedContentType, out MediaTypeHeaderValue? parsed)
            ? parsed
            : new MediaTypeHeaderValue("application/octet-stream");

        using HttpResponseMessage response = await _http
            .PutAsync(new Uri(presignedUrl, UriKind.Absolute), content, ct)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return false;
        }

        await this.Cache.WriteAsync(objectId, data, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Returns cached bytes for <paramref name="objectId"/> or downloads via a fresh presigned URL.</summary>
    public async Task<byte[]?> DownloadAsync(
        Guid objectId,
        Func<CancellationToken, Task<(string SidecarBaseUrl, string PresignTicket)?>> ticketFactory,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ticketFactory);

        byte[]? cached = await this.Cache.TryReadAsync(objectId, ct).ConfigureAwait(false);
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
        await this.Cache.WriteAsync(objectId, data, ct).ConfigureAwait(false);
        return data;
    }

    private async Task<string?> RequestPresignedUrlAsync(
        string sidecarBaseUrl,
        string presignTicket,
        CancellationToken ct)
        => (await this.RequestPresignAsync(sidecarBaseUrl, presignTicket, ct).ConfigureAwait(false))?.Url;

    private async Task<SidecarPresignResponse?> RequestPresignAsync(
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

        return await response.Content.ReadFromJsonAsync(
            SidecarClientJsonContext.Default.SidecarPresignResponse,
            ct).ConfigureAwait(false);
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
