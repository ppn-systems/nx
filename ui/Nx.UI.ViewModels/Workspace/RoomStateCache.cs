// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Isolated per-scope in-memory room, message, member, quick-reply, and attachment-load cache.
/// A room counts as loaded only after <see cref="SetRoomMessages"/>; pushes before that only accumulate pending rows.
/// </summary>
internal sealed class RoomStateCache : IRoomMuteStore
{
    private readonly List<ConversationRoomItem> _rooms = [];
    private readonly Dictionary<Guid, List<ChatMessageItem>> _roomMessages = [];
    private readonly HashSet<Guid> _loadedRooms = [];
    private readonly Dictionary<Guid, List<ChatMessageItem>> _pendingRows = [];
    private readonly List<ConversationMemberItem> _activeMembers = [];
    private readonly List<QuickReplyTemplate> _quickReplies = [];
    private readonly HashSet<Guid> _manuallyLoadedAttachments = [];
    private readonly HashSet<Guid> _starredMessages = [];
    private readonly Dictionary<Guid, string> _savedAttachmentPaths = [];

    // What pushes changed, by revision, so that a reload that started earlier cannot undo it. A null room is a removal.
    private readonly Dictionary<Guid, (long Revision, ConversationRoomItem? Room)> _pushed = [];

    // Rooms the member added here (created or opened), which a reload that started earlier does not list yet.
    private readonly Dictionary<Guid, long> _added = [];

    // Messages only this device holds, oldest first. They outlive every reload of the loaded rows.
    private readonly List<KeptMessage> _kept = [];
    private long _keptOrder;

    // Which kept messages are on disk, and how many file bytes each takes there.
    private readonly Dictionary<Guid, long> _persisted = [];

    /// <summary>The largest file of a kept message that is written to disk; a larger one stays in memory only.</summary>
    public const long MaxPersistedFileBytes = 10L * 1024 * 1024;

    /// <summary>The most file bytes of all kept messages together that are written to disk.</summary>
    public const long MaxPersistedTotalBytes = 50L * 1024 * 1024;

    /// <summary>The clock that ends kept messages of disappearing rooms.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>A message is held or changed, and should survive a restart.</summary>
    public event Action<KeptMessage>? Held;

    /// <summary>A message is no longer held.</summary>
    public event Action<KeptMessage>? Released;

    /// <summary>Taken before a reload of the room list and handed to <see cref="Reconcile"/> with its result.</summary>
    public long Revision { get; private set; }

    public IReadOnlyList<ConversationRoomItem> Rooms => _rooms;

    public IReadOnlyList<ConversationMemberItem> ActiveMembers => _activeMembers;

    public IReadOnlyList<QuickReplyTemplate> QuickReplies => _quickReplies;

    public IReadOnlySet<Guid> ManuallyLoadedAttachments => _manuallyLoadedAttachments;

    public IReadOnlySet<Guid> StarredMessages => _starredMessages;

    public bool TryGetSavedAttachmentPath(Guid messageId, out string? localPath)
        => _savedAttachmentPaths.TryGetValue(messageId, out localPath);

    public void SetSavedAttachmentPath(Guid messageId, string localPath)
    {
        if (messageId != Guid.Empty && !string.IsNullOrWhiteSpace(localPath))
        {
            _savedAttachmentPaths[messageId] = localPath;
        }
    }

    public void LoadSavedAttachmentPaths(IReadOnlyDictionary<Guid, string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        foreach (KeyValuePair<Guid, string> pair in paths)
        {
            this.SetSavedAttachmentPath(pair.Key, pair.Value);
        }
    }

    public void ReplaceMetadata(
        IReadOnlyList<ConversationRoomItem> rooms,
        IReadOnlyList<QuickReplyTemplate> quickReplies)
    {
        if (!ReferenceEquals(rooms, _rooms))
        {
            _rooms.Clear();
            _rooms.AddRange(rooms);
        }

        if (!ReferenceEquals(quickReplies, _quickReplies))
        {
            _quickReplies.Clear();
            _quickReplies.AddRange(quickReplies);
        }
    }

    public void ReplaceQuickReplies(IReadOnlyList<QuickReplyTemplate> quickReplies)
    {
        if (!ReferenceEquals(quickReplies, _quickReplies))
        {
            _quickReplies.Clear();
            _quickReplies.AddRange(quickReplies);
        }
    }

