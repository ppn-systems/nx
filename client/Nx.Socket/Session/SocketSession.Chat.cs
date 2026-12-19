// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.C2S;
using Nx.Contracts.Chat.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Chat;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <summary>Opens or lazily creates a 1-1 direct message room with <paramref name="peerMemberId"/>.</summary>
    public async Task<OpenRoomOutcome> OpenDirectRoomAsync(
        Guid peerMemberId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<OpenDirectRoom> lease = PacketFactory<OpenDirectRoom>.Acquire();
        lease.Value.PeerMemberId = peerMemberId;

        using OpenRoomReply reply = await this
            .RequestAsync<OpenRoomReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return new OpenRoomOutcome(
            reply.Status,
            reply.RoomId,
            reply.Kind,
            reply.Created,
            reply.LastSeq,
            reply.MetadataVersion);
    }

    /// <summary>Creates a public or private channel in the authenticated member's organization.</summary>
    public async Task<OpenRoomOutcome> CreateChannelAsync(
        RoomKind kind,
        string name,
        string topic = "",
        RoomPostPolicy postPolicy = RoomPostPolicy.AllMembers,
        Guid[]? initialMemberIds = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<CreateChannel> lease = PacketFactory<CreateChannel>.Acquire();
        CreateChannel packet = lease.Value;
        packet.Kind = kind;
        packet.Name = name ?? string.Empty;
        packet.Topic = topic ?? string.Empty;
        packet.PostPolicy = postPolicy;
        packet.InitialMemberIds = initialMemberIds ?? [];

        using OpenRoomReply reply = await this
            .RequestAsync<OpenRoomReply>(packet, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return new OpenRoomOutcome(
            reply.Status,
            reply.RoomId,
            reply.Kind,
            reply.Created,
            reply.LastSeq,
            reply.MetadataVersion);
    }

    /// <summary>Joins a public channel in the authenticated member's organization.</summary>
    public async Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<JoinPublicChannel> lease = PacketFactory<JoinPublicChannel>.Acquire();
        lease.Value.RoomId = roomId;

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    /// <summary>Adds organization members to a channel.</summary>
    public async Task<OpStatus> AddRoomMembersAsync(
        Guid roomId,
        Guid[] memberIds,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<AddRoomMembers> lease = PacketFactory<AddRoomMembers>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.MemberIds = memberIds ?? [];

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    /// <summary>Leaves a non-managed channel.</summary>
    public async Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<LeaveRoom> lease = PacketFactory<LeaveRoom>.Acquire();
        lease.Value.RoomId = roomId;

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    /// <summary>Sends a message (or inline quote-reply) idempotently to a room.</summary>
    public async Task<SendMessageOutcome> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        Guid? replyToMessageId = null,
        Guid[]? mentionIds = null,
        bool mentionAll = false,
        Guid? attachmentObjectId = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SendMessage> lease = PacketFactory<SendMessage>.Acquire();
        SendMessage packet = lease.Value;
        packet.RoomId = roomId;
        packet.ClientMessageId = clientMessageId;
        packet.ReplyToMessageId = replyToMessageId ?? Guid.Empty;
        packet.Body = body ?? string.Empty;
        packet.MentionIds = mentionIds ?? [];
        packet.MentionAll = mentionAll;
        packet.AttachmentObjectId = attachmentObjectId ?? Guid.Empty;

        using SendMessageReply reply = await this
            .RequestIdempotentAsync<SendMessageReply>(packet, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return new SendMessageOutcome(
            reply.Status,
            reply.RoomId,
            reply.ClientMessageId,
            reply.MessageId,
            reply.RoomSeq,
            reply.CreatedAtUnixMs);
    }

    /// <summary>Advances the member's monotonic read cursor in a room.</summary>
    public async Task<OpStatus> MarkRoomReadAsync(
        Guid roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<MarkRoomRead> lease = PacketFactory<MarkRoomRead>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.UpToRoomSeq = upToRoomSeq;

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    /// <summary>Synchronizes the member's authoritative room list and unread state.</summary>
    public Task<SyncRoomsOutcome> SyncRoomsAsync(CancellationToken ct = default)
        => this.RequestPooledAsync<SyncRooms, SyncRoomsReply, SyncRoomsOutcome>(
            static _ => { },
            static reply => new SyncRoomsOutcome(reply.Status, CopyRoomSummaries(reply.Rooms)),
            ct,
            RequestRetryMode.Idempotent);

    private static ChatRoomSummarySnapshot[] CopyRoomSummaries(RoomSummaryWire[]? wireRooms)
    {
        if (wireRooms is null || wireRooms.Length == 0)
        {
            return [];
        }

        ChatRoomSummarySnapshot[] rooms = new ChatRoomSummarySnapshot[wireRooms.Length];
        for (int i = 0; i < rooms.Length; i++)
        {
            rooms[i] = CopyRoomSummary(wireRooms[i]);
        }

        return rooms;
    }

    /// <summary>Synchronizes state-based timeline deltas (<c>mod_seq &gt; sinceModSeq</c>) for a room.</summary>
    public async Task<SyncRoomOutcome> SyncRoomAsync(
        Guid roomId,
        long sinceModSeq,
        int limit = 200,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SyncRoom> lease = PacketFactory<SyncRoom>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.SinceModSeq = sinceModSeq;
        lease.Value.Limit = limit;

        using SyncRoomReply reply = await this
            .RequestIdempotentAsync<SyncRoomReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return new SyncRoomOutcome(
            reply.Status,
            reply.RoomId,
            reply.HeadSeq,
            reply.HasMore,
            CopyMessages(reply.Messages));
    }

    /// <summary>Fetches older messages in a room strictly before <paramref name="beforeRoomSeq"/>.</summary>
    public async Task<RoomHistoryOutcome> GetRoomHistoryAsync(
        Guid roomId,
        long beforeRoomSeq,
        int limit = 50,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<GetRoomHistory> lease = PacketFactory<GetRoomHistory>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.BeforeRoomSeq = beforeRoomSeq;
        lease.Value.Limit = limit;

        using GetRoomHistoryReply reply = await this
            .RequestIdempotentAsync<GetRoomHistoryReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return new RoomHistoryOutcome(
            reply.Status,
            reply.RoomId,
            reply.HasMore,
            CopyMessages(reply.Messages));
    }

    /// <summary>
    /// Subscribes to unsolicited room timeline pushes, copying pooled wire payloads into immutable
    /// <see cref="ChatTimelinePush"/> snapshots inside the callback.
    /// </summary>
    public IDisposable SubscribeRoomTimeline(Action<ChatTimelinePush> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return this.Subscribe<RoomTimelineEvent>(pkt =>
        {
            ChatMessageSnapshot message = CopyMessage(pkt.Message);
            callback(new ChatTimelinePush(pkt.RoomId, pkt.RoomSeq, pkt.Kind, message));
        });
    }

    /// <summary>
    /// Subscribes to unsolicited room-list and read-state pushes, copying pooled wire payloads into immutable
    /// <see cref="ChatRoomListPush"/> snapshots inside the callback.
    /// </summary>
    public IDisposable SubscribeRoomListChanges(Action<ChatRoomListPush> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return this.Subscribe<RoomListChangedEvent>(pkt =>
            callback(new ChatRoomListPush(
                pkt.RoomId,
                pkt.ChangeKind,
                pkt.LastReadSeq,
                pkt.MentionCount,
                pkt.MetadataVersion)));
    }

    /// <summary>Synchronizes the caller's personal conversation labels.</summary>
    public async Task<SyncConversationLabelsOutcome> SyncConversationLabelsAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SyncConversationLabels> lease = PacketFactory<SyncConversationLabels>.Acquire();
        using SyncConversationLabelsReply reply = await this
            .RequestAsync<SyncConversationLabelsReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return new SyncConversationLabelsOutcome(reply.Status, CopyLabels(reply.Labels));
    }

    /// <summary>Creates or updates a personal conversation label and its assigned room IDs.</summary>
    public async Task<UpsertConversationLabelOutcome> UpsertConversationLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        Guid[]? roomIds = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<UpsertConversationLabel> lease = PacketFactory<UpsertConversationLabel>.Acquire();
        UpsertConversationLabel packet = lease.Value;
        packet.LabelId = labelId;
        packet.Name = name ?? string.Empty;
        packet.ColorIndex = colorIndex;
        packet.SortOrder = sortOrder;
        packet.RoomIds = roomIds ?? [];

        using UpsertConversationLabelReply reply = await this
            .RequestAsync<UpsertConversationLabelReply>(packet, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        ConversationLabelSnapshot? snapshot = reply.Status == OpStatus.Ok
            ? CopyLabel(reply.Label)
            : null;
        return new UpsertConversationLabelOutcome(reply.Status, snapshot);
    }

    /// <summary>Deletes a personal conversation label owned by the caller.</summary>
    public async Task<OpStatus> DeleteConversationLabelAsync(Guid labelId, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<DeleteConversationLabel> lease = PacketFactory<DeleteConversationLabel>.Acquire();
        lease.Value.LabelId = labelId;

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    /// <summary>Replaces the personal labels assigned to a room.</summary>
    public async Task<OpStatus> SetRoomConversationLabelsAsync(
        Guid roomId,
        Guid[]? labelIds = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SetRoomConversationLabels> lease = PacketFactory<SetRoomConversationLabels>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.LabelIds = labelIds ?? [];

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    /// <summary>Subscribes to unsolicited multi-device conversation label synchronization pushes.</summary>
    public IDisposable SubscribeConversationLabelsChanged(Action<IReadOnlyList<ConversationLabelSnapshot>> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return this.Subscribe<ConversationLabelsChangedEvent>(pkt => callback(CopyLabels(pkt.Labels)));
    }

    private static IReadOnlyList<ConversationLabelSnapshot> CopyLabels(ConversationLabelWire[]? labels)
    {
        if (labels is null || labels.Length == 0)
        {
            return [];
        }

        ConversationLabelSnapshot[] snapshots = new ConversationLabelSnapshot[labels.Length];
        for (int i = 0; i < snapshots.Length; i++)
        {
            snapshots[i] = CopyLabel(labels[i]);
        }

        return snapshots;
    }

    private static ConversationLabelSnapshot CopyLabel(ConversationLabelWire wire)
    {
        Guid[] roomIds = wire.RoomIds is null || wire.RoomIds.Length == 0
            ? []
            : (Guid[])wire.RoomIds.Clone();

        return new ConversationLabelSnapshot(
            wire.LabelId,
            wire.Name ?? string.Empty,
            wire.ColorIndex,
            wire.SortOrder,
            roomIds);
    }

    private static IReadOnlyList<ChatMessageSnapshot> CopyMessages(MessageWire[]? messages)
    {
        if (messages is null || messages.Length == 0)
        {
            return [];
        }

        ChatMessageSnapshot[] snapshots = new ChatMessageSnapshot[messages.Length];
        for (int i = 0; i < messages.Length; i++)
        {
            snapshots[i] = CopyMessage(messages[i]);
        }

        return snapshots;
    }

    internal static ChatMessageSnapshot CopyMessage(MessageWire wire)
    {
        Guid[] mentions = wire.MentionIds is null || wire.MentionIds.Length == 0
            ? []
            : (Guid[])wire.MentionIds.Clone();

        return new ChatMessageSnapshot(
            wire.MessageId,
            wire.RoomId,
            wire.RoomSeq,
            wire.ModSeq,
            wire.SenderMemberId,
            wire.ClientMessageId,
            wire.Kind,
            wire.ReplyToMessageId,
            wire.Body ?? string.Empty,
            mentions,
            wire.MentionAll,
            wire.CreatedAtUnixMs,
            wire.EditedAtUnixMs,
            wire.IsRecalled,
            wire.IsPinned,
            wire.AttachmentObjectId,
            wire.AttachmentFileName ?? string.Empty,
            wire.AttachmentContentType ?? string.Empty,
            wire.AttachmentSizeBytes,
            wire.AttachmentWidth,
            wire.AttachmentHeight,
            wire.ExpiresAtUnixMs,
            wire.SenderErased,
            CopyReactions(wire.Reactions));
    }

    private static IReadOnlyList<ChatReactionSnapshot> CopyReactions(ReactionWire[]? reactions)
    {
        if (reactions is null || reactions.Length == 0)
        {
            return [];
        }

        ChatReactionSnapshot[] chips = new ChatReactionSnapshot[reactions.Length];
        for (int i = 0; i < chips.Length; i++)
        {
            ReactionWire chip = reactions[i];
            Guid[] reactorIds = chip.ReactorIds is null || chip.ReactorIds.Length == 0 ? [] : (Guid[])chip.ReactorIds.Clone();
            chips[i] = new ChatReactionSnapshot(chip.Emoji ?? string.Empty, chip.Count, chip.ReactedByMe, reactorIds);
        }

        return chips;
    }

    internal static ChatRoomSummarySnapshot CopyRoomSummary(RoomSummaryWire w)
        => new(
            w.RoomId,
            w.Kind,
            w.Name ?? string.Empty,
            w.Topic ?? string.Empty,
            w.PeerMemberId,
            w.LastSeq,
            w.MetadataVersion,
            w.MemberCount,
            w.MyRole,
            w.LastReadSeq,
            w.MentionCount,
            w.UnreadCountCapped,
            w.AllMentionCountCapped,
            w.AvatarObjectId,
            w.IsPinned,
            w.MutedUntilUnixMs,
            w.IsHidden,
            w.MemberPermissions,
            w.HighlightAdminMessages,
            w.AllowNewMemberHistory,
            w.DisappearingSeconds,
            w.PinnedMessageId,
            w.PinnedMessagePreview ?? string.Empty,
            w.ManagedUnitKind,
            w.NotifyLevel);
}
