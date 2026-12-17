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
using Nx.Abstractions.Realtime;
using Nx.Application.Internal;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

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
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoomMessagingService"/>.</summary>
    public RoomMessagingService(
        IRoomStore roomStore,
        IRoomTimelineStore timelineStore,
        IMemberDirectoryReader memberDirectory,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(timelineStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _roomStore = roomStore;
        _timelineStore = timelineStore;
        _memberDirectory = memberDirectory;
        _chatNotifier = chatNotifier;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<SendMessageResult> SendMessageAsync(
        RequestContext context,
        SendMessageCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.RoomId.IsEmpty
            || command.ClientMessageId == Guid.Empty
            || !ChatDomainPolicy.IsValidMessageBody(command.Body)
            || command.MentionIds.Count > ChatDomainPolicy.MaxMentionsPerMessage
            || (command.ReplyToMessageId is { } replyId && replyId.IsEmpty))
        {
            return new SendMessageResult { Status = OpStatus.Invalid };
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new SendMessageResult { Status = OpStatus.Forbidden };
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, command.RoomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return new SendMessageResult { Status = OpStatus.NotFound };
        }

        RoomMemberRecord? membership = await _roomStore
            .GetRoomMemberAsync(context.OrganizationId, command.RoomId, context.MemberId, ct)
            .ConfigureAwait(false);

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

        List<MemberId> validatedMentions = [];
        if (command.MentionIds.Count > 0)
        {
            (OpStatus mentionStatus, validatedMentions) = await OrganizationMemberValidator
                .ValidateTargetMembersAsync(
                    _memberDirectory,
                    context.OrganizationId,
                    command.MentionIds,
                    rejectInactiveTargets: false,
                    ct)
                .ConfigureAwait(false);
            if (mentionStatus != OpStatus.Ok)
            {
                return new SendMessageResult { Status = mentionStatus };
            }
        }

        ChatStoreAppendRequest request = new()
        {
            RoomId = command.RoomId,
            CandidateMessageId = MessageId.NewVersion7(),
            SenderId = context.MemberId,
            ClientMessageId = command.ClientMessageId,
            Kind = MessageKind.User,
            ReplyToMessageId = command.ReplyToMessageId,
            Body = command.Body,
            MentionIds = validatedMentions,
            MentionAll = command.MentionAll,
            NowUtc = _time.GetUtcNow(),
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

        return OpStatus.Ok;
    }
}
