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
    /// <summary>How long the check of a stored staff file may take.</summary>
    public static readonly TimeSpan StaffFileCheckLimit = TimeSpan.FromSeconds(3);

    private readonly IStorageObjectStore _objectStore;
    private readonly IRoomStore _roomStore;
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IStorageTicketSigner _ticketSigner;
    private readonly TimeProvider _time;
    private readonly string _sidecarBaseUrl;
    private readonly MediaAccess _omniMedia;
    private readonly IStoredObjectClient? _inspector;
    private readonly StorageQuota _quota;
    private readonly IStorageLinkIssuer? _links;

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
        _inspector = inspector;
        _quota = quota;
        _links = links;
    }

    /// <inheritdoc />
    public async Task<RequestObjectUploadOutcome> RequestUploadAsync(
        RequestContext context,
        RequestObjectUploadCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        // Staff files go up only through their own audited operation, which holds the member's rights to them.
        if (command.Purpose == StorageObjectPurpose.StaffRecordFile)
        {
            return new RequestObjectUploadOutcome { Status = OpStatus.Invalid };
        }

        PreparedUpload prepared = await this.PrepareUploadAsync(context, command, ct).ConfigureAwait(false);
        if (prepared.Record is not { } record)
        {
            return new RequestObjectUploadOutcome { Status = prepared.Status };
        }

        await this.CreatePendingAsync(context, prepared, ct).ConfigureAwait(false);

        return new RequestObjectUploadOutcome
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
        RequestObjectUploadCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new RequestObjectUploadLinkOutcome { Status = OpStatus.Unauthorized };
        }

        // The closed list of links, before every other check of the purpose: no way to files of chats or customers.
        if (!IsUploadLinkPurpose(command.Purpose))
        {
            return new RequestObjectUploadLinkOutcome { Status = OpStatus.Invalid };
        }

        return await this.IssueUploadLinkAsync(context, command, ct).ConfigureAwait(false);
    }

    private static bool IsUploadLinkPurpose(StorageObjectPurpose purpose) => purpose == StorageObjectPurpose.OrganizationLogo;

    // The pictures members set of themselves are loaded and never uploaded by this way.
    private static bool IsDownloadLinkPurpose(StorageObjectPurpose purpose)
        => purpose is StorageObjectPurpose.OrganizationLogo or StorageObjectPurpose.UserAvatar;

    /// <summary>
    /// The checks of an upload, then the link and only then the pending row, so that a link that cannot be had leaves
    /// nothing behind. It does not consult the closed list; its caller does.
    /// </summary>
    private async Task<RequestObjectUploadLinkOutcome> IssueUploadLinkAsync(
        RequestContext context,
        RequestObjectUploadCommand command,
        CancellationToken ct)
    {
        PreparedUpload prepared = await this.PrepareUploadAsync(context, command, ct).ConfigureAwait(false);
        if (prepared.Record is not { } record)
        {
            return new RequestObjectUploadLinkOutcome { Status = prepared.Status };
        }

        StorageLink? link = null;
        try
        {
            link = _links is null ? null : await _links.IssueAsync(prepared.Ticket!, ct).ConfigureAwait(false);
        }
        finally
        {
            if (link is null)
            {
                prepared.Admission?.Release();
            }
        }

        if (link is null)
        {
            return new RequestObjectUploadLinkOutcome { Status = OpStatus.Unavailable };
        }

        await this.CreatePendingAsync(context, prepared, ct).ConfigureAwait(false);

        return new RequestObjectUploadLinkOutcome
        {
            Status = OpStatus.Ok,
            ObjectId = record.Id,
            Link = link,
            ContentType = record.ContentType,
        };
    }

    private async Task<PreparedUpload> PrepareUploadAsync(
        RequestContext context,
        RequestObjectUploadCommand command,
        CancellationToken ct)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return PreparedUpload.Refused(OpStatus.Unauthorized);
        }

        // Provider media is re-hosted by a satellite only; no client may upload with this purpose.
        if (command.Purpose == StorageObjectPurpose.OmniMedia)
        {
            return PreparedUpload.Refused(OpStatus.Forbidden);
        }

        // Data exports are generated by the Host only and delivered through the request-bound export opcode.
        if (command.Purpose == StorageObjectPurpose.DataExport)
        {
            return PreparedUpload.Refused(OpStatus.Invalid);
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
            return PreparedUpload.Refused(OpStatus.Invalid);
        }

        if (command.Purpose == StorageObjectPurpose.OrganizationLogo
            && !context.Permissions.HasPermission(Permissions.OrganizationSettingsManage))
        {
            return PreparedUpload.Refused(OpStatus.Forbidden);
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
            MemberRecord? caller = await OrganizationMemberValidator
                .GetActiveCallerAsync(_memberDirectory, context, ct)
                .ConfigureAwait(false);
            if (caller is null)
            {
                return PreparedUpload.Refused(OpStatus.Forbidden);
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
                return PreparedUpload.Refused(access.Status);
            }

            if (command.Purpose == StorageObjectPurpose.RoomAvatar
                && !RoomAuthorizer.CanEditRoomProfile(context.Role, access.Room, access.Membership))
            {
                return PreparedUpload.Refused(OpStatus.Forbidden);
            }

            if (command.Purpose == StorageObjectPurpose.ChatAttachment
                && !RoomAuthorizer.CanPostMessage(context.Permissions, access.Room, access.Membership))
            {
                return PreparedUpload.Refused(OpStatus.Forbidden);
            }

            scopedRoomId = access.Room.Id;
        }

        // Profile, room and organization pictures are never refused; they count towards the use all the same. Conflict is the storage-full
        // answer of this request and nothing else here returns it.
        StorageAdmission? admission = null;
        if (command.Purpose is not (StorageObjectPurpose.UserAvatar or StorageObjectPurpose.RoomAvatar or StorageObjectPurpose.OrganizationLogo))
        {
            admission = await _quota
                .TryAdmitAsync(context.OrganizationId, context.MemberId, command.SizeBytes, ct)
                .ConfigureAwait(false);
            if (admission is null)
            {
                return PreparedUpload.Refused(OpStatus.Conflict);
            }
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

        StoragePresignTicket ticket = new()
        {
            Method = StoragePresignMethod.Put,
            OrganizationId = context.OrganizationId,
            ObjectId = objectId,
            ObjectKey = objectKey,
            ContentType = contentType,
            SizeBytes = command.SizeBytes,
            ExpiresAtUnixMs = expiresAt.ToUnixTimeMilliseconds(),
        };

        return new PreparedUpload(OpStatus.Ok, record, ticket, admission);
    }

    private async Task CreatePendingAsync(RequestContext context, PreparedUpload prepared, CancellationToken ct)
    {
        try
        {
            await _objectStore.CreatePendingObjectAsync(context.OrganizationId, prepared.Record!, ct).ConfigureAwait(false);
        }
        catch
        {
            prepared.Admission?.Release();
            throw;
        }

        prepared.Admission?.Record();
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
            || pending.Purpose == StorageObjectPurpose.StaffRecordFile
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
            .ProbeAsync(context.OrganizationId, objectId, record.ObjectKey, ct)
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
        (OpStatus status, StorageObjectRecord? record) = await this.AuthorizeDownloadAsync(context, objectId, ct).ConfigureAwait(false);
        if (record is null)
        {
            return new RequestObjectDownloadOutcome { Status = status };
        }

        return new RequestObjectDownloadOutcome
        {
            Status = OpStatus.Ok,
            SidecarBaseUrl = _sidecarBaseUrl,
            PresignTicket = _ticketSigner.Sign(this.DownloadTicket(context, record)),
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

        if (!IsDownloadLinkPurpose(record.Purpose))
        {
            return new RequestObjectDownloadLinkOutcome { Status = OpStatus.Invalid };
        }

        StorageLink? link = _links is null
            ? null
            : await _links.IssueAsync(this.DownloadTicket(context, record), ct).ConfigureAwait(false);

        return link is null
            ? new RequestObjectDownloadLinkOutcome { Status = OpStatus.Unavailable }
            : new RequestObjectDownloadLinkOutcome { Status = OpStatus.Ok, Link = link };
    }

    /// <inheritdoc />
    public async Task<RequestObjectUploadLinkOutcome> RequestStaffFileUploadLinkAsync(
        RequestContext context,
        string contentType,
        long sizeBytes,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new RequestObjectUploadLinkOutcome { Status = OpStatus.Unauthorized };
        }

        RequestObjectUploadCommand command = new()
        {
            Purpose = StorageObjectPurpose.StaffRecordFile,
            OriginalFileName = StorageDomainPolicy.StaffFileObjectName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
        };
        return await this.IssueUploadLinkAsync(context, command, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OpStatus> VerifyStaffFileUploadAsync(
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

        StorageObjectRecord? pending = await _objectStore
            .GetObjectAsync(context.OrganizationId, objectId, ct)
            .ConfigureAwait(false);
        if (pending is null
            || pending.Status != StorageObjectStatus.Pending
            || pending.Purpose != StorageObjectPurpose.StaffRecordFile
            || pending.UploaderId != context.MemberId
            || _time.GetUtcNow() - pending.CreatedAt >= StorageDomainPolicy.PendingUploadRetention)
        {
            return OpStatus.NotFound;
        }

        // No scan is filed that nobody looked at.
        if (_inspector is null)
        {
            return OpStatus.Unavailable;
        }

        // Shorter than the handler's limit, over the check and the deletion after a mismatch together: a silent store
        // gets an answer, the object stays pending and the completion can be sent again.
        using CancellationTokenSource limit = new(StaffFileCheckLimit, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        try
        {
            return await this.VerifyStoredObjectAsync(context, pending, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return OpStatus.Unavailable;
        }
    }

    /// <inheritdoc />
    public async Task<RequestObjectDownloadLinkOutcome> IssueStaffFileLinkAsync(
        RequestContext context,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        (OpStatus callerStatus, MemberRecord? _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return new RequestObjectDownloadLinkOutcome { Status = callerStatus };
        }

        StorageObjectRecord? record = await _objectStore
            .GetObjectAsync(context.OrganizationId, objectId, ct)
            .ConfigureAwait(false);
        if (record is null || record.Status != StorageObjectStatus.Committed || record.Purpose != StorageObjectPurpose.StaffRecordFile)
        {
            return new RequestObjectDownloadLinkOutcome { Status = OpStatus.NotFound };
        }

        StorageLink? link = _links is null
            ? null
            : await _links.IssueAsync(this.DownloadTicket(context, record), ct).ConfigureAwait(false);

        return link is null
            ? new RequestObjectDownloadLinkOutcome { Status = OpStatus.Unavailable }
            : new RequestObjectDownloadLinkOutcome { Status = OpStatus.Ok, Link = link };
    }

    private StoragePresignTicket DownloadTicket(RequestContext context, StorageObjectRecord record)
        => new()
        {
            Method = StoragePresignMethod.Get,
            OrganizationId = context.OrganizationId,
            ObjectId = record.Id,
            ObjectKey = record.ObjectKey,
            ContentType = record.ContentType,
            SizeBytes = record.SizeBytes,
            ExpiresAtUnixMs = _time.GetUtcNow().Add(StorageDomainPolicy.TicketLifetime).ToUnixTimeMilliseconds(),
        };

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

    private sealed record PreparedUpload(OpStatus Status, StorageObjectRecord? Record, StoragePresignTicket? Ticket, StorageAdmission? Admission)
    {
        public static PreparedUpload Refused(OpStatus status) => new(status, null, null, null);
    }
}
