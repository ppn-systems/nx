// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using Nx.Contracts.Identity.StaffRecords;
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

    /// <summary>
    /// What the object of a staff file is called: the real name is personal data and lives with the file, not here.
    /// </summary>
    public const string StaffFileObjectName = "staff-record-file";

    /// <summary>Maximum character length of a stored display file name.</summary>
    public const int MaxFileNameLength = 200;

    /// <summary>Maximum character length of a MIME content type.</summary>
    public const int MaxContentTypeLength = 128;

    /// <summary>
    /// Age after which a pending upload is abandoned: it can no longer be completed and the pending-object sweeper removes it.
    /// More than 5x the longest a presigned PUT can still be valid (its ticket's lifetime).
    /// </summary>
    public static readonly TimeSpan PendingUploadRetention = TimeSpan.FromHours(1);

    /// <summary>Default lifetime of a presigned ticket (5 minutes).</summary>
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long a presigned link made now may live: until its ticket ends, and never longer than
    /// <see cref="TicketLifetime"/>.
    /// </summary>
    public static TimeSpan LinkLifetime(long ticketExpiresAtUnixMs, DateTimeOffset nowUtc)
    {
        TimeSpan left = TimeSpan.FromMilliseconds(ticketExpiresAtUnixMs - nowUtc.ToUnixTimeMilliseconds());
        return left < TicketLifetime ? left : TicketLifetime;
    }

    /// <summary>
    /// The closed list of upload links: whether a finished upload link may be had for <paramref name="purpose"/>.
    /// </summary>
    public static bool IsUploadLinkPurpose(StorageObjectPurpose purpose) => purpose switch
    {
        StorageObjectPurpose.OrganizationLogo => true,
        StorageObjectPurpose.UserAvatar => false,
        StorageObjectPurpose.UserCover => false,
        StorageObjectPurpose.RoomAvatar => false,
        StorageObjectPurpose.ChatAttachment => false,
        StorageObjectPurpose.OmniMedia => false,
        StorageObjectPurpose.DataExport => false,
        StorageObjectPurpose.StaffRecordFile => false,
        _ => false,
    };

    /// <summary>
    /// Whether the generic request for a finished download link serves <paramref name="purpose"/>. The pictures members set
    /// of themselves are loaded and never uploaded by this way.
    /// </summary>
    public static bool IsDownloadLinkPurpose(StorageObjectPurpose purpose) => purpose switch
    {
        StorageObjectPurpose.OrganizationLogo => true,
        StorageObjectPurpose.UserAvatar => true,
        StorageObjectPurpose.UserCover => false,
        StorageObjectPurpose.RoomAvatar => false,
        StorageObjectPurpose.ChatAttachment => false,
        StorageObjectPurpose.OmniMedia => false,
        StorageObjectPurpose.DataExport => false,
        StorageObjectPurpose.StaffRecordFile => false,
        _ => false,
    };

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

        // A staff file is never renamed or retyped: a type that is missing or not listed is refused, not replaced.
        if (purpose == StorageObjectPurpose.StaffRecordFile)
        {
            if (sizeBytes <= 0 || sizeBytes > StaffFileLimits.MaxBytes
                || !TryNormalizeContentType(rawContentType, out string staffType)
                || !StaffFileLimits.ContentTypes.Contains(staffType))
            {
                return false;
            }

            fileName = StaffFileObjectName;
            contentType = staffType;
            return true;
        }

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

        string mime = TryNormalizeContentType(rawContentType, out string normalized)
            ? normalized
            : purpose == StorageObjectPurpose.ChatAttachment
                ? "application/octet-stream"
                : "image/png";

        if (purpose is StorageObjectPurpose.UserAvatar or StorageObjectPurpose.UserCover or StorageObjectPurpose.RoomAvatar
            && !mime.StartsWith("image/", StringComparison.Ordinal))
        {
            return false;
        }

        // Every member's app draws the logo: only the raster types that are safe to render inline.
        if (purpose == StorageObjectPurpose.OrganizationLogo
            && !(mime.StartsWith("image/", StringComparison.Ordinal) && IsInlineSafeContentType(mime)))
        {
            return false;
        }

        fileName = safeName;
        contentType = mime;
        return true;
    }

    /// <summary>
    /// Normalizes a MIME content type: trims, drops parameters after the first <c>;</c>, lower-cases invariantly and accepts only
    /// <c>type/subtype</c> made of letters, digits and <c>. + _ -</c> (so no pipe, control character or whitespace can reach a signed header or ticket).
    /// </summary>
    public static bool TryNormalizeContentType(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxContentTypeLength)
        {
            return false;
        }

        ReadOnlySpan<char> span = raw.AsSpan();
        int semicolon = span.IndexOf(';');
        if (semicolon >= 0)
        {
            span = span[..semicolon];
        }

        span = span.Trim();
        int slash = span.IndexOf('/');
        if (slash <= 0 || slash >= span.Length - 1 || !IsValidMimeToken(span[..slash]) || !IsValidMimeToken(span[(slash + 1)..]))
        {
            return false;
        }

        normalized = string.Create(span.Length, span.ToString(), static (dest, src) => src.AsSpan().ToLowerInvariant(dest));
        return true;
    }

    /// <summary>
    /// Returns <see langword="true"/> only for raster image and video types that are safe to render inline from the file origin;
    /// every other type (including <c>image/svg+xml</c> and <c>text/html</c>) must be served as an attachment.
    /// </summary>
    public static bool IsInlineSafeContentType(string? contentType)
        => contentType is "image/png" or "image/jpeg" or "image/gif" or "image/webp"
            or "video/mp4" or "video/webm" or "video/quicktime";

    private static bool IsValidMimeToken(ReadOnlySpan<char> token)
    {
        if (token.Length is 0 or > 64 || !char.IsAsciiLetterOrDigit(token[0]))
        {
            return false;
        }

        for (int i = 1; i < token.Length; i++)
        {
            char c = token[i];
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '+' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Builds the committed, organization-scoped storage record of a rehosted omnichannel media file (no member uploader,
    /// created and committed at the same instant).
    /// </summary>
    public static StorageObjectRecord NewCommittedOmniMedia(
        OrganizationId organizationId,
        StorageObjectId objectId,
        string originalFileName,
        string contentType,
        long sizeBytes,
        int imageWidth,
        int imageHeight,
        DateTimeOffset now)
        => new()
        {
            OrganizationId = organizationId,
            Id = objectId,
            UploaderId = default,
            Purpose = StorageObjectPurpose.OmniMedia,
            ObjectKey = BuildObjectKey(organizationId, StorageObjectPurpose.OmniMedia, objectId),
            OriginalFileName = originalFileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            ImageWidth = imageWidth,
            ImageHeight = imageHeight,
            Status = StorageObjectStatus.Committed,
            CreatedAt = now,
            CommittedAt = now,
        };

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
            StorageObjectPurpose.DataExport => "data-exports",
            StorageObjectPurpose.OrganizationLogo => "organization-logos",
            StorageObjectPurpose.StaffRecordFile => "staff-records",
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
