// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Media;

/// <summary>A re-hosted object: its storage id and the facts stored with it.</summary>
internal sealed record RehostedMedia(StorageObjectId ObjectId, string ContentType, long SizeBytes, string FileName);

/// <summary>The re-hosting class of a Zalo attachment; it decides which sniffed types and size cap apply.</summary>
internal enum ZaloMediaKind
{
    Image,
    Video,
    Audio,
    Document,
    Avatar,
}

/// <summary>
/// Downloads provider media inside the allowlist/SSRF guard, writes it to the private bucket under a server-built key and records
/// the <c>OmniMedia</c> storage object. Provider URLs, file names and bytes never reach logs.
/// </summary>
internal sealed class ZaloMediaRehoster : IDisposable
{
    private readonly GuardedMediaDownloader _downloader;
    private readonly IMediaBlobStore _blobs;
    private readonly IMediaObjectStore _media;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly long _maxBytes;
    private readonly long _videoMaxBytes;

    // The downloader buffers the whole body (about 3x its size at peak), so one download runs at a time per process.
    private readonly SemaphoreSlim _downloadGate = new(1, 1);

    public ZaloMediaRehoster(
        GuardedMediaDownloader downloader,
        IMediaBlobStore blobs,
        IMediaObjectStore media,
        TimeProvider time,
        ILogger logger,
        long maxBytes = ZaloMediaOptions.DefaultMaxBytes,
        long videoMaxBytes = ZaloMediaOptions.VideoMaxBytes)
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
        _maxBytes = maxBytes;
        _videoMaxBytes = videoMaxBytes;
    }

    public void Dispose() => _downloadGate.Dispose();

    /// <summary>Maps a Zalo.Net attachment type to its re-hosting kind; <see langword="null"/> for a type that is never downloaded.</summary>
    internal static ZaloMediaKind? KindFor(string providerType)
        => providerType switch
        {
            "chat.photo" or "chat.gif" => ZaloMediaKind.Image,
            "chat.video.msg" => ZaloMediaKind.Video,
            "chat.voice" => ZaloMediaKind.Audio,
            "share.file" => ZaloMediaKind.Document,
            _ => null,
        };

    /// <summary>
    /// Re-hosts one inbound attachment and returns its version 2 payload entry (no URL). A failed download or upload keeps the
    /// entry with <see cref="Guid.Empty"/> so the host shows a placeholder.
    /// </summary>
    public async Task<ZaloInboundAttachment> RehostAttachmentAsync(OrganizationId organizationId, ZaloAttachment attachment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        string type = attachment.Type ?? string.Empty;
        string fileName = attachment.FileName ?? string.Empty;

        ZaloMediaKind? kind = KindFor(type);
        RehostedMedia? stored = kind is null || string.IsNullOrEmpty(attachment.Url)
            ? null
            : await this.RehostAsync(organizationId, attachment.Url, fileName, kind.Value, ct).ConfigureAwait(false);
        return stored is null
            ? new ZaloInboundAttachment(string.Empty, fileName, type)
            : new ZaloInboundAttachment(string.Empty, fileName, type, stored.ObjectId.Value, stored.ContentType, stored.SizeBytes);
    }

    /// <summary>Re-hosts a contact avatar; <see langword="null"/> when it could not be stored.</summary>
    public Task<RehostedMedia?> RehostAvatarAsync(OrganizationId organizationId, string avatarUrl, CancellationToken ct)
        => this.RehostAsync(organizationId, avatarUrl, string.Empty, ZaloMediaKind.Avatar, ct);

    private async Task<RehostedMedia?> RehostAsync(OrganizationId organizationId, string url, string fileName, ZaloMediaKind kind, CancellationToken ct)
    {
        string kindName = kind.ToString();
        await _downloadGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            MediaDownloadResult download = await _downloader.DownloadAsync(url, ct).ConfigureAwait(false);
            if (!download.IsSuccess)
            {
                _logger.MediaDownloadFailed(kindName, download.Failure);
                return null;
            }

            // The provider's declared type is only a claim: the sniffed bytes decide whether this kind accepts them.
            if (!Accepts(kind, download.ContentType))
            {
                _logger.MediaDownloadFailed(kindName, MediaDownloadFailure.TypeMismatch);
                return null;
            }

            long cap = kind == ZaloMediaKind.Video ? _videoMaxBytes : _maxBytes;
            if (download.Bytes.Length > cap)
            {
                _logger.MediaDownloadFailed(kindName, MediaDownloadFailure.TooLarge);
                return null;
            }

            return await this.StoreAsync(organizationId, download, fileName, kindName, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _downloadGate.Release();
        }
    }

    private static bool Accepts(ZaloMediaKind kind, string sniffedType)
        => kind switch
        {
            ZaloMediaKind.Image or ZaloMediaKind.Avatar => sniffedType.StartsWith("image/", StringComparison.Ordinal),
            ZaloMediaKind.Video => sniffedType.StartsWith("video/", StringComparison.Ordinal),
            ZaloMediaKind.Audio => sniffedType.StartsWith("audio/", StringComparison.Ordinal) || sniffedType == "video/mp4",
            ZaloMediaKind.Document => true,
            _ => false,
        };

    private async Task<RehostedMedia?> StoreAsync(OrganizationId organizationId, MediaDownloadResult download, string fileName, string kindName, CancellationToken ct)
    {
        StorageObjectId objectId = StorageObjectId.NewVersion7();
        string key = StorageDomainPolicy.BuildObjectKey(organizationId, StorageObjectPurpose.OmniMedia, objectId);
        (int width, int height) = MediaSniffer.TryGetDimensions(download.Bytes, download.ContentType);
        string safeName = SafeFileName(fileName, download.ContentType);
        try
        {
            await _blobs.PutAsync(key, download.Bytes, download.ContentType, ct).ConfigureAwait(false);
            await _media.InsertOmniMediaObjectAsync(
                organizationId,
                new StorageObjectRecord
                {
                    OrganizationId = organizationId,
                    Id = objectId,
                    UploaderId = default,
                    Purpose = StorageObjectPurpose.OmniMedia,
                    ObjectKey = key,
                    OriginalFileName = safeName,
                    ContentType = download.ContentType,
                    SizeBytes = download.Bytes.Length,
                    ImageWidth = width,
                    ImageHeight = height,
                    Status = StorageObjectStatus.Committed,
                    CreatedAt = _time.GetUtcNow(),
                    CommittedAt = _time.GetUtcNow(),
                },
                ct).ConfigureAwait(false);
        }
        catch (MediaStorageException)
        {
            _logger.MediaUploadFailed(kindName);
            return null;
        }

        _logger.MediaRehosted(kindName, download.ContentType, download.Bytes.Length);
        return new RehostedMedia(objectId, download.ContentType, download.Bytes.Length, safeName);
    }

    private static string SafeFileName(string rawName, string contentType)
    {
        string name = System.IO.Path.GetFileName(rawName.Trim());
        if (name.Length > StorageDomainPolicy.MaxFileNameLength)
        {
            name = name[..StorageDomainPolicy.MaxFileNameLength];
        }

        return name.Length > 0 ? name : contentType switch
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
            "audio/aac" => "audio.aac",
            "audio/ogg" => "audio.ogg",
            "audio/wav" => "audio.wav",
            "application/pdf" => "file.pdf",
            _ => "file.bin",
        };
    }
}
