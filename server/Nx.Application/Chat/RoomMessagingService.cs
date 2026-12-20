// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Application.Internal;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Storage;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Storage;

namespace Nx.Application.Chat;

/// <summary>
/// Handles idempotent message submission, quote/mention validation, commit-then-fan-out, and read-cursor updates.
/// </summary>
public sealed class RoomMessagingService : IRoomMessagingService
{
    private readonly IRoomStore _roomStore;
    private readonly IRoomTimelineStore _timelineStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly IStorageObjectStore? _storageStore;
    private readonly IRoomSendPrecheckStore _sendPrecheckStore;
    private readonly IOrganizationStore? _organizations;
    private readonly IRoomPresenceNotifier? _presence;
    private readonly ChatReceiptsSettingCache? _receiptsCache;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoomMessagingService"/>.</summary>
    public RoomMessagingService(
        IRoomStore roomStore,
        IRoomTimelineStore timelineStore,
        IMemberDirectoryReader memberDirectory,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time,
        ILogger logger,
        IStorageObjectStore? storageStore,
        IRoomSendPrecheckStore sendPrecheckStore,
        IOrganizationStore? organizations = null,
        IRoomPresenceNotifier? presence = null,
        ChatReceiptsSettingCache? receiptsCache = null)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(timelineStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(sendPrecheckStore);

        _roomStore = roomStore;
        _timelineStore = timelineStore;
        _memberDirectory = memberDirectory;
        _chatNotifier = chatNotifier;
        _time = time;
        _logger = logger;
        _storageStore = storageStore;
        _sendPrecheckStore = sendPrecheckStore;
        _organizations = organizations;
        _presence = presence;
        _receiptsCache = receiptsCache;
    }

    /// <inheritdoc />
    public async Task<SendMessageResult> SendMessageAsync(
        RequestContext context,
        SendMessageCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        bool hasAttachment = command.AttachmentObjectId is { IsEmpty: false };
        if (command.RoomId.IsEmpty
            || command.ClientMessageId == Guid.Empty
            || !ChatDomainPolicy.IsValidMessagePayload(command.Body, hasAttachment)
            || command.MentionIds.Count > ChatDomainPolicy.MaxMentionsPerMessage
            || (command.ReplyToMessageId is { } replyId && replyId.IsEmpty))
        {
            return new SendMessageResult { Status = OpStatus.Invalid };
        }

        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new SendMessageResult { Status = OpStatus.Forbidden };
        }

        bool hasEmptyMention = false;
        List<MemberId> mentionCandidates = new(command.MentionIds.Count);
        for (int i = 0; i < command.MentionIds.Count; i++)
        {
            MemberId mentionId = command.MentionIds[i];
            if (mentionId.IsEmpty)
            {
                hasEmptyMention = true;
                continue;
            }

            mentionCandidates.Add(mentionId);
        }

        RoomSendPrecheck precheck = await _sendPrecheckStore
            .GetSendPrecheckAsync(context.OrganizationId, command.RoomId, context.MemberId, mentionCandidates, ct)
            .ConfigureAwait(false);

        if (!precheck.MemberStatuses.TryGetValue(context.MemberId, out MemberStatus callerStatus)
            || callerStatus != MemberStatus.Active)
        {
            return new SendMessageResult { Status = OpStatus.Forbidden };
        }

        RoomRecord? room = precheck.Room;
        if (room is null)
        {
            return new SendMessageResult { Status = OpStatus.NotFound };
        }

        RoomMemberRecord? membership = precheck.Membership;
        if (membership is null)
        {
            return new SendMessageResult { Status = ChatDomainPolicy.ResolveNonMemberStatus(room.Kind) };
        }

        if (room.ArchivedAt is not null)
        {
            return new SendMessageResult { Status = OpStatus.Forbidden };
        }

        if (!RoomAuthorizer.CanPostMessage(context.Permissions, room, membership))
        {
            return new SendMessageResult { Status = OpStatus.Forbidden };
        }

        if (room.Kind == RoomKind.Direct && precheck.DirectMessageAllowed == false)
        {
            return new SendMessageResult { Status = OpStatus.Forbidden };
        }

        if (command.MentionAll)
        {
            if (room.Kind == RoomKind.Direct)
            {
                return new SendMessageResult { Status = OpStatus.Invalid };
            }

            if (!RoomAuthorizer.CanMentionAll(
                context.Permissions,
                context.Role,
                membership,
                room.MemberCount,
                ChatDomainPolicy.LargeChannelMemberThreshold))
            {
                return new SendMessageResult { Status = OpStatus.Forbidden };
            }
        }

        if (hasEmptyMention)
        {
            return new SendMessageResult { Status = OpStatus.Invalid };
        }

        List<MemberId> validatedMentions = [];
        if (mentionCandidates.Count > 0)
        {
            (OpStatus mentionStatus, validatedMentions) = OrganizationMemberValidator.ValidateTargetMembers(
                mentionCandidates,
                precheck.MemberStatuses,
                rejectInactiveTargets: false);
            if (mentionStatus != OpStatus.Ok)
            {
                return new SendMessageResult { Status = mentionStatus };
            }
        }

