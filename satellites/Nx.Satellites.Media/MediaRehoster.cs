// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Satellites.Http;
using Nx.Satellites.Media.Internal;

namespace Nx.Satellites.Media;

/// <summary>One piece of provider media to re-host, with the facts its platform knows about it.</summary>
/// <param name="OrganizationId">The organization that owns the object.</param>
/// <param name="Url">The provider URL; never logged or stored.</param>
/// <param name="Kind">A fixed label of the platform's attachment type, for logs only.</param>
/// <param name="Family">The family the sniffed bytes must belong to.</param>
/// <param name="FileName">The file name to store, already cleaned; empty takes the default of the sniffed type.</param>
/// <param name="MaxBytes">A cap below the downloader's own, when the platform has one for this type.</param>
public sealed record MediaRehostRequest(
    OrganizationId OrganizationId,
    string Url,
    string Kind,
    MediaFamily Family,
    string FileName = "",
    long MaxBytes = long.MaxValue);

/// <summary>Outcome of re-hosting: the stored object, or a failure code with its retry class.</summary>
/// <param name="Failure">The failure code; a failed put or insert reports <see cref="MediaDownloadFailure.Transport"/>.</param>
/// <param name="IsTransient">Whether a later attempt can succeed.</param>
/// <param name="ObjectId">The storage object; empty on failure.</param>
/// <param name="ContentType">The sniffed content type.</param>
/// <param name="SizeBytes">The stored size.</param>
/// <param name="FileName">The stored file name.</param>
public sealed record MediaRehostResult(
    MediaDownloadFailure Failure,
    bool IsTransient,
    Guid ObjectId = default,
    string ContentType = "",
    long SizeBytes = 0,
    string FileName = "")
{
    /// <summary>Gets whether the object was stored.</summary>
    public bool IsSuccess => this.Failure == MediaDownloadFailure.None;
}

/// <summary>
/// Downloads provider media inside the allowlist/SSRF guard, checks the sniffed bytes against the claimed family, writes them to the private
/// bucket under a server-built, organization-scoped key and records the committed <c>OmniMedia</c> storage object. Provider URLs, file names,
/// provider user ids and bytes never reach logs. Each download is buffered in memory, so the caller bounds how many run at once.
/// </summary>
public sealed class MediaRehoster
{
    private readonly GuardedMediaDownloader _downloader;
    private readonly IMediaBlobStore _blobs;
    private readonly IMediaObjectStore _media;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="MediaRehoster"/> class.</summary>
    /// <param name="downloader">The guarded downloader of the platform.</param>
    /// <param name="blobs">The private bucket.</param>
    /// <param name="media">The storage object records.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The logger.</param>
    public MediaRehoster(GuardedMediaDownloader downloader, IMediaBlobStore blobs, IMediaObjectStore media, TimeProvider time, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(downloader);
        ArgumentNullException.ThrowIfNull(blobs);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _downloader = downloader;
        _blobs = blobs;
        _media = media;
        _time = time;
        _logger = logger;
    }

    /// <summary>Re-hosts one piece of media; never throws for provider, bucket or database failures.</summary>
    /// <param name="request">What to re-host.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The stored object or the failure.</returns>
    public async Task<MediaRehostResult> RehostAsync(MediaRehostRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        MediaDownloadResult download = await _downloader.DownloadAsync(request.Url, ct).ConfigureAwait(false);
        if (!download.IsSuccess)
        {
            return this.Refuse(request.Kind, download.Failure, download.IsTransient);
        }

        // The provider's declared type is only a claim: the sniffed bytes decide whether it is accepted.
        string contentType = download.ContentType;
        if (!MediaSniffer.IsAcceptable(contentType, request.Family))
        {
            return this.Refuse(request.Kind, MediaDownloadFailure.TypeMismatch, isTransient: false);
        }

        if (download.Bytes.Length > request.MaxBytes)
        {
            return this.Refuse(request.Kind, MediaDownloadFailure.TooLarge, isTransient: false);
        }

        StorageObjectId objectId = StorageObjectId.NewVersion7();
        string fileName = request.FileName.Length > 0 ? request.FileName : MediaFileName.DefaultFor(contentType);
        (int width, int height) = MediaSniffer.TryGetDimensions(download.Bytes, contentType);
        StorageObjectRecord record = StorageDomainPolicy.NewCommittedOmniMedia(
            request.OrganizationId, objectId, fileName, contentType, download.Bytes.Length, width, height, _time.GetUtcNow());
        try
        {
            await _blobs.PutAsync(record.ObjectKey, download.Bytes, contentType, ct).ConfigureAwait(false);
            await _media.InsertOmniMediaObjectAsync(request.OrganizationId, record, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MediaStorageException or DbException)
        {
            // A blob whose insert failed stays in the bucket; a later attempt writes a fresh key.
            _logger.MediaUploadFailed(request.Kind);
            return new MediaRehostResult(MediaDownloadFailure.Transport, IsTransient: true);
        }

        _logger.MediaRehosted(request.Kind, contentType, download.Bytes.Length);
        return new MediaRehostResult(MediaDownloadFailure.None, IsTransient: false, objectId.Value, contentType, download.Bytes.Length, fileName);
    }

    private MediaRehostResult Refuse(string kind, MediaDownloadFailure failure, bool isTransient)
    {
        _logger.MediaDownloadFailed(kind, failure);
        return new MediaRehostResult(failure, isTransient);
    }
}
