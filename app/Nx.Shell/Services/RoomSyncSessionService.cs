// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.Shell.Services;

/// <summary>Syncs rooms, messages and members of the internal chat with a local cache fallback, and opens rooms.</summary>
internal sealed class RoomSyncSessionService(
    ISocketSession socket,
    ILocalWorkspaceStore store,
    LocalizationService loc,
    TimeProvider time,
    IWorkspaceSessionState state,
    ChannelRoomStore channelRooms,
    Func<List<ConversationRoomItem>, CancellationToken, Task> appendChannelRooms)
{
    /// <summary>Number of cached messages kept per room and requested per sync page.</summary>
    internal const int CachedMessageLimit = 200;

    /// <summary>Syncs the room list, then merges the omnichannel rooms; falls back to the cache on any failure.</summary>
    public async Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct)
    {
        try
        {
            SyncRoomsOutcome outcome = await socket.SyncRoomsAsync(ct).ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                return await this.LoadRoomsFallbackAsync(ct).ConfigureAwait(false);
            }

            DateTimeOffset nowUtc = time.GetUtcNow();
            List<ConversationRoomItem> rooms = new(outcome.Rooms.Count);
            for (int i = 0; i < outcome.Rooms.Count; i++)
            {
                rooms.Add(WorkspaceModelMapper.MapRoomSummary(outcome.Rooms[i], loc, nowUtc));
            }

            await appendChannelRooms(rooms, ct).ConfigureAwait(false);

            // One merged replace: ReplaceRoomsAsync deletes every cached room missing from the list.
            await store.ReplaceRoomsAsync(rooms, ct).ConfigureAwait(false);
            return rooms;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await this.LoadRoomsFallbackAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Delta-syncs the messages of an internal room from the highest mod_seq cursor.</summary>
    public async Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct)
    {
        try
        {
            long since = await store.GetHighestModSeqAsync(roomId, ct).ConfigureAwait(false);
            SyncRoomOutcome outcome = await socket
                .SyncRoomAsync(roomId, sinceModSeq: since, limit: CachedMessageLimit, ct: ct)
                .ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                return await store.LoadMessagesAsync(roomId, CachedMessageLimit, ct).ConfigureAwait(false);
            }

            List<StoredMessage> stored = new(outcome.Messages.Count);
            long maxModSeq = 0;
            for (int i = 0; i < outcome.Messages.Count; i++)
            {
                ChatMessageSnapshot snapshot = outcome.Messages[i];
                stored.Add(WorkspaceModelMapper.MapStoredMessage(
                    snapshot,
                    state.Account.MemberId,
                    state.Account.DisplayName,
                    loc));
                if (snapshot.ModSeq > maxModSeq)
                {
                    maxModSeq = snapshot.ModSeq;
                }
            }

            if (outcome.HasMore)
            {
                // More changes than one page: the server returned the newest page, so the local copy is replaced.
                await store.ReplaceRoomMessagesAsync(roomId, stored, ct).ConfigureAwait(false);
            }
            else if (stored.Count > 0)
            {
                await store.UpsertMessagesAsync(roomId, stored, ct).ConfigureAwait(false);
            }

            if (stored.Count > 0)
            {
                // Cursor = max mod_seq actually received, never HeadSeq (hidden/expired rows would skip a gap).
                await store.SetHighestModSeqAsync(roomId, maxModSeq, ct).ConfigureAwait(false);
            }

            return await store.LoadMessagesAsync(roomId, CachedMessageLimit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await store.LoadMessagesAsync(roomId, CachedMessageLimit, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Loads the members of a room, replacing the cached copy; falls back to the cache on failure.</summary>
    public async Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct)
    {
        try
        {
            (OpStatus status, IReadOnlyList<RoomMemberSnapshot> members) = await socket
                .ListRoomMembersAsync(roomId, ct)
                .ConfigureAwait(false);

            if (status != OpStatus.Ok)
            {
                return await store.LoadMembersAsync(roomId, ct).ConfigureAwait(false);
            }

            List<ConversationMemberItem> result = new(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                result.Add(WorkspaceModelMapper.MapRoomMember(members[i], loc));
            }

            await store.ReplaceMembersAsync(roomId, result, ct).ConfigureAwait(false);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await store.LoadMembersAsync(roomId, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Creates a channel and returns the room item the caller can show at once.</summary>
    public async Task<ConversationRoomItem> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate,
        IReadOnlyList<Guid>? initialMemberIds,
        CancellationToken ct)
    {
        RoomKind kind = isPrivate ? RoomKind.PrivateChannel : RoomKind.PublicChannel;
        Guid[]? initialIds = initialMemberIds is { Count: > 0 } ? [.. initialMemberIds] : null;
        OpenRoomOutcome outcome = await socket.CreateChannelAsync(kind, name, topic, initialMemberIds: initialIds, ct: ct).ConfigureAwait(false);

        return new ConversationRoomItem
        {
            RoomId = outcome.RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = isPrivate ? ConversationKind.PrivateChannel : ConversationKind.PublicChannel,
            Title = name,
            Topic = topic,
            AvatarColorIndex = AvatarPalette.FromId(outcome.RoomId),
            MemberCount = 1 + (initialIds?.Length ?? 0),
            MyRole = RoomMemberRole.Owner,
            LastSeq = outcome.LastSeq,
            LastActivityAtUtc = time.GetUtcNow(),
        };
    }

    /// <summary>Opens (or creates) the direct room with a peer; returns null when the server refuses.</summary>
    public async Task<ConversationRoomItem?> OpenDirectAsync(Guid peerMemberId, CancellationToken ct)
    {
        OpenRoomOutcome outcome = await socket.OpenDirectRoomAsync(peerMemberId, ct).ConfigureAwait(false);
        if (!outcome.IsOk || outcome.RoomId == Guid.Empty)
        {
            return null;
        }

        return new ConversationRoomItem
        {
            RoomId = outcome.RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            ExternalChannel = ExternalChannelKind.None,
            PeerMemberId = peerMemberId,
            Title = loc.Format("FallbackMemberNameFormat", peerMemberId.ToString("N")[..6]),
            AvatarColorIndex = AvatarPalette.FromId(outcome.RoomId),
            LastSeq = outcome.LastSeq,
            MemberCount = 2,
            LastActivityAtUtc = time.GetUtcNow(),
        };
    }

    private async Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsFallbackAsync(CancellationToken ct)
    {
        IReadOnlyList<ConversationRoomItem> cached = await store.LoadRoomsAsync(ct).ConfigureAwait(false);
        for (int i = 0; i < cached.Count; i++)
        {
            if (cached[i].Section == WorkspaceSection.Omnichannel)
            {
                channelRooms[cached[i].RoomId] = cached[i];
            }
        }

        return cached;
    }
}