        StorageObjectRecord? attachmentObj = null;
        if (command.AttachmentObjectId is { IsEmpty: false } attachmentId)
        {
            if (_storageStore is null)
            {
                return new SendMessageResult { Status = OpStatus.Invalid };
            }

            StorageObjectRecord? referenced = await _storageStore
                .GetObjectAsync(context.OrganizationId, attachmentId, ct)
                .ConfigureAwait(false);

            // A retry of a send that already committed is resolved by the append dedupe; it must never clone or authorize anything again.
            bool alreadySent = referenced is not null
                && await _storageStore
                    .IsClientMessageAlreadySentAsync(context.OrganizationId, context.MemberId, command.ClientMessageId, ct)
                    .ConfigureAwait(false);
            bool referencedByMessage = !alreadySent
                && referenced is { RoomId: { } ownRoomId }
                && ownRoomId == command.RoomId
                && await _storageStore.IsObjectReferencedByMessageAsync(context.OrganizationId, referenced.Id, ct).ConfigureAwait(false);
            if (!alreadySent && referenced is { RoomId: { } sourceRoomId } && (sourceRoomId != command.RoomId || referencedByMessage))
            {
                // A different room's object is a forward candidate: authorize against the source room before anything is written.
                RoomRecord? sourceRoom = await _roomStore
                    .GetRoomAsync(context.OrganizationId, sourceRoomId, ct)
                    .ConfigureAwait(false);
                RoomMemberRecord? sourceMembership = sourceRoom is null
                    ? null
                    : await _roomStore
                        .GetRoomMemberAsync(context.OrganizationId, sourceRoomId, context.MemberId, ct)
                        .ConfigureAwait(false);

                AttachmentForwardDecision decision = AttachmentForwardPolicy.Evaluate(new AttachmentForwardFacts(
                    context.OrganizationId,
                    referenced,
                    command.RoomId,
                    sourceRoom is not null,
                    sourceMembership is not null,
                    sourceRoom?.IsSharingBlocked ?? false,
                    referencedByMessage));
                OpStatus? refusal = decision switch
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
                if (refusal is { } refusedStatus)
                {
                    return new SendMessageResult { Status = refusedStatus };
                }

                // The clone id is the client message id, so an idempotent retry reuses the same clone row.
                StorageObjectId cloneId = new(command.ClientMessageId);
                _ = await _storageStore
                    .CloneCommittedObjectAsync(
                        context.OrganizationId,
                        referenced.Id,
                        cloneId,
                        command.RoomId,
                        context.MemberId,
                        _time.GetUtcNow(),
                        ct)
                    .ConfigureAwait(false);
                StorageObjectRecord? clone = await _storageStore
                    .GetObjectAsync(context.OrganizationId, cloneId, ct)
                    .ConfigureAwait(false);
                if (clone is null
                    || clone.RoomId != command.RoomId
                    || clone.Status != StorageObjectStatus.Committed
                    || clone.Purpose != StorageObjectPurpose.ChatAttachment
                    || !string.Equals(clone.ObjectKey, referenced.ObjectKey, StringComparison.Ordinal))
                {
                    return new SendMessageResult { Status = OpStatus.Invalid };
                }

                attachmentObj = clone;
            }
            else if (alreadySent)
            {
                attachmentObj = referenced;
            }
            else if (referenced is null)
            {
                // A missing row and another organization's row are indistinguishable here (organization-scoped lookup) and never confirm existence.
                return new SendMessageResult { Status = OpStatus.NotFound };
            }
            else
            {
                if (referenced.Purpose == StorageObjectPurpose.OmniMedia
                    || !StorageDomainPolicy.IsValidCommittedObject(
                        referenced,
                        StorageObjectPurpose.ChatAttachment,
                        command.RoomId))
                {
                    return new SendMessageResult { Status = OpStatus.Invalid };
                }

                attachmentObj = referenced;
            }
        }

        string effectiveBody = string.IsNullOrWhiteSpace(command.Body) && attachmentObj is not null
            ? attachmentObj.OriginalFileName
            : (command.Body ?? string.Empty);

        ChatStoreAppendRequest request = new()
        {
            RoomId = command.RoomId,
            CandidateMessageId = MessageId.NewVersion7(),
            SenderId = context.MemberId,
            ClientMessageId = command.ClientMessageId,
            Kind = MessageKind.User,
            ReplyToMessageId = command.ReplyToMessageId,
            Body = effectiveBody,
            MentionIds = validatedMentions,
            MentionAll = command.MentionAll,
            NowUtc = _time.GetUtcNow(),
            AttachmentObjectId = attachmentObj?.Id,
            AttachmentFileName = attachmentObj?.OriginalFileName ?? string.Empty,
            AttachmentContentType = attachmentObj?.ContentType ?? string.Empty,
            AttachmentSizeBytes = attachmentObj?.SizeBytes ?? 0L,
            AttachmentWidth = attachmentObj?.ImageWidth ?? 0,
            AttachmentHeight = attachmentObj?.ImageHeight ?? 0,
        };

