// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Storage.LocalStore;

/// <summary>
/// Dictionary-backed <see cref="ILocalWorkspaceStore"/> with the same semantics as the SQLite store,
/// for the showcase session and ViewModel tests.
/// </summary>
public sealed class InMemoryLocalWorkspaceStore : ILocalWorkspaceStore
{
    private readonly Lock _lock = new();
    private readonly RoomWriteWatches _roomWrites = new();
    private readonly StoredRoomPreview _preview = new();
    private readonly TimeProvider _time;
    private readonly Dictionary<Guid, ConversationRoomItem> _rooms = [];
    private readonly Dictionary<Guid, MemberNameEntry> _memberNames = [];
    private readonly Dictionary<Guid, Dictionary<Guid, StoredMessage>> _messages = [];
    private readonly Dictionary<Guid, List<ConversationMemberItem>> _members = [];
    private readonly Dictionary<Guid, long> _modSeq = [];
    private readonly Dictionary<Guid, RoomDraftState> _drafts = [];
    private readonly Dictionary<Guid, KeptMessage> _kept = [];
    private readonly Dictionary<Guid, string> _savedPaths = [];
    private readonly Dictionary<Guid, Guid> _savedRooms = [];
    private List<ConversationLabelItem> _labels = [];

    /// <inheritdoc />
    public event Action<ReleasedFiles>? FilesReleased;

