// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// The rows of each room, those pushed before its first load included. It knows <see cref="KeptMessages"/>, never
/// the reverse: a timeline that is dropped, loaded or merged has to get the rows of the held messages back and end
/// those the server has by now.
/// </summary>
internal sealed class RoomTimelines(KeptMessages kept)
{
    private readonly Dictionary<Guid, List<ChatMessageItem>> _roomMessages = [];
    private readonly HashSet<Guid> _loadedRooms = [];
    private readonly List<RoomLoad> _loads = [];
    private readonly Dictionary<Guid, RoomCoverage> _coverage = [];
    private readonly KeptMessages _kept = kept;

    // The earliest end of the rows of each room, so that one change looks at one room and the next end at none.
    private readonly Dictionary<Guid, DateTimeOffset> _endOfRoom = [];
    private readonly SortedSet<(DateTimeOffset End, Guid RoomId)> _ends = [];

    // The messages of each room that ended, with the file each had of its own, so that a reply loaded later does not
    // quote them and their files stay shut.
    private readonly Dictionary<Guid, Dictionary<Guid, Guid>> _ended = [];

    // The file of every message that was ever held, and the messages known to be recalled: a recalled row names no
    // file any more, and what runs for it must still find out.
    private readonly Dictionary<Guid, Guid> _files = [];
    private readonly HashSet<Guid> _recalled = [];

    // The messages whose file an administrator removed, held or not.
    private readonly Dictionary<Guid, RemovedFileKind> _removedFiles = [];

    // The last sequence each room's history was cleared up to here: the server shows the member nothing at or below
    // it again, so a page that was asked for before the clear must not bring it back.
    private readonly Dictionary<Guid, long> _clearedUpTo = [];

    // Kept rows that a load or a retry found ended: they left the rows, and nothing was told yet.
    private readonly List<ChatMessageItem> _untold = [];

    /// <summary>The disappearing time of a room, zero for none.</summary>
    public Func<Guid, int>? DisappearingSecondsOf { get; set; }

    /// <summary><see cref="NextEnd"/> changed.</summary>
    public event Action? NextEndChanged;

    /// <summary>When the next held row ends; <see langword="null"/> when none can.</summary>
    public DateTimeOffset? NextEnd => _untold.Count > 0 ? DateTimeOffset.MinValue : _ends.Count > 0 ? _ends.Min.End : null;

    /// <summary>
    /// Whether the file belonged to a message that ended, was recalled or lost its file, and no held row that has
    /// none of these holds it.
    /// </summary>
    public bool HasEnded(Guid objectId)
        => objectId != Guid.Empty
            && (_ended.Values.Any(files => files.ContainsValue(objectId))
                || _files.Any(file => file.Value == objectId && (_recalled.Contains(file.Key) || _removedFiles.ContainsKey(file.Key))))
            && !_roomMessages.Values.Any(rows => rows.Exists(row => row.Attachment?.ObjectId == objectId && !this.IsExpired(row)));

    /// <summary>Whether this message is known to have been recalled or to have ended, held or not.</summary>
    public bool IsOver(Guid messageId)
        => _recalled.Contains(messageId) || _ended.Values.Any(files => files.ContainsKey(messageId));

    /// <summary>What the file was that an administrator removed from this message, held or not.</summary>
    public RemovedFileKind RemovedFileOf(Guid messageId) => _removedFiles.GetValueOrDefault(messageId);

