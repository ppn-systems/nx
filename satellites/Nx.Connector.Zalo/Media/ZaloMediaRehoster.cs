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

/// <summary>
/// Downloads provider media inside the allowlist/SSRF guard, writes it to the private bucket under a server-built key and records
/// the <c>OmniMedia</c> storage object. Provider URLs, file names and bytes never reach logs.
/// </summary>
internal sealed class ZaloMediaRehoster
{
    private readonly GuardedMediaDownloader _downloader;
    private readonly IMediaBlobStore _blobs;
    private readonly IMediaObjectStore _media;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    public ZaloMediaRehoster(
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

    /// <summary>
    /// Re-hosts one inbound attachment and returns its version 2 payload entry (no URL). A failed download or upload keeps the
    /// entry with <see cref="Guid.Empty"/> so the host shows a placeholder.
    /// </summary>
    public async Task<ZaloInboundAttachment> RehostAttachmentAsync(OrganizationId organizationId, ZaloAttachment attachment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        string type = attachment.Type ?? string.Empty;
        string fileName = attachment.FileName ?? string.Empty;

        RehostedMedia? stored = string.IsNullOrEmpty(attachment.Url)
            ? null
            : await this.RehostAsync(organizationId, attachment.Url, fileName, type, ct).ConfigureAwait(false);
        return stored is null
            ? new ZaloInboundAttachment(string.Empty, fileName, type)
            : new ZaloInboundAttachment(string.Empty, fileName, type, stored.ObjectId.Value, stored.ContentType, stored.SizeBytes);
    }

    /// <summary>Re-hosts a contact avatar; <see langword="null"/> when it could not be stored.</summary>
    public Task<RehostedMedia?> RehostAvatarAsync(OrganizationId organizationId, string avatarUrl, CancellationToken ct)
        => this.RehostAsync(organizationId, avatarUrl, string.Empty, "avatar", ct);

    private async Task<RehostedMedia?> RehostAsync(OrganizationId organizationId, string url, string fileName, string kind, CancellationToken ct)
    {
        MediaDownloadResult download = await _downloader.DownloadAsync(url, ct).ConfigureAwait(false);
        if (!download.IsSuccess)
        {
            _logger.MediaDownloadFailed(kind, download.Failure);
            return null;
        }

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
            _logger.MediaUploadFailed(kind);
            return null;
        }

        _logger.MediaRehosted(kind, download.ContentType, download.Bytes.Length);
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
            _ => "file.bin",
        };
    }
}
