// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Board.C2S;
using Nx.Contracts.Chat.Board.S2C;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.C2S;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Contracts.Common;
using Nx.Socket.Chat;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <summary>Lists members of a room.</summary>
    public async Task<(OpStatus Status, IReadOnlyList<RoomMemberSnapshot> Members)> ListRoomMembersAsync(
        Guid roomId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ListRoomMembers> lease = PacketFactory<ListRoomMembers>.Acquire();
        lease.Value.RoomId = roomId;

        using ListRoomMembersReply reply = await this
            .RequestAsync<ListRoomMembersReply>(lease.Value, DefaultRequestTimeoutMs, ct)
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
        => this.SendMutationAsync<RemoveRoomMember>(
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
        => this.SendMutationAsync<SetRoomMemberRole>(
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
        => this.SendMutationAsync<UpdateRoomProfile>(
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
        => this.SendMutationAsync<UpdateRoomManagement>(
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
        => this.SendMutationAsync<DeleteRoom>(packet => packet.RoomId = roomId, ct);

    /// <summary>Updates the caller's personal pin, mute, and hide state for a conversation.</summary>
    public Task<OpStatus> SetRoomPreferenceAsync(
        Guid roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default)
        => this.SendMutationAsync<SetRoomPreference>(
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
        => this.SendMutationAsync<SetRoomNotifyLevel>(packet => PopulateSetRoomNotifyLevel(packet, roomId, level), ct);

    internal static void PopulateSetRoomNotifyLevel(SetRoomNotifyLevel packet, Guid roomId, NotifyLevel level)
    {
        packet.RoomId = roomId;
        packet.Level = level;
    }

    /// <summary>Turns the room's "block sharing" deterrence flag on or off.</summary>
    public Task<OpStatus> SetRoomSharingBlockedAsync(Guid roomId, bool isBlocked, CancellationToken ct = default)
        => this.SendMutationAsync<SetRoomBlockSharing>(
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
        => this.SendMutationAsync<ClearRoomHistory>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.UpToRoomSeq = upToRoomSeq;
            },
            ct);

    /// <summary>Hides one message for the caller only.</summary>
    public Task<OpStatus> HideMessageForMeAsync(
        Guid roomId,
        Guid messageId,
        CancellationToken ct = default)
        => this.SendMutationAsync<HideMessageForMe>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.MessageId = messageId;
            },
            ct);

    /// <summary>Pins or unpins a message in a room.</summary>
    public Task<OpStatus> SetMessagePinnedAsync(
        Guid roomId,
        Guid messageId,
        bool isPinned,
        CancellationToken ct = default)
        => this.SendMutationAsync<SetMessagePinned>(
            packet =>
            {
                packet.RoomId = roomId;
                packet.MessageId = messageId;
                packet.IsPinned = isPinned;
            },
            ct);

    /// <summary>Searches messages inside a room.</summary>
    public async Task<(OpStatus Status, IReadOnlyList<ChatMessageSnapshot> Messages)> SearchRoomMessagesAsync(
        Guid roomId,
        string query,
        Guid senderMemberId = default,
        long fromUnixMs = 0,
        long toUnixMs = 0,
        int limit = 50,
        long beforeUnixMs = 0,
        Guid beforeMessageId = default,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SearchRoomMessages> lease = PacketFactory<SearchRoomMessages>.Acquire();
        lease.Value.RoomId = roomId;
        lease.Value.Query = query ?? string.Empty;
        lease.Value.SenderMemberId = senderMemberId;
        lease.Value.FromUnixMs = fromUnixMs;
        lease.Value.ToUnixMs = toUnixMs;
        lease.Value.Limit = limit;
        lease.Value.BeforeUnixMs = beforeUnixMs;
        lease.Value.BeforeMessageId = beforeMessageId;

        using SearchRoomMessagesReply reply = await this
            .RequestAsync<SearchRoomMessagesReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, CopyMessages(reply.Messages));
    }

    /// <summary>Lists mutual groups shared with <paramref name="peerMemberId"/>.</summary>
    public Task<(OpStatus Status, IReadOnlyList<MutualGroupSnapshot> Groups)> ListMutualGroupsAsync(
        Guid peerMemberId,
        CancellationToken ct = default)
        => this.RequestPooledAsync<ListMutualGroups, ListMutualGroupsReply, (OpStatus, IReadOnlyList<MutualGroupSnapshot>)>(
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
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ListRoomBoardItems> lease = PacketFactory<ListRoomBoardItems>.Acquire();
        lease.Value.RoomId = roomId;

        using ListRoomBoardItemsReply reply = await this
            .RequestAsync<ListRoomBoardItemsReply>(lease.Value, DefaultRequestTimeoutMs, ct)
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
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<UpsertRoomBoardItem> lease = PacketFactory<UpsertRoomBoardItem>.Acquire();
        lease.Value.ItemId = itemId;
        lease.Value.RoomId = roomId;
        lease.Value.Kind = kind;
        lease.Value.Title = title ?? string.Empty;
        lease.Value.Content = content ?? string.Empty;
        lease.Value.DueAtUnixMs = dueAtUnixMs;
        lease.Value.IsPinned = isPinned;

        using UpsertRoomBoardItemReply reply = await this
            .RequestAsync<UpsertRoomBoardItemReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.Status == OpStatus.Ok ? CopyBoardItem(reply.Item) : null);
    }

    /// <summary>Deletes a note or reminder from a room's board.</summary>
    public Task<OpStatus> DeleteRoomBoardItemAsync(
        Guid roomId,
        Guid itemId,
        CancellationToken ct = default)
        => this.SendMutationAsync<DeleteRoomBoardItem>(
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
