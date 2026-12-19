// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Storage;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>
/// Application service authorizing private S3 object upload and download tickets.
/// </summary>
public sealed class StorageService : IStorageService
{
    private readonly IStorageObjectStore _objectStore;
    private readonly IRoomStore _roomStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IStorageTicketSigner _ticketSigner;
    private readonly TimeProvider _time;
    private readonly string _sidecarBaseUrl;
    private readonly MediaAccess? _omniMedia;
    private readonly IStoredObjectInspector? _inspector;

    /// <summary>Initializes a new <see cref="StorageService"/>.</summary>
    public StorageService(
        IStorageObjectStore objectStore,
        IRoomStore roomStore,
        IMemberDirectoryReader memberDirectory,
        IStorageTicketSigner ticketSigner,
        TimeProvider time,
        string sidecarBaseUrl,
        MediaAccess? omniMedia = null,
        IStoredObjectInspector? inspector = null)
    {
        ArgumentNullException.ThrowIfNull(objectStore);
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(ticketSigner);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentException.ThrowIfNullOrWhiteSpace(sidecarBaseUrl);

        _objectStore = objectStore;
        _roomStore = roomStore;
        _memberDirectory = memberDirectory;
        _ticketSigner = ticketSigner;
        _time = time;
        _sidecarBaseUrl = sidecarBaseUrl.TrimEnd('/');
        _omniMedia = omniMedia;
        _inspector = inspector;
    }

    /// <inheritdoc />
    public async Task<RequestObjectUploadOutcome> RequestUploadAsync(
        RequestContext context,
        RequestObjectUploadCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new RequestObjectUploadOutcome { Status = OpStatus.Unauthorized };
        }

        // Provider media is re-hosted by a satellite only; no client may upload with this purpose.
        if (command.Purpose == StorageObjectPurpose.OmniMedia)
        {
            return new RequestObjectUploadOutcome { Status = OpStatus.Forbidden };
        }

        if (!Enum.IsDefined(command.Purpose)
            || !StorageDomainPolicy.TryValidateUploadRequest(
            command.Purpose,
            command.OriginalFileName,
            command.ContentType,
            command.SizeBytes,
            out string fileName,
            out string contentType))
        {
            return new RequestObjectUploadOutcome { Status = OpStatus.Invalid };
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new RequestObjectUploadOutcome { Status = OpStatus.Forbidden };
        }

        RoomId? scopedRoomId = null;

        // An omnichannel agent attaches images to customer replies without a room.
        bool roomless = command.Purpose == StorageObjectPurpose.ChatAttachment
            && (command.RoomId is null || command.RoomId.Value.IsEmpty)
            && context.Permissions.HasPermission(Permissions.OmnichannelConversationHandle);
        if (!roomless && command.Purpose is StorageObjectPurpose.RoomAvatar or StorageObjectPurpose.ChatAttachment)
        {
            RoomAccessCheck access = await CallerRoomAccessGuard
                .RequireRoomMemberAsync(_memberDirectory, _roomStore, context, command.RoomId ?? default, requireActiveRoom: true, ct)
                .ConfigureAwait(false);
            if (!access.IsOk || access.Room is null)
            {
                return new RequestObjectUploadOutcome { Status = access.Status };
            }

            if (command.Purpose == StorageObjectPurpose.RoomAvatar
                && !RoomAuthorizer.CanEditRoomProfile(context.Role, access.Room, access.Membership))
            {
                return new RequestObjectUploadOutcome { Status = OpStatus.Forbidden };
            }

            if (command.Purpose == StorageObjectPurpose.ChatAttachment
                && !RoomAuthorizer.CanPostMessage(context.Permissions, access.Room, access.Membership))
            {
                return new RequestObjectUploadOutcome { Status = OpStatus.Forbidden };
            }

            scopedRoomId = access.Room.Id;
        }

        DateTimeOffset now = _time.GetUtcNow();
        StorageObjectId objectId = StorageObjectId.NewVersion7();
        string objectKey = StorageDomainPolicy.BuildObjectKey(context.OrganizationId, command.Purpose, objectId);
        DateTimeOffset expiresAt = now.Add(StorageDomainPolicy.TicketLifetime);

        StorageObjectRecord record = new()
        {
            OrganizationId = context.OrganizationId,
            Id = objectId,
            UploaderId = context.MemberId,
            RoomId = scopedRoomId,
            Purpose = command.Purpose,
            ObjectKey = objectKey,
            OriginalFileName = fileName,
            ContentType = contentType,
            SizeBytes = command.SizeBytes,
            ImageWidth = Math.Max(0, command.ImageWidth),
            ImageHeight = Math.Max(0, command.ImageHeight),
            Status = StorageObjectStatus.Pending,
            CreatedAt = now,
        };

        await _objectStore.CreatePendingObjectAsync(context.OrganizationId, record, ct).ConfigureAwait(false);

        long expiresUnixMs = expiresAt.ToUnixTimeMilliseconds();
        string ticket = _ticketSigner.Sign(new StoragePresignTicket
        {
            Method = "PUT",
            OrganizationId = context.OrganizationId,
            ObjectId = objectId,
            ObjectKey = objectKey,
            ContentType = contentType,
            SizeBytes = command.SizeBytes,
            ExpiresAtUnixMs = expiresUnixMs,
        });

