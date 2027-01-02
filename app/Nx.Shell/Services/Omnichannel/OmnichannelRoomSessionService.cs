// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Contacts;
using Nx.Shell.Services.Conversations;
using Nx.Shell.Services.Rooms;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Conversations;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Syncs omnichannel conversations and their messages, marks them read and sets their assignees.</summary>
internal sealed class OmnichannelRoomSessionService(
    IConversationSocketClient conversations,
    IChannelMessageSocketClient channelMessages,
    CustomerStoreGate store,
    ChannelRoomStore channelRooms,
    ChannelAccountRegistry channelAccounts,
    MemberDirectoryService memberDirectory,
    LocalizationService loc,
    IWorkspaceSessionState state,
    InboxSessionService inbox,
    ConversationMarkerSessionService markers) : ICustomerConversationWorkspaceSession, IAsyncDisposable
{
    private const int ConversationSyncLimit = 200;
    private const int MaxPages = 5;
    private const int MaxCatchUps = 20;

    // Conversations kept beyond a full list page; with the page, the most this service holds is the two together.
    private const int MaxCarried = ConversationSyncLimit;

    private readonly CancellationTokenSource _catchUpStop = new();
    private Guid _lastOpened;
    private readonly ConcurrentDictionary<Guid, bool> _failedLoads = new();
    private readonly ConcurrentDictionary<Guid, Lazy<Task<(OpStatus Status, ConversationRoomItem? Room)>>> _asked = new();

    // What the server answered and the store did not take; a later load without the server keeps to it.
    private readonly ConcurrentDictionary<Guid, UnstoredMessages> _unstored = new();

    /// <summary>The running catch-up of cached conversations that changed; completed when none runs.</summary>
    public Task CatchUp { get; private set; } = Task.CompletedTask;

    /// <summary>Raised once per conversation whose cached messages the catch-up changed; never after disposal.</summary>
    public event Action<Guid>? OmnichannelMessagesCaughtUp;

    /// <summary>Raised when the server says a conversation no longer exists for the member; never after disposal.</summary>
    public event Action<Guid>? OmnichannelConversationGone;

    public event Action<ConversationRoomItem>? OmnichannelConversationChanged
    {
        add => channelRooms.RoomChanged += value;
        remove => channelRooms.RoomChanged -= value;
    }

    public Task<OpStatus> SetOmnichannelManualUnreadAsync(Guid roomId, bool unread, CancellationToken ct = default)
        => markers.SetManualUnreadAsync(roomId, unread, ct);

    /// <summary>Whether the latest message load of the conversation did not get all the server's changes.</summary>
    public bool LastLoadFailed(Guid roomId) => _failedLoads.GetValueOrDefault(roomId);

    /// <summary>Notes the room being read, which is kept when a full list page does not hold it.</summary>
    public void NoteOpened(Guid roomId) => _lastOpened = roomId;

    /// <summary>Whether the latest load of the conversation list was answered from the cache for want of the server.</summary>
    public bool LastListFailed { get; private set; }

    /// <summary>Replaces the in-memory conversations with the synced ones and appends them to <paramref name="rooms"/>.</summary>
    public async Task AppendRoomsAsync(List<ConversationRoomItem> rooms, CancellationToken ct)
    {
        try
        {
            long askedAt = channelRooms.RemovalMark;
            SyncConversationsOutcome outcome = await conversations
                .SyncConversationsAsync(ConversationSyncLimit, ct)
                .ConfigureAwait(false);

            if (outcome.Status == OpStatus.Forbidden)
            {
                channelRooms.Clear();
                inbox.ForgetAll();
                _unstored.Clear();
                this.LastListFailed = false;
                return;
            }

            if (outcome.IsOk)
            {
                List<Guid> assigneeIds = [];
                for (int i = 0; i < outcome.Conversations.Count; i++)
                {
                    assigneeIds.AddRange(outcome.Conversations[i].AssigneeMemberIds);
                }

                IReadOnlyDictionary<Guid, string> names = await memberDirectory.GetMemberNamesAsync(assigneeIds, ct).ConfigureAwait(false);
                await channelAccounts.RefreshAsync(ct).ConfigureAwait(false);
                Dictionary<Guid, ConversationRoomItem> known = [];
                // A full page says nothing about the conversations it does not hold.
                bool full = outcome.Conversations.Count >= ConversationSyncLimit;
                if (full)
                {
                    IReadOnlyList<ConversationRoomItem> stored = [];
                    try
                    {
                        stored = await store.LoadRoomsAsync(ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // A store that cannot be read leaves the server's list as it is.
                    }

                    for (int i = 0; i < stored.Count; i++)
                    {
                        if (stored[i].Section == WorkspaceSection.Omnichannel)
                        {
                            known[stored[i].RoomId] = stored[i];
                        }
                    }
                }

                foreach (KeyValuePair<Guid, ConversationRoomItem> previous in channelRooms.Entries)
                {
                    known[previous.Key] = previous.Value;
                }

                List<ConversationRoomItem> listed = new(outcome.Conversations.Count);
                HashSet<Guid> movedToAnotherContact = [];
                for (int i = 0; i < outcome.Conversations.Count; i++)
                {
                    ConversationRoomItem room = OmnichannelModelMapper.MapConversation(outcome.Conversations[i], names, loc, channelAccounts.IsSendUnavailable(outcome.Conversations[i].ChannelAccountId));
                    if (known.TryGetValue(room.RoomId, out ConversationRoomItem? before))
                    {
                        bool sameContact = before.ChannelContactId == room.ChannelContactId;
                        if (!sameContact)
                        {
                            _ = movedToAnotherContact.Add(room.RoomId);
                        }

                        room = room with
                        {
                            CustomerHandle = sameContact ? before.CustomerHandle : string.Empty,
                            IsReplyRefusedAsLate = before.IsReplyRefusedAsLate && room.ReplyDeadlineUtc == before.ReplyDeadlineUtc,
                        };
                    }

                    listed.Add(room);
                }

                List<ConversationRoomItem> replaced = channelRooms.Replace(listed, full ? this.CarryOver(known.Values, listed) : [], askedAt);
                rooms.AddRange(replaced);

                // Not every reload of the list opens the conversation on screen again, so a merge is told as a push is.
                for (int i = 0; i < replaced.Count; i++)
                {
                    if (!state.IsDisposed && movedToAnotherContact.Contains(replaced[i].RoomId))
                    {
                        channelRooms.RaiseRoomChanged(replaced[i]);
                    }
                }

                List<(Guid RoomId, long LastModSeq)> changes = new(outcome.Conversations.Count);
                for (int i = 0; i < outcome.Conversations.Count; i++)
                {
                    if (outcome.Conversations[i].LastModSeq > 0)
                    {
                        changes.Add((outcome.Conversations[i].ConversationId, outcome.Conversations[i].LastModSeq));
                    }
                }

                if (!_catchUpStop.IsCancellationRequested)
                {
                    this.CatchUp = this.CatchUpAsync(this.CatchUp, changes, _catchUpStop.Token);
                }

                this.LastListFailed = false;
                return;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fall through to the cached omnichannel rooms.
        }

        this.LastListFailed = true;
        await this.AppendCachedRoomsAsync(rooms, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one conversation known: a held one is returned at once, any other is asked for and added as a pushed one
    /// is. Callers asking at the same time share one request. A conversation removed while it was asked for is
    /// <see cref="OpStatus.NotFound"/>; no answer and a closing session are <see cref="OpStatus.Unavailable"/>.
    /// </summary>
    public async Task<(OpStatus Status, ConversationRoomItem? Room)> MakeOmnichannelConversationKnownAsync(Guid roomId, CancellationToken ct = default)
    {
        // Nothing of a customer is asked for while the right to read them is gone.
        if (store.IsWithheld)
        {
            return (OpStatus.NotFound, null);
        }

        if (channelRooms.TryGet(roomId, out ConversationRoomItem? held))
        {
            return (OpStatus.Ok, held);
        }

        if (state.IsDisposed)
        {
            return (OpStatus.Unavailable, null);
        }

        Lazy<Task<(OpStatus Status, ConversationRoomItem? Room)>> asked = _asked.GetOrAdd(
            roomId, id => new(() => this.AskAsync(id, _catchUpStop.Token)));
        return await asked.Value.WaitAsync(ct).ConfigureAwait(false);
    }

    private async Task<(OpStatus Status, ConversationRoomItem? Room)> AskAsync(Guid roomId, CancellationToken ct)
    {
        try
        {
            long askedAt = channelRooms.RemovalMark;
            GetConversationOutcome outcome = await SocketCallGuard
                .AnsweredAsync(() => conversations.GetConversationAsync(roomId, ct), static refused => new GetConversationOutcome(refused, null), ct)
                .ConfigureAwait(false);
            if (outcome.Conversation is not { } conversation)
            {
                return (outcome.Status, null);
            }

            IReadOnlyDictionary<Guid, string> names = await memberDirectory.GetMemberNamesAsync(conversation.AssigneeMemberIds, ct).ConfigureAwait(false);
            if (state.IsDisposed)
            {
                return (OpStatus.Unavailable, null);
            }

            ConversationRoomItem mapped = OmnichannelModelMapper.MapConversation(
                conversation, names, loc, channelAccounts.IsSendUnavailable(conversation.ChannelAccountId));
            if (channelRooms.Add(mapped, askedAt) is not { } added)
            {
                return (OpStatus.NotFound, null);
            }

            await channelRooms.PersistAsync(added).ConfigureAwait(false);
            // Removed while the store was writing: the list has already been told that it is gone.
            if (!channelRooms.TryGet(roomId, out _))
            {
                // The write may have landed after the removal's delete.
                await this.RemoveStoredAsync(roomId).ConfigureAwait(false);
                return (OpStatus.NotFound, null);
            }

            channelRooms.RaiseRoomChanged(added);
            return (OpStatus.Ok, added);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return (OpStatus.Unavailable, null);
        }
        finally
        {
            _ = _asked.TryRemove(roomId, out _);
        }
    }

    // The open conversation first, then the most recently active ones, up to the limit.
    private List<ConversationRoomItem> CarryOver(IEnumerable<ConversationRoomItem> known, List<ConversationRoomItem> listed)
    {
        HashSet<Guid> held = [.. listed.Select(static r => r.RoomId)];
        List<ConversationRoomItem> missing = [];
        foreach (ConversationRoomItem room in known)
        {
            if (!held.Contains(room.RoomId))
            {
                missing.Add(room);
            }
        }

        Guid opened = _lastOpened;
        missing.Sort((a, b) => a.RoomId == opened ? -1 : b.RoomId == opened ? 1 : b.LastActivityAtUtc.CompareTo(a.LastActivityAtUtc));
        if (missing.Count > MaxCarried)
        {
            missing.RemoveRange(MaxCarried, missing.Count - MaxCarried);
        }

        return missing;
    }

    /// <summary>
    /// The server says the member can no longer see the conversation: it goes as a gone one does. One that is not held
    /// is announced too, because the filtered inbox may show it.
    /// </summary>
    public async Task DropRemovedAsync(Guid roomId)
    {
        bool announced = channelRooms.IsTaken(roomId);
        bool held = channelRooms.Take(roomId);
        bool listed = inbox.Forget(roomId);
        if (!held && !listed && announced)
        {
            return;
        }

        // Asked of the store before anything of a later push, so that a conversation given back at once stays.
        Task removal = held ? this.RemoveStoredAsync(roomId) : Task.CompletedTask;
        if (!state.IsDisposed)
        {
            this.OmnichannelConversationGone?.Invoke(roomId);
        }

        await removal.ConfigureAwait(false);
    }

    private async Task RemoveStoredAsync(Guid roomId)
    {
        _ = _unstored.TryRemove(roomId, out _);
        try
        {
            await store.RemoveRoomAsync(roomId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort cache write; the mark keeps what stayed on disk from being given back in this session.
        }
    }

    // NotFound and Forbidden are the server's word that the conversation is not the member's any more.
    private async Task DropIfGoneAsync(Guid roomId, OpStatus status, CancellationToken ct)
    {
        if (status is not (OpStatus.NotFound or OpStatus.Forbidden))
        {
            return;
        }

        channelRooms.Remove(roomId);
        _ = inbox.Forget(roomId);
        await this.RemoveStoredAsync(roomId).ConfigureAwait(false);
        if (!state.IsDisposed && !ct.IsCancellationRequested)
        {
            this.OmnichannelConversationGone?.Invoke(roomId);
        }
    }

    /// <summary>Brings the cached messages of a conversation up to the server's state and returns them.</summary>
    public async Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct)
    {
        Answer answer = new();
        try
        {
            OpStatus status = await this.SyncMessagesAsync(channelRooms[roomId], null, answer, ct).ConfigureAwait(false);
            _failedLoads[roomId] = status != OpStatus.Ok;
            await this.DropIfGoneAsync(roomId, status, ct).ConfigureAwait(false);
            if (status is OpStatus.NotFound or OpStatus.Forbidden)
            {
                // Gone, whether or not the store could let go of it.
                return [];
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _failedLoads[roomId] = true;
        }

        return await this.ShownAsync(roomId, answer, ct).ConfigureAwait(false);
    }

    /// <summary>The stored rows of a conversation, as far as the server is known to leave them.</summary>
    public Task<IReadOnlyList<ChatMessageItem>> LoadCachedAsync(Guid roomId, CancellationToken ct)
        => this.ShownAsync(roomId, new Answer(), ct);

    /// <summary>Forgets every kept answer and every message that waits for its conversation, at sign-out.</summary>
    public void ForgetUnstored()
    {
        _unstored.Clear();
        channelRooms.ForgetWaiting();
    }

    // The stored rows, with what the server answered and the store did not take over them.
    private async Task<IReadOnlyList<ChatMessageItem>> ShownAsync(Guid roomId, Answer answer, CancellationToken ct)
    {
        const int limit = RoomSyncSessionService.CachedMessageLimit;

        // Customer messages do not expire on a clock, so none is needed here.
        DateTimeOffset now = default;
        bool answered = answer.Rows is not null;

        if (_unstored.TryGetValue(roomId, out UnstoredMessages? unstored))
        {
            return await unstored.LoadOverAsync(store, roomId, answered, limit, now, ct).ConfigureAwait(false);
        }

        try
        {
            return await store.LoadMessagesAsync(roomId, limit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (answered && ex is not OperationCanceledException)
        {
            return answer.Rows!.Over([], answered: true, limit, now);
        }
    }

    /// <summary>Stops the catch-up and waits for it; no other starts afterwards.</summary>
    public async ValueTask DisposeAsync()
    {
        await _catchUpStop.CancelAsync().ConfigureAwait(false);
        await this.CatchUp.ConfigureAwait(false);
        _catchUpStop.Dispose();
    }

    // Reads the changes after the stored cursor page by page into the local cache; returns the status of a refused page, else Ok.
    private async Task<OpStatus> SyncMessagesAsync(ConversationRoomItem room, Action? onApplied, Answer answer, CancellationToken ct)
    {
        long cursor;
        try
        {
            cursor = await store.GetHighestModSeqAsync(room.RoomId, ct).ConfigureAwait(false);
            if (cursor > 0 && await store.GetHighestRoomSeqAsync(room.RoomId, ct).ConfigureAwait(false) is null)
            {
                // Nothing is cached any more, so the changes after the cursor would not fill the timeline.
                cursor = 0;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Nothing is known of what is stored: the newest page is asked for and nothing is written.
            cursor = 0;
            answer.Written = false;
        }

        for (int page = 0; page <= MaxPages; page++)
        {
            if (page == MaxPages)
            {
                // Too far behind: changes come in cursor order, so the newest messages could be among those not read.
                cursor = 0;
            }

            SyncConversationOutcome outcome = await channelMessages
                .SyncConversationAsync(room.RoomId, cursor, RoomSyncSessionService.CachedMessageLimit, ct)
                .ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                return outcome.Status;
            }

            List<Guid> senderIds = new(outcome.Messages.Count);
            for (int i = 0; i < outcome.Messages.Count; i++)
            {
                senderIds.Add(outcome.Messages[i].SenderMemberId);
            }

            IReadOnlyDictionary<Guid, string> names = await memberDirectory.GetMemberNamesAsync(senderIds, ct).ConfigureAwait(false);
            List<StoredMessage> stored = new(outcome.Messages.Count);
            for (int i = 0; i < outcome.Messages.Count; i++)
            {
                ChatMessageItem item = OmnichannelModelMapper.MapMessage(
                    outcome.Messages[i], room, state.Account.MemberId, state.Account.DisplayName, names, loc);
                stored.Add(new StoredMessage(item, item.ChangeSeq));
            }

            long replacedUpTo = cursor == 0 ? outcome.Cursor : 0;
            answer.Rows = (answer.Rows ?? UnstoredMessages.None).WithConversationPage(stored, replacedUpTo);

            // After a page that was not taken no later one is written: its cursor would pass the missing changes. The
            // rest is still read, so that the answer is whole.
            if (answer.Written)
            {
                try
                {
                    await store.ApplyConversationSyncAsync(room.RoomId, stored, outcome.Cursor, cursor == 0, ct).ConfigureAwait(false);
                    if (stored.Count > 0)
                    {
                        onApplied?.Invoke();
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    answer.Written = false;
                }
            }

            // A kept value takes in every page, written or not, so that a later partial sync forgets nothing of it.
            if ((!answer.Written || _unstored.ContainsKey(room.RoomId)) && channelRooms.TryGet(room.RoomId, out _))
            {
                _ = _unstored.AddOrUpdate(
                    room.RoomId, _ => answer.Rows, (_, before) => before.WithConversationPage(stored, replacedUpTo));
            }

            if (!outcome.HasMore || outcome.Cursor <= cursor)
            {
                break;
            }

            cursor = outcome.Cursor;
        }

        if (answer.Written)
        {
            _ = _unstored.TryRemove(room.RoomId, out _);
        }

        return OpStatus.Ok;
    }

    // Only conversations with cached messages that are behind: nothing else can show something old. Bounded, because the
    // server limits the sync rate; the rest catches up when it is opened.
    private async Task CatchUpAsync(Task previous, List<(Guid RoomId, long LastModSeq)> changes, CancellationToken ct)
    {
        await previous.ConfigureAwait(false);
        try
        {
            int synced = 0;
            for (int i = 0; i < changes.Count && synced < MaxCatchUps; i++)
            {
                (Guid roomId, long lastModSeq) = changes[i];
                if (!channelRooms.TryGet(roomId, out ConversationRoomItem? room)
                    || await store.GetHighestRoomSeqAsync(roomId, ct).ConfigureAwait(false) is null
                    || await store.GetHighestModSeqAsync(roomId, ct).ConfigureAwait(false) >= lastModSeq)
                {
                    continue;
                }

                synced++;
                bool changed = false;
                OpStatus status;
                try
                {
                    status = await this.SyncMessagesAsync(room, () => changed = true, new Answer(), ct).ConfigureAwait(false);
                }
                finally
                {
                    // Pages applied before a refusal or a failure are in the cache all the same.
                    if (changed && !state.IsDisposed && !ct.IsCancellationRequested)
                    {
                        this.OmnichannelMessagesCaughtUp?.Invoke(roomId);
                    }
                }

                await this.DropIfGoneAsync(roomId, status, ct).ConfigureAwait(false);

                // Another refusal is about this one conversation; it must not keep those after it from catching up.
                if (status == OpStatus.RateLimited)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The session is closing.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best effort: the next list sync or the opening of the conversation tries again.
        }
    }

    /// <summary>Marks a conversation read on the server and, on success, in the in-memory room.</summary>
    public async Task<OpStatus> MarkReadAsync(Guid roomId, long upToSeq, CancellationToken ct)
    {
        OpStatus status = await conversations.MarkConversationReadAsync(roomId, upToSeq, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok && channelRooms.MarkRead(roomId, upToSeq) is { } read)
        {
            await channelRooms.PersistAsync(read).ConfigureAwait(false);
        }

        return status;
    }

    /// <summary>
    /// Replaces the assignees of a conversation; returns the ids and a display summary. They are the resolved requested
    /// ones, or those of the conversation when the server pushed it during the call.
    /// </summary>
    public async Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
        Guid roomId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assigneeMemberIds);

        IReadOnlyDictionary<Guid, string> names = await memberDirectory.GetMemberNamesAsync(assigneeMemberIds, ct).ConfigureAwait(false);
        List<Guid> requestedIds = [];
        List<Guid> resolvedIds = [];
        List<string> resolvedNames = [];
        HashSet<Guid> seen = [];

        for (int i = 0; i < assigneeMemberIds.Count; i++)
        {
            Guid memberId = assigneeMemberIds[i];
            if (memberId == Guid.Empty || !seen.Add(memberId))
            {
                continue;
            }

            requestedIds.Add(memberId);
            if (names.TryGetValue(memberId, out string? name))
            {
                resolvedIds.Add(memberId);
                resolvedNames.Add(name);
            }
        }

        long pushMark = channelRooms.PushMarkOf(roomId);
        OpStatus status = await SocketCallGuard
            .RefusableAsync(() => conversations.SetConversationAssigneesAsync(roomId, requestedIds, ct), static refused => refused)
            .ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return (status, [], string.Empty);
        }

        IReadOnlyList<Guid> shownIds = resolvedIds;
        string summary = string.Join(", ", resolvedNames);

        // The server may store fewer than were sent, so a conversation it pushed during the call is not written over.
        ConversationRoomItem Assign(ConversationRoomItem room)
        {
            if (channelRooms.PushMarkOf(roomId) == pushMark)
            {
                return room with { AssigneeMemberIds = shownIds, AssigneeName = summary };
            }

            shownIds = room.AssigneeMemberIds;
            summary = room.AssigneeName;
            return room;
        }

        await channelRooms.UpdateAsync(roomId, Assign, ct).ConfigureAwait(false);
        return (OpStatus.Ok, shownIds, summary);
    }

    private async Task AppendCachedRoomsAsync(List<ConversationRoomItem> rooms, CancellationToken ct)
    {
        IReadOnlyList<ConversationRoomItem> cached = await store.LoadRoomsAsync(ct).ConfigureAwait(false);
        for (int i = 0; i < cached.Count; i++)
        {
            if (cached[i].Section == WorkspaceSection.Omnichannel)
            {
                rooms.Add(channelRooms.Restore(cached[i]));
            }
        }
    }

    // What one sync was answered, and whether the store took all of it.
    private sealed class Answer
    {
        public UnstoredMessages? Rows { get; set; }

        public bool Written { get; set; } = true;
    }
}