    /// <summary>Initializes a new in-memory store.</summary>
    /// <param name="scopeKey">Scope key reported by <see cref="ScopeKey"/>.</param>
    /// <param name="time">Optional clock used for message expiry.</param>
    public InMemoryLocalWorkspaceStore(string scopeKey = "0000000000000000", TimeProvider? time = null)
    {
        this.ScopeKey = scopeKey;
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public string ScopeKey { get; }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
    {
        lock (_lock)
        {
            foreach (Guid roomId in _rooms.Keys.ToArray())
            {
                this.ScrubRoom(roomId);
            }

            return Task.FromResult<IReadOnlyList<ConversationRoomItem>>(
                [.. _rooms.Values.OrderByDescending(static r => r.LastActivityAtUtc.ToUnixTimeMilliseconds()).ThenBy(static r => r.RoomId.ToString("D"), StringComparer.Ordinal)]);
        }
    }

    /// <inheritdoc />
    public IRoomListReplacement BeginRoomListReplacement() => _roomWrites.Begin(this.ReplaceRoomsCoreAsync);

    /// <inheritdoc />
    public Task ReplaceRoomsAsync(IReadOnlyList<ConversationRoomItem> rooms, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return this.ReplaceRoomsCoreAsync(rooms, static () => new Dictionary<Guid, bool>(), ct);
    }

    private Task ReplaceRoomsCoreAsync(IReadOnlyList<ConversationRoomItem> rooms, Func<IReadOnlyDictionary<Guid, bool>> written, CancellationToken ct)
    {
        lock (_lock)
        {
            List<ConversationRoomItem> fresh = RoomWriteWatches.Filter(rooms, written(), out HashSet<Guid> keep);
            foreach (Guid id in _rooms.Keys.Where(id => !keep.Contains(id)).ToArray())
            {
                this.RemoveRoomCore(id);
            }

            foreach (ConversationRoomItem room in fresh)
            {
                // As the database: a list from the server does not take the stranger flag away.
                bool isStranger = room.IsStranger || (_rooms.TryGetValue(room.RoomId, out ConversationRoomItem? held) && held.IsStranger);
                _rooms[room.RoomId] = room with { AvatarBytes = null, IsStranger = isStranger };
                this.ScrubRoom(room.RoomId);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetStrangerFlagsAsync(IReadOnlySet<Guid> friendMemberIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(friendMemberIds);
        lock (_lock)
        {
            foreach (Guid roomId in _rooms.Keys.ToArray())
            {
                if (StrangerFlag.Changed(_rooms[roomId], friendMemberIds) is { } marked)
                {
                    _rooms[roomId] = marked;
                }
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task UpsertRoomAsync(ConversationRoomItem room, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        _roomWrites.Note(room.RoomId, removed: false);
        lock (_lock)
        {
            // As the database: a write of the room does not take the stranger flag away.
            bool isStranger = room.IsStranger || (_rooms.TryGetValue(room.RoomId, out ConversationRoomItem? held) && held.IsStranger);
            _rooms[room.RoomId] = room with { AvatarBytes = null, IsStranger = isStranger };
            this.ScrubRoom(room.RoomId);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeleteMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows) && rows.Remove(messageId, out StoredMessage? removed))
            {
                _ = _savedPaths.Remove(messageId);
                _preview.NoteRemoved(roomId, removed.Message.RoomSeq);
                this.EmptyQuotes(roomId, new HashSet<Guid> { messageId });
                this.ScrubRoom(roomId);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ClearRoomMessagesAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
    {
        lock (_lock)
        {
            this.RemoveUnseen(roomId, new RoomRemovals(upToRoomSeq, []));
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveRoomAsync(Guid roomId, CancellationToken ct = default)
    {
        _roomWrites.Note(roomId, removed: true);
        lock (_lock)
        {
            this.RemoveRoomCore(roomId);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default)
    {
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_lock)
        {
            if (!_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows))
            {
                return Task.FromResult<long?>(null);
            }

            long? highest = null;
            foreach (StoredMessage m in rows.Values)
            {
                if (m.ExpiresAtUnixMs > 0 && m.ExpiresAtUnixMs <= now)
                {
                    continue;
                }

                if (highest is null || m.Message.RoomSeq > highest.Value)
                {
                    highest = m.Message.RoomSeq;
                }
            }

            return Task.FromResult(highest);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_lock)
        {
            if (!_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows))
            {
                return Task.FromResult<IReadOnlyList<ChatMessageItem>>([]);
            }

            return Task.FromResult<IReadOnlyList<ChatMessageItem>>(
                [.. rows.Values
                    .Where(m => !(m.ExpiresAtUnixMs > 0 && m.ExpiresAtUnixMs <= now))
                    .OrderByDescending(static m => m.Message.RoomSeq)
                    .Take(limit)
                    .OrderBy(static m => m.Message.RoomSeq)
                    .Select(static m => m.Message)]);
        }
    }

    /// <inheritdoc />
    public Task UpsertMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        FileRelease files = new();
        ReleasedFiles? released;
        lock (_lock)
        {
            this.UpsertCore(roomId, messages, files);
            released = this.Unnamed(files);
        }

        this.Release(released);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task UpdatePollAsync(Guid roomId, Guid messageId, PollItem poll, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        lock (_lock)
        {
            if (_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows)
                && rows.TryGetValue(messageId, out StoredMessage? stored)
                && stored.Message is { IsRecalled: false, Poll: { } held })
            {
                rows[messageId] = stored with { Message = stored.Message with { Poll = PollItem.Merge(held, poll) } };
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task UpdateChannelPollAsync(Guid roomId, Guid messageId, ChannelPollItem poll, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(poll);
        lock (_lock)
        {
            if (_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows)
                && rows.TryGetValue(messageId, out StoredMessage? stored)
                && stored.Message is { IsRecalled: false, ChannelPoll: { } held })
            {
                rows[messageId] = stored with { Message = stored.Message with { ChannelPoll = ChannelPollItem.Merge(held, poll) } };
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task UpdateFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteItem invite, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(invite);
        lock (_lock)
        {
            if (_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows)
                && rows.TryGetValue(messageId, out StoredMessage? stored)
                && stored.Message is { IsRecalled: false, FriendInvite: { } held })
            {
                rows[messageId] = stored with { Message = stored.Message with { FriendInvite = ChannelFriendInviteItem.Merge(held, invite) } };
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> UpsertPushedMessageAsync(Guid roomId, StoredMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        FileRelease files = new();
        ReleasedFiles? released;
        bool advanced;
        lock (_lock)
        {
            this.UpsertCore(roomId, [message], files);
            released = this.Unnamed(files);
            long current = _modSeq.TryGetValue(roomId, out long value) ? value : 0L;
            advanced = message.ModSeq == current + 1;
            if (advanced)
            {
                _modSeq[roomId] = message.ModSeq;
            }
        }

        this.Release(released);
        return Task.FromResult(advanced);
    }

    /// <inheritdoc />
    public Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, CancellationToken ct = default)
        => this.ApplyRoomSyncAsync(roomId, messages, replaceRoomMessages, new RoomRemovals(0, []), ct);

    /// <inheritdoc />
    public Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, RoomRemovals removals, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(removals);
        FileRelease files = new();
        ReleasedFiles? released;
        lock (_lock)
        {
            if (replaceRoomMessages)
            {
                foreach (Guid id in this.SavedIdsIn(roomId))
                {
                    _savedRooms[id] = roomId;
                }

                if (_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? before))
                {
                    this.NoteDropped(files, before.Values.Where(m => removals.HeldIds?.Contains(m.Message.MessageId) != false));
                }

                if (removals.HeldIds is null)
                {
                    _ = _messages.Remove(roomId);
                }
                else if (_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows))
                {
                    foreach (Guid id in removals.HeldIds)
                    {
                        _ = rows.Remove(id);
                    }
                }
            }

            this.UpsertCore(roomId, messages, files);
            if (messages.Count > 0)
            {
                long maxModSeq = messages[0].ModSeq;
                for (int i = 1; i < messages.Count; i++)
                {
                    if (messages[i].ModSeq > maxModSeq)
                    {
                        maxModSeq = messages[i].ModSeq;
                    }
                }

                _modSeq[roomId] = _modSeq.TryGetValue(roomId, out long existing) ? Math.Max(existing, maxModSeq) : maxModSeq;
            }

            this.RemoveUnseen(roomId, removals);
            released = this.Unnamed(files);
        }

        this.Release(released);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, long>> GetRoomSeqsAsync(Guid roomId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            IReadOnlyDictionary<Guid, long> seqs = _messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows)
                ? rows.Where(static p => p.Value.Message.RoomSeq > 0).ToDictionary(static p => p.Key, static p => p.Value.Message.RoomSeq)
                : new Dictionary<Guid, long>();
            return Task.FromResult(seqs);
        }
    }

    private void RemoveUnseen(Guid roomId, RoomRemovals removals)
    {
        if (removals.ClearedUpToSeq <= 0 && removals.HiddenMessageIds.Count == 0)
        {
            return;
        }

        HashSet<Guid> gone = [.. removals.HiddenMessageIds];
        if (_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows))
        {
            gone.UnionWith(rows.Where(p => p.Value.Message.RoomSeq > 0 && p.Value.Message.RoomSeq <= removals.ClearedUpToSeq).Select(static p => p.Key));
            foreach (Guid id in gone)
            {
                _ = _savedPaths.Remove(id);
                if (rows.Remove(id, out StoredMessage? removed))
                {
                    _preview.NoteRemoved(roomId, removed.Message.RoomSeq);
                }
            }

            this.EmptyQuotes(roomId, gone, removals.ClearedUpToSeq > 0);
        }

        if (removals.ClearedUpToSeq > 0)
        {
            _preview.NoteCleared(roomId, removals.ClearedUpToSeq);
        }

        this.ScrubRoom(roomId);
    }

    // A reply stored by this device can carry the quoted text: an empty snippet is shown as the neutral line.
    private void EmptyQuotes(Guid roomId, IReadOnlySet<Guid> targets, bool cleared = false)
    {
        if (!_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows))
        {
            return;
        }

        foreach ((Guid id, StoredMessage row) in rows.ToList())
        {
            if (row.Message.QuoteReply is { Snippet.Length: > 0 } quote
                && (targets.Contains(quote.TargetMessageId) || (cleared && !rows.ContainsKey(quote.TargetMessageId))))
            {
                rows[id] = row with { Message = row.Message with { QuoteReply = quote with { Snippet = string.Empty } } };
            }
        }
    }

    /// <inheritdoc />
    public Task ApplyConversationSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, long cursor, bool replaceRoomMessages, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        FileRelease files = new();
        ReleasedFiles? released;
        lock (_lock)
        {
            IReadOnlyList<StoredMessage> applied = messages;
            if (_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows))
            {
                if (replaceRoomMessages)
                {
                    foreach (Guid id in this.SavedIdsIn(roomId))
                    {
                        _savedRooms[id] = roomId;
                    }

                    this.NoteDropped(files, rows.Values.Where(m => m.ModSeq <= cursor));
                    foreach (Guid id in rows.Where(p => p.Value.ModSeq <= cursor).Select(static p => p.Key).ToArray())
                    {
                        _ = rows.Remove(id);
                    }
                }
                else
                {
                    long[] sequenced = [.. rows.Values.Select(static m => m.Message.RoomSeq).Where(static seq => seq != 0)];
                    if (sequenced.Length > 0)
                    {
                        long floor = sequenced.Min();
                        applied = [.. messages.Where(m => m.Message.RoomSeq >= floor)];
                    }
                }
            }

            this.UpsertCore(roomId, applied, files);

            // A removal below the stored rows is learned all the same.
            foreach (StoredMessage stored in messages.Except(applied))
            {
                if (stored.Message.RemovedFile != RemovedFileKind.None)
                {
                    files.Note(null, stored.Message);
                }
            }

            _modSeq[roomId] = _modSeq.TryGetValue(roomId, out long existing) ? Math.Max(existing, cursor) : cursor;
            released = this.Unnamed(files);
        }

        this.Release(released);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<long> GetHighestModSeqAsync(Guid roomId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            return Task.FromResult(_modSeq.TryGetValue(roomId, out long value) ? value : 0L);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<ConversationMemberItem>>(
                _members.TryGetValue(roomId, out List<ConversationMemberItem>? list) ? [.. list] : []);
        }
    }

    /// <inheritdoc />
    public Task ReplaceMembersAsync(Guid roomId, IReadOnlyList<ConversationMemberItem> members, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(members);
        lock (_lock)
        {
            _members[roomId] = [.. LastOccurrenceWins.Collapse(members, static m => m.MemberId)
                .Select(m => m with { AvatarBytes = null, DisplayName = this.IsErasedCore(m.MemberId) ? string.Empty : m.DisplayName })];
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MemberNameEntry>> LoadMemberNamesAsync(CancellationToken ct = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<MemberNameEntry>>([.. _memberNames.Values]);
        }
    }

    /// <inheritdoc />
    public Task SaveMemberNamesAsync(IReadOnlyList<MemberNameEntry> names, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(names);
        lock (_lock)
        {
            foreach (MemberNameEntry entry in names)
            {
                if (entry.IsErased || !this.IsErasedCore(entry.MemberId))
                {
                    _memberNames[entry.MemberId] = entry;
                }

                if (entry.IsErased)
                {
                    this.ScrubNameCore(entry.MemberId);
                }
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<ConversationLabelItem>>([.. _labels]);
        }
    }

    /// <inheritdoc />
    public Task ReplaceLabelsAsync(IReadOnlyList<ConversationLabelItem> labels, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labels);
        lock (_lock)
        {
            _labels = LastOccurrenceWins.Collapse(labels, static l => l.LabelId);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>(_drafts));
        }
    }

    /// <inheritdoc />
    public Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (draft is null || (string.IsNullOrWhiteSpace(draft.Text) && draft.QuoteReply is null))
            {
                _ = _drafts.Remove(roomId);
            }
            else
            {
                _drafts[roomId] = draft;
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<KeptMessage>>([.. _kept.Values.OrderBy(static k => k.Order)]);
        }
    }

    /// <inheritdoc />
    public Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kept);
        lock (_lock)
        {
            _kept[kept.Message.ClientMessageId] = kept;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            _ = _kept.Remove(clientMessageId);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>(_savedPaths));
        }
    }

