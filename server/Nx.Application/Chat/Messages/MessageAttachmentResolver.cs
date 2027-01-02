// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Application.Chat.Messages;

/// <summary>
/// Outcome of resolving the attachment of a send: <see cref="Attachment"/> is meaningful only when <see cref="Status"/> is <see cref="OpStatus.Ok"/>.
/// <see cref="ForwardedObjectId"/> names the object a forward was made from.
/// </summary>
internal readonly record struct MessageAttachmentResolution(
    OpStatus Status,
    StorageObjectRecord? Attachment,
    StorageObjectId? ForwardedObjectId = null);

/// <summary>
/// Resolves the storage object a new message may carry, including authorizing and cloning an object forwarded from another message.
/// </summary>
internal sealed class MessageAttachmentResolver
{
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IStorageObjectStore _storageStore;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="MessageAttachmentResolver"/>.</summary>
    public MessageAttachmentResolver(IRoomAccessStore roomAccessStore, IStorageObjectStore storageStore, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(roomAccessStore);
        ArgumentNullException.ThrowIfNull(storageStore);
        ArgumentNullException.ThrowIfNull(time);

        _roomAccessStore = roomAccessStore;
        _storageStore = storageStore;
        _time = time;
    }

    /// <summary>Resolves the attachment of <paramref name="command"/>; a command without one resolves to no attachment.</summary>
    public async Task<MessageAttachmentResolution> ResolveAsync(RequestContext context, SendMessageCommand command, CancellationToken ct)
    {
        if (command.AttachmentObjectId is not { IsEmpty: false } attachmentId)
        {
            return new MessageAttachmentResolution(OpStatus.Ok, null);
        }

        AttachmentSendFacts? facts = await _storageStore
            .GetAttachmentSendFactsAsync(context.OrganizationId, attachmentId, context.MemberId, command.ClientMessageId, ct)
            .ConfigureAwait(false);
        StorageObjectRecord? referenced = facts?.Record;

        // A retry of a send that already committed is resolved by the append dedupe; it must never clone or authorize anything again.
        bool alreadySent = facts is { AlreadySent: true };
        bool referencedByMessage = !alreadySent
            && facts is { ReferencedByMessage: true }
            && referenced is { RoomId: { } ownRoomId }
            && ownRoomId == command.RoomId;
        if (!alreadySent && referenced is { RoomId: { } sourceRoomId } && (sourceRoomId != command.RoomId || referencedByMessage))
        {
            return await this
                .ForwardAsync(_storageStore, context, command, referenced, sourceRoomId, referencedByMessage, ct)
                .ConfigureAwait(false);
        }

        if (alreadySent)
        {
            return new MessageAttachmentResolution(OpStatus.Ok, referenced);
        }

        if (referenced is null)
        {
            // A missing row and another organization's row are indistinguishable here (organization-scoped lookup) and never confirm existence.
            return Refused(OpStatus.NotFound);
        }

        if (referenced.Purpose == StorageObjectPurpose.OmniMedia
            || !StorageDomainPolicy.IsValidCommittedObject(
                referenced,
                StorageObjectPurpose.ChatAttachment,
                command.RoomId))
        {
            return Refused(OpStatus.Invalid);
        }

        return new MessageAttachmentResolution(OpStatus.Ok, referenced);
    }

    private static MessageAttachmentResolution Refused(OpStatus status) => new(status, null);

    /// <summary>Returns the status that refuses <paramref name="decision"/>, or <see langword="null"/> when the forward is allowed.</summary>
    private static OpStatus? MapRefusal(AttachmentForwardDecision decision)
        => decision switch
        {
            AttachmentForwardDecision.Allowed => null,
            AttachmentForwardDecision.ObjectUnavailable
                or AttachmentForwardDecision.SourceRoomUnavailable
                or AttachmentForwardDecision.SourceNotMember => OpStatus.NotFound,
            AttachmentForwardDecision.SourceSharingBlocked => OpStatus.Forbidden,
            AttachmentForwardDecision.NotAForward => OpStatus.Invalid,
            AttachmentForwardDecision.WrongPurpose => OpStatus.Invalid,
            _ => OpStatus.Invalid,
        };

    private async Task<MessageAttachmentResolution> ForwardAsync(
        IStorageObjectStore storageStore,
        RequestContext context,
        SendMessageCommand command,
        StorageObjectRecord referenced,
        RoomId sourceRoomId,
        bool referencedByMessage,
        CancellationToken ct)
    {
        // A different room's object is a forward candidate: authorize against the source room before anything is written.
        RoomWithMembership? source = await _roomAccessStore
            .GetRoomWithMembershipAsync(context.OrganizationId, sourceRoomId, context.MemberId, ct)
            .ConfigureAwait(false);
        RoomRecord? sourceRoom = source?.Room;
        RoomMemberRecord? sourceMembership = source?.Membership;

        AttachmentForwardDecision decision = AttachmentForwardPolicy.Evaluate(new AttachmentForwardFacts(
            context.OrganizationId,
            referenced,
            command.RoomId,
            sourceRoom is { ArchivedAt: null },
            sourceMembership is not null,
            sourceRoom?.IsSharingBlocked ?? false,
            referencedByMessage));
        if (MapRefusal(decision) is { } refusedStatus)
        {
            return Refused(refusedStatus);
        }

        // A file of a message the caller cleared is gone for them; forwarding it would hand them a new copy.
        if (sourceMembership is { ClearedBeforeSeq: > 0 }
            && await _roomAccessStore
                .IsFileClearedForMemberAsync(context.OrganizationId, sourceRoomId, context.MemberId, referenced.Id, ct)
                .ConfigureAwait(false))
        {
            return Refused(OpStatus.NotFound);
        }

        // The clone id is the client message id, so an idempotent retry reuses the same clone row.
        StorageObjectId cloneId = new(command.ClientMessageId);
        _ = await storageStore
            .CloneCommittedObjectAsync(
                context.OrganizationId,
                referenced.Id,
                cloneId,
                command.RoomId,
                context.MemberId,
                _time.GetUtcNow(),
                ct)
            .ConfigureAwait(false);
        StorageObjectRecord? clone = await storageStore
            .GetObjectAsync(context.OrganizationId, cloneId, ct)
            .ConfigureAwait(false);
        if (clone is null
            || clone.RoomId != command.RoomId
            || clone.Status != StorageObjectStatus.Committed
            || clone.Purpose != StorageObjectPurpose.ChatAttachment
            || !string.Equals(clone.ObjectKey, referenced.ObjectKey, StringComparison.Ordinal))
        {
            return Refused(OpStatus.Invalid);
        }

        return new MessageAttachmentResolution(OpStatus.Ok, clone, referenced.Id);
    }
}
