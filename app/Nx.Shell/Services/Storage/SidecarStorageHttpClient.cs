// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Serialization;
using Nx.UI.Core.Models;
using Nx.UI.Storage;

namespace Nx.Shell.Services.Storage;

/// <summary>
/// AOT-safe HTTP client exchanging signed tickets with <c>Nx.Sidecar</c> for presigned S3 upload/download URLs
/// and caching immutable object bytes locally keyed strictly by <c>ObjectId</c>.
/// A transfer is cut when no bytes move for <see cref="StallLimit"/>, not because it takes long.
/// </summary>
public sealed class SidecarStorageHttpClient : IDisposable
{
    /// <summary>The longest a transfer may move no bytes; also the fixed limit for asking for the presigned URL.</summary>
    internal static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The longest the answer to an upload may take after the last byte is written. The operating system may still be
    /// sending its buffer then, which on a slow line takes longer than <see cref="StallLimit"/>.
    /// </summary>
    internal static readonly TimeSpan UploadAnswerLimit = TimeSpan.FromMinutes(2);

    // Total upload limit: the base plus the time the size takes at this average rate. For the largest file it stays under
    // the hour after which the server sweeps a pending upload, so no file arrives after its record is gone.
    private static readonly TimeSpan s_uploadBaseLimit = TimeSpan.FromMinutes(5);
    private const int UploadFloorBytesPerSecond = 20 * 1024;

    private const long MaxDownloadBytes = ChatAttachmentPreview.MaxChatAttachmentBytes;

    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="SidecarStorageHttpClient"/>.</summary>
    public SidecarStorageHttpClient(string scopeKey, HttpClient? httpClient = null, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);

        // No timeout on the whole request: each step has its own deadline.
        _http = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _time = time ?? TimeProvider.System;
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
        MediaTypeHeaderValue mediaType = MediaTypeHeaderValue.TryParse(signedContentType, out MediaTypeHeaderValue? parsed)
            ? parsed
            : new MediaTypeHeaderValue("application/octet-stream");

        bool accepted = await TransferDeadline.RunAsync(
            _time,
            StallLimit,
            s_uploadBaseLimit + TimeSpan.FromSeconds((double)data.Length / UploadFloorBytesPerSecond),
            deadline => this.PutAsync(new Uri(presignedUrl, UriKind.Absolute), mediaType, data, deadline),
            ct).ConfigureAwait(false);
        if (!accepted)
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

        byte[]? data = await TransferDeadline.RunAsync(
            _time,
            StallLimit,
            total: null,
            deadline => this.GetAsync(new Uri(presignedUrl, UriKind.Absolute), deadline),
            ct).ConfigureAwait(false);
        if (data is null)
        {
            return null;
        }

        await this.Cache.WriteAsync(objectId, data, ct).ConfigureAwait(false);
        return data;
    }

    private async Task<bool> PutAsync(Uri url, MediaTypeHeaderValue mediaType, byte[] data, TransferDeadline deadline)
    {
        using ChunkedUploadContent content = new(
            data,
            chunkSent: () => deadline.Restart(StallLimit),
            allSent: () => deadline.Restart(UploadAnswerLimit));
        content.Headers.ContentType = mediaType;

        using HttpResponseMessage response = await _http.PutAsync(url, content, deadline.Token).ConfigureAwait(false);
        return response.IsSuccessStatusCode;
    }

    // Returns null for a refusal and for a body larger than any file this client accepts.
    private async Task<byte[]?> GetAsync(Uri url, TransferDeadline deadline)
    {
        using HttpResponseMessage response = await _http
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
            .ConfigureAwait(false);
        long? declared = response.Content.Headers.ContentLength;
        if (!response.IsSuccessStatusCode || declared > MaxDownloadBytes)
        {
            return null;
        }

        deadline.Restart(StallLimit);
        Stream body = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        await using (body.ConfigureAwait(false))
        {
            return declared is long length
                ? await ReadExactAsync(body, checked((int)length), deadline).ConfigureAwait(false)
                : await ReadToEndAsync(body, deadline).ConfigureAwait(false);
        }
    }

    // The length is known: one array, filled in place.
    private static async Task<byte[]> ReadExactAsync(Stream body, int length, TransferDeadline deadline)
    {
        byte[] data = new byte[length];
        int offset = 0;
        while (offset < length)
        {
            int read = await body
                .ReadAsync(data.AsMemory(offset, Math.Min(ChunkedUploadContent.ChunkBytes, length - offset)), deadline.Token)
                .ConfigureAwait(false);
            if (read == 0)
            {
                throw new HttpRequestException("The response ended before its declared length.");
            }

            offset += read;
            deadline.Restart(StallLimit);
        }

        return data;
    }

    private static async Task<byte[]?> ReadToEndAsync(Stream body, TransferDeadline deadline)
    {
        using MemoryStream collected = new();
        byte[] chunk = new byte[ChunkedUploadContent.ChunkBytes];
        int read;
        while ((read = await body.ReadAsync(chunk, deadline.Token).ConfigureAwait(false)) > 0)
        {
            if (collected.Length + read > MaxDownloadBytes)
            {
                return null;
            }

            await collected.WriteAsync(chunk.AsMemory(0, read), deadline.Token).ConfigureAwait(false);
            deadline.Restart(StallLimit);
        }

        return collected.ToArray();
    }

    private async Task<string?> RequestPresignedUrlAsync(
        string sidecarBaseUrl,
        string presignTicket,
        CancellationToken ct)
        => (await this.RequestPresignAsync(sidecarBaseUrl, presignTicket, ct).ConfigureAwait(false))?.Url;

    private Task<SidecarPresignResponse?> RequestPresignAsync(
        string sidecarBaseUrl,
        string presignTicket,
        CancellationToken ct)
        => TransferDeadline.RunAsync(
            _time,
            StallLimit,
            total: null,
            async deadline =>
            {
                string endpoint = sidecarBaseUrl.TrimEnd('/') + "/storage/presign";
                using HttpResponseMessage response = await _http.PostAsJsonAsync(
                    new Uri(endpoint, UriKind.Absolute),
                    new SidecarPresignRequest(presignTicket),
                    SidecarClientJsonContext.Default.SidecarPresignRequest,
                    deadline.Token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                return await response.Content.ReadFromJsonAsync(
                    SidecarClientJsonContext.Default.SidecarPresignResponse,
                    deadline.Token).ConfigureAwait(false);
            },
            ct);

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