    /// <inheritdoc />
    public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(localPath);
        lock (_lock)
        {
            _savedPaths[messageId] = localPath;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Guid[] SavedIdsIn(Guid roomId)
        => _messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows)
            ? [.. _savedPaths.Keys.Where(rows.ContainsKey)]
            : [];

    private void RemoveRoomCore(Guid roomId)
    {
        foreach (Guid id in _kept.Where(p => p.Value.Message.RoomId == roomId).Select(static p => p.Key).ToArray())
        {
            _ = _kept.Remove(id);
        }

        foreach (Guid id in this.SavedIdsIn(roomId).Concat(_savedRooms.Where(p => p.Value == roomId).Select(static p => p.Key)).ToArray())
        {
            _ = _savedPaths.Remove(id);
            _ = _savedRooms.Remove(id);
        }

        _ = _rooms.Remove(roomId);
        _ = _messages.Remove(roomId);
        _ = _members.Remove(roomId);
        _ = _modSeq.Remove(roomId);
        _ = _drafts.Remove(roomId);
    }

    private bool IsErasedCore(Guid memberId) => _memberNames.TryGetValue(memberId, out MemberNameEntry? entry) && entry.IsErased;

    // Every other stored place that holds a member's name.
    private void ScrubNameCore(Guid memberId)
    {
        foreach (List<ConversationMemberItem> list in _members.Values)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].MemberId == memberId)
                {
                    list[i] = list[i] with { DisplayName = string.Empty };
                }
            }
        }

        foreach (Dictionary<Guid, StoredMessage> rows in _messages.Values)
        {
            foreach ((Guid id, StoredMessage row) in rows.Where(r => r.Value.Message.SenderId == memberId).ToList())
            {
                rows[id] = row with { Message = row.Message with { SenderName = string.Empty } };
            }
        }

        foreach ((Guid id, ConversationRoomItem room) in _rooms.ToList())
        {
            ConversationRoomItem next = room.AssigneeMemberIds.Contains(memberId) ? room with { AssigneeName = string.Empty } : room;
            next = next.PeerMemberId == memberId ? next with { Title = string.Empty } : next;
            if (!ReferenceEquals(next, room))
            {
                _rooms[id] = next;
            }
        }
    }

    private void NoteDropped(FileRelease files, IEnumerable<StoredMessage> rows)
    {
        foreach (StoredMessage row in rows)
        {
            if (row.Message.Attachment is { ObjectId: var held } && held != Guid.Empty)
            {
                _ = files.Dropped.Add(held);
            }
        }
    }

    // Under the lock: those of the noted files that no stored message names by now.
    private ReleasedFiles? Unnamed(FileRelease files)
        => files.IsEmpty
            ? null
            : files.Except(_messages.Values
                .SelectMany(static rows => rows.Values)
                .Select(static m => m.Message.Attachment?.ObjectId ?? Guid.Empty)
                .ToHashSet());

    private void Release(ReleasedFiles? released)
    {
        if (released is not null)
        {
            this.FilesReleased?.Invoke(released);
        }
    }

    private void UpsertCore(Guid roomId, IReadOnlyList<StoredMessage> messages, FileRelease files)
    {
        if (!_messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows))
        {
            rows = [];
            _messages[roomId] = rows;
        }

        foreach (StoredMessage stored in messages)
        {
            Guid id = stored.Message.MessageId;
            if (stored.Message.IsRecalled || stored.Message.RemovedFile != RemovedFileKind.None)
            {
                files.Note(rows.GetValueOrDefault(id)?.Message, stored.Message);
            }

            if (!rows.TryGetValue(id, out StoredMessage? existing) || stored.ModSeq >= existing.ModSeq)
            {
                rows[id] = stored with { Message = SqliteLocalWorkspaceStore.StripBytes(stored.Message.KeepingPoll(existing?.Message)) };
            }
        }

        this.ScrubRoom(roomId);
    }

    // Under the lock: the stored room under the preview rule.
    private void ScrubRoom(Guid roomId)
    {
        if (!_rooms.TryGetValue(roomId, out ConversationRoomItem? room) || !StoredRoomPreview.Applies(room))
        {
            return;
        }

        ChatMessageItem? shown = room.LastMessageSeq > 0 && _messages.TryGetValue(roomId, out Dictionary<Guid, StoredMessage>? rows)
            ? rows.Values.FirstOrDefault(m => m.Message.RoomSeq == room.LastMessageSeq)?.Message
            : null;
        _rooms[roomId] = _preview.Sanitize(room, shown, _time.GetUtcNow());
    }
}
