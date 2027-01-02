// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Messages.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;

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
    Func<List<ConversationRoomItem>, CancellationToken, Task> appendChannelRooms) : IRoomDirectoryWorkspaceSession

{
    /// <summary>Number of cached messages kept per room and requested per sync page.</summary>
    internal const int CachedMessageLimit = 200;

    private readonly ConcurrentDictionary<Guid, bool> _failedLoads = new();

    // What the latest sync of a room reported as changed; null when it answered with the newest page only.
    private readonly ConcurrentDictionary<Guid, IReadOnlyList<ChatMessageItem>?> _changes = new();

    // Internal rooms the server itself named in this run.
    private readonly ConcurrentDictionary<Guid, bool> _internalRooms = new();

    // The rows of the history pages shown in this run: they are not stored, and may hold hidden messages.
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, long>> _shownHistory = new();

    // What the server answered and the store did not take; a later load without the server keeps to it.
    private readonly ConcurrentDictionary<Guid, UnstoredMessages> _unstored = new();

    // Room rows the store did not take after a history was hidden: the stored row may still preview what is gone.
    private readonly ConcurrentDictionary<Guid, ConversationRoomItem> _unstoredRooms = new();

    /// <summary>Raised when a sync says that messages left the member's view of a room.</summary>
    public event Action<RoomHistoryRemoval>? HistoryRemoved;

    /// <summary>Notes a history page this device shows, so that a sync asks about its messages too.</summary>
    public void NoteHistory(Guid roomId, IReadOnlyList<ChatMessageItem> page)
    {
        for (int i = 0; i < page.Count; i++)
        {
            if (page[i].RoomSeq is > 0 and long seq)
            {
                _shownHistory.GetOrAdd(roomId, static _ => new())[page[i].MessageId] = seq;
            }
        }
    }

    /// <summary>Keeps a history the server cleared and the store did not, so that a later load does not show it.</summary>
    public void KeepCleared(Guid roomId, long upToRoomSeq)
    {
        RoomRemovals removals = new(upToRoomSeq, []);
        UnstoredMessages With(UnstoredMessages before) => before.WithRoomAnswer([], removals, [], newestPage: false);
        _ = _unstored.AddOrUpdate(roomId, _ => With(UnstoredMessages.None), (_, before) => With(before));
    }

    /// <summary>Keeps the list row of a room that the store did not take; <see langword="null"/> once any later write of it did.</summary>
    public void KeepRoomRow(Guid roomId, ConversationRoomItem? row)
    {
        if (row is null)
        {
            _ = _unstoredRooms.TryRemove(roomId, out _);
        }
        else
        {
            _unstoredRooms[roomId] = row;
        }
    }

    /// <summary>
    /// Removes what the member no longer sees from a room this device holds, without moving its cursor or taking in
    /// changes: those reach the views by their own loads and pushes.
    /// </summary>
    /// <returns><see langword="false"/> when nothing of the room is held.</returns>
    public async Task<bool> SyncRemovalsAsync(Guid roomId, CancellationToken ct)
    {
        HeldRows held = await this.HoldAsync(roomId, ct).ConfigureAwait(false);
        if (held.Lowest == 0)
        {
            return false;
        }

        // No row is newer than this: the answer carries only what is gone, or the newest page when that is too much.
        SyncRoomOutcome outcome = await messageClient
            .SyncRoomAsync(roomId, long.MaxValue, CachedMessageLimit, held.Lowest, ct)
            .ConfigureAwait(false);
        if (outcome.IsOk)
        {
            _ = await this.ApplyAsync(roomId, this.ToStored(outcome.Messages), outcome, held, onPush: true, readable: true, ct).ConfigureAwait(false);
        }

        return true;
    }

    // Taken before a sync is asked for: a row that arrives while it is out is not one the answer can speak about.
    private async Task<HeldRows> HoldAsync(Guid roomId, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, long> stored = await store.GetRoomSeqsAsync(roomId, ct).ConfigureAwait(false);
        List<KeyValuePair<Guid, long>> shown = [];
        if (_shownHistory.TryGetValue(roomId, out ConcurrentDictionary<Guid, long>? rows))
        {
            // Enumerated, not copied: the dictionary may change while it is read.
            foreach (KeyValuePair<Guid, long> row in rows)
            {
                shown.Add(row);
            }
        }

        return new HeldRows(stored, shown);
    }

    private List<StoredMessage> ToStored(IReadOnlyList<ChatMessageSnapshot> messages)
    {
        List<StoredMessage> stored = new(messages.Count);
        for (int i = 0; i < messages.Count; i++)
        {
            stored.Add(WorkspaceModelMapper.MapStoredMessage(messages[i], state.Account.MemberId, state.Account.DisplayName, loc));
        }

        return stored;
    }

    // HasMore: the server returned the newest page only, so what was held and is not in it leaves this device.
    // A write that fails is not a load that fails: the answer is returned for the caller to show all the same. Without
    // a readable store nothing is written, so the cursor cannot pass rows that were never looked at.
    private async Task<(UnstoredMessages Answer, bool Written)> ApplyAsync(
        Guid roomId, List<StoredMessage> stored, SyncRoomOutcome outcome, HeldRows held, bool onPush, bool readable, CancellationToken ct)
    {
        List<Guid> gone = [.. outcome.HiddenMessageIds];
        List<Guid> unseen = [.. outcome.HiddenMessageIds];
        List<Guid> replaced = [];
        if (outcome.HasMore)
        {
            HashSet<Guid> page = [.. stored.Select(static m => m.Message.MessageId)];
            List<Guid> left = [.. held.Stored.Keys.Where(id => !page.Contains(id))];
            if (onPush)
            {
                // A push sync asks for no changes, so it is limited only when there are too many hidden ids to name:
                // history rows on screen go too, because some may be hidden. Scrolling loads them again.
                left.AddRange(held.Shown.Select(static p => p.Key).Where(id => !page.Contains(id) && !held.Stored.ContainsKey(id)));
                unseen.AddRange(left);
                _ = _shownHistory.TryRemove(roomId, out _);
            }

            gone.AddRange(left);
            replaced = left;
        }

        RoomRemovals removals = new(outcome.ClearedUpToSeq, unseen) { HeldIds = [.. held.Stored.Keys] };
        bool written = readable;
        if (readable)
        {
            try
            {
                await store.ApplyRoomSyncAsync(roomId, stored, outcome.HasMore, removals, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                written = false;
            }
        }

        RoomRemovals told = new(outcome.ClearedUpToSeq, [.. outcome.HiddenMessageIds]);
        UnstoredMessages With(UnstoredMessages before) => before.WithRoomAnswer(stored, told, replaced, outcome.HasMore);

        // A kept value takes in every answer, written or not: what this one hides may be only there.
        UnstoredMessages answer = written && !_unstored.ContainsKey(roomId)
            ? With(UnstoredMessages.None)
            : _unstored.AddOrUpdate(roomId, _ => With(UnstoredMessages.None), (_, before) => With(before));

        if (outcome.ClearedUpToSeq > 0 || gone.Count > 0)
        {
            this.HistoryRemoved?.Invoke(new RoomHistoryRemoval(roomId, outcome.ClearedUpToSeq, gone));
        }

        return (answer, written);
    }

    /// <summary>The stored rows of an internal room, as far as the server is known to leave them.</summary>
    public Task<IReadOnlyList<ChatMessageItem>> LoadCachedAsync(Guid roomId, CancellationToken ct)
        => _unstored.TryGetValue(roomId, out UnstoredMessages? unstored)
            ? unstored.LoadOverAsync(store, roomId, answered: false, CachedMessageLimit, time.GetUtcNow(), ct)
            : store.LoadMessagesAsync(roomId, CachedMessageLimit, ct);

    /// <summary>Forgets what was kept of a room the member left or that was deleted.</summary>
    public void OnRoomListPush(ChatRoomListPush push)
    {
        if (push.ChangeKind is RoomListChangeKind.Left or RoomListChangeKind.RoomDeleted)
        {
            _ = _unstored.TryRemove(push.RoomId, out _);
            _ = _unstoredRooms.TryRemove(push.RoomId, out _);
        }
    }

    /// <summary>Forgets every kept answer, at sign-out.</summary>
    public void ForgetUnstored()
    {
        _unstored.Clear();
        _unstoredRooms.Clear();
    }

    /// <summary>Whether the server has said that the room is an internal one.</summary>
    public bool IsInternalRoom(Guid roomId) => _internalRooms.ContainsKey(roomId);

    /// <summary>Whether the latest message load of the room was answered from the cache for want of the server.</summary>
    public bool LastLoadFailed(Guid roomId) => _failedLoads.GetValueOrDefault(roomId);

    /// <inheritdoc cref="IChatWorkspaceSession.SyncedChanges" />
    public IReadOnlyList<ChatMessageItem>? SyncedChanges(Guid roomId)
        => _changes.TryGetValue(roomId, out IReadOnlyList<ChatMessageItem>? changes) ? changes : [];

    /// <summary>Whether the latest load of the room list was answered from the cache for want of the server.</summary>
    public bool LastRoomListFailed { get; private set; }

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

            try
            {
                // One merged replace: it deletes every cached room missing from the list.
                await replacement.ReplaceAsync(rooms, ct).ConfigureAwait(false);
                _unstoredRooms.Clear();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The store is a cache (a full disk, for one): the server's list is shown all the same.
            }

            this.LastRoomListFailed = false;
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
            long since = 0;
            HeldRows held = new(new Dictionary<Guid, long>(), []);
            bool readable = true;
            try
            {
                since = await store.GetHighestModSeqAsync(roomId, ct).ConfigureAwait(false);
                held = await this.HoldAsync(roomId, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Nothing is known of what is stored, so the newest page is asked for.
                since = 0;
                readable = false;
            }

            SyncRoomOutcome outcome = await messageClient
                .SyncRoomAsync(roomId, sinceModSeq: since, limit: CachedMessageLimit, lowestHeldSeq: held.Lowest, ct: ct)
                .ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                _failedLoads[roomId] = true;
                return await this.LoadCachedAsync(roomId, ct).ConfigureAwait(false);
            }

            List<StoredMessage> stored = this.ToStored(outcome.Messages);
            (UnstoredMessages answer, bool written) = await this
                .ApplyAsync(roomId, stored, outcome, held, onPush: false, readable, ct)
                .ConfigureAwait(false);
            _internalRooms[roomId] = true;
            _failedLoads[roomId] = false;
            _changes[roomId] = outcome.HasMore ? null : [.. stored.ConvertAll(static m => m.Message)];

            if (!written)
            {
                IReadOnlyList<ChatMessageItem> shown = await answer
                    .LoadOverAsync(store, roomId, answered: true, CachedMessageLimit, time.GetUtcNow(), ct)
                    .ConfigureAwait(false);

                // Noted as shown, so that a hide or a clear made on another device takes them away.
                this.NoteHistory(roomId, shown);
                return shown;
            }

            _ = _unstored.TryRemove(roomId, out _);
            try
            {
                return await store.LoadMessagesAsync(roomId, CachedMessageLimit, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return answer.Over([], answered: true, CachedMessageLimit, time.GetUtcNow());
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _failedLoads[roomId] = true;
            return await this.LoadCachedAsync(roomId, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Loads the members of a room, replacing the cached copy; falls back to the cache on failure.</summary>
    public async Task<(bool Answered, IReadOnlyList<ConversationMemberItem> Members)> LoadMembersAsync(Guid roomId, CancellationToken ct)
    {
        try
        {
            (OpStatus status, IReadOnlyList<RoomMemberSnapshot> members) = await roomClient
                .ListRoomMembersAsync(roomId, ct)
                .ConfigureAwait(false);

            if (status != OpStatus.Ok)
            {
                return (false, await store.LoadMembersAsync(roomId, ct).ConfigureAwait(false));
            }

            List<ConversationMemberItem> result = new(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                result.Add(WorkspaceModelMapper.MapRoomMember(members[i]));
            }

            try
            {
                await store.ReplaceMembersAsync(roomId, result, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The store is a cache: the server's members are shown all the same.
            }

            return (true, result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, await store.LoadMembersAsync(roomId, ct).ConfigureAwait(false));
        }
    }

    /// <summary>Creates a channel and returns the room item to show at once; null when the server refuses.</summary>
    public async Task<ConversationRoomItem?> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate = true,
        IReadOnlyList<Guid>? initialMemberIds = null,
        CancellationToken ct = default)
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

    /// <summary>Reads one page of the public groups; nothing of it is stored.</summary>
    public async Task<PublicChannelPage> ListPublicChannelsAsync(string query, Guid afterRoomId, CancellationToken ct = default)
    {
        PublicChannelsOutcome outcome = await SocketCallGuard
            .RefusableAsync(
                () => roomClient.ListPublicChannelsAsync(query, afterRoomId, ct: ct),
                static status => new PublicChannelsOutcome(status, [], false))
            .ConfigureAwait(false);
        if (outcome.Status != OpStatus.Ok)
        {
            return new PublicChannelPage(outcome.Status, [], false);
        }

        return new PublicChannelPage(
            outcome.Status,
            [.. outcome.Channels.Select(static c => new PublicChannelItem(c.RoomId, c.Name, c.Topic, c.MemberCount, c.IsJoined))],
            outcome.HasMore);
    }

    /// <summary>Joins a public group; a refusal is its status.</summary>
    public Task<OpStatus> JoinPublicChannelAsync(Guid roomId, CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(() => roomClient.JoinPublicChannelAsync(roomId, ct), static status => status);

    /// <summary>Opens (or creates) the direct room with a peer; returns null when the server refuses.</summary>
    public async Task<ConversationRoomItem?> OpenDirectConversationAsync(Guid peerMemberId, CancellationToken ct = default)
    {
        OpenRoomOutcome outcome = await SocketCallGuard
            .RefusableAsync(
                () => roomClient.OpenDirectRoomAsync(peerMemberId, ct),
                static status => new OpenRoomOutcome(status, Guid.Empty, 0))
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
            Title = loc.Format(nameof(LocalizationService.FallbackMemberNameFormat), peerMemberId.ToString("N")[..6]),
            AvatarColorIndex = AvatarPalette.FromId(outcome.RoomId),
            LastSeq = outcome.LastSeq,
            MemberCount = 2,
            LastActivityAtUtc = time.GetUtcNow(),
        };
    }

    private async Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsFallbackAsync(CancellationToken ct)
    {
        this.LastRoomListFailed = true;
        IReadOnlyList<ConversationRoomItem> stored = await store.LoadRoomsAsync(ct).ConfigureAwait(false);
        List<ConversationRoomItem> cached = [.. stored.Select(r => _unstoredRooms.GetValueOrDefault(r.RoomId, r))];
        for (int i = 0; i < cached.Count; i++)
        {
            if (cached[i].Section == WorkspaceSection.Omnichannel)
            {
                _ = channelRooms.Restore(cached[i]);
            }
        }

        return cached;
    }

    private sealed record HeldRows(IReadOnlyDictionary<Guid, long> Stored, List<KeyValuePair<Guid, long>> Shown)
    {
        /// <summary>The lowest sequence held or shown; 0 when nothing is.</summary>
        public long Lowest => this.Stored.Values.Concat(this.Shown.Select(static p => p.Value)).DefaultIfEmpty(0).Min();
    }
}