        return new RequestObjectUploadOutcome
        {
            Status = OpStatus.Ok,
            ObjectId = objectId,
            SidecarBaseUrl = _sidecarBaseUrl,
            PresignTicket = ticket,
            ExpiresAtUnixMs = expiresUnixMs,
        };
    }

    /// <inheritdoc />
    public async Task<OpStatus> CompleteUploadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        (OpStatus callerStatus, MemberRecord? _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return callerStatus;
        }

        if (objectId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        // A pending upload older than the sweep retention is abandoned: the sweeper may already be removing it, so it can no longer be completed.
        StorageObjectRecord? pending = await _objectStore
            .GetObjectAsync(context.OrganizationId, objectId, ct)
            .ConfigureAwait(false);
        if (pending is null
            || pending.Status != StorageObjectStatus.Pending
            || pending.UploaderId != context.MemberId
            || _time.GetUtcNow() - pending.CreatedAt >= StorageDomainPolicy.PendingUploadRetention)
        {
            return OpStatus.NotFound;
        }

        if (_inspector is not null)
        {
            OpStatus verification = await this.VerifyStoredObjectAsync(context, pending, ct).ConfigureAwait(false);
            if (verification != OpStatus.Ok)
            {
                return verification;
            }
        }

        bool committed = await _objectStore
            .CommitObjectAsync(context.OrganizationId, objectId, context.MemberId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        return committed ? OpStatus.Ok : OpStatus.NotFound;
    }

    /// <summary>
    /// Verifies the bytes behind a pending row before it is committed: the object must exist and match the declared
    /// size and normalized content type. A mismatch deletes the object; the row stays pending for the sweeper.
    /// </summary>
    private async Task<OpStatus> VerifyStoredObjectAsync(RequestContext context, StorageObjectRecord record, CancellationToken ct)
    {
        StorageObjectId objectId = record.Id;
        StoredObjectProbe probe = await _inspector!
            .HeadAsync(context.OrganizationId, objectId, record.ObjectKey, ct)
            .ConfigureAwait(false);
        if (probe.Status == StoredObjectProbeStatus.Missing)
        {
            return OpStatus.NotFound;
        }

        if (probe.Status != StoredObjectProbeStatus.Found)
        {
            return OpStatus.Unavailable;
        }

        string storedType = StorageDomainPolicy.TryNormalizeContentType(probe.ContentType, out string normalized)
            ? normalized
            : string.Empty;
        if (probe.SizeBytes != record.SizeBytes
            || !string.Equals(storedType, record.ContentType, StringComparison.Ordinal))
        {
            _ = await _inspector
                .DeleteAsync(context.OrganizationId, objectId, record.ObjectKey, ct)
                .ConfigureAwait(false);
            return OpStatus.Invalid;
        }

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<RequestObjectDownloadOutcome> RequestDownloadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        (OpStatus callerStatus, MemberRecord? _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return new RequestObjectDownloadOutcome { Status = callerStatus };
        }

        if (objectId.IsEmpty)
        {
            return new RequestObjectDownloadOutcome { Status = OpStatus.Invalid };
        }

        // Omnichannel objects may have no uploader row, so they are read through the omnichannel store first.
        StorageObjectRecord? record = _omniMedia is null
            ? null
            : await _omniMedia.FindAsync(context, objectId, ct).ConfigureAwait(false);
        record ??= await _objectStore
            .GetObjectAsync(context.OrganizationId, objectId, ct)
            .ConfigureAwait(false);

        if (record is null || record.Status != StorageObjectStatus.Committed)
        {
            return new RequestObjectDownloadOutcome { Status = OpStatus.NotFound };
        }

        if (record.Purpose == StorageObjectPurpose.OmniMedia
            || (record.Purpose == StorageObjectPurpose.ChatAttachment && record.RoomId is null && record.UploaderId != context.MemberId))
        {
            // Visibility follows the conversations that reference the object; deny with NotFound to avoid confirming existence.
            if (_omniMedia is null || !await _omniMedia.CanReadAsync(context, objectId, ct).ConfigureAwait(false))
            {
                return new RequestObjectDownloadOutcome { Status = OpStatus.NotFound };
            }
        }

        if (record.Purpose is StorageObjectPurpose.ChatAttachment or StorageObjectPurpose.RoomAvatar
            && record.RoomId is { } roomId)
        {
            RoomMemberRecord? membership = await _roomStore
                .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
                .ConfigureAwait(false);

            if (membership is null)
            {
                return new RequestObjectDownloadOutcome { Status = OpStatus.NotFound };
            }
        }

        DateTimeOffset expiresAt = _time.GetUtcNow().Add(StorageDomainPolicy.TicketLifetime);
        long expiresUnixMs = expiresAt.ToUnixTimeMilliseconds();
        string ticket = _ticketSigner.Sign(new StoragePresignTicket
        {
            Method = "GET",
            OrganizationId = context.OrganizationId,
            ObjectId = record.Id,
            ObjectKey = record.ObjectKey,
            ContentType = record.ContentType,
            SizeBytes = record.SizeBytes,
            ExpiresAtUnixMs = expiresUnixMs,
        });

        return new RequestObjectDownloadOutcome
        {
            Status = OpStatus.Ok,
            ObjectId = record.Id,
            SidecarBaseUrl = _sidecarBaseUrl,
            PresignTicket = ticket,
            OriginalFileName = record.OriginalFileName,
            ContentType = record.ContentType,
            SizeBytes = record.SizeBytes,
            ExpiresAtUnixMs = expiresUnixMs,
        };
    }
}