        ChatStoreAppendResult appendResult = await _timelineStore
            .AppendMessageAsync(context.OrganizationId, request, ct)
            .ConfigureAwait(false);

        if (appendResult.Status != ChatStoreAppendStatus.Appended
            && appendResult.Status != ChatStoreAppendStatus.Duplicate)
        {
            OpStatus mapped = appendResult.Status switch
            {
                ChatStoreAppendStatus.Appended => OpStatus.Ok,
                ChatStoreAppendStatus.Duplicate => OpStatus.Ok,
                ChatStoreAppendStatus.RoomNotFound => OpStatus.NotFound,
                ChatStoreAppendStatus.NotMember => ChatDomainPolicy.ResolveNonMemberStatus(room.Kind),
                ChatStoreAppendStatus.RoomArchived => OpStatus.Forbidden,
                ChatStoreAppendStatus.PostForbidden => OpStatus.Forbidden,
                ChatStoreAppendStatus.InvalidReplyTarget => OpStatus.Invalid,
                _ => OpStatus.Invalid,
            };

            return new SendMessageResult { Status = mapped };
        }

        MessageRecord committed = appendResult.Message!;

        // Commit-then-fan-out: only newly committed writes emit a live timeline push.
        if (appendResult.Status == ChatStoreAppendStatus.Appended)
        {
            await _chatNotifier.PublishRoomMessageCreatedAsync(
                context.OrganizationId,
                committed,
                excludeConnectionKey: context.ConnectionKey == 0 ? null : context.ConnectionKey,
                ct: ct).ConfigureAwait(false);

            _logger.MessageCommitted(
                context.OrganizationId.Value,
                committed.RoomId.Value,
                committed.SenderId.Value,
                committed.Id.Value,
                committed.RoomSeq);
        }

        return new SendMessageResult
        {
            Status = OpStatus.Ok,
            RoomId = committed.RoomId,
            ClientMessageId = command.ClientMessageId,
            MessageId = committed.Id,
            RoomSeq = committed.RoomSeq,
            CreatedAtUtc = committed.CreatedAt,
        };
    }

    /// <inheritdoc />
    public async Task<OpStatus> MarkRoomReadAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || upToRoomSeq < 0)
        {
            return OpStatus.Invalid;
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Forbidden;
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return OpStatus.NotFound;
        }

        // The prior position only gates the read receipt, which cannot be published unless this holds.
        RoomMemberRecord? prior = this.CanPublishReadReceipt(room)
            ? await _roomStore
                .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
                .ConfigureAwait(false)
            : null;

        (long LastReadSeq, int MentionCount)? updated = await _timelineStore
            .MarkRoomReadAsync(context.OrganizationId, roomId, context.MemberId, upToRoomSeq, ct)
            .ConfigureAwait(false);

        if (updated is null)
        {
            return ChatDomainPolicy.ResolveNonMemberStatus(room.Kind);
        }

        await _chatNotifier.PublishRoomListChangedAsync(
            context.OrganizationId,
            context.MemberId,
            roomId,
            RoomListChangeKind.ReadStateUpdated,
            lastReadSeq: updated.Value.LastReadSeq,
            mentionCount: updated.Value.MentionCount,
            metadataVersion: room.MetadataVersion,
            ct: ct).ConfigureAwait(false);

        if (prior is not null && updated.Value.LastReadSeq > prior.LastReadSeq)
        {
            await this.PublishReadReceiptAsync(context, room, updated.Value.LastReadSeq, ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    private bool CanPublishReadReceipt(RoomRecord room)
        => _presence is not null && _organizations is not null && ChatReceiptPolicy.IsSmallRoom(room.MemberCount);

    private async Task PublishReadReceiptAsync(RequestContext context, RoomRecord room, long lastReadSeq, CancellationToken ct)
    {
        if (!this.CanPublishReadReceipt(room) || _presence is null)
        {
            return;
        }

        if (await this.ReceiptsEnabledAsync(context.OrganizationId, ct).ConfigureAwait(false))
        {
            await _presence
                .PublishReadReceiptAsync(context.OrganizationId, room.Id, context.MemberId, lastReadSeq, ct)
                .ConfigureAwait(false);
        }
    }

    private async Task<bool> ReceiptsEnabledAsync(OrganizationId organizationId, CancellationToken ct)
    {
        if (_receiptsCache is not null)
        {
            return await _receiptsCache.IsEnabledAsync(organizationId, ct).ConfigureAwait(false);
        }

        if (_organizations is null)
        {
            return false;
        }

        OrganizationRecord? organization = await _organizations
            .GetOrganizationAsync(organizationId, ct)
            .ConfigureAwait(false);
        return organization is { ChatReceiptsEnabled: true };
    }
}
