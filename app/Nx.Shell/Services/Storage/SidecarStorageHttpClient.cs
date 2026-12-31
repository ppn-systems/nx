// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Serialization;
using Nx.UI.Core.Messages;
using Nx.UI.Storage;

namespace Nx.Shell.Services.Storage;

/// <summary>
/// AOT-safe HTTP client exchanging signed tickets with <c>Nx.Sidecar</c> for presigned S3 upload/download URLs
/// and caching immutable object bytes locally keyed strictly by <c>ObjectId</c>.
/// A transfer is cut when no bytes move for <see cref="StallLimit"/>, not because it takes long. Once the whole body of
/// an upload is taken, only its size-derived total limit applies. An upload link writes its object once: an upload
/// whose answer was lost is sent once more, and "the object exists" then means the earlier attempt arrived.
/// </summary>
public sealed class SidecarStorageHttpClient : IDisposable
{
    /// <summary>The longest a transfer may move no bytes; also the fixed limit for asking for the presigned URL.</summary>
    internal static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);

    // Total upload limit: the base plus the time the size takes at this average rate. For the largest file it stays under
    // the hour after which the server sweeps a pending upload, so no file arrives after its record is gone.
    private static readonly TimeSpan s_uploadBaseLimit = TimeSpan.FromMinutes(5);
    private const int UploadFloorBytesPerSecond = 20 * 1024;

    private const long MaxDownloadBytes = ChatAttachmentPreview.MaxChatAttachmentBytes;

    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _disposing = new();
    private readonly CancellationToken _closed;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="SidecarStorageHttpClient"/>.</summary>
    public SidecarStorageHttpClient(string scopeKey, HttpClient? httpClient = null, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);

        // No timeout on the whole request: each step has its own deadline.
        _http = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _time = time ?? TimeProvider.System;
        _closed = _disposing.Token;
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

        using CancellationTokenSource open = CancellationTokenSource.CreateLinkedTokenSource(ct, _closed);
        SidecarPresignResponse? presigned = await this.RequestPresignAsync(sidecarBaseUrl, presignTicket, open.Token)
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
            deadline => this.PutAsync(new Uri(presignedUrl, UriKind.Absolute), mediaType, presigned?.Headers, data, deadline),
            open.Token).ConfigureAwait(false);
        if (!accepted)
        {
            return false;
        }

        open.Token.ThrowIfCancellationRequested();
        await this.Cache.WriteAsync(objectId, data, open.Token).ConfigureAwait(false);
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

        using CancellationTokenSource open = CancellationTokenSource.CreateLinkedTokenSource(ct, _closed);
        (string SidecarBaseUrl, string PresignTicket)? ticketInfo = await ticketFactory(open.Token).ConfigureAwait(false);
        if (ticketInfo is null)
        {
            return null;
        }

        string? presignedUrl = await this
            .RequestPresignedUrlAsync(ticketInfo.Value.SidecarBaseUrl, ticketInfo.Value.PresignTicket, open.Token)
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
            open.Token).ConfigureAwait(false);
        if (data is null)
        {
            return null;
        }

        open.Token.ThrowIfCancellationRequested();
        await this.Cache.WriteAsync(objectId, data, open.Token).ConfigureAwait(false);
        return data;
    }

    // The answer to a whole body can be lost on the way. The body is then sent once more, which the store refuses where
    // the first one arrived.
    private async Task<bool> PutAsync(
        Uri url,
        MediaTypeHeaderValue mediaType,
        Dictionary<string, string>? headers,
        byte[] data,
        TransferDeadline deadline)
    {
        bool sentWhole = false;
        try
        {
            return await this.SendAsync(url, mediaType, headers, data, askFirst: false, () => sentWhole = true, deadline)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (sentWhole && ex is HttpRequestException or IOException)
        {
            deadline.Restart(StallLimit);
            return await this.SendAsync(url, mediaType, headers, data, askFirst: true, static () => { }, deadline)
                .ConfigureAwait(false);
        }
    }

    // True where the object is there: the store took this body, or holds the one an earlier attempt brought. The server
    // checks the object when the upload is completed.
    private async Task<bool> SendAsync(
        Uri url,
        MediaTypeHeaderValue mediaType,
        Dictionary<string, string>? headers,
        byte[] data,
        bool askFirst,
        Action sentWhole,
        TransferDeadline deadline)
    {
        // After the last byte is taken, the operating system, or a handler that drained the body at once, may still be sending it.
        using ChunkedUploadContent content = new(
            data,
            chunkSent: () => deadline.Restart(StallLimit),
            allSent: () =>
            {
                sentWhole();
                deadline.StopIdleLimit();
            });
        content.Headers.ContentType = mediaType;

        using HttpRequestMessage request = new(HttpMethod.Put, url) { Content = content };
        if (headers is not null)
        {
            foreach ((string name, string value) in headers)
            {
                _ = request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        // A second attempt is likely refused: ask before the bytes go out again.
        if (askFirst)
        {
            request.Headers.ExpectContinue = true;
        }

        using HttpResponseMessage response = await _http.SendAsync(request, deadline.Token).ConfigureAwait(false);
        return response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.PreconditionFailed;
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
        try
        {
            Stream body = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            await using (body.ConfigureAwait(false))
            {
                return declared is long length
                    ? await ReadExactAsync(body, checked((int)length), deadline).ConfigureAwait(false)
                    : await ReadToEndAsync(body, deadline).ConfigureAwait(false);
            }
        }
        catch (IOException ex)
        {
            // Every cut body reaches the caller as one type, whichever handler read it.
            deadline.Token.ThrowIfCancellationRequested();
            throw new HttpRequestException("The response body was cut short.", ex);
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

        // HttpClient.Dispose stops a request only until its headers arrive, so running bodies are cancelled here.
        _disposing.Cancel();
        _disposing.Dispose();
        _http.Dispose();
    }
}