    /// <summary>Drops the cached timelines, except that of <paramref name="openRoomId"/>: its rows are where the reader is.</summary>
    public void ClearMessages(Guid openRoomId)
    {
        List<ChatMessageItem>? open = _loadedRooms.Contains(openRoomId) ? _roomMessages[openRoomId] : null;
        _roomMessages.Clear();
        _loadedRooms.Clear();
        _pendingRows.Clear();
        if (open is not null)
        {
            _roomMessages[openRoomId] = open;
            _ = _loadedRooms.Add(openRoomId);
        }

        // Kept rows are not part of the cache: every dropped timeline gets its own back.
        foreach (KeptMessage entry in _kept)
        {
            if (open is null || entry.Message.RoomId != openRoomId)
            {
                this.AddKeptRow(entry);
            }
        }
    }

    /// <summary>Drops the cached timeline of one room, so that opening it loads it again.</summary>
    public void ForgetMessages(Guid roomId)
    {
        _ = _roomMessages.Remove(roomId);
        _ = _loadedRooms.Remove(roomId);
        _ = _pendingRows.Remove(roomId);
        foreach (KeptMessage entry in _kept)
        {
            if (entry.Message.RoomId == roomId)
            {
                this.AddKeptRow(entry);
            }
        }
    }

    private void AddKeptRow(KeptMessage entry)
    {
        if (!_roomMessages.TryGetValue(entry.Message.RoomId, out List<ChatMessageItem>? list))
        {
            _roomMessages[entry.Message.RoomId] = list = [];
        }

        list.Add(entry.Row);
    }

