// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Access;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>
/// Application service authorizing private S3 object upload and download tickets.
/// </summary>
public sealed class StorageService : IStorageService
{
    private readonly IStorageObjectStore _objectStore;
    private readonly IRoomStore _roomStore;
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IStorageTicketSigner _ticketSigner;
    private readonly TimeProvider _time;
    private readonly string _sidecarBaseUrl;
    private readonly MediaAccess _omniMedia;
    private readonly StorageTransfer _transfer;

    /// <summary>Initializes a new <see cref="StorageService"/>.</summary>
    public StorageService(
        IStorageObjectStore objectStore,
        IRoomStore roomStore,
        IRoomAccessStore roomAccessStore,
        IMemberDirectoryReader memberDirectory,
        IStorageTicketSigner ticketSigner,
        TimeProvider time,
        string sidecarBaseUrl,
        MediaAccess omniMedia,
        IStoredObjectClient? inspector,
        StorageQuota quota,
        IStorageLinkIssuer? links = null)
    {
        ArgumentNullException.ThrowIfNull(objectStore);
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(ticketSigner);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(omniMedia);
        ArgumentNullException.ThrowIfNull(quota);
        ArgumentException.ThrowIfNullOrWhiteSpace(sidecarBaseUrl);

        _objectStore = objectStore;
        _roomStore = roomStore;
        _roomAccessStore = roomAccessStore;
        _memberDirectory = memberDirectory;
        _ticketSigner = ticketSigner;
        _time = time;
        _sidecarBaseUrl = sidecarBaseUrl.TrimEnd('/');
        _omniMedia = omniMedia;
        _transfer = new StorageTransfer(objectStore, time, inspector, quota, links);
    }

    /// <inheritdoc />
    public async Task<RequestObjectUploadTicketOutcome> RequestUploadAsync(
        RequestContext context,
        RequestObjectUploadTicketCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        // Staff files go up only through their own audited operation, which holds the member's rights to them.
        if (command.Purpose == StorageObjectPurpose.StaffRecordFile)
        {
            return new RequestObjectUploadTicketOutcome { Status = OpStatus.Invalid };
        }

        StorageTransfer.PreparedUpload prepared = await this.PrepareUploadAsync(context, command, ct).ConfigureAwait(false);
        if (prepared.Record is not { } record)
        {
            return new RequestObjectUploadTicketOutcome { Status = prepared.Status };
        }

        await _transfer.CreatePendingAsync(context, prepared, ct).ConfigureAwait(false);

        return new RequestObjectUploadTicketOutcome
        {
            Status = OpStatus.Ok,
            ObjectId = record.Id,
            SidecarBaseUrl = _sidecarBaseUrl,
            PresignTicket = _ticketSigner.Sign(prepared.Ticket!),
        };
    }

    /// <inheritdoc />
    public async Task<RequestObjectUploadLinkOutcome> RequestUploadLinkAsync(
        RequestContext context,
        RequestObjectUploadTicketCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new RequestObjectUploadLinkOutcome { Status = OpStatus.Unauthorized };
        }

        // The closed list of links, before every other check of the purpose: no way to files of chats or customers.
        if (!StorageDomainPolicy.IsUploadLinkPurpose(command.Purpose))
        {
            return new RequestObjectUploadLinkOutcome { Status = OpStatus.Invalid };
        }