    /// <summary>Records the recalls and removed files among rows that were read, also of messages that are not held.</summary>
    public void NoteRecalled(IReadOnlyList<ChatMessageItem> rows)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].IsRecalled)
            {
                _ = _recalled.Add(rows[i].MessageId);
            }

            if (rows[i].RemovedFile != RemovedFileKind.None)
            {
                _removedFiles[rows[i].MessageId] = rows[i].RemovedFile;
                if (rows[i].RemovedFileObjectId != Guid.Empty)
                {
                    _files[rows[i].MessageId] = rows[i].RemovedFileObjectId;
                }
            }
        }
    }

    /// <summary>
    /// Takes the rows whose time is up out of every room, open or not.
    /// </summary>
    /// <returns>Those rows.</returns>
    public IReadOnlyList<ChatMessageItem> TakeEnded()
    {
        DateTimeOffset now = _kept.Time.GetUtcNow();
        List<ChatMessageItem> ended = [.. _untold];
        _untold.Clear();
        List<Guid> due = [.. _ends.TakeWhile(e => e.End <= now).Select(static e => e.RoomId)];
        foreach (Guid roomId in due)
        {
            if (_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
            {
                ended.AddRange(list.Where(this.IsExpired));
                _ = list.RemoveAll(this.IsExpired);
            }
        }

        foreach (ChatMessageItem row in ended)
        {
            if (!_ended.TryGetValue(row.RoomId, out Dictionary<Guid, Guid>? files))
            {
                _ended[row.RoomId] = files = [];
            }

            // A kept row has no file of its own: an unsent forward carries the one of its source.
            files[row.MessageId] = row.IsKept ? Guid.Empty : row.Attachment?.ObjectId ?? Guid.Empty;
            if (row.IsKept)
            {
                _kept.Drop(row.ClientMessageId);
            }
        }

        foreach (Guid roomId in due.Union(ended.Select(static m => m.RoomId)).ToList())
        {
            this.Retrack(roomId);
        }

        return ended;
    }

    // After any change of the rows of one room.
    private void Retrack(Guid roomId)
    {
        DateTimeOffset? before = this.NextEnd;
        this.Index(roomId);
        if (before != this.NextEnd)
        {
            this.NextEndChanged?.Invoke();
        }
    }

    private void Index(Guid roomId)
    {
        DateTimeOffset? earliest = null;
        if (_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            if (_ended.TryGetValue(roomId, out Dictionary<Guid, Guid>? gone))
            {
                // Back without having ended: the end it left by was this device's guess, and the server says otherwise.
                foreach (ChatMessageItem row in list)
                {
                    if (!this.IsExpired(row))
                    {
                        _ = gone.Remove(row.MessageId);
                    }
                }

                _ = this.BlankQuotes(roomId, gone.Keys.ToHashSet(), 0);
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is { IsRecalled: false, Attachment: { } file })
                {
                    _files[list[i].MessageId] = file.ObjectId;
                }

                if (list[i].ExpiresAtUtc is { } end && (earliest is null || end < earliest))
                {
                    earliest = end;
                }
            }
        }

        if (_endOfRoom.Remove(roomId, out DateTimeOffset old))
        {
            _ = _ends.Remove((old, roomId));
        }

        if (earliest is { } next)
        {
            _endOfRoom[roomId] = next;
            _ = _ends.Add((next, roomId));
        }
    }

    // A row this device made carries no end: the room's setting gives it when the row comes in, so that a row held
    // since before the setting was turned on keeps none.
    private ChatMessageItem Dated(Guid roomId, ChatMessageItem row)
        => row is { ExpiresAtUtc: null, IsKept: false, DeliveryState: MessageDeliveryState.Sent }
            && this.DisappearingSecondsOf?.Invoke(roomId) is int seconds and > 0
                ? row with { ExpiresAtUtc = row.CreatedAtUtc.AddSeconds(seconds) }
                : row;

    private IReadOnlyList<ChatMessageItem> Dated(Guid roomId, IReadOnlyList<ChatMessageItem> rows)
        => this.DisappearingSecondsOf?.Invoke(roomId) > 0 ? [.. rows.Select(row => this.Dated(roomId, row))] : rows;

    /// <summary>
    /// Puts <paramref name="name"/> over every row held, loaded or not. Returns the rooms that changed.
    /// </summary>
    public IReadOnlyList<Guid> Rename(Func<ChatMessageItem, ChatMessageItem> name)
    {
        List<Guid> changed = [];
        foreach ((Guid roomId, List<ChatMessageItem> rows) in _roomMessages)
        {
            if (Rename(rows, name))
            {
                changed.Add(roomId);
            }
        }

        return changed;
    }

    private static bool Rename(List<ChatMessageItem> rows, Func<ChatMessageItem, ChatMessageItem> name)
    {
        bool changed = false;
        for (int i = 0; i < rows.Count; i++)
        {
            ChatMessageItem next = name(rows[i]);
            if (!ReferenceEquals(next, rows[i]))
            {
                rows[i] = next;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Drops the cached timelines, except that of <paramref name="openRoomId"/>: its rows are where the reader is.</summary>
    public void ClearMessages(Guid openRoomId)
    {
        List<ChatMessageItem>? open = _loadedRooms.Contains(openRoomId) ? _roomMessages[openRoomId] : null;
        _roomMessages.Clear();
        _loadedRooms.Clear();
        RoomCoverage? openCoverage = open is null ? null : this.FindCoverage(openRoomId);
        _coverage.Clear();
        if (openCoverage is not null)
        {
            _coverage[openRoomId] = openCoverage;
        }

        if (open is not null)
        {
            _roomMessages[openRoomId] = open;
            _ = _loadedRooms.Add(openRoomId);
        }

        // Kept rows are not part of the cache: every dropped timeline gets its own back.
        foreach (KeptMessage entry in _kept.Entries)
        {
            if (open is null || entry.Message.RoomId != openRoomId)
            {
                this.AddKeptRow(entry);
            }
        }

        DateTimeOffset? before = this.NextEnd;
        _endOfRoom.Clear();
        _ends.Clear();
        foreach (Guid roomId in _roomMessages.Keys.ToList())
        {
            this.Index(roomId);
        }

        if (before != this.NextEnd)
        {
            this.NextEndChanged?.Invoke();
        }
    }

    /// <summary>Drops the cached timeline of one room, so that opening it loads it again.</summary>
    public void ForgetMessages(Guid roomId)
    {
        _ = _roomMessages.Remove(roomId);
        _ = _loadedRooms.Remove(roomId);
        _ = _coverage.Remove(roomId);
        foreach (KeptMessage entry in _kept.Entries)
        {
            if (entry.Message.RoomId == roomId)
            {
                this.AddKeptRow(entry);
            }
        }

        this.Retrack(roomId);
    }

    /// <summary>
    /// Empties the quoted text of held replies to a message that left the member's view. After a clear, a quoted
    /// message that is not held above the cleared position counts as one: its sequence is not known here.
    /// </summary>
    /// <returns>Whether a row changed.</returns>
    public bool BlankQuotes(Guid roomId, IReadOnlySet<Guid> gone, long upToSeq)
    {
        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? rows))
        {
            return false;
        }

        HashSet<Guid> above = upToSeq > 0 ? [.. rows.Where(m => m.RoomSeq > upToSeq).Select(static m => m.MessageId)] : [];
        return Rename(rows, row => row.QuoteReply is { Snippet.Length: > 0 } quote
            && (gone.Contains(quote.TargetMessageId) || (upToSeq > 0 && !above.Contains(quote.TargetMessageId)))
                ? row with { QuoteReply = quote with { Snippet = string.Empty } }
                : row);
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

    /// <summary>Follows what is removed from a room from now until the returned load is disposed.</summary>
    public RoomLoad BeginLoad(Guid roomId)
    {
        RoomLoad load = new(roomId, _loads, row => this.IsBelowClear(roomId, row));
        _loads.Add(load);
        return load;
    }

    /// <summary>
    /// Puts the reloaded rows of a room in place of those the reader holds.
    /// </summary>
    /// <param name="roomId">The room.</param>
    /// <param name="held">The rows as they were when the load started.</param>
    /// <param name="loaded">What the load returned: the newest page.</param>
    /// <param name="keepOlder">Keeps held rows below the page, when the page connects to them.</param>
    /// <param name="keepNewer">Keeps held rows above the page: a read of the local store can be behind a push.</param>
    /// <param name="keepAll">Removes no held row: the load failed, so what it lacks is not known to be gone.</param>
    /// <param name="changes">
    /// The rows the load reported as changed, those below the page included; <see langword="null"/> when what changed
    /// there is not known, so that the rows held below the page cannot stay.
    /// </param>
    /// <returns>How many messages of others are new and were not counted by a push.</returns>
    public int ApplyReloadedMessages(
        Guid roomId,
        IReadOnlyList<ChatMessageItem> held,
        IReadOnlyList<ChatMessageItem> loaded,
        bool keepOlder,
        bool keepNewer,
        bool keepAll,
        IReadOnlyList<ChatMessageItem>? changes)
    {
        // A room not loaded yet holds only what was pushed or is kept here: all of it stays, and nothing is new.
        if (!_loadedRooms.Contains(roomId))
        {
            this.SetRoomMessages(roomId, loaded);
            return 0;
        }

        loaded = this.Dated(roomId, loaded);
        changes = changes is null ? null : this.Dated(roomId, changes);

        // The page can bring the server's copy of a kept message; the loop below then puts it in the row's place.
        _kept.DropArrivedIn(loaded);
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

        bool keepsBelow = keepOlder && connects && changes is not null;
        List<ChatMessageItem> next = [.. loaded];
        for (int i = 0; i < current.Count; i++)
        {
            ChatMessageItem row = current[i];
            if (!TryTakeNewer(next, row)
                && !this.IsExpired(row)
                && (keepAll
                    || (!heldIds.Contains(row.MessageId) && (row.RoomSeq >= oldestLoaded || keepsBelow || oldestLoaded == long.MaxValue))
                    || row.RoomSeq == 0
                    || (keepsBelow && row.RoomSeq < oldestLoaded)
                    || (keepNewer && row.RoomSeq > newestLoaded)))
            {
                InsertBySeq(next, row);
            }
        }

        if (changes is not null)
        {
            ApplyChanges(next, changes);
        }

        _roomMessages[roomId] = next;
        if (!keepAll && loaded.Count > 0)
        {
            // What was known about the rows below the page goes with them.
            if (keepsBelow)
            {
                this.FindCoverage(roomId)?.Cover(oldestLoaded, long.MaxValue);
            }
            else
            {
                _ = _coverage.Remove(roomId);
            }
        }

        this.Retrack(roomId);
        return arrived;
    }

    private static void ApplyChanges(List<ChatMessageItem> rows, IReadOnlyList<ChatMessageItem> changes)
    {
        if (changes.Count == 0)
        {
            return;
        }

        Dictionary<Guid, int> at = new(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            at[rows[i].MessageId] = i;
        }

        for (int i = 0; i < changes.Count; i++)
        {
            if (at.TryGetValue(changes[i].MessageId, out int index) && RoomLoad.IsNewer(changes[i], rows[index]))
            {
                rows[index] = changes[i].KeepingPoll(rows[index]).KeepingPicture(rows[index]);
            }
        }
    }

    /// <summary>What is known about the held history of a room; <see langword="null"/> when nothing is.</summary>
    public RoomCoverage? FindCoverage(Guid roomId) => _coverage.GetValueOrDefault(roomId);

    private RoomCoverage CoverageOf(Guid roomId)
    {
        if (!_coverage.TryGetValue(roomId, out RoomCoverage? coverage))
        {
            _coverage[roomId] = coverage = new RoomCoverage();
        }

        return coverage;
    }

    /// <summary>The lowest sequence of the held rows (zero is a send without one); <see langword="null"/> when none is held.</summary>
    public long? OldestSeq(Guid roomId)
    {
        long? oldest = null;
        if (_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            for (int i = 0; i < list.Count; i++)
            {
                long seq = list[i].RoomSeq;
                if (seq != 0 && (oldest is null || seq < oldest))
                {
                    oldest = seq;
                }
            }
        }

        return oldest;
    }

    /// <summary>Records that nothing older than the held rows exists.</summary>
    public void ReachStart(Guid roomId) => this.CoverageOf(roomId).ReachedStart = true;

    /// <summary>
    /// Takes in a part of the history: every row from <paramref name="from"/> up to, not including,
    /// <paramref name="before"/>. <see cref="long.MinValue"/> as <paramref name="from"/> says nothing older exists.
    /// </summary>
    /// <returns><see langword="true"/> when what is held or known about it changed.</returns>
    public bool AddHistory(Guid roomId, IReadOnlyList<ChatMessageItem> rows, long from, long before)
    {
        long? oldest = this.OldestSeq(roomId);
        RoomCoverage coverage = this.CoverageOf(roomId);
        int gaps = coverage.Gaps.Count;
        SeqGap? first = gaps > 0 ? coverage.Gaps[0] : null;
        bool added = this.PrependOlderMessages(roomId, rows);
        coverage.Cover(from, before);
        if (oldest is { } held && before < held)
        {
            coverage.Open(before, held);
        }

        coverage.Paged |= added;
        bool reached = from == long.MinValue && !coverage.ReachedStart;
        coverage.ReachedStart |= reached;
        return added || reached || gaps != coverage.Gaps.Count || first != (coverage.Gaps.Count > 0 ? coverage.Gaps[0] : null);
    }

    /// <summary>
    /// Takes a message as it is sent (<see cref="MessageDeliveryState.Sending"/>), then the result of that send. A
    /// message being sent, without an answer, or refused for a reason that can pass, is held and comes back flagged.
    /// <see langword="null"/> when the server's copy is in the room already.
    /// </summary>
    public ChatMessageItem? Settle(OutgoingMessage message, ChatMessageItem result, int disappearingSeconds)
    {
        if (result.DeliveryState == MessageDeliveryState.Sending)
        {
            return _kept.Begin(message, result, disappearingSeconds);
        }

        // The server's copy settled it already, and may say more by now than this answer.
        (bool isFirst, bool hasArrived) = _kept.Answered(message.ClientMessageId);
        if (hasArrived)
        {
            return null;
        }

        // A message held since an earlier attempt is never lost to a later refusal: its text and file stay until the
        // member removes them. The first attempt's final refusal is shown and not held.
        bool keep = result.DeliveryState == MessageDeliveryState.NotConfirmed
            || (result.DeliveryState == MessageDeliveryState.Failed
                && (result.IsRefusalTransient || (!isFirst && _kept.Contains(message.ClientMessageId))));
        if (!keep)
        {
            if (isFirst)
            {
                _kept.Drop(message.ClientMessageId);
            }

            return result;
        }

        if (_roomMessages.TryGetValue(message.RoomId, out List<ChatMessageItem>? list)
            && list.Exists(m => !m.IsKept && m.ClientMessageId == message.ClientMessageId))
        {
            return null;
        }

        return _kept.Hold(message, result, disappearingSeconds);
    }

    /// <summary>
    /// Takes back what was held when the application was closed.
    /// </summary>
    public void Restore(IReadOnlyList<KeptMessage> kept)
    {
        foreach (KeptMessage entry in kept)
        {
            if (!_kept.Admits(entry))
            {
                continue;
            }

            Guid clientMessageId = entry.Message.ClientMessageId;
            List<ChatMessageItem> list = this.RowsOf(entry.Message.RoomId);
            if (list.Exists(m => m.ClientMessageId == clientMessageId))
            {
                _kept.Discard(entry);
                continue;
            }

            list.Add(_kept.TakeBack(entry));
            this.Retrack(entry.Message.RoomId);
        }
    }

    /// <summary>Marks a kept message as being sent. <see langword="false"/> when there is none or it is being sent already.</summary>
    public bool TryBeginSendAgain(Guid clientMessageId, out OutgoingMessage? message)
    {
        this.DropExpiredKept();
        if (!_kept.TryMarkSending(clientMessageId, out message, out ChatMessageItem? row))
        {
            return false;
        }

        if (_roomMessages.TryGetValue(message!.RoomId, out List<ChatMessageItem>? list))
        {
            int rowIdx = list.FindIndex(m => m.IsKept && m.ClientMessageId == clientMessageId);
            if (rowIdx >= 0)
            {
                list[rowIdx] = row!;
            }
        }

        return true;
    }

    /// <summary>Drops the timeline of a room that is gone, with what is held for it.</summary>
    public void Remove(Guid roomId)
    {
        _ = _roomMessages.Remove(roomId);
        _ = _loadedRooms.Remove(roomId);
        _ = _coverage.Remove(roomId);
        _kept.DropRoom(roomId);
        _ = _ended.Remove(roomId);
        foreach (RoomLoad load in _loads)
        {
            if (load.RoomId == roomId)
            {
                load.IsVoid = true;
            }
        }

        this.Retrack(roomId);
    }

    public bool HasLoadedMessages(Guid roomId) => _loadedRooms.Contains(roomId);

    /// <summary>
    /// Records that the history of a room is cleared up to <paramref name="upToSeq"/>. No row at or below it is
    /// taken in from now on. A send that has no sequence yet was not cleared.
    /// </summary>
    /// <returns>The held rows that the clear takes away.</returns>
    public IReadOnlyList<Guid> ClearUpTo(Guid roomId, long upToSeq)
    {
        _clearedUpTo[roomId] = Math.Max(upToSeq, _clearedUpTo.GetValueOrDefault(roomId));
        _ = _coverage.Remove(roomId);
        return _roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list)
            ? [.. list.Where(m => this.IsBelowClear(roomId, m)).Select(static m => m.MessageId)]
            : [];
    }

    // Older provider history has negative sequences: it is below every clear.
    private bool IsBelowClear(Guid roomId, ChatMessageItem row)
        => row.RoomSeq != 0 && _clearedUpTo.TryGetValue(roomId, out long upTo) && row.RoomSeq <= upTo;

    public void SetRoomMessages(Guid roomId, IReadOnlyList<ChatMessageItem> messages)
    {
        List<ChatMessageItem> next = [.. this.Dated(roomId, messages)];

        // Rows pushed before the first load are merged into it.
        if (_loadedRooms.Add(roomId) && _roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? pushed))
        {
            foreach (ChatMessageItem row in pushed)
            {
                if (!TryTakeNewer(next, row))
                {
                    InsertBySeq(next, row);
                }
            }
        }

        // The loaded rows never decide what is held on this device, only whether the server has it by now.
        _ = next.RemoveAll(static m => m.IsKept);
        _kept.DropArrivedIn(next);
        this.DropExpiredKept();

        foreach ((OutgoingMessage message, ChatMessageItem row, _, _) in _kept.Entries)
        {
            if (message.RoomId == roomId)
            {
                next.Add(row);
            }
        }

        _roomMessages[roomId] = next;
        this.Retrack(roomId);
    }

    // The one rule for a row on both sides: it stays once, and a push can be newer than what a load read.
    private static bool TryTakeNewer(List<ChatMessageItem> next, ChatMessageItem row)
    {
        int index = next.FindIndex(m => m.MessageId == row.MessageId
            || (row.ClientMessageId != Guid.Empty && m.ClientMessageId == row.ClientMessageId));
        if (index < 0)
        {
            return false;
        }

        // A poll changes without a new ModSeq, so its own version decides, whichever row is kept.
        ChatMessageItem taken = RoomLoad.IsNewer(row, next[index])
            ? row.KeepingPoll(next[index])
            : next[index].KeepingPoll(row).KeepingPicture(row);

        // A row that says the same stays the one the reader holds, so that nothing is built for it.
        next[index] = MessageCopies.IsSame(taken, row) ? row : taken;

        return true;
    }

    private bool IsExpired(ChatMessageItem row) => row.ExpiresAtUtc is { } end && end <= _kept.Time.GetUtcNow();

    public bool TryGetRoomMessages(Guid roomId, out List<ChatMessageItem>? messages)
        => _roomMessages.TryGetValue(roomId, out messages);

    /// <summary>Puts a pushed or sent message into its place.</summary>
    /// <param name="roomId">The room.</param>
    /// <param name="message">The message.</param>
    /// <param name="keepMine">Keeps "mine" on reaction chips the server truncated.</param>
    /// <returns>The rows of the room, whether the message was not among them, and whether they hold a newer snapshot.</returns>
    public (List<ChatMessageItem> Rows, bool IsUnknown, bool IsStale) Put(Guid roomId, ChatMessageItem message, bool keepMine)
    {
        // The server's row, or a final refusal, takes the place of the one held here.
        if (!message.IsKept && message.ClientMessageId != Guid.Empty)
        {
            _kept.Arrived(message.ClientMessageId);
        }

        message = this.Dated(roomId, message);
        this.NoteRecalled([message]);
        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            list = [];
            _roomMessages[roomId] = list;
        }

        int existingIdx = list.FindIndex(m =>
            m.MessageId == message.MessageId
            || (message.ClientMessageId != Guid.Empty && m.ClientMessageId == message.ClientMessageId));

        // Edit/recall snapshots carry the message's change number; an older snapshot (late push, old delta page) must never overwrite a
        // newer one, so neither a recall nor a removed file is undone by a late push. A row without a number is this device's own
        // and may always take its place.
        bool isStale = existingIdx >= 0 && (message.ModSeq > 0 || message.ChangeSeq > 0) && RoomLoad.IsNewer(list[existingIdx], message);

        if (existingIdx >= 0)
        {
            message = message.KeepingPicture(list[existingIdx]);
        }

        if (existingIdx < 0)
        {
            // A change of a message that is not held: shown here it would stand beside rows it does not follow, and
            // the next older page would start below it. Paging brings it in its place.
            if (this.IsBelowClear(roomId, message))
            {
                // A late copy of a message the history no longer has.
            }
            else if (!this.IsOutsideHeld(roomId, message.RoomSeq))
            {
                InsertBySeq(list, message);
            }
            else
            {
                // A load on its way can have read the message before this change.
                foreach (RoomLoad load in _loads)
                {
                    if (load.RoomId == roomId)
                    {
                        load.Record(message);
                    }
                }
            }
        }
        else if (list[existingIdx].RoomSeq == 0 && message.RoomSeq > 0)
        {
            // An acked send replacing an unsequenced entry moves to its sequenced position.
            list.RemoveAt(existingIdx);
            InsertBySeq(list, message);
        }
        else if (!isStale)
        {
            list[existingIdx] = (keepMine ? KeepPreviousMineForTruncatedChips(list[existingIdx], message) : message)
                .KeepingPoll(list[existingIdx]);
        }

        this.Retrack(roomId);
        return (list, existingIdx < 0, isStale);
    }

    private bool IsOutsideHeld(Guid roomId, long roomSeq)
    {
        if (roomSeq == 0 || !_loadedRooms.Contains(roomId) || this.OldestSeq(roomId) is not { } oldest)
        {
            return false;
        }

        RoomCoverage? coverage = this.FindCoverage(roomId);
        if (coverage?.IsInGap(roomSeq) == true)
        {
            return true;
        }

        // A sequence of older provider history (negative) is next to the held rows when they reach the first one.
        return roomSeq < oldest && coverage?.ReachedStart != true && (roomSeq > 0 || oldest > 1);
    }

    /// <summary>Removes a message on this device only, held or not.</summary>
    /// <returns><see langword="false"/> when the room had no such row.</returns>
    public bool TryRemove(Guid roomId, Guid messageId, out List<ChatMessageItem>? list)
    {
        // Recorded also when the room holds no rows: a load on its way can still bring the message.
        foreach (RoomLoad load in _loads)
        {
            if (load.RoomId == roomId)
            {
                _ = load.Removed.Add(messageId);
            }
        }

        if (!_roomMessages.TryGetValue(roomId, out list))
        {
            return false;
        }

        _kept.Drop(messageId);
        bool removed = list.RemoveAll(m => m.MessageId == messageId) > 0;
        this.Retrack(roomId);
        return removed;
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
        older = this.Dated(roomId, older);

        for (int i = 0; i < older.Count; i++)
        {
            ChatMessageItem item = older[i];
            if (this.IsBelowClear(roomId, item))
            {
                // Asked for before the history was cleared.
                continue;
            }

            if (item.ClientMessageId != Guid.Empty && _kept.Contains(item.ClientMessageId))
            {
                // The original of a kept message, further back than the newest page: it takes the row's place.
                _kept.Arrived(item.ClientMessageId);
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

        this.Retrack(roomId);
        return added;
    }

    /// <summary>Shows a newer state of a held message's poll; false when nothing held changed.</summary>
    public bool UpdateMessagePoll(Guid roomId, Guid messageId, PollItem poll)
    {
        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            return false;
        }

        int index = list.FindIndex(m => m.MessageId == messageId);
        if (index < 0 || list[index] is not { Poll: { } held, IsRecalled: false } message)
        {
            return false;
        }

        PollItem merged = PollItem.Merge(held, poll)!;
        if (merged.Equals(held))
        {
            return false;
        }

        list[index] = message with { Poll = merged };
        return true;
    }

    /// <summary>Shows a newer state of a held message's platform poll; false when nothing held changed.</summary>
    public bool UpdateMessageChannelPoll(Guid roomId, Guid messageId, ChannelPollItem poll)
    {
        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            return false;
        }

        int index = list.FindIndex(m => m.MessageId == messageId);
        if (index < 0 || list[index] is not { ChannelPoll: { } held, IsRecalled: false } message)
        {
            return false;
        }

        ChannelPollItem merged = ChannelPollItem.Merge(held, poll)!;
        if (merged.Equals(held))
        {
            return false;
        }

        list[index] = message with { ChannelPoll = merged };
        return true;
    }

    /// <summary>Whether a held friend request card of the room is not closed yet.</summary>
    public bool HasOpenFriendInvite(Guid roomId)
        => _roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list)
            && list.Exists(static m => m is { FriendInvite.IsClosed: false, IsRecalled: false });

    /// <summary>Shows a newer state of a held message's friend request card; false when nothing held changed.</summary>
    public bool UpdateMessageFriendInvite(Guid roomId, Guid messageId, ChannelFriendInviteItem invite)
    {
        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            return false;
        }

        int index = list.FindIndex(m => m.MessageId == messageId);
        if (index < 0 || list[index] is not { FriendInvite: { } held, IsRecalled: false } message)
        {
            return false;
        }

        ChannelFriendInviteItem merged = ChannelFriendInviteItem.Merge(held, invite)!;
        if (merged.Equals(held))
        {
            return false;
        }

        list[index] = message with { FriendInvite = merged };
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

    private List<ChatMessageItem> RowsOf(Guid roomId)
    {
        if (!_roomMessages.TryGetValue(roomId, out List<ChatMessageItem>? list))
        {
            _roomMessages[roomId] = list = [];
        }

        return list;
    }

    // A kept message of a disappearing room leaves the rows when it expires.
    private void DropExpiredKept()
    {
        foreach (KeptMessage entry in _kept.Expired())
        {
            Guid clientMessageId = entry.Message.ClientMessageId;
            if (_roomMessages.TryGetValue(entry.Message.RoomId, out List<ChatMessageItem>? list))
            {
                _untold.AddRange(list.Where(m => m.IsKept && m.ClientMessageId == clientMessageId));
                _ = list.RemoveAll(m => m.IsKept && m.ClientMessageId == clientMessageId);
            }

            _kept.Drop(clientMessageId);
            this.Retrack(entry.Message.RoomId);
        }
    }
}
