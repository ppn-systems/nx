// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Board.C2S;
using Nx.Contracts.Chat.Board.S2C;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;

namespace Nx.Socket.Chat;

/// <summary>Rooms: creation, membership, management, board and the room list.</summary>
internal sealed class RoomSocketClient : IRoomSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public RoomSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <summary>Opens or lazily creates a 1-1 direct message room with <paramref name="peerMemberId"/>.</summary>
    public async Task<OpenRoomOutcome> OpenDirectRoomAsync(
        Guid peerMemberId,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<OpenDirectRoom> lease = PacketFactory<OpenDirectRoom>.Acquire();
        lease.Value.PeerMemberId = peerMemberId;

        using OpenRoomReply reply = await _channel
            .RequestAsync<OpenRoomReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return new OpenRoomOutcome(
            reply.Status,
            reply.RoomId,
            reply.Kind,
            reply.LastSeq);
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
        _channel.ThrowIfDisposed();

        using PacketScope<CreateChannel> lease = PacketFactory<CreateChannel>.Acquire();
        CreateChannel packet = lease.Value;
        packet.Kind = kind;
        packet.Name = name ?? string.Empty;
        packet.Topic = topic ?? string.Empty;
        packet.PostPolicy = postPolicy;
        packet.InitialMemberIds = initialMemberIds ?? [];

        using OpenRoomReply reply = await _channel
            .RequestAsync<OpenRoomReply>(packet, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return new OpenRoomOutcome(
            reply.Status,
            reply.RoomId,
            reply.Kind,
            reply.LastSeq);
    }

    /// <summary>Lists one page of the public channels that can be joined.</summary>
    public Task<PublicChannelsOutcome> ListPublicChannelsAsync(
        string query,
        Guid afterRoomId,
        int limit = 50,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListPublicChannels, ListPublicChannelsReply, PublicChannelsOutcome>(
            packet =>
            {
                packet.Query = query ?? string.Empty;
                packet.AfterRoomId = afterRoomId;
                packet.Limit = limit;
            },
            static reply => new PublicChannelsOutcome(reply.Status, CopyPublicChannels(reply.Channels), reply.HasMore),
            ct,
            RequestRetryMode.Idempotent);

    private static PublicChannelSnapshot[] CopyPublicChannels(PublicChannelWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        PublicChannelSnapshot[] channels = new PublicChannelSnapshot[wires.Length];
        for (int i = 0; i < wires.Length; i++)
        {
            PublicChannelWire w = wires[i];
            channels[i] = new PublicChannelSnapshot(w.RoomId, w.Name ?? string.Empty, w.Topic ?? string.Empty, w.MemberCount, w.IsJoined);
        }

        return channels;
    }

    /// <summary>Joins a public channel in the authenticated member's organization.</summary>
    public Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default)
        => _channel.SendMutationAsync<JoinPublicChannel>(
            p => p.RoomId = roomId,
            ct);

    /// <summary>Adds organization members to a channel.</summary>
    public Task<OpStatus> AddRoomMembersAsync(
        Guid roomId,
        Guid[] memberIds,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<AddRoomMembers>(
            p =>
            {
                p.RoomId = roomId;
                p.MemberIds = memberIds ?? [];
            },
            ct);

    /// <summary>Leaves a non-managed channel.</summary>
    public Task<OpStatus> LeaveRoomAsync(Guid roomId, CancellationToken ct = default)
        => _channel.SendMutationAsync<LeaveRoom>(
            p => p.RoomId = roomId,
            ct);

    /// <summary>Synchronizes the member's authoritative room list and unread state.</summary>
    public Task<SyncRoomsOutcome> SyncRoomsAsync(CancellationToken ct = default)
        => _channel.RequestPooledAsync<SyncRooms, SyncRoomsReply, SyncRoomsOutcome>(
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

    /// <summary>
    /// Subscribes to unsolicited room-list and read-state pushes, copying pooled wire payloads into immutable
    /// <see cref="ChatRoomListPush"/> snapshots inside the callback.
    /// </summary>
    public IDisposable SubscribeRoomListChanges(Action<ChatRoomListPush> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return _channel.Subscribe<RoomListChangedEvent>(pkt =>
            callback(new ChatRoomListPush(
                pkt.RoomId,
                pkt.ChangeKind,
                pkt.LastReadSeq,
                pkt.MentionCount,
                pkt.MetadataVersion)));
    }

    /// <inheritdoc />
    public IDisposable SubscribeRoomMembersChanges(Action<Guid> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        return _channel.Subscribe<RoomMembersChangedEvent>(pkt => callback(pkt.RoomId));
    }

    internal static ChatRoomSummarySnapshot CopyRoomSummary(RoomSummaryWire w)
        => new(
            w.RoomId,
            w.Kind,
            w.Name ?? string.Empty,
            w.Topic ?? string.Empty,
            w.PeerMemberId,
            w.LastSeq,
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
            w.NotifyLevel,
            w.IsSharingBlocked,
            w.LastMessageSeq,
            w.LastMessageSenderId,
            w.IsLastMessageSenderErased,
            w.LastMessagePreview ?? string.Empty,
            w.LastMessageAttachment,
            w.IsLastMessageRecalled,
            w.LastActivityAtUnixMs,
            w.LastMessageExpiresAtUnixMs,
            w.IsClosed);

    /// <summary>Lists members of a room.</summary>
    public async Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> ListRoomMembersAsync(
        Guid roomId,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<ListRoomMembers> lease = PacketFactory<ListRoomMembers>.Acquire();
        lease.Value.RoomId = roomId;

        using ListRoomMembersReply reply = await _channel
            .RequestAsync<ListRoomMembersReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        if (reply.Members is null || reply.Members.Length == 0)
        {
            return (reply.Status, []);
        }

        RoomMemberSnapshot[] snapshots = new RoomMemberSnapshot[reply.Members.Length];
        for (int i = 0; i < snapshots.Length; i++)
        {
            RoomMemberWire w = reply.Members[i];
            snapshots[i] = new RoomMemberSnapshot(
                w.MemberId,
                w.DisplayName ?? string.Empty,
                w.Role,
                w.AvatarObjectId);
        }

        return (reply.Status, snapshots);
    }

    /// <summary>Removes a member from a group or channel.</summary>
    public Task<OpStatus> RemoveRoomMemberAsync(
        Guid roomId,
        Guid targetMemberId,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<RemoveRoomMember>(
            p =>
            {
                p.RoomId = roomId;
                p.TargetMemberId = targetMemberId;
            },
            ct);

    /// <summary>Promotes or demotes a room member's role.</summary>
    public Task<OpStatus> SetRoomMemberRoleAsync(
        Guid roomId,
        Guid targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<SetRoomMemberRole>(
            p =>
            {
                p.RoomId = roomId;
                p.TargetMemberId = targetMemberId;
                p.Role = role;
            },
            ct);

    /// <summary>Updates a group or channel's name, topic, and S3 avatar object identifier.</summary>
    public Task<OpStatus> UpdateRoomProfileAsync(
        Guid roomId,
        string name,
        string topic = "",
        Guid avatarObjectId = default,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<UpdateRoomProfile>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.Name = name ?? string.Empty;
                packet.Topic = topic ?? string.Empty;
                packet.AvatarObjectId = avatarObjectId;
            },
            ct);

    /// <summary>Updates group management policies and disappearing message lifetime.</summary>
    public Task<OpStatus> UpdateRoomManagementAsync(
        Guid roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<UpdateRoomManagement>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.MemberPermissions = memberPermissions;
                packet.HighlightAdminMessages = highlightAdminMessages;
                packet.AllowNewMemberHistory = allowNewMemberHistory;
                packet.DisappearingSeconds = disappearingSeconds;
            },
            ct);

    /// <summary>Archives/deletes a group or channel.</summary>
    public Task<OpStatus> DeleteRoomAsync(Guid roomId, CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteRoom>(packet => packet.RoomId = roomId, ct);

    /// <summary>Updates the caller's personal pin, mute, and hide state for a conversation.</summary>
    public Task<OpStatus> SetRoomPreferenceAsync(
        Guid roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<SetRoomPreference>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.IsPinned = isPinned;
                packet.MutedUntilUnixMs = mutedUntilUnixMs;
                packet.IsHidden = isHidden;
            },
            ct);

    /// <summary>Updates the caller's personal notification level for a conversation.</summary>
    public Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetRoomNotifyLevel>(packet => PopulateSetRoomNotifyLevel(packet, roomId, level), ct);

    internal static void PopulateSetRoomNotifyLevel(SetRoomNotifyLevel packet, Guid roomId, NotifyLevel level)
    {
        packet.RoomId = roomId;
        packet.Level = level;
    }

    /// <summary>Turns the room's "block sharing" deterrence flag on or off.</summary>
    public Task<OpStatus> SetRoomSharingBlockedAsync(Guid roomId, bool isBlocked, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetRoomBlockSharing>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.IsBlocked = isBlocked;
            },
            ct);

    /// <summary>Clears the caller's own visible history up to <paramref name="upToRoomSeq"/>.</summary>
    public Task<OpStatus> ClearRoomHistoryAsync(
        Guid roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<ClearRoomHistory>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.UpToRoomSeq = upToRoomSeq;
            },
            ct);

    /// <inheritdoc />
    public Task<OpStatus> ClearRoomHistoryForEveryoneAsync(
        Guid roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<ClearRoomHistoryForEveryone>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.UpToRoomSeq = upToRoomSeq;
            },
            ct);

    /// <summary>Lists mutual groups shared with <paramref name="peerMemberId"/>.</summary>
    public Task<(OpStatus Status, IReadOnlyList<MutualGroupSnapshot> Groups)> ListMutualGroupsAsync(
        Guid peerMemberId,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<ListMutualGroups, ListMutualGroupsReply, (OpStatus, IReadOnlyList<MutualGroupSnapshot>)>(
            packet => packet.PeerMemberId = peerMemberId,
            static reply => (reply.Status, CopyMutualGroups(reply.Rooms)),
            ct);

    private static MutualGroupSnapshot[] CopyMutualGroups(MutualGroupWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        MutualGroupSnapshot[] groups = new MutualGroupSnapshot[wires.Length];
        for (int i = 0; i < wires.Length; i++)
        {
            MutualGroupWire w = wires[i];
            groups[i] = new MutualGroupSnapshot(w.RoomId, w.Kind, w.Name ?? string.Empty, w.AvatarObjectId, w.MemberCount);
        }

        return groups;
    }

    /// <summary>Lists notes and reminders on a room's board.</summary>
    public async Task<(OpStatus Status, IReadOnlyList<RoomBoardItemSnapshot> Items)> ListRoomBoardItemsAsync(
        Guid roomId,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<ListRoomBoardItems> lease = PacketFactory<ListRoomBoardItems>.Acquire();
        lease.Value.RoomId = roomId;

        using ListRoomBoardItemsReply reply = await _channel
            .RequestAsync<ListRoomBoardItemsReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        if (reply.Items is null || reply.Items.Length == 0)
        {
            return (reply.Status, []);
        }

        RoomBoardItemSnapshot[] snapshots = new RoomBoardItemSnapshot[reply.Items.Length];
        for (int i = 0; i < snapshots.Length; i++)
        {
            snapshots[i] = CopyBoardItem(reply.Items[i]);
        }

        return (reply.Status, snapshots);
    }

    /// <summary>Creates or updates a note or reminder on a room's board.</summary>
    public async Task<(OpStatus Status, RoomBoardItemSnapshot? Item)> UpsertRoomBoardItemAsync(
        Guid itemId,
        Guid roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        long dueAtUnixMs = 0,
        bool isPinned = false,
        CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<UpsertRoomBoardItem> lease = PacketFactory<UpsertRoomBoardItem>.Acquire();
        lease.Value.ItemId = itemId;
        lease.Value.RoomId = roomId;
        lease.Value.Kind = kind;
        lease.Value.Title = title ?? string.Empty;
        lease.Value.Content = content ?? string.Empty;
        lease.Value.DueAtUnixMs = dueAtUnixMs;
        lease.Value.IsPinned = isPinned;

        using UpsertRoomBoardItemReply reply = await _channel
            .RequestAsync<UpsertRoomBoardItemReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.Status == OpStatus.Ok ? CopyBoardItem(reply.Item) : null);
    }

    /// <summary>Deletes a note or reminder from a room's board.</summary>
    public Task<OpStatus> DeleteRoomBoardItemAsync(
        Guid roomId,
        Guid itemId,
        CancellationToken ct = default)
        => _channel.SendMutationAsync<DeleteRoomBoardItem>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.ItemId = itemId;
            },
            ct);

    private static RoomBoardItemSnapshot CopyBoardItem(RoomBoardItemWire wire)
        => new(
            wire.ItemId,
            wire.RoomId,
            wire.AuthorMemberId,
            wire.AuthorName ?? string.Empty,
            wire.Kind,
            wire.Title ?? string.Empty,
            wire.Content ?? string.Empty,
            wire.DueAtUnixMs,
            wire.IsPinned,
            wire.UpdatedAtUnixMs);
}