        // The checks of an upload come before the link.
        StorageTransfer.PreparedUpload prepared = await this.PrepareUploadAsync(context, command, ct).ConfigureAwait(false);
        return await _transfer.IssueUploadLinkAsync(context, prepared, ct).ConfigureAwait(false);
    }

    private async Task<StorageTransfer.PreparedUpload> PrepareUploadAsync(
        RequestContext context,
        RequestObjectUploadTicketCommand command,
        CancellationToken ct)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return StorageTransfer.PreparedUpload.Refused(OpStatus.Unauthorized);
        }

        // Provider media is re-hosted by a satellite only; no client may upload with this purpose.
        if (command.Purpose == StorageObjectPurpose.OmniMedia)
        {
            return StorageTransfer.PreparedUpload.Refused(OpStatus.Forbidden);
        }

        // Data exports are generated by the Host only and delivered through the request-bound export opcode.
        if (command.Purpose == StorageObjectPurpose.DataExport)
        {
            return StorageTransfer.PreparedUpload.Refused(OpStatus.Invalid);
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
            return StorageTransfer.PreparedUpload.Refused(OpStatus.Invalid);
        }

        if (command.Purpose == StorageObjectPurpose.OrganizationLogo
            && !context.Permissions.HasPermission(Permissions.OrganizationSettingsManage))
        {
            return StorageTransfer.PreparedUpload.Refused(OpStatus.Forbidden);
        }

        // An omnichannel agent attaches images to customer replies without a room.
        bool roomless = command.Purpose == StorageObjectPurpose.ChatAttachment
            && (command.RoomId is null || command.RoomId.Value.IsEmpty)
            && context.Permissions.HasPermission(Permissions.OmnichannelConversationHandle);
        bool roomScoped = !roomless && command.Purpose is StorageObjectPurpose.RoomAvatar or StorageObjectPurpose.ChatAttachment;

        // A room-scoped upload with a room id gets the same active-member check (and Forbidden) from
        // RequireRoomMemberAsync below, so the standalone read runs only when that guard would not read.
        if (!roomScoped || command.RoomId is null || command.RoomId.Value.IsEmpty)
        {
            MemberRecord? caller = await CallerAccess
                .GetActiveCallerAsync(_memberDirectory, context, ct)
                .ConfigureAwait(false);
            if (caller is null)
            {
                return StorageTransfer.PreparedUpload.Refused(OpStatus.Forbidden);
            }
        }

        RoomId? scopedRoomId = null;

        if (roomScoped)
        {
            RoomAccessCheck access = await CallerRoomAccessGuard
                .RequireRoomMemberAsync(_roomAccessStore, context, command.RoomId ?? default, ct)
                .ConfigureAwait(false);
            if (!access.IsOk || access.Room is null)
            {
                return StorageTransfer.PreparedUpload.Refused(access.Status);
            }

            if (command.Purpose == StorageObjectPurpose.RoomAvatar
                && !RoomAuthorizer.CanEditRoomProfile(context.Role, access.Room, access.Membership))
            {
                return StorageTransfer.PreparedUpload.Refused(OpStatus.Forbidden);
            }

            if (command.Purpose == StorageObjectPurpose.ChatAttachment
                && !RoomAuthorizer.CanPostMessage(context.Permissions, access.Room, access.Membership))
            {
                return StorageTransfer.PreparedUpload.Refused(OpStatus.Forbidden);
            }

            scopedRoomId = access.Room.Id;
        }

        return await _transfer.PrepareAsync(context, command, fileName, contentType, scopedRoomId, ct).ConfigureAwait(false);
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
        StorageObjectRecord? pending = await _transfer.FindOwnPendingAsync(context, objectId, ct).ConfigureAwait(false);
        if (pending is null || pending.Purpose == StorageObjectPurpose.StaffRecordFile)
        {
            return OpStatus.NotFound;
        }

        if (_transfer.CanVerify)
        {
            OpStatus verification = await _transfer.VerifyStoredObjectAsync(context, pending, ct).ConfigureAwait(false);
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

    /// <inheritdoc />
    public async Task<RequestObjectDownloadTicketOutcome> RequestDownloadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        (OpStatus status, StorageObjectRecord? record) = await this.AuthorizeDownloadAsync(context, objectId, ct).ConfigureAwait(false);
        if (record is null)
        {
            return new RequestObjectDownloadTicketOutcome { Status = status };
        }

        return new RequestObjectDownloadTicketOutcome
        {
            Status = OpStatus.Ok,
            SidecarBaseUrl = _sidecarBaseUrl,
            PresignTicket = _ticketSigner.Sign(_transfer.DownloadTicket(context, record)),
        };
    }

    /// <inheritdoc />
    public async Task<RequestObjectDownloadLinkOutcome> RequestDownloadLinkAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        // The checks of today come first and keep their answers: what the caller may not read stays NotFound.
        (OpStatus status, StorageObjectRecord? record) = await this.AuthorizeDownloadAsync(context, objectId, ct).ConfigureAwait(false);
        if (record is null)
        {
            return new RequestObjectDownloadLinkOutcome { Status = status };
        }

        if (!StorageDomainPolicy.IsDownloadLinkPurpose(record.Purpose))
        {
            return new RequestObjectDownloadLinkOutcome { Status = OpStatus.Invalid };
        }

        return await _transfer.IssueDownloadLinkAsync(context, record, ct).ConfigureAwait(false);
    }

    /// <summary>Returns the object the caller may read, or why not.</summary>
    private async Task<(OpStatus Status, StorageObjectRecord? Record)> AuthorizeDownloadAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct)
    {
        (OpStatus callerStatus, MemberRecord? _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return (callerStatus, null);
        }

        if (objectId.IsEmpty)
        {
            return (OpStatus.Invalid, null);
        }

        // Omnichannel objects may have no uploader row, so they are read through the omnichannel store first.
        StorageObjectRecord? record = await _omniMedia.FindAsync(context, objectId, ct).ConfigureAwait(false);
        record ??= await _objectStore
            .GetObjectAsync(context.OrganizationId, objectId, ct)
            .ConfigureAwait(false);

        // A staff file is handed out by its own operations alone, to its uploader too.
        if (record is null || record.Status != StorageObjectStatus.Committed
            || record.Purpose is StorageObjectPurpose.DataExport or StorageObjectPurpose.StaffRecordFile)
        {
            return (OpStatus.NotFound, null);
        }

        if (record.Purpose == StorageObjectPurpose.OmniMedia
            || (record.Purpose == StorageObjectPurpose.ChatAttachment && record.RoomId is null && record.UploaderId != context.MemberId))
        {
            // Visibility follows the conversations that reference the object; deny with NotFound to avoid confirming existence.
            if (!await _omniMedia.CanReadAsync(context, objectId, ct).ConfigureAwait(false))
            {
                return (OpStatus.NotFound, null);
            }
        }

        if (record.Purpose is StorageObjectPurpose.ChatAttachment or StorageObjectPurpose.RoomAvatar
            && record.RoomId is { } roomId)
        {
            // One read for the membership and the room: the files of a deleted room are gone for its former members too.
            // For an attachment the same read says whether the caller cleared every message that holds it.
            (RoomMemberRecord? membership, bool cleared) = record.Purpose == StorageObjectPurpose.ChatAttachment
                ? await _roomStore
                    .GetLiveRoomMemberForFileAsync(context.OrganizationId, roomId, context.MemberId, record.Id, ct)
                    .ConfigureAwait(false)
                : (await _roomStore
                    .GetLiveRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
                    .ConfigureAwait(false), false);

            if (membership is null || cleared)
            {
                return (OpStatus.NotFound, null);
            }
        }

        return (OpStatus.Ok, record);
    }
}
