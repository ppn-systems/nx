// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identifiers;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Realtime;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Default implementation of <see cref="IChatRoomService"/> enforcing strict organization isolation,
/// room-level ACLs, gapless sequence allocation, idempotency, and commit-then-fan-out delivery.
/// </summary>
public sealed partial class ChatRoomService : IChatRoomService
{
    /// <summary>Maximum UTF-8 byte length of a message body (8 KB).</summary>
    public const int MaxMessageBodyUtf8Bytes = 8_192;

    /// <summary>Maximum character length of a channel name.</summary>
    public const int MaxRoomNameLength = 120;

    /// <summary>Maximum character length of a channel topic.</summary>
    public const int MaxRoomTopicLength = 500;

    /// <summary>Maximum number of structured direct mentions per message.</summary>
    public const int MaxMentionsPerMessage = 50;

    /// <summary>Member count threshold above which <c>@all</c> requires moderator/owner privileges.</summary>
    public const int LargeChannelMemberThreshold = 500;

    /// <summary>Default <c>SyncRoom</c> page size.</summary>
    public const int DefaultSyncLimit = 200;

    /// <summary>Maximum <c>SyncRoom</c> page size.</summary>
    public const int MaxSyncLimit = 500;

    /// <summary>Default <c>GetRoomHistory</c> page size.</summary>
    public const int DefaultHistoryLimit = 50;

    /// <summary>Maximum <c>GetRoomHistory</c> page size.</summary>
    public const int MaxHistoryLimit = 200;

    private readonly IChatStore _chatStore;
    private readonly IIdentityStore _identityStore;
    private readonly IRealtimePublisher _realtime;
    private readonly IIdGenerator _idGenerator;
    private readonly TimeProvider _time;
    private readonly ILogger<ChatRoomService> _logger;

    /// <summary>Initializes a new <see cref="ChatRoomService"/>.</summary>
    public ChatRoomService(
        IChatStore chatStore,
        IIdentityStore identityStore,
        IRealtimePublisher realtime,
        IIdGenerator idGenerator,
        TimeProvider time,
        ILogger<ChatRoomService> logger)
    {
        ArgumentNullException.ThrowIfNull(chatStore);
        ArgumentNullException.ThrowIfNull(identityStore);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(idGenerator);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _chatStore = chatStore;
        _identityStore = identityStore;
        _realtime = realtime;
        _idGenerator = idGenerator;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task BindConnectionRoomsAsync(RequestContext context, CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty || context.ConnectionKey == 0)
        {
            return;
        }

        MemberRecord? caller = await _identityStore
            .GetMemberAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (caller is null || caller.Status != MemberStatus.Active)
        {
            return;
        }

        IReadOnlyList<RoomId> roomIds = await _chatStore
            .ListMemberRoomIdsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        await _realtime
            .JoinRoomGroupsAsync(context.ConnectionKey, context.OrganizationId, roomIds, ct)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OpenRoomResult> OpenDirectRoomAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default)
    {
        if (!context.Permissions.HasPermission(Permissions.ChatDirectOpen))
        {
            return new OpenRoomResult { Status = ChatOperationStatus.Forbidden };
        }

        if (peerMemberId.IsEmpty || peerMemberId == context.MemberId)
        {
            return new OpenRoomResult { Status = ChatOperationStatus.Invalid };
        }

        MemberRecord? caller = await this.GetActiveCallerAsync(context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return new OpenRoomResult { Status = ChatOperationStatus.Forbidden };
        }

        MemberRecord? peer = await _identityStore
            .GetMemberAsync(context.OrganizationId, peerMemberId, ct)
            .ConfigureAwait(false);
        if (peer is null)
        {
            return new OpenRoomResult { Status = ChatOperationStatus.NotFound };
        }

        if (peer.Status != MemberStatus.Active)
        {
            return new OpenRoomResult { Status = ChatOperationStatus.Forbidden };
        }

        (MemberId directLow, MemberId directHigh) = OrderPairCanonical(context.MemberId, peerMemberId);
        RoomId candidateRoomId = new(_idGenerator.NewId());
        DateTimeOffset nowUtc = _time.GetUtcNow();

        (RoomRecord room, bool created) = await _chatStore
            .OpenOrCreateDirectRoomAsync(
                context.OrganizationId,
                candidateRoomId,
                context.MemberId,
                peerMemberId,
                directLow,
                directHigh,
                nowUtc,
                ct)
            .ConfigureAwait(false);

        await _realtime.AddMemberToRoomGroupAsync(context.OrganizationId, context.MemberId, room.Id, ct).ConfigureAwait(false);
        await _realtime.AddMemberToRoomGroupAsync(context.OrganizationId, peerMemberId, room.Id, ct).ConfigureAwait(false);

        if (created)
        {
            await _realtime.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                room.Id,
                RoomListChangeKind.Joined,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);

            await _realtime.PublishRoomListChangedAsync(
                context.OrganizationId,
                peerMemberId,
                room.Id,
                RoomListChangeKind.Joined,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);

            LogRoomCreated(_logger, context.OrganizationId.Value, room.Id.Value, (short)room.Kind);
        }

