// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.Shell.Services.Rooms;

/// <summary>Syncs rooms, messages and members of the internal chat with a local cache fallback, and opens rooms.</summary>
internal sealed class RoomSyncSessionService(
    IRoomSocketClient roomClient,
    IChatMessageSocketClient messageClient,
    ILocalWorkspaceStore store,
    LocalizationService loc,
    TimeProvider time,
    IWorkspaceSessionState state,
    ChannelRoomStore channelRooms,
    Func<List<ConversationRoomItem>, CancellationToken, Task> appendChannelRooms)
{
    /// <summary>Number of cached messages kept per room and requested per sync page.</summary>
    internal const int CachedMessageLimit = 200;

    private readonly ConcurrentDictionary<Guid, bool> _failedLoads = new();

    // What the latest sync of a room reported as changed; null when it answered with the newest page only.
    private readonly ConcurrentDictionary<Guid, IReadOnlyList<ChatMessageItem>?> _changes = new();

    // Internal rooms the server itself named in this run.
    private readonly ConcurrentDictionary<Guid, bool> _internalRooms = new();

    /// <summary>Whether the server has said that the room is an internal one.</summary>
    public bool IsInternalRoom(Guid roomId) => _internalRooms.ContainsKey(roomId);

    /// <summary>Whether the latest message load of the room was answered from the cache for want of the server.</summary>
    public bool LastLoadFailed(Guid roomId) => _failedLoads.GetValueOrDefault(roomId);

    /// <inheritdoc cref="IChatWorkspaceSession.SyncedChanges" />
    public IReadOnlyList<ChatMessageItem>? SyncedChanges(Guid roomId)
        => _changes.TryGetValue(roomId, out IReadOnlyList<ChatMessageItem>? changes) ? changes : [];

    /// <summary>Syncs the room list, then merges the omnichannel rooms; falls back to the cache on any failure.</summary>
    public async Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct)
    {
        try
        {
            // Begun before the request: what is removed or written while it runs is newer than the reply.
            using IRoomListReplacement replacement = store.BeginRoomListReplacement();
            SyncRoomsOutcome outcome = await roomClient.SyncRoomsAsync(ct).ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                return await this.LoadRoomsFallbackAsync(ct).ConfigureAwait(false);
            }

            DateTimeOffset nowUtc = time.GetUtcNow();
            List<ConversationRoomItem> rooms = new(outcome.Rooms.Count);
            for (int i = 0; i < outcome.Rooms.Count; i++)
            {
                rooms.Add(WorkspaceModelMapper.MapRoomSummary(outcome.Rooms[i], state.Account.MemberId, loc, nowUtc));
                if (rooms[i].ExternalChannel is null)
                {
                    _internalRooms[rooms[i].RoomId] = true;
                }
            }

            await appendChannelRooms(rooms, ct).ConfigureAwait(false);

            // One merged replace: it deletes every cached room missing from the list.
            await replacement.ReplaceAsync(rooms, ct).ConfigureAwait(false);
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
            SyncRoomOutcome outcome = await messageClient
                .SyncRoomAsync(roomId, sinceModSeq: since, limit: CachedMessageLimit, ct: ct)
                .ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                _failedLoads[roomId] = true;
                return await store.LoadMessagesAsync(roomId, CachedMessageLimit, ct).ConfigureAwait(false);
            }

            List<StoredMessage> stored = new(outcome.Messages.Count);
            for (int i = 0; i < outcome.Messages.Count; i++)
            {
                ChatMessageSnapshot snapshot = outcome.Messages[i];
                stored.Add(WorkspaceModelMapper.MapStoredMessage(
                    snapshot,
                    state.Account.MemberId,
                    state.Account.DisplayName,
                    loc));
            }

            // HasMore: the server returned the newest page only, so the local copy is replaced.
            await store.ApplyRoomSyncAsync(roomId, stored, outcome.HasMore, ct).ConfigureAwait(false);
            _internalRooms[roomId] = true;
            _failedLoads[roomId] = false;
            _changes[roomId] = outcome.HasMore ? null : [.. stored.ConvertAll(static m => m.Message)];

            return await store.LoadMessagesAsync(roomId, CachedMessageLimit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _failedLoads[roomId] = true;
            return await store.LoadMessagesAsync(roomId, CachedMessageLimit, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Loads the members of a room, replacing the cached copy; falls back to the cache on failure.</summary>
    public async Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct)
    {
        try
        {
            (OpStatus status, IReadOnlyList<RoomMemberSnapshot> members) = await roomClient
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

    /// <summary>Creates a channel and returns the room item to show at once; null when the server refuses.</summary>
    public async Task<ConversationRoomItem?> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate,
        IReadOnlyList<Guid>? initialMemberIds,
        CancellationToken ct)
    {
        RoomKind kind = isPrivate ? RoomKind.PrivateChannel : RoomKind.PublicChannel;
        Guid[]? initialIds = initialMemberIds is { Count: > 0 } ? [.. initialMemberIds] : null;
        OpenRoomOutcome outcome = await roomClient.CreateChannelAsync(kind, name, topic, initialMemberIds: initialIds, ct: ct).ConfigureAwait(false);
        if (!outcome.IsOk || outcome.RoomId == Guid.Empty)
        {
            return null;
        }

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
        OpenRoomOutcome outcome = await SocketCallGuard
            .RefusableAsync(
                () => roomClient.OpenDirectRoomAsync(peerMemberId, ct),
                static status => new OpenRoomOutcome(status, Guid.Empty, RoomKind.Direct, 0))
            .ConfigureAwait(false);
        if (!outcome.IsOk || outcome.RoomId == Guid.Empty)
        {
            return null;
        }

        return new ConversationRoomItem
        {
            RoomId = outcome.RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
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
