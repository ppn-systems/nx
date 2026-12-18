// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Storage;

/// <summary>
/// Pure validation rules and server-generated object key construction for private S3 storage.
/// </summary>
public static class StorageDomainPolicy
{
    /// <summary>Maximum allowed image size for avatars and covers (10 MB).</summary>
    public const long MaxProfileImageBytes = 10L * 1024 * 1024;

    /// <summary>Maximum allowed attachment size in chat rooms (50 MB).</summary>
    public const long MaxChatAttachmentBytes = 50L * 1024 * 1024;

    /// <summary>Maximum character length of a stored display file name.</summary>
    public const int MaxFileNameLength = 200;

    /// <summary>Maximum character length of a MIME content type.</summary>
    public const int MaxContentTypeLength = 128;

    /// <summary>Default lifetime of a presigned ticket (5 minutes).</summary>
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Validates upload metadata and normalizes file name and content type.</summary>
    public static bool TryValidateUploadRequest(
        StorageObjectPurpose purpose,
        string? rawFileName,
        string? rawContentType,
        long sizeBytes,
        out string fileName,
        out string contentType)
    {
        fileName = string.Empty;
        contentType = string.Empty;

        long maxBytes = purpose is StorageObjectPurpose.ChatAttachment
            ? MaxChatAttachmentBytes
            : MaxProfileImageBytes;

        if (sizeBytes <= 0 || sizeBytes > maxBytes)
        {
            return false;
        }

        string safeName = Path.GetFileName((rawFileName ?? string.Empty).Trim());
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = purpose == StorageObjectPurpose.ChatAttachment ? "file.bin" : "image.png";
        }

        if (safeName.Length > MaxFileNameLength)
        {
            safeName = safeName[..MaxFileNameLength];
        }

        string mime = (rawContentType ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(mime) || mime.Length > MaxContentTypeLength || !mime.Contains('/', StringComparison.Ordinal))
        {
            mime = purpose == StorageObjectPurpose.ChatAttachment
                ? "application/octet-stream"
                : "image/png";
        }

        if (purpose is StorageObjectPurpose.UserAvatar or StorageObjectPurpose.UserCover or StorageObjectPurpose.RoomAvatar
            && !mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        fileName = safeName;
        contentType = mime;
        return true;
    }

    /// <summary>Builds a deterministic, tenant-isolated server-side object key (never using user-supplied paths).</summary>
    public static string BuildObjectKey(
        OrganizationId organizationId,
        StorageObjectPurpose purpose,
        StorageObjectId objectId)
    {
        string folder = purpose switch
        {
            StorageObjectPurpose.UserAvatar => "avatars",
            StorageObjectPurpose.UserCover => "covers",
            StorageObjectPurpose.RoomAvatar => "room-avatars",
            StorageObjectPurpose.ChatAttachment => "attachments",
            StorageObjectPurpose.OmniMedia => "omni-media",
            _ => "objects",
        };

        return $"{organizationId.Value:N}/{folder}/{objectId.Value:N}";
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="obj"/> is committed, matches <paramref name="expectedPurpose"/>,
    /// and (when specified) belongs to <paramref name="expectedRoomId"/>.
    /// </summary>
    public static bool IsValidCommittedObject(
        StorageObjectRecord? obj,
        StorageObjectPurpose expectedPurpose,
        RoomId? expectedRoomId = null)
        => obj is not null
            && obj.Status == StorageObjectStatus.Committed
            && obj.Purpose == expectedPurpose
            && (expectedRoomId is null || obj.RoomId == expectedRoomId.Value);
}