        return new OpenRoomResult
        {
            Status = ChatOperationStatus.Ok,
            RoomId = room.Id,
            Kind = room.Kind,
            Created = created,
            LastSeq = room.LastSeq,
            MetadataVersion = room.MetadataVersion,
        };
    }

    /// <inheritdoc />
    public async Task<OpenRoomResult> CreateChannelAsync(
        RequestContext context,
        CreateChannelCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.Kind is not (RoomKind.PublicChannel or RoomKind.PrivateChannel))
        {
            return new OpenRoomResult { Status = ChatOperationStatus.Invalid };
        }

        string requiredPermission = command.Kind == RoomKind.PublicChannel
            ? Permissions.ChatChannelCreatePublic
            : Permissions.ChatChannelCreatePrivate;

        if (!context.Permissions.HasPermission(requiredPermission))
        {
            return new OpenRoomResult { Status = ChatOperationStatus.Forbidden };
        }

        string trimmedName = (command.Name ?? string.Empty).Trim();
        string trimmedTopic = (command.Topic ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName)
            || trimmedName.Length > MaxRoomNameLength
            || trimmedTopic.Length > MaxRoomTopicLength)
        {
            return new OpenRoomResult { Status = ChatOperationStatus.Invalid };
        }

        MemberRecord? caller = await this.GetActiveCallerAsync(context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return new OpenRoomResult { Status = ChatOperationStatus.Forbidden };
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        RoomId roomId = new(_idGenerator.NewId());
        List<MemberId> distinctMembers = [context.MemberId];
        HashSet<MemberId> seen = [context.MemberId];

        for (int i = 0; i < command.InitialMemberIds.Count; i++)
        {
            MemberId candidate = command.InitialMemberIds[i];
            if (candidate.IsEmpty)
            {
                return new OpenRoomResult { Status = ChatOperationStatus.Invalid };
            }

            if (!seen.Add(candidate))
            {
                continue;
            }

            MemberRecord? target = await _identityStore
                .GetMemberAsync(context.OrganizationId, candidate, ct)
                .ConfigureAwait(false);
            if (target is null)
            {
                return new OpenRoomResult { Status = ChatOperationStatus.NotFound };
            }

            if (target.Status != MemberStatus.Active)
            {
                return new OpenRoomResult { Status = ChatOperationStatus.Forbidden };
            }

            distinctMembers.Add(candidate);
        }

        RoomRecord room = new()
        {
            OrganizationId = context.OrganizationId,
            Id = roomId,
            Kind = command.Kind,
            Name = trimmedName,
            Topic = string.IsNullOrEmpty(trimmedTopic) ? null : trimmedTopic,
            LastSeq = 0,
            MetadataVersion = 1,
            MemberCount = distinctMembers.Count,
            PostPolicy = command.PostPolicy,
            CreatedBy = context.MemberId,
            CreatedAt = nowUtc,
        };

        List<RoomMemberRecord> initialMembers = new(distinctMembers.Count);
        for (int i = 0; i < distinctMembers.Count; i++)
        {
            MemberId memberId = distinctMembers[i];
            initialMembers.Add(new RoomMemberRecord
            {
                OrganizationId = context.OrganizationId,
                RoomId = roomId,
                MemberId = memberId,
                Role = memberId == context.MemberId ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = nowUtc,
                JoinedSeq = 0,
                LastReadSeq = 0,
                MentionCount = 0,
                NotifyLevel = NotifyLevel.Default,
            });
        }

        RoomRecord created = await _chatStore
            .CreateChannelAsync(context.OrganizationId, room, initialMembers, ct)
            .ConfigureAwait(false);

        for (int i = 0; i < distinctMembers.Count; i++)
        {
            MemberId memberId = distinctMembers[i];
            await _realtime.AddMemberToRoomGroupAsync(context.OrganizationId, memberId, created.Id, ct).ConfigureAwait(false);
            await _realtime.PublishRoomListChangedAsync(
                context.OrganizationId,
                memberId,
                created.Id,
                RoomListChangeKind.Joined,
                metadataVersion: created.MetadataVersion,
                ct: ct).ConfigureAwait(false);
        }

        LogRoomCreated(_logger, context.OrganizationId.Value, created.Id.Value, (short)created.Kind);

        return new OpenRoomResult
        {
            Status = ChatOperationStatus.Ok,
            RoomId = created.Id,
            Kind = created.Kind,
            Created = true,
            LastSeq = created.LastSeq,
            MetadataVersion = created.MetadataVersion,
        };
    }

    /// <inheritdoc />
    public async Task<ChatOperationStatus> JoinPublicChannelAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return ChatOperationStatus.Invalid;
        }

        if (!context.Permissions.HasPermission(Permissions.ChatChannelJoinPublic))
        {
            return ChatOperationStatus.Forbidden;
        }

        MemberRecord? caller = await this.GetActiveCallerAsync(context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return ChatOperationStatus.Forbidden;
        }

        RoomRecord? room = await _chatStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null || room.Kind == RoomKind.PrivateChannel)
        {
            return ChatOperationStatus.NotFound;
        }

        if (room.Kind == RoomKind.Direct)
        {
            return ChatOperationStatus.Invalid;
        }

        if (room.ArchivedAt is not null)
        {
            return ChatOperationStatus.Forbidden;
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        (bool joined, int metadataVersion) = await _chatStore
            .JoinPublicChannelAsync(context.OrganizationId, roomId, context.MemberId, nowUtc, ct)
            .ConfigureAwait(false);

        await _realtime.AddMemberToRoomGroupAsync(context.OrganizationId, context.MemberId, roomId, ct).ConfigureAwait(false);

        if (joined)
        {
            await _realtime.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                roomId,
                RoomListChangeKind.Joined,
                metadataVersion: metadataVersion,
                ct: ct).ConfigureAwait(false);
        }

        return ChatOperationStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<ChatOperationStatus> AddRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        if (roomId.IsEmpty || memberIds.Count == 0)
        {
            return ChatOperationStatus.Invalid;
        }

        MemberRecord? caller = await this.GetActiveCallerAsync(context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return ChatOperationStatus.Forbidden;
        }

        RoomRecord? room = await _chatStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return ChatOperationStatus.NotFound;
        }

        RoomMemberRecord? callerMembership = await _chatStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (room.Kind == RoomKind.PrivateChannel && callerMembership is null)
        {
            return ChatOperationStatus.NotFound;
        }

        if (room.Kind == RoomKind.Direct)
        {
            return ChatOperationStatus.Invalid;
        }

        if (room.ArchivedAt is not null)
        {
            return ChatOperationStatus.Forbidden;
        }

        bool isRoomModerator = callerMembership is not null
            && callerMembership.Role is RoomMemberRole.Moderator or RoomMemberRole.Owner;
        bool isPublicChannelOrgAdmin = room.Kind == RoomKind.PublicChannel
            && context.Role is OrganizationRole.Admin or OrganizationRole.Owner;

        if (!isRoomModerator && !isPublicChannelOrgAdmin)
        {
            return ChatOperationStatus.Forbidden;
        }

        List<MemberId> validatedIds = new(memberIds.Count);
        HashSet<MemberId> seen = [];
        for (int i = 0; i < memberIds.Count; i++)
        {
            MemberId candidate = memberIds[i];
            if (candidate.IsEmpty)
            {
                return ChatOperationStatus.Invalid;
            }

            if (!seen.Add(candidate))
            {
                continue;
            }

            MemberRecord? target = await _identityStore
                .GetMemberAsync(context.OrganizationId, candidate, ct)
                .ConfigureAwait(false);
            if (target is null)
            {
                return ChatOperationStatus.NotFound;
            }

            if (target.Status != MemberStatus.Active)
            {
                return ChatOperationStatus.Forbidden;
            }

            validatedIds.Add(candidate);
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        IReadOnlyList<MemberId> added = await _chatStore
            .AddRoomMembersAsync(context.OrganizationId, roomId, validatedIds, nowUtc, ct)
            .ConfigureAwait(false);

        for (int i = 0; i < added.Count; i++)
        {
            MemberId addedId = added[i];
            await _realtime.AddMemberToRoomGroupAsync(context.OrganizationId, addedId, roomId, ct).ConfigureAwait(false);
            await _realtime.PublishRoomListChangedAsync(
                context.OrganizationId,
                addedId,
                roomId,
                RoomListChangeKind.Joined,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);
        }

        return ChatOperationStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<ChatOperationStatus> LeaveRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return ChatOperationStatus.Invalid;
        }

        MemberRecord? caller = await this.GetActiveCallerAsync(context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return ChatOperationStatus.Forbidden;
        }

        RoomRecord? room = await _chatStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return ChatOperationStatus.NotFound;
        }

        RoomMemberRecord? membership = await _chatStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (membership is null)
        {
            return room.Kind == RoomKind.PublicChannel
                ? ChatOperationStatus.Forbidden
                : ChatOperationStatus.NotFound;
        }

        if (room.Kind == RoomKind.Direct)
        {
            return ChatOperationStatus.Invalid;
        }

        if (!string.IsNullOrWhiteSpace(room.ManagedSource))
        {
            return ChatOperationStatus.Forbidden;
        }

        bool removed = await _chatStore
            .LeaveRoomAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (removed)
        {
            await _realtime.RemoveMemberFromRoomGroupAsync(context.OrganizationId, context.MemberId, roomId, ct).ConfigureAwait(false);
            await _realtime.PublishRoomListChangedAsync(
                context.OrganizationId,
                context.MemberId,
                roomId,
                RoomListChangeKind.Left,
                metadataVersion: room.MetadataVersion,
                ct: ct).ConfigureAwait(false);
        }

        return ChatOperationStatus.Ok;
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
            || string.IsNullOrWhiteSpace(command.Body)
            || Encoding.UTF8.GetByteCount(command.Body) > MaxMessageBodyUtf8Bytes
            || command.MentionIds.Count > MaxMentionsPerMessage
            || (command.ReplyToMessageId is { } replyId && replyId.IsEmpty))
        {
            return new SendMessageResult { Status = ChatOperationStatus.Invalid };
        }

        MemberRecord? caller = await this.GetActiveCallerAsync(context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return new SendMessageResult { Status = ChatOperationStatus.Forbidden };
        }

        RoomRecord? room = await _chatStore.GetRoomAsync(context.OrganizationId, command.RoomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return new SendMessageResult { Status = ChatOperationStatus.NotFound };
        }

        RoomMemberRecord? membership = await _chatStore
            .GetRoomMemberAsync(context.OrganizationId, command.RoomId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (membership is null)
        {
            return room.Kind == RoomKind.PublicChannel
                ? new SendMessageResult { Status = ChatOperationStatus.Forbidden }
                : new SendMessageResult { Status = ChatOperationStatus.NotFound };
        }

        if (room.ArchivedAt is not null)
        {
            return new SendMessageResult { Status = ChatOperationStatus.Forbidden };
        }

        if (!RoomAuthorizer.CanPostMessage(context.Permissions, room, membership))
        {
            return new SendMessageResult { Status = ChatOperationStatus.Forbidden };
        }

        if (command.MentionAll)
        {
            if (room.Kind == RoomKind.Direct)
            {
                return new SendMessageResult { Status = ChatOperationStatus.Invalid };
            }

            if (!RoomAuthorizer.CanMentionAll(context.Permissions, membership, room.MemberCount, LargeChannelMemberThreshold)
                && context.Role is not (OrganizationRole.Admin or OrganizationRole.Owner))
            {
                return new SendMessageResult { Status = ChatOperationStatus.Forbidden };
            }
        }

        List<MemberId> validatedMentions = [];
        if (command.MentionIds.Count > 0)
        {
            HashSet<MemberId> seen = [];
            for (int i = 0; i < command.MentionIds.Count; i++)
            {
                MemberId mentionedId = command.MentionIds[i];
                if (mentionedId.IsEmpty)
                {
                    return new SendMessageResult { Status = ChatOperationStatus.Invalid };
                }

                if (!seen.Add(mentionedId))
                {
                    continue;
                }

                MemberRecord? target = await _identityStore
                    .GetMemberAsync(context.OrganizationId, mentionedId, ct)
                    .ConfigureAwait(false);
                if (target is null)
                {
                    return new SendMessageResult { Status = ChatOperationStatus.Invalid };
                }

                if (target.Status == MemberStatus.Active)
                {
                    validatedMentions.Add(mentionedId);
                }
            }
        }

        ChatStoreAppendRequest request = new()
        {
            RoomId = command.RoomId,
            CandidateMessageId = new MessageId(_idGenerator.NewId()),
            SenderId = context.MemberId,
            ClientMessageId = command.ClientMessageId,
            Kind = MessageKind.User,
            ReplyToMessageId = command.ReplyToMessageId,
            Body = command.Body,
            MentionIds = validatedMentions,
            MentionAll = command.MentionAll,
            NowUtc = _time.GetUtcNow(),
        };

        ChatStoreAppendResult appendResult = await _chatStore
            .AppendMessageAsync(context.OrganizationId, request, _idGenerator.NewId, ct)
            .ConfigureAwait(false);

        if (appendResult.Status != ChatStoreAppendStatus.Appended
            && appendResult.Status != ChatStoreAppendStatus.Duplicate)
        {
            ChatOperationStatus mapped = appendResult.Status switch
            {
                ChatStoreAppendStatus.Appended => ChatOperationStatus.Ok,
                ChatStoreAppendStatus.Duplicate => ChatOperationStatus.Ok,
                ChatStoreAppendStatus.RoomNotFound => ChatOperationStatus.NotFound,
                ChatStoreAppendStatus.NotMember => room.Kind == RoomKind.PublicChannel
                    ? ChatOperationStatus.Forbidden
                    : ChatOperationStatus.NotFound,
                ChatStoreAppendStatus.RoomArchived => ChatOperationStatus.Forbidden,
                ChatStoreAppendStatus.PostForbidden => ChatOperationStatus.Forbidden,
                ChatStoreAppendStatus.InvalidReplyTarget => ChatOperationStatus.Invalid,
                _ => ChatOperationStatus.Invalid,
            };

            return new SendMessageResult { Status = mapped };
        }

        MessageRecord committed = appendResult.Message!;

        // Commit-then-fan-out: only newly committed writes emit a live timeline push.
        if (appendResult.Status == ChatStoreAppendStatus.Appended)
        {
            await _realtime.PublishRoomMessageCreatedAsync(
                context.OrganizationId,
                committed,
                excludeConnectionKey: context.ConnectionKey == 0 ? null : context.ConnectionKey,
                ct: ct).ConfigureAwait(false);

            LogMessageCommitted(
                _logger,
                context.OrganizationId.Value,
                committed.RoomId.Value,
                committed.SenderId.Value,
                committed.Id.Value,
                committed.RoomSeq);
        }

        return new SendMessageResult
        {
            Status = ChatOperationStatus.Ok,
            RoomId = committed.RoomId,
            ClientMessageId = command.ClientMessageId,
            MessageId = committed.Id,
            RoomSeq = committed.RoomSeq,
            CreatedAtUtc = committed.CreatedAt,
        };
    }

    /// <inheritdoc />
    public async Task<ChatOperationStatus> MarkRoomReadAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || upToRoomSeq < 0)
        {
            return ChatOperationStatus.Invalid;
        }

        MemberRecord? caller = await this.GetActiveCallerAsync(context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return ChatOperationStatus.Forbidden;
        }

        RoomRecord? room = await _chatStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return ChatOperationStatus.NotFound;
        }

        (long LastReadSeq, int MentionCount)? updated = await _chatStore
            .MarkRoomReadAsync(context.OrganizationId, roomId, context.MemberId, upToRoomSeq, ct)
            .ConfigureAwait(false);

        if (updated is null)
        {
            return room.Kind == RoomKind.PublicChannel
                ? ChatOperationStatus.Forbidden
                : ChatOperationStatus.NotFound;
        }

        await _realtime.PublishRoomListChangedAsync(
            context.OrganizationId,
            context.MemberId,
            roomId,
            RoomListChangeKind.ReadStateUpdated,
            lastReadSeq: updated.Value.LastReadSeq,
            mentionCount: updated.Value.MentionCount,
            metadataVersion: room.MetadataVersion,
            ct: ct).ConfigureAwait(false);

        return ChatOperationStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<SyncRoomsResult> SyncRoomsAsync(RequestContext context, CancellationToken ct = default)
    {
        MemberRecord? caller = await this.GetActiveCallerAsync(context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return new SyncRoomsResult { Status = ChatOperationStatus.Forbidden };
        }

        IReadOnlyList<RoomSummaryRecord> rooms = await _chatStore
            .SyncRoomsAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        if (context.ConnectionKey != 0 && rooms.Count > 0)
        {
            List<RoomId> roomIds = new(rooms.Count);
            for (int i = 0; i < rooms.Count; i++)
            {
                roomIds.Add(rooms[i].RoomId);
            }

            await _realtime
                .JoinRoomGroupsAsync(context.ConnectionKey, context.OrganizationId, roomIds, ct)
                .ConfigureAwait(false);
        }

        return new SyncRoomsResult
        {
            Status = ChatOperationStatus.Ok,
            Rooms = rooms,
        };
    }

    /// <inheritdoc />
    public async Task<SyncRoomResult> SyncRoomAsync(
        RequestContext context,
        RoomId roomId,
        long sinceModSeq,
        int limit,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return new SyncRoomResult { Status = ChatOperationStatus.Invalid };
        }

        MemberRecord? caller = await this.GetActiveCallerAsync(context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return new SyncRoomResult { Status = ChatOperationStatus.Forbidden };
        }

        RoomRecord? room = await _chatStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return new SyncRoomResult { Status = ChatOperationStatus.NotFound };
        }

        RoomMemberRecord? membership = await _chatStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (membership is null)
        {
            return new SyncRoomResult
            {
                Status = room.Kind == RoomKind.PublicChannel
                    ? ChatOperationStatus.Forbidden
                    : ChatOperationStatus.NotFound,
            };
        }

        long normalizedSince = Math.Max(0L, sinceModSeq);
        int normalizedLimit = limit <= 0 ? DefaultSyncLimit : Math.Clamp(limit, 1, MaxSyncLimit);

        (long headSeq, bool limited, IReadOnlyList<MessageRecord> messages) = await _chatStore
            .SyncRoomDeltaAsync(context.OrganizationId, roomId, normalizedSince, normalizedLimit, ct)
            .ConfigureAwait(false);

        return new SyncRoomResult
        {
            Status = ChatOperationStatus.Ok,
            RoomId = roomId,
            HeadSeq = headSeq,
            Limited = limited,
            Messages = SanitizeRecalledMessages(messages),
        };
    }

    /// <inheritdoc />
    public async Task<GetRoomHistoryResult> GetRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return new GetRoomHistoryResult { Status = ChatOperationStatus.Invalid };
        }

        MemberRecord? caller = await this.GetActiveCallerAsync(context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return new GetRoomHistoryResult { Status = ChatOperationStatus.Forbidden };
        }

        RoomRecord? room = await _chatStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return new GetRoomHistoryResult { Status = ChatOperationStatus.NotFound };
        }

        RoomMemberRecord? membership = await _chatStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (membership is null)
        {
            return new GetRoomHistoryResult
            {
                Status = room.Kind == RoomKind.PublicChannel
                    ? ChatOperationStatus.Forbidden
                    : ChatOperationStatus.NotFound,
            };
        }

        long normalizedBefore = beforeRoomSeq <= 0 ? long.MaxValue : beforeRoomSeq;
        int normalizedLimit = limit <= 0 ? DefaultHistoryLimit : Math.Clamp(limit, 1, MaxHistoryLimit);

        (bool hasMore, IReadOnlyList<MessageRecord> messages) = await _chatStore
            .GetRoomHistoryBeforeAsync(context.OrganizationId, roomId, normalizedBefore, normalizedLimit, ct)
            .ConfigureAwait(false);

        return new GetRoomHistoryResult
        {
            Status = ChatOperationStatus.Ok,
            RoomId = roomId,
            HasMore = hasMore,
            Messages = SanitizeRecalledMessages(messages),
        };
    }

    private async Task<MemberRecord?> GetActiveCallerAsync(RequestContext context, CancellationToken ct)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return null;
        }

        MemberRecord? member = await _identityStore
            .GetMemberAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        return member is not null && member.Status == MemberStatus.Active ? member : null;
    }

    private static (MemberId Low, MemberId High) OrderPairCanonical(MemberId a, MemberId b)
    {
        Span<byte> bytesA = stackalloc byte[16];
        Span<byte> bytesB = stackalloc byte[16];
        _ = a.Value.TryWriteBytes(bytesA, bigEndian: true, out _);
        _ = b.Value.TryWriteBytes(bytesB, bigEndian: true, out _);

        return bytesA.SequenceCompareTo(bytesB) <= 0 ? (a, b) : (b, a);
    }

    private static IReadOnlyList<MessageRecord> SanitizeRecalledMessages(IReadOnlyList<MessageRecord> messages)
    {
        bool needsSanitize = false;
        for (int i = 0; i < messages.Count; i++)
        {
            if (messages[i].RecalledAt is not null && messages[i].Body is not null)
            {
                needsSanitize = true;
                break;
            }
        }

        if (!needsSanitize)
        {
            return messages;
        }

        MessageRecord[] sanitized = new MessageRecord[messages.Count];
        for (int i = 0; i < messages.Count; i++)
        {
            MessageRecord m = messages[i];
            sanitized[i] = m.RecalledAt is not null && m.Body is not null
                ? m with { Body = null, MentionIds = [] }
                : m;
        }

        return sanitized;
    }

    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Information,
        Message = "Room created OrganizationId={OrganizationId}, RoomId={RoomId}, Kind={Kind}.")]
    private static partial void LogRoomCreated(ILogger logger, Guid organizationId, Guid roomId, short kind);

    [LoggerMessage(
        EventId = 2002,
        Level = LogLevel.Debug,
        Message = "Message committed OrganizationId={OrganizationId}, RoomId={RoomId}, SenderId={SenderId}, MessageId={MessageId}, RoomSeq={RoomSeq}.")]
    private static partial void LogMessageCommitted(ILogger logger, Guid organizationId, Guid roomId, Guid senderId, Guid messageId, long roomSeq);
}
