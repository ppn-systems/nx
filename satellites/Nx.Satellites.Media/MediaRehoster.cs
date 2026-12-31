// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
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
/// <param name="IsStorageFailure">Whether the download worked and the bucket write or the record failed.</param>
public sealed record MediaRehostResult(
    MediaDownloadFailure Failure,
    bool IsTransient,
    Guid ObjectId = default,
    string ContentType = "",
    long SizeBytes = 0,
    string FileName = "",
    bool IsStorageFailure = false)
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
    // One limit per cleanup step: two of them together stay inside the connectors' 10 s shutdown budget.
    private static readonly TimeSpan s_cleanupTimeout = TimeSpan.FromSeconds(4);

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
        MediaRehostResult stored = new(MediaDownloadFailure.None, IsTransient: false, objectId.Value, contentType, download.Bytes.Length, fileName);
        MediaRehostResult failed = new(MediaDownloadFailure.Transport, IsTransient: true, IsStorageFailure: true);
        try
        {
            await _blobs.PutAsync(record.ObjectKey, download.Bytes, contentType, ct).ConfigureAwait(false);
        }
        catch (MediaStorageException ex)
        {
            _logger.MediaUploadFailed(request.Kind, MediaErrorDescription.Of(ex));
            if (!MediaErrorDescription.IsRefusedByBucket(ex))
            {
                // The bucket may hold the file although the answer was lost, and no record will ever name it.
                _logger.MediaPutUnanswered(request.Kind, request.OrganizationId.Value, record.Id.Value);
                await this.RemoveAsync(request.Kind, record).ConfigureAwait(false);
            }

            return failed;
        }
        catch (OperationCanceledException)
        {
            _logger.MediaPutUnanswered(request.Kind, request.OrganizationId.Value, record.Id.Value);
            await this.RemoveAsync(request.Kind, record).ConfigureAwait(false);
            throw;
        }

        if (ct.IsCancellationRequested)
        {
            // The record was never sent, so the file has no other owner.
            await this.RemoveAsync(request.Kind, record).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }

        if (!await this.TryRecordAsync(request, record, ct).ConfigureAwait(false))
        {
            return failed;
        }

        _logger.MediaRehosted(request.Kind, contentType, download.Bytes.Length);
        return stored;
    }

    // True when the record exists. The file is removed only on evidence that the database refused the record; when the outcome is
    // unknown (the answer was lost, the call timed out or was cancelled) it is kept, because the record may have been committed.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever failed, the file just written must be accounted for; an unexpected failure is rethrown.")]
    private async Task<bool> TryRecordAsync(MediaRehostRequest request, StorageObjectRecord record, CancellationToken ct)
    {
        try
        {
            await _media.InsertOmniMediaObjectAsync(request.OrganizationId, record, ct).ConfigureAwait(false);
            return true;
        }
        catch (DbException ex) when (MediaErrorDescription.IsRefusedByDatabase(ex))
        {
            _logger.MediaRecordFailed(request.Kind, MediaErrorDescription.Of(ex));
            await this.RemoveAsync(request.Kind, record).ConfigureAwait(false);
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.MediaRecordFailed(request.Kind, MediaErrorDescription.Of(ex));
            if (ct.IsCancellationRequested)
            {
                // Sending again could create a record that the caller, who has given up, would never reference.
                _logger.MediaFileUnsettled(request.Kind, record.OrganizationId.Value, record.Id.Value, MediaErrorDescription.Of(ex));
                ct.ThrowIfCancellationRequested();
            }

            bool recorded = await this.SettleAsync(request.Kind, record).ConfigureAwait(false);
            if (ct.IsCancellationRequested)
            {
                // A record may exist now that nothing will reference.
                _logger.MediaFileUnsettled(request.Kind, record.OrganizationId.Value, record.Id.Value, MediaErrorDescription.Of(ex));
                ct.ThrowIfCancellationRequested();
            }

            if (!recorded && ex is not (DbException or TimeoutException or IOException or OperationCanceledException))
            {
                throw;
            }

            return recorded;
        }
    }

    // Sends the same record once more: the insert is "ON CONFLICT DO NOTHING" on the primary key, so it succeeds whether the
    // first statement was committed, is still running (it is waited for) or never arrived, and the record then exists. A
    // failure proves nothing, so the file stays and its ids are logged for the operator.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Best effort: the first failure is already reported and must not be masked.")]
    private async Task<bool> SettleAsync(string kind, StorageObjectRecord record)
    {
        using CancellationTokenSource limit = new(s_cleanupTimeout, _time);
        try
        {
            await _media.InsertOmniMediaObjectAsync(record.OrganizationId, record, limit.Token).WaitAsync(limit.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.MediaFileUnsettled(kind, record.OrganizationId.Value, record.Id.Value, MediaErrorDescription.Of(ex));
            return false;
        }
    }

    // Best effort with its own time limit: the caller's cancellation must not leave the file behind.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Best effort: a failed removal is logged and never changes the outcome.")]
    private async Task RemoveAsync(string kind, StorageObjectRecord record)
    {
        using CancellationTokenSource limit = new(s_cleanupTimeout, _time);
        try
        {
            await _blobs.DeleteAsync(record.ObjectKey, limit.Token).WaitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.MediaRemovalFailed(kind, record.OrganizationId.Value, record.Id.Value, MediaErrorDescription.Of(ex));
        }
    }

    private MediaRehostResult Refuse(string kind, MediaDownloadFailure failure, bool isTransient)
    {
        _logger.MediaDownloadFailed(kind, failure);
        return new MediaRehostResult(failure, isTransient);
    }
}
