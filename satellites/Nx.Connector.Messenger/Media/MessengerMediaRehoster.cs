// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Internal;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.Http;
using Nx.Satellites.Media;

namespace Nx.Connector.Messenger.Media;

/// <summary>Outcome of re-hosting one attachment: the version 2 payload entry, or a failure code with its retry class.</summary>
internal sealed record MessengerRehostResult(MessengerInboundAttachment? Attachment, MediaDownloadFailure Failure, bool IsTransient)
{
    public bool IsSuccess => this.Attachment is not null;

    public static MessengerRehostResult Fail(MediaDownloadFailure failure, bool transient) => new(null, failure, transient);
}

/// <summary>
/// Downloads provider media inside the allowlist/SSRF guard, checks it against the declared attachment type, writes it to the private
/// bucket under a server-built, organization-scoped key and records the committed <c>OmniMedia</c> storage object. Provider URLs,
/// PSIDs and bytes never reach logs, keys or file names.
/// </summary>
internal sealed class MessengerMediaRehoster
{
    private readonly GuardedMediaDownloader _downloader;
    private readonly IMediaBlobStore _blobs;
    private readonly IMediaObjectStore _media;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    public MessengerMediaRehoster(
        GuardedMediaDownloader downloader,
        IMediaBlobStore blobs,
        IMediaObjectStore media,
        TimeProvider time,
        ILogger logger)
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

    /// <summary>Returns whether the provider attachment type is downloaded at all (image, video, audio, file).</summary>
    public static bool IsDownloadableType(string type)
        => type is "image" or "video" or "audio" or "file";

    /// <summary>Re-hosts one attachment; never throws for provider-side or storage failures.</summary>
    public async Task<MessengerRehostResult> RehostAsync(OrganizationId organizationId, string type, string url, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(url);
        if (!IsDownloadableType(type))
        {
            return MessengerRehostResult.Fail(MediaDownloadFailure.UnsupportedType, transient: false);
        }

        MediaDownloadResult download = await _downloader.DownloadAsync(url, ct).ConfigureAwait(false);
        if (!download.IsSuccess)
        {
            _logger.MediaDownloadFailed(type, download.Failure);
            return MessengerRehostResult.Fail(download.Failure, download.IsTransient);
        }

        string contentType = download.ContentType;
        if (!MatchesDeclaredType(type, contentType))
        {
            _logger.MediaDownloadFailed(type, MediaDownloadFailure.TypeMismatch);
            return MessengerRehostResult.Fail(MediaDownloadFailure.TypeMismatch, transient: false);
        }

        StorageObjectId objectId = StorageObjectId.NewVersion7();
        string key = StorageDomainPolicy.BuildObjectKey(organizationId, StorageObjectPurpose.OmniMedia, objectId);
        string fileName = FileNameFor(contentType);
        (int width, int height) = MediaSniffer.TryGetDimensions(download.Bytes, contentType);
        try
        {
            await _blobs.PutAsync(key, download.Bytes, contentType, ct).ConfigureAwait(false);
            DateTimeOffset now = _time.GetUtcNow();
            await _media.InsertOmniMediaObjectAsync(
                organizationId,
                new StorageObjectRecord
                {
                    OrganizationId = organizationId,
                    Id = objectId,
                    UploaderId = default,
                    Purpose = StorageObjectPurpose.OmniMedia,
                    ObjectKey = key,
                    OriginalFileName = fileName,
                    ContentType = contentType,
                    SizeBytes = download.Bytes.Length,
                    ImageWidth = width,
                    ImageHeight = height,
                    Status = StorageObjectStatus.Committed,
                    CreatedAt = now,
                    CommittedAt = now,
                },
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MediaStorageException or DbException)
        {
            // An orphaned blob (insert failed after the put) is out of scope; the retry writes a fresh key.
            _logger.MediaUploadFailed(type);
            return MessengerRehostResult.Fail(MediaDownloadFailure.Transport, transient: true);
        }

        _logger.MediaRehosted(type, contentType, download.Bytes.Length);
        return new MessengerRehostResult(
            new MessengerInboundAttachment(type, null, fileName, objectId.Value, contentType, download.Bytes.Length),
            MediaDownloadFailure.None,
            IsTransient: false);
    }

    // The provider's declared type is only a claim: the sniffed bytes must agree with it.
    private static bool MatchesDeclaredType(string type, string sniffed)
        => type switch
        {
            "image" => sniffed.StartsWith("image/", StringComparison.Ordinal),
            "video" => sniffed.StartsWith("video/", StringComparison.Ordinal),
            "audio" => sniffed.StartsWith("audio/", StringComparison.Ordinal) || sniffed == "video/mp4",
            "file" => true,
            _ => false,
        };

    private static string FileNameFor(string contentType)
        => contentType switch
        {
            "image/jpeg" => "image.jpg",
            "image/png" => "image.png",
            "image/gif" => "image.gif",
            "image/webp" => "image.webp",
            "video/mp4" => "video.mp4",
            "video/quicktime" => "video.mov",
            "video/webm" => "video.webm",
            "audio/mp4" => "audio.m4a",
            "audio/mpeg" => "audio.mp3",
            "audio/ogg" => "audio.ogg",
            "audio/aac" => "audio.aac",
            "audio/wav" => "audio.wav",
            "application/pdf" => "file.pdf",
            _ => "file.bin",
        };
}