    /// <summary>A copy of the cached rows, taken before they are loaded again.</summary>
    public IReadOnlyList<ChatMessageItem> CopyMessages(Guid roomId)
        => _roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list) ? [.. list] : [];

    /// <summary>
    /// Puts the reloaded rows of a room in place of those the reader holds.
    /// </summary>
    /// <param name="roomId">The room.</param>
    /// <param name="held">The rows as they were when the load started.</param>
    /// <param name="loaded">What the load returned: the newest page.</param>
    /// <param name="keepOlder">Keeps held rows below the page, when the page connects to them.</param>
    /// <param name="keepNewer">Keeps held rows above the page: a read of the local store can be behind a push.</param>
    /// <param name="keepAll">Removes no held row: the load failed, so what it lacks is not known to be gone.</param>
    /// <returns>How many messages of others are new and were not counted by a push.</returns>
    public int ApplyReloadedMessages(
        Guid roomId,
        IReadOnlyList<ChatMessageItem> held,
        IReadOnlyList<ChatMessageItem> loaded,
        bool keepOlder,
        bool keepNewer,
        bool keepAll)
    {
        if (!_loadedRooms.Contains(roomId))
        {
            this.SetRoomMessages(roomId, loaded);
            return 0;
        }

        // The page can bring the server's copy of a kept message; the loop below then puts it in the row's place.
        this.DropKeptArrivedIn(loaded);
        this.DropExpiredKept();

        List<ChatMessageItem> current = _roomMessages[roomId];
        HashSet<Guid> heldIds = [];
        long newestHeld = 0;
        for (int i = 0; i < held.Count; i++)
        {
            _ = heldIds.Add(held[i].MessageId);
            newestHeld = Math.Max(newestHeld, held[i].RoomSeq);
        }

        long oldestLoaded = long.MaxValue;
        long newestLoaded = 0;
        bool connects = false;
        for (int i = 0; i < loaded.Count; i++)
        {
            connects |= heldIds.Contains(loaded[i].MessageId);
            newestLoaded = Math.Max(newestLoaded, loaded[i].RoomSeq);
            if (loaded[i].RoomSeq != 0)
            {
                oldestLoaded = Math.Min(oldestLoaded, loaded[i].RoomSeq);
            }
        }

        int arrived = 0;
        if (heldIds.Count > 0)
        {
            for (int i = 0; i < loaded.Count; i++)
            {
                Guid id = loaded[i].MessageId;
                if (!loaded[i].IsMine && loaded[i].RoomSeq > newestHeld && !current.Exists(m => m.MessageId == id))
                {
                    arrived++;
                }
            }
        }

        List<ChatMessageItem> next = [.. loaded];
        for (int i = 0; i < current.Count; i++)
        {
            ChatMessageItem row = current[i];
            int index = next.FindIndex(m => m.MessageId == row.MessageId
                || (row.ClientMessageId != Guid.Empty && m.ClientMessageId == row.ClientMessageId));
            if (index >= 0)
            {
                // A push during the load can be newer than what the load read.
                if (row.ModSeq > next[index].ModSeq)
                {
                    next[index] = row;
                }
            }
            else if (keepAll
                || !heldIds.Contains(row.MessageId)
                || row.RoomSeq == 0
                || (keepOlder && connects && row.RoomSeq < oldestLoaded)
                || (keepNewer && row.RoomSeq > newestLoaded))
            {
                InsertBySeq(next, row);
            }
        }

        _roomMessages[roomId] = next;
        return arrived;
    }

    /// <summary>
    /// Takes the result of a send. A message without an answer, or refused for a reason that can pass, is held here
    /// and comes back flagged. <see langword="null"/> when the server's copy is in the room already.
    /// </summary>
    public ChatMessageItem? Settle(OutgoingMessage message, ChatMessageItem result)
    {
        // A held message is never lost to a later refusal: its text and file stay until the member removes them.
        bool keep = result.DeliveryState == MessageDeliveryState.NotConfirmed
            || (result.DeliveryState == MessageDeliveryState.Failed && (result.IsRefusalTransient || this.IsKept(message.ClientMessageId)));
        if (!keep)
        {
            return result;
        }

        if (_roomMessages.TryGetValue(message.RoomId, out List<ChatMessageItem>? list)
            && list.Exists(m => !m.IsKept && m.ClientMessageId == message.ClientMessageId))
        {
            return null;
        }

        ChatMessageItem row;
        int idx = this.IndexOfKept(message.ClientMessageId);
        if (idx < 0)
        {
            row = result with
            {
                MessageId = message.ClientMessageId,
                ClientMessageId = message.ClientMessageId,
                RoomSeq = 0,
                IsKept = true,
            };
            int lifetime = this.FindRoom(message.RoomId)?.DisappearingSeconds ?? 0;
            long expires = lifetime > 0 ? row.CreatedAtUtc.AddSeconds(lifetime).ToUnixTimeMilliseconds() : 0;
            _kept.Add(new KeptMessage(message, row, ++_keptOrder, expires));
            idx = _kept.Count - 1;
        }
        else
        {
            // Another attempt changes what became of the message, never what it says or when it was written.
            row = _kept[idx].Row with { DeliveryState = result.DeliveryState, IsRefusalTransient = result.IsRefusalTransient };
            _kept[idx] = _kept[idx] with { Row = row };
        }

        this.Persist(_kept[idx]);
        return row;
    }

    /// <summary>
    /// Takes back what was held when the application was closed. A send that was running then has no answer.
    /// </summary>
    public void Restore(IReadOnlyList<KeptMessage> kept)
    {
        foreach (KeptMessage entry in kept)
        {
            _keptOrder = Math.Max(_keptOrder, entry.Order);
            Guid clientMessageId = entry.Message.ClientMessageId;
            if (this.IsKept(clientMessageId))
            {
                continue;
            }

            if (this.HasExpired(entry))
            {
                this.Released?.Invoke(entry);
                continue;
            }

            if (!_roomMessages.TryGetValue(entry.Message.RoomId, out List<ChatMessageItem>? list))
            {
                _roomMessages[entry.Message.RoomId] = list = [];
            }

            if (list.Exists(m => m.ClientMessageId == clientMessageId))
            {
                this.Released?.Invoke(entry);
                continue;
            }

            KeptMessage restored = WithImageBytes(entry, entry.Message.File is { } file ? file.Data : null);
            if (restored.Row.DeliveryState == MessageDeliveryState.Sending)
            {
                restored = restored with { Row = restored.Row with { DeliveryState = MessageDeliveryState.NotConfirmed } };
            }

            _persisted[clientMessageId] = restored.Message.File?.Data.LongLength ?? 0;
            _kept.Add(restored);
            list.Add(restored.Row);
        }
    }

    public bool IsKept(Guid clientMessageId) => this.IndexOfKept(clientMessageId) >= 0;

    public bool HasKept(Guid roomId) => _kept.Exists(k => k.Message.RoomId == roomId);

    /// <summary>The room of a kept message, or <see cref="Guid.Empty"/>.</summary>
    public Guid KeptRoomOf(Guid clientMessageId)
        => this.IndexOfKept(clientMessageId) is int idx && idx >= 0 ? _kept[idx].Message.RoomId : Guid.Empty;

    /// <summary>Marks a kept message as being sent. <see langword="false"/> when there is none or it is being sent already.</summary>
    public bool TryBeginSendAgain(Guid clientMessageId, out OutgoingMessage? message)
    {
        this.DropExpiredKept();
        int idx = this.IndexOfKept(clientMessageId);
        if (idx < 0 || _kept[idx].Row.DeliveryState == MessageDeliveryState.Sending)
        {
            message = null;
            return false;
        }

        message = _kept[idx].Message;
        ChatMessageItem row = _kept[idx].Row with { DeliveryState = MessageDeliveryState.Sending };
        _kept[idx] = _kept[idx] with { Row = row };
        if (_roomMessages.TryGetValue(message.RoomId, out List<ChatMessageItem>? list))
        {
            int rowIdx = list.FindIndex(m => m.IsKept && m.ClientMessageId == clientMessageId);
            if (rowIdx >= 0)
            {
                list[rowIdx] = row;
            }
        }

        return true;
    }

    /// <summary>Drops every message held for a room whose history was cleared.</summary>
    public void DropKept(Guid roomId) => this.Release(k => k.Message.RoomId == roomId);

    private void DropKeptMessage(Guid clientMessageId) => this.Release(k => k.Message.ClientMessageId == clientMessageId);

    private bool HasExpired(KeptMessage entry)
        => entry.ExpiresAtUnixMs > 0 && entry.ExpiresAtUnixMs <= this.Time.GetUtcNow().ToUnixTimeMilliseconds();

    // A kept message of a disappearing room ends when the stored one would.
    private void DropExpiredKept()
    {
        foreach (KeptMessage entry in _kept.FindAll(this.HasExpired))
        {
            Guid clientMessageId = entry.Message.ClientMessageId;
            if (_roomMessages.TryGetValue(entry.Message.RoomId, out List<ChatMessageItem>? list))
            {
                _ = list.RemoveAll(m => m.IsKept && m.ClientMessageId == clientMessageId);
            }

            this.DropKeptMessage(clientMessageId);
        }
    }

    // Within the limits only. The preview's picture repeats the file, so it is not written twice.
    private void Persist(KeptMessage entry)
    {
        Guid clientMessageId = entry.Message.ClientMessageId;
        long size = entry.Message.File?.Data.LongLength ?? 0;
        long others = 0;
        foreach (KeyValuePair<Guid, long> pair in _persisted)
        {
            if (pair.Key != clientMessageId)
            {
                others += pair.Value;
            }
        }

        if (size > MaxPersistedFileBytes || (size > 0 && others + size > MaxPersistedTotalBytes))
        {
            return;
        }

        _persisted[clientMessageId] = size;
        this.Held?.Invoke(entry.Message.File is null ? entry : WithImageBytes(entry, null));
    }

    private static KeptMessage WithImageBytes(KeptMessage entry, byte[]? data)
    {
        ChatAttachmentPreview? Picture(ChatAttachmentPreview? preview)
            => preview is { IsImage: true } && entry.Message.File is not null ? preview with { ImageBytes = data } : preview;

        return entry with
        {
            Message = entry.Message with { Preview = Picture(entry.Message.Preview) },
            Row = entry.Row with { Attachment = Picture(entry.Row.Attachment) },
        };
    }

    private void DropKeptArrivedIn(IReadOnlyList<ChatMessageItem> rows)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].ClientMessageId != Guid.Empty)
            {
                this.DropKeptMessage(rows[i].ClientMessageId);
            }
        }
    }

    private void Release(Predicate<KeptMessage> match)
    {
        for (int i = _kept.Count - 1; i >= 0; i--)
        {
            KeptMessage entry = _kept[i];
            if (match(entry))
            {
                _kept.RemoveAt(i);
                _ = _persisted.Remove(entry.Message.ClientMessageId);
                this.Released?.Invoke(entry);
            }
        }
    }

    private int IndexOfKept(Guid clientMessageId) => _kept.FindIndex(k => k.Message.ClientMessageId == clientMessageId);

    /// <summary>Applies to <paramref name="rooms"/> what pushes changed after <paramref name="since"/>.</summary>
    public IReadOnlyList<ConversationRoomItem> Reconcile(IReadOnlyList<ConversationRoomItem> rooms, long since)
    {
        if (this.Revision == since)
        {
            return rooms;
        }

        List<ConversationRoomItem> result = [.. rooms];
        foreach ((Guid roomId, (long revision, ConversationRoomItem? pushed)) in _pushed)
        {
            if (revision <= since)
            {
                continue;
            }

            int idx = result.FindIndex(r => r.RoomId == roomId);
            if (pushed is null)
            {
                if (idx >= 0)
                {
                    result.RemoveAt(idx);
                }
            }
            else if (idx >= 0)
            {
                result[idx] = WithRoomFacts(result[idx], pushed);
            }
            else
            {
                // The cached copy also has what the client added, such as the stranger mark.
                result.Add(this.FindRoom(roomId) ?? pushed);
            }
        }

        foreach ((Guid roomId, long revision) in _added)
        {
            // Only kept when missing: what the list says about a room it does hold is newer.
            if (revision > since && !result.Exists(r => r.RoomId == roomId) && this.FindRoom(roomId) is { } added)
            {
                result.Insert(0, added);
            }
        }

        return result;
    }

    /// <summary>
    /// Takes the internal rooms of a pushed sync: an unknown room is added, a known one gets the new name, topic,
    /// type and policy. Returns only those, so nothing else is redrawn.
    /// </summary>
    public IReadOnlyList<(ConversationRoomItem? Before, ConversationRoomItem After)> ApplySyncedRooms(IReadOnlyList<ConversationRoomItem> fresh)
    {
        List<(ConversationRoomItem?, ConversationRoomItem)> changed = [];
        long revision = ++this.Revision;
        for (int i = 0; i < fresh.Count; i++)
        {
            ConversationRoomItem next = fresh[i];
            if (next.Section != WorkspaceSection.InternalChat)
            {
                continue;
            }

            _pushed[next.RoomId] = (revision, next);
            int idx = _rooms.FindIndex(r => r.RoomId == next.RoomId);
            if (idx < 0)
            {
                _rooms.Add(next);
                changed.Add((null, next));
                continue;
            }

            ConversationRoomItem current = _rooms[idx];
            ConversationRoomItem updated = WithRoomFacts(current, next);
            if (updated != current)
            {
                _rooms[idx] = updated;
                changed.Add((current, updated));
            }
        }

        return changed;
    }

    // The facts the room itself has. Unread state and the last message follow their own pushes.
    private static ConversationRoomItem WithRoomFacts(ConversationRoomItem room, ConversationRoomItem facts)
        => room with
        {
            Title = facts.Title,
            Topic = facts.Topic,
            Kind = facts.Kind,
            AvatarObjectId = facts.AvatarObjectId,
            MyRole = facts.MyRole,
            MemberPermissions = facts.MemberPermissions,
            HighlightAdminMessages = facts.HighlightAdminMessages,
            AllowNewMemberHistory = facts.AllowNewMemberHistory,
            DisappearingSeconds = facts.DisappearingSeconds,
            PinnedMessageId = facts.PinnedMessageId,
            PinnedMessagePreview = facts.PinnedMessagePreview,
            MemberCount = facts.MemberCount,
            ManagedUnitKind = facts.ManagedUnitKind,
        };

    public void InsertRoom(int index, ConversationRoomItem room)
    {
        _added[room.RoomId] = ++this.Revision;
        _rooms.Insert(index, room);
    }

    public ConversationRoomItem? FindRoom(Guid roomId) => _rooms.Find(r => r.RoomId == roomId);

    public void UpdateRoom(ConversationRoomItem updated)
    {
        int idx = _rooms.FindIndex(r => r.RoomId == updated.RoomId);
        if (idx >= 0)
        {
            _rooms[idx] = updated;
        }
    }

    /// <inheritdoc />
    public bool ApplyPreferences(IReadOnlyList<ConversationRoomItem> fresh)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        bool changed = false;
        Dictionary<Guid, int> index = new(_rooms.Count);
        for (int i = 0; i < _rooms.Count; i++)
        {
            index[_rooms[i].RoomId] = i;
        }

        for (int i = 0; i < fresh.Count; i++)
        {
            ConversationRoomItem next = fresh[i];
            if (next.Section != WorkspaceSection.InternalChat || !index.TryGetValue(next.RoomId, out int idx))
            {
                continue;
            }

            ConversationRoomItem current = _rooms[idx];
            if (current.IsPinned != next.IsPinned || current.IsMuted != next.IsMuted || current.MutedUntilUtc != next.MutedUntilUtc
                || current.NotifyLevel != next.NotifyLevel || current.IsHidden != next.IsHidden || current.IsSharingBlocked != next.IsSharingBlocked)
            {
                _rooms[idx] = current with { IsPinned = next.IsPinned, IsMuted = next.IsMuted, MutedUntilUtc = next.MutedUntilUtc, NotifyLevel = next.NotifyLevel, IsHidden = next.IsHidden, IsSharingBlocked = next.IsSharingBlocked };
                changed = true;
            }
        }

        return changed;
    }

    /// <inheritdoc />
    public bool ExpireMutes(DateTimeOffset nowUtc)
    {
        bool changed = false;
        for (int i = 0; i < _rooms.Count; i++)
        {
            if (_rooms[i] is { IsMuted: true, MutedUntilUtc: { } until } room && !RoomMuteState.IsIndefinite(until) && until <= nowUtc)
            {
                _rooms[i] = room with { IsMuted = false };
                changed = true;
            }
        }

        return changed;
    }

    /// <inheritdoc />
    public DateTimeOffset? NextMuteExpiry(DateTimeOffset nowUtc)
    {
        _ = nowUtc;
        DateTimeOffset? earliest = null;
        for (int i = 0; i < _rooms.Count; i++)
        {
            if (_rooms[i] is { IsMuted: true, MutedUntilUtc: { } until } && !RoomMuteState.IsIndefinite(until) && (earliest is null || until < earliest))
            {
                earliest = until;
            }
        }

        return earliest;
    }

    public void UpsertRoom(ConversationRoomItem room)
    {
        if (this.FindRoom(room.RoomId) is null)
        {
            this.InsertRoom(0, room);
        }
        else
        {
            this.UpdateRoom(room);
        }
    }

    public void RemoveRoom(Guid roomId)
    {
        _pushed[roomId] = (++this.Revision, null);
        _ = _added.Remove(roomId);
        _ = _rooms.RemoveAll(r => r.RoomId == roomId);
        _ = _roomMessages.Remove(roomId);
        _ = _loadedRooms.Remove(roomId);
        _ = _pendingRows.Remove(roomId);
        this.DropKept(roomId);
    }

    public bool HasLoadedMessages(Guid roomId) => _loadedRooms.Contains(roomId);

    public void SetRoomMessages(Guid roomId, IReadOnlyList<ChatMessageItem> messages)
    {
        List<ChatMessageItem> next = [.. messages];
        if (_loadedRooms.Add(roomId))
        {
            // Rows pushed before the first load are merged into it and into the one replace that follows it.
            if (_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? pending) && pending.Count > 0)
            {
                MergePending(next, pending);
                _pendingRows[roomId] = pending;
            }
        }
        else if (_pendingRows.Remove(roomId, out List<ChatMessageItem>? carried) && next.Count > 0)
        {
            // An empty replace of a loaded room is an explicit clear (history cleared): the carry-over dies with it.
            MergePending(next, carried);
        }

        // The loaded rows never decide what is held on this device, only whether the server has it by now.
        _ = next.RemoveAll(static m => m.IsKept);
        this.DropKeptArrivedIn(next);
        this.DropExpiredKept();

        foreach ((OutgoingMessage message, ChatMessageItem row, _, _) in _kept)
        {
            if (message.RoomId == roomId)
            {
                next.Add(row);
            }
        }

        _roomMessages[roomId] = next;
    }

    private static void MergePending(List<ChatMessageItem> next, List<ChatMessageItem> pending)
    {
        HashSet<Guid> knownIds = [];
        HashSet<Guid> knownClientIds = [];
        foreach (ChatMessageItem item in next)
        {
            _ = knownIds.Add(item.MessageId);
            if (item.ClientMessageId != Guid.Empty)
            {
                _ = knownClientIds.Add(item.ClientMessageId);
            }
        }

        for (int i = 0; i < pending.Count; i++)
        {
            ChatMessageItem row = pending[i];
            if (!knownIds.Contains(row.MessageId)
                && (row.ClientMessageId == Guid.Empty || !knownClientIds.Contains(row.ClientMessageId)))
            {
                InsertBySeq(next, row);
            }
        }
    }

    public bool TryGetRoomMessages(Guid roomId, out List<ChatMessageItem>? messages)
        => _roomMessages.TryGetValue(roomId, out messages);

    public void SetActiveMembers(IReadOnlyList<ConversationMemberItem> members)
    {
        _activeMembers.Clear();
        _activeMembers.AddRange(members);
    }

    public void MarkAttachmentLoaded(Guid messageId) => _ = _manuallyLoadedAttachments.Add(messageId);

    public bool ToggleMessageStarred(Guid messageId)
    {
        if (!_starredMessages.Add(messageId))
        {
            _ = _starredMessages.Remove(messageId);
            return false;
        }

        return true;
    }

    public bool RemoveMessageLocal(Guid roomId, Guid messageId, LocalizationService loc)
    {
        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            return false;
        }

        this.DropKeptMessage(messageId);
        int removed = list.RemoveAll(m => m.MessageId == messageId);
        if (removed == 0)
        {
            return false;
        }

        int roomIdx = _rooms.FindIndex(r => r.RoomId == roomId);
        if (roomIdx >= 0)
        {
            ConversationRoomItem room = _rooms[roomIdx];
            if (list.Count > 0)
            {
                ChatMessageItem last = list[^1];
                _rooms[roomIdx] = room with
                {
                    LastMessageSenderPrefix = last.IsInternalNote
                        ? loc.Get("PreviewInternalNotePrefix")
                        : (last.IsMine ? loc.Get("PreviewSelfPrefix") : last.SenderName + ": "),
                    LastMessagePreview = last.IsRecalled ? loc.Get("MessageRecalledShort") : MessageBodyDisplay.Resolve(last.Body, room.ExternalChannel, loc),
                    LastActivityAtUtc = last.CreatedAtUtc,
                };
            }
            else
            {
                _rooms[roomIdx] = room with
                {
                    LastMessageSenderPrefix = string.Empty,
                    LastMessagePreview = string.Empty,
                };
            }
        }

        return true;
    }

    public (bool IsNewMessage, string RoomTitle, bool IsNotificationSuppressed) AppendOrReplaceMessage(
        Guid roomId,
        ChatMessageItem message,
        Guid activeRoomId,
        bool isAtBottom,
        LocalizationService loc)
    {
        // The server's row, or a final refusal, takes the place of the one held here.
        if (!message.IsKept && message.ClientMessageId != Guid.Empty)
        {
            this.DropKeptMessage(message.ClientMessageId);
        }

        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            list = [];
            _roomMessages[roomId] = list;
        }

        int existingIdx = list.FindIndex(m =>
            m.MessageId == message.MessageId
            || (message.ClientMessageId != Guid.Empty && m.ClientMessageId == message.ClientMessageId));

        // Edit/recall snapshots carry the message's ModSeq; an older snapshot (late push, old delta page) must never overwrite a newer one,
        // so a recall can never be resurrected by a late "edited" snapshot.
        bool isStale = existingIdx >= 0 && message.ModSeq > 0 && list[existingIdx].ModSeq > message.ModSeq;

        int roomIdx = _rooms.FindIndex(r => r.RoomId == roomId);

        // A snapshot of an unknown message is "genuinely new" when it lies beyond the room head, or is still in its creation state (a message's
        // ModSeq equals its RoomSeq until something mutates it), which covers out-of-order delivery. An edit, recall or reaction push of an
        // older message that was never cached is still inserted by sequence, but never raises unread or a notification candidate.
        // A negative RoomSeq is older history prepended on demand (never new): it raises nothing, whatever its ModSeq is.
        bool isGenuinelyNew = existingIdx < 0
            && message.RoomSeq >= 0
            && (roomIdx < 0 || message.RoomSeq == 0 || message.RoomSeq > _rooms[roomIdx].LastSeq || message.ModSeq <= message.RoomSeq);

        if (existingIdx < 0)
        {
            InsertBySeq(list, message);
        }
        else if (list[existingIdx].RoomSeq == 0 && message.RoomSeq > 0)
        {
            // An acked send replacing an unsequenced entry moves to its sequenced position.
            list.RemoveAt(existingIdx);
            InsertBySeq(list, message);
        }
        else if (!isStale)
        {
            bool internalRoom = roomIdx >= 0 && _rooms[roomIdx].Section == WorkspaceSection.InternalChat;
            list[existingIdx] = internalRoom ? KeepPreviousMineForTruncatedChips(list[existingIdx], message) : message;
        }

        string roomTitle = string.Empty;
        bool isSuppressed = false;
        if (roomIdx >= 0)
        {
            ConversationRoomItem room = _rooms[roomIdx];
            roomTitle = room.Title;
            bool repliesToMyMessage = message.QuoteReply is { } quote
                && list.Exists(m => m.IsMine && m.MessageId == quote.TargetMessageId);
            isSuppressed = !IncomingNotificationPolicy.ShouldNotify(room, message, repliesToMyMessage);
            bool incrementUnread = isGenuinelyNew && !message.IsMine && (activeRoomId != roomId || !isAtBottom);

            // A live mention of me bumps the badge once; a delta replay of history (RoomSeq <= LastSeq) never does. Muted rooms still count.
            bool incrementMention = incrementUnread && message.MentionsMe && message.RoomSeq > room.LastSeq;

            // Pushes can arrive out of RoomSeq order: an older message must not regress the preview.
            bool isLatest = message.RoomSeq == 0 || (message.RoomSeq > 0 && message.RoomSeq >= room.LastSeq);
            ConversationRoomItem updated = room with
            {
                LastSeq = Math.Max(room.LastSeq, message.RoomSeq),
                LastReadSeq = activeRoomId == roomId && isAtBottom ? Math.Max(room.LastReadSeq, message.RoomSeq) : room.LastReadSeq,
                UnreadCount = incrementUnread ? room.UnreadCount + 1 : room.UnreadCount,
                MentionCount = incrementMention ? room.MentionCount + 1 : room.MentionCount,
            };
            _rooms[roomIdx] = isLatest && !isStale
                ? updated with
                {
                    LastMessageSenderPrefix = message.IsInternalNote
                        ? loc.Get("PreviewInternalNotePrefix")
                        : (message.IsMine ? loc.Get("PreviewSelfPrefix") : message.SenderName + ": "),
                    LastMessagePreview = message.IsRecalled ? loc.Get("MessageRecalledShort") : MessageBodyDisplay.Resolve(message.Body, room.ExternalChannel, loc),
                    LastActivityAtUtc = message.CreatedAtUtc,
                }
                : updated;
        }

        return (isGenuinelyNew, roomTitle, isSuppressed);
    }

    // A chip with more reactors than the server lists cannot prove "mine" from its ids; keep the flag the previous snapshot carried.
    private static ChatMessageItem KeepPreviousMineForTruncatedChips(ChatMessageItem previous, ChatMessageItem incoming)
    {
        if (incoming.Reactions.Count == 0 || previous.Reactions.Count == 0)
        {
            return incoming;
        }

        List<ReactionSummaryItem>? adjusted = null;
        for (int i = 0; i < incoming.Reactions.Count; i++)
        {
            ReactionSummaryItem chip = incoming.Reactions[i];
            if (chip.ReactedByMe || chip.Count <= chip.ReactorIds.Count)
            {
                continue;
            }

            for (int j = 0; j < previous.Reactions.Count; j++)
            {
                ReactionSummaryItem before = previous.Reactions[j];
                if (before.ReactedByMe && string.Equals(before.Emoji, chip.Emoji, StringComparison.Ordinal))
                {
                    adjusted ??= [.. incoming.Reactions];
                    adjusted[i] = chip with { ReactedByMe = true };
                    break;
                }
            }
        }

        return adjusted is null ? incoming : incoming with { Reactions = adjusted };
    }

    private static void InsertBySeq(List<ChatMessageItem> list, ChatMessageItem message)
    {
        if (message.RoomSeq < 0)
        {
            // Older history prepended on demand: sorted among the other negative rows, always above sequenced rows.
            int front = 0;
            while (front < list.Count && list[front].RoomSeq <= message.RoomSeq)
            {
                front++;
            }

            list.Insert(front, message);
            return;
        }

        if (message.RoomSeq == 0)
        {
            list.Add(message);
            return;
        }

        // Pushes are almost always the newest message: scan only the tail, never past an unsequenced item.
        // Messages held on this device stay below what the server has.
        int i = list.Count;
        while (i > 0 && list[i - 1].IsKept)
        {
            i--;
        }

        while (i > 0 && list[i - 1].RoomSeq > message.RoomSeq)
        {
            i--;
        }

        list.Insert(i, message);
    }

    /// <summary>
    /// Merges older history rows (negative or lower sequences) into the room list in <c>RoomSeq</c> order, skipping ids already present.
    /// Room head, read state, unread, mention count, preview and activity time are never touched.
    /// </summary>
    /// <returns><see langword="true"/> when at least one row was added.</returns>
    public bool PrependOlderMessages(Guid roomId, IReadOnlyList<ChatMessageItem> older)
    {
        ArgumentNullException.ThrowIfNull(older);
        if (older.Count == 0)
        {
            return false;
        }

        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            list = [];
            _roomMessages[roomId] = list;
        }

        bool added = false;

        for (int i = 0; i < older.Count; i++)
        {
            ChatMessageItem item = older[i];
            if (item.ClientMessageId != Guid.Empty && this.IsKept(item.ClientMessageId))
            {
                // The original of a kept message, further back than the newest page: it takes the row's place.
                this.DropKeptMessage(item.ClientMessageId);
                _ = list.RemoveAll(m => m.IsKept && m.ClientMessageId == item.ClientMessageId);
                added = true;
            }

            if (list.Exists(m => m.MessageId == item.MessageId))
            {
                continue;
            }

            InsertBySeq(list, item);
            added = true;
        }

        return added;
    }

    public bool UpdateRoomReadState(Guid roomId, long lastReadSeq, int mentionCount)
    {
        int idx = _rooms.FindIndex(r => r.RoomId == roomId);
        if (idx < 0)
        {
            return false;
        }

        ConversationRoomItem r = _rooms[idx];
        _rooms[idx] = r with
        {
            LastReadSeq = Math.Max(r.LastReadSeq, lastReadSeq),
            UnreadCount = lastReadSeq >= r.LastSeq ? 0 : r.UnreadCount,
            MentionCount = mentionCount,
        };
        return true;
    }

    public void UpdateMessageReactions(Guid roomId, Guid messageId, IReadOnlyList<ReactionSummaryItem> updated)
    {
        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            return;
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].MessageId == messageId)
            {
                list[i] = list[i] with { Reactions = updated };
                break;
            }
        }
    }
}
