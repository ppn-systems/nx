// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// The rooms of one scope: what changed while a list was loading, preferences, mutes, read state and the last message
/// shown for each. It knows nothing of timelines; a caller says what a message was to its room.
/// </summary>
internal sealed class RoomList : IRoomMuteStore
{
    private readonly List<ConversationRoomItem> _rooms = [];

    // The journal of the load that is running; RoomListLoads lets only one run at a time.
    private readonly List<RoomReload> _reloads = [];

    // Per room, the sequences a loaded list brought that were not known before: it counts them, so a push of one
    // afterwards does not. Of a customer conversation the list counts everything up to its head.
    private readonly Dictionary<Guid, (long After, long Through)> _countedByList = [];

    // Of the messages the running loads journalled, those no customer wrote: whether they count depends on the section
    // of the room, which only the loaded list is sure to know.
    private readonly HashSet<(Guid RoomId, long Seq)> _notFromCustomer = [];

    private LocalizationService? _previewText;

    public IReadOnlyList<ConversationRoomItem> Rooms => _rooms;

    /// <summary>Puts the current names into a room's preview and title; applied to every row that comes in.</summary>
    public Func<ConversationRoomItem, ConversationRoomItem>? Name { get; set; }

    /// <summary>
    /// Names changed: renames the previews and titles, and returns the rooms that changed. A name is not news of the room, so a
    /// running load is not told: what it brings is named when it replaces these rows.
    /// </summary>
    public IReadOnlyList<Guid> RenameSenders()
    {
        List<Guid> changed = [];
        for (int i = 0; i < _rooms.Count; i++)
        {
            ConversationRoomItem next = this.Named(_rooms[i]);
            if (!ReferenceEquals(next, _rooms[i]))
            {
                _rooms[i] = next;
                changed.Add(next.RoomId);
            }
        }

        return changed;
    }

    private ConversationRoomItem Named(ConversationRoomItem room) => this.Name?.Invoke(room) ?? room;

    /// <summary>Raised for each room that left the list: removed, or missing from the list that replaced it.</summary>
    public event Action<Guid>? Gone;

    /// <summary>Raised for each overseen row that left the list, or that a member's own row took the place of.</summary>
    public event Action<Guid>? OverseenGone;

    public void Replace(IReadOnlyList<ConversationRoomItem> rooms)
    {
        if (!ReferenceEquals(rooms, _rooms))
        {
            HashSet<Guid> gone = [.. _rooms.Select(static r => r.RoomId)];
            HashSet<Guid> overseen = [.. _rooms.Where(static r => r.IsOverseeReadOnly).Select(static r => r.RoomId)];
            _rooms.Clear();
            for (int i = 0; i < rooms.Count; i++)
            {
                _rooms.Add(this.Named(rooms[i]));
                _ = gone.Remove(rooms[i].RoomId);
                if (rooms[i].IsOverseeReadOnly)
                {
                    _ = overseen.Remove(rooms[i].RoomId);
                }
            }

            foreach (Guid roomId in overseen)
            {
                this.OverseenGone?.Invoke(roomId);
            }

            foreach (Guid roomId in gone)
            {
                this.Gone?.Invoke(roomId);
            }
        }
    }

    /// <summary>Taken before a load of the room list and handed to <see cref="Reconcile"/> with its result.</summary>
    public RoomReload BeginReload()
    {
        RoomReload reload = new(this);
        if (_reloads.Count == 0)
        {
            _notFromCustomer.Clear();
        }

        for (int i = 0; i < _rooms.Count; i++)
        {
            reload.Start[_rooms[i].RoomId] = (_rooms[i].LastSeq, _rooms[i].LastReadSeq);
        }

        _reloads.Add(reload);
        return reload;
    }

    public void EndReload(RoomReload reload) => _ = _reloads.Remove(reload);

    /// <summary>Applies to the loaded <paramref name="rooms"/> what happened since <paramref name="reload"/> began.</summary>
    public IReadOnlyList<ConversationRoomItem> Reconcile(IReadOnlyList<ConversationRoomItem> rooms, RoomReload reload)
    {
        ArgumentNullException.ThrowIfNull(reload);
        reload.Dispose();
        List<ConversationRoomItem> result = new(rooms.Count);
        HashSet<Guid> listed = [];
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem loaded = rooms[i];
            _ = listed.Add(loaded.RoomId);
            if (!reload.Rooms.TryGetValue(loaded.RoomId, out RoomNews? news) && IsBehind(reload, loaded))
            {
                // Nothing happened meanwhile, but the list is behind what was known: it is compared all the same.
                news = new RoomNews();
            }

            // Whether the member is a friend is the client's own fact; no list carries it.
            ConversationRoomItem next = this.FindRoom(loaded.RoomId) is { IsStranger: true } ? loaded with { IsStranger = true } : loaded;
            if (news is null)
            {
                this.NoteCounted(reload, next);
                result.Add(next);
            }
            else if (!news.IsRemoved)
            {
                result.Add(this.Combine(reload, next, news));
            }
        }

        foreach ((Guid roomId, RoomNews news) in reload.Rooms)
        {
            if (news.IsPresent && !listed.Contains(roomId) && this.FindRoom(roomId) is { } added)
            {
                result.Add(added);
            }
        }

        return result;
    }

    // Behind what was known when it was asked for, as a stored list is: by its head, or by how far the room was read.
    private static bool IsBehind(RoomReload reload, ConversationRoomItem list)
        => reload.Start.TryGetValue(list.RoomId, out (long Seq, long ReadSeq) known)
            && (known.Seq > list.LastSeq || (known.Seq == list.LastSeq && known.ReadSeq > list.LastReadSeq));

    private void NoteCounted(RoomReload reload, ConversationRoomItem loaded)
    {
        // Of a room that was not known only the head is certain: an older one may be a late delivery, which counts.
        long known = loaded.Section == WorkspaceSection.Omnichannel ? 0
            : reload.Start.TryGetValue(loaded.RoomId, out (long Seq, long ReadSeq) start) ? start.Seq : loaded.LastSeq - 1;
        if (loaded.LastSeq > known)
        {
            _countedByList[loaded.RoomId] = (known, loaded.LastSeq);
        }
    }

    private ConversationRoomItem Combine(RoomReload reload, ConversationRoomItem loaded, RoomNews news)
    {
        ConversationRoomItem? cached = this.FindRoom(loaded.RoomId);
        ConversationRoomItem room = loaded;
        if (news.Preferences is { } preferences)
        {
            room = WithPreferences(room, preferences);
        }

        if (cached is not null)
        {
            room = RoomFacts.Take(news.IsSynced ? WithRoomFacts(room, cached) : room, cached, news.Changed);
        }

        // The counts start from the newest numbers the server computed: the list's, or a conversation pushed after it.
        ConversationRoomItem counted = news.Pushed is { } pushed && pushed.LastSeq >= loaded.LastSeq ? pushed : loaded;

        // A pushed customer conversation carries no count of the server: its head says nothing about what was counted.
        bool isCustomer = loaded.Section == WorkspaceSection.Omnichannel;
        ConversationRoomItem tally = isCustomer ? loaded : counted;
        if (cached is not null && IsBehind(reload, tally))
        {
            return WithLastMessageOf(room, cached) with
            {
                LastSeq = cached.LastSeq,
                LastReadSeq = Math.Max(cached.LastReadSeq, counted.LastReadSeq),
                UnreadCount = cached.UnreadCount,
                MentionCount = cached.MentionCount,
            };
        }

        this.NoteCounted(reload, tally);
        long head = Math.Max(counted.LastSeq, news.Head);
        long read = Math.Max(Math.Max(counted.LastReadSeq, tally.LastReadSeq), news.ReadSeq);

        // The server's count goes up to its own head; only messages beyond that head, and not read since, are added.
        long from = Math.Max(tally.LastSeq, read);
        int newer = 0;
        int newerMentions = 0;
        foreach ((long seq, bool isMention) in news.Counted)
        {
            if ((seq == 0 || seq > from) && !(isCustomer && _notFromCustomer.Contains((loaded.RoomId, seq))))
            {
                newer++;
                newerMentions += isMention ? 1 : 0;
            }
        }

        bool readFurther = read > tally.LastReadSeq;
        bool readAll = read >= tally.LastSeq;
        int unread = !readFurther
            ? tally.UnreadCount
            : readAll ? 0 : (int)Math.Min(tally.UnreadCount, tally.LastSeq - read);
        int mentions = (readFurther && readAll ? 0 : tally.MentionCount) + newerMentions;
        if (news.ReadState is { } state && state.Seq >= tally.LastReadSeq)
        {
            mentions = state.Mentions;
            for (int i = state.CountedBefore; i < news.Counted.Count; i++)
            {
                mentions += news.Counted[i].IsMention && news.Counted[i].Seq > state.Seq ? 1 : 0;
            }
        }

        // A conversation pushed beyond the list, with nothing read since, holds the session's count: it is not lowered.
        int total = isCustomer && counted.LastSeq > tally.LastSeq && read <= counted.LastReadSeq
            ? Math.Max(unread + newer, counted.UnreadCount)
            : unread + newer;

        room = WithLastMessageOf(room, counted) with
        {
            LastSeq = head,
            LastReadSeq = read,
            UnreadCount = total,
            MentionCount = mentions,
        };

        // The pushed message wins when it is beyond everything the list knows, or is a newer snapshot of the very message
        // the list shows (edited or recalled after the list's last message was sent).
        if (news.PreviewSeq is not { } previewSeq || (previewSeq < counted.LastSeq && previewSeq != counted.LastMessageSeq))
        {
            return room;
        }

        if (news.Preview is { } message && _previewText is { } loc)
        {
            return WithLastMessage(room, message, loc);
        }

        return cached is null ? room : WithLastMessageOf(room, cached);
    }

    private static ConversationRoomItem WithLastMessageOf(ConversationRoomItem room, ConversationRoomItem source)
        => room with
        {
            LastMessageSeq = source.LastMessageSeq,
            LastMessageExpiresAtUtc = source.LastMessageExpiresAtUtc,
            LastMessageSenderId = source.LastMessageSenderId,
            IsLastMessageSenderErased = source.IsLastMessageSenderErased,
            LastMessagePreview = source.LastMessagePreview,
            IsLastMessageFileRemoved = source.IsLastMessageFileRemoved,
            LastMessageSenderPrefix = source.LastMessageSenderPrefix,
            LastActivityAtUtc = source.LastActivityAtUtc,
        };

    // Writes a room and tells the running loads which of its facts changed.
    private void Write(int index, ConversationRoomItem next)
    {
        ConversationRoomItem current = _rooms[index];
        _rooms[index] = next;
        if (_reloads.Count == 0)
        {
            return;
        }

        ulong changed = RoomFacts.Changed(current, next);
        for (int i = 0; i < _reloads.Count; i++)
        {
            RoomNews news = _reloads[i].For(next.RoomId);
            news.Changed |= changed;
            if (next.LastReadSeq > current.LastReadSeq)
            {
                news.ReadSeq = Math.Max(news.ReadSeq, next.LastReadSeq);
            }
        }
    }

    /// <summary>
    /// Takes the internal rooms of a pushed sync: an unknown room is added, a known one gets the new name, topic,
    /// type and policy. Returns only those, so nothing else is redrawn.
    /// </summary>
    public IReadOnlyList<(ConversationRoomItem? Before, ConversationRoomItem After)> ApplySyncedRooms(IReadOnlyList<ConversationRoomItem> fresh)
    {
        List<(ConversationRoomItem?, ConversationRoomItem)> changed = [];
        for (int i = 0; i < fresh.Count; i++)
        {
            ConversationRoomItem next = fresh[i];
            if (next.Section != WorkspaceSection.InternalChat)
            {
                continue;
            }

            for (int j = 0; j < _reloads.Count; j++)
            {
                RoomNews news = _reloads[j].For(next.RoomId);
                news.IsSynced = true;
                news.IsPresent = true;
                news.IsRemoved = false;
            }

            int idx = _rooms.FindIndex(r => r.RoomId == next.RoomId);
            if (idx < 0)
            {
                next = this.Named(next);
                _rooms.Add(next);
                changed.Add((null, next));
                continue;
            }

            ConversationRoomItem current = _rooms[idx];
            // Named before the comparison: the pushed row carries the stand-in title again.
            ConversationRoomItem updated = this.Named(WithRoomFacts(current, next));
            if (updated != current)
            {
                this.Write(idx, updated);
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
            IsClosed = facts.IsClosed,
        };

    /// <summary>
    /// Takes the server's preview and counts of a room whose history the member hid or cleared elsewhere. A list
    /// behind a message pushed since changes nothing.
    /// </summary>
    public bool ApplyHistoryFacts(ConversationRoomItem facts)
    {
        int idx = _rooms.FindIndex(r => r.RoomId == facts.RoomId);
        if (idx < 0 || facts.LastSeq < _rooms[idx].LastSeq)
        {
            return false;
        }

        ConversationRoomItem current = _rooms[idx];
        // An answer asked for before the room was read here counts what has been read since.
        bool countsOlder = facts.LastReadSeq < current.LastReadSeq;
        ConversationRoomItem updated = WithLastMessageOf(current, this.Named(facts)) with
        {
            LastSeq = facts.LastSeq,
            LastReadSeq = Math.Max(current.LastReadSeq, facts.LastReadSeq),
            UnreadCount = countsOlder ? current.UnreadCount : facts.UnreadCount,
            MentionCount = countsOlder ? current.MentionCount : facts.MentionCount,
        };
        if (updated == current)
        {
            return false;
        }

        this.Write(idx, updated);
        return true;
    }

    public void InsertRoom(int index, ConversationRoomItem room)
    {
        for (int i = 0; i < _reloads.Count; i++)
        {
            RoomNews news = _reloads[i].For(room.RoomId);
            news.IsPresent = true;
            news.IsRemoved = false;
        }

        _rooms.Insert(index, this.Named(this.AtNewestKnownTime(room)));
    }

    // An internal room opened or created here carries this device's clock, which must not order it against rooms with
    // server times: it goes on top by the newest of those. The next list brings its own time. An overseen room keeps the
    // time it was listed with, which orders the listing, and is not one of the rooms with server times.
    private ConversationRoomItem AtNewestKnownTime(ConversationRoomItem room)
    {
        if (room.Section != WorkspaceSection.InternalChat || room.IsOverseeReadOnly)
        {
            return room;
        }

        DateTimeOffset? newest = null;
        for (int i = 0; i < _rooms.Count; i++)
        {
            if (_rooms[i] is { Section: WorkspaceSection.InternalChat, IsOverseeReadOnly: false }
                && (newest is null || _rooms[i].LastActivityAtUtc > newest))
            {
                newest = _rooms[i].LastActivityAtUtc;
            }
        }

        // A millisecond, the step the local store sorts by.
        return newest is { } at ? room with { LastActivityAtUtc = at.AddMilliseconds(1) } : room;
    }

    public ConversationRoomItem? FindRoom(Guid roomId) => _rooms.Find(r => r.RoomId == roomId);

    public void UpdateRoom(ConversationRoomItem updated)
    {
        int idx = _rooms.FindIndex(r => r.RoomId == updated.RoomId);
        if (idx >= 0)
        {
            this.Write(idx, updated);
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
            if (next.Section != WorkspaceSection.InternalChat)
            {
                continue;
            }

            if (!index.TryGetValue(next.RoomId, out int idx))
            {
                for (int j = 0; j < _reloads.Count; j++)
                {
                    _reloads[j].For(next.RoomId).Preferences = next;
                }

                continue;
            }

            ConversationRoomItem current = _rooms[idx];
            if (current.IsPinned != next.IsPinned || current.IsMuted != next.IsMuted || current.MutedUntilUtc != next.MutedUntilUtc
                || current.NotifyLevel != next.NotifyLevel || current.IsHidden != next.IsHidden || current.IsSharingBlocked != next.IsSharingBlocked)
            {
                this.Write(idx, WithPreferences(current, next));
                changed = true;
            }
        }

        return changed;
    }

    private static ConversationRoomItem WithPreferences(ConversationRoomItem room, ConversationRoomItem next)
        => room with { IsPinned = next.IsPinned, IsMuted = next.IsMuted, MutedUntilUtc = next.MutedUntilUtc, NotifyLevel = next.NotifyLevel, IsHidden = next.IsHidden, IsSharingBlocked = next.IsSharingBlocked };

    /// <inheritdoc />
    /// <remarks>Also drops the preview of a disappearing message whose time has passed: one timer serves both.</remarks>
    public bool ExpireMutes(DateTimeOffset nowUtc)
    {
        bool changed = false;
        for (int i = 0; i < _rooms.Count; i++)
        {
            if (_rooms[i] is { IsMuted: true, MutedUntilUtc: { } until } room && !RoomMuteState.IsIndefinite(until) && until <= nowUtc)
            {
                this.Write(i, room with { IsMuted = false });
                changed = true;
            }

            if (_rooms[i] is { LastMessageExpiresAtUtc: { } end } shown && end <= nowUtc)
            {
                // Direct, as a removed row is: a load that is running brings the server's own answer.
                _rooms[i] = WithoutPreview(shown);
                changed = true;
            }
        }

        return changed;
    }

    /// <inheritdoc />
    public DateTimeOffset? NextMuteExpiry()
    {
        DateTimeOffset? earliest = null;
        for (int i = 0; i < _rooms.Count; i++)
        {
            if (_rooms[i] is { IsMuted: true, MutedUntilUtc: { } until } && !RoomMuteState.IsIndefinite(until) && (earliest is null || until < earliest))
            {
                earliest = until;
            }

            if (_rooms[i].LastMessageExpiresAtUtc is { } end && (earliest is null || end < earliest))
            {
                earliest = end;
            }
        }

        return earliest;
    }

    public void UpsertRoom(ConversationRoomItem room)
    {
        if (this.FindRoom(room.RoomId) is not { } current)
        {
            this.InsertRoom(0, room);

            // A customer conversation that arrives with a waiting customer has counted up to its head.
            if (room is { Section: WorkspaceSection.Omnichannel, UnreadCount: > 0 })
            {
                _countedByList[room.RoomId] = (0, room.LastSeq);
            }

            return;
        }

        bool newCounts = room.LastSeq != current.LastSeq || room.LastReadSeq != current.LastReadSeq
            || room.UnreadCount != current.UnreadCount || room.MentionCount != current.MentionCount;
        bool newPreview = room.LastMessagePreview != current.LastMessagePreview || room.LastActivityAtUtc != current.LastActivityAtUtc;
        this.UpdateRoom(room);
        for (int i = 0; i < _reloads.Count; i++)
        {
            RoomNews news = _reloads[i].For(room.RoomId);
            if (newCounts)
            {
                news.Pushed = room;
            }

            if (newPreview)
            {
                news.Preview = null;
                news.PreviewSeq = room.LastSeq;
            }
        }
    }

    public void Remove(Guid roomId)
    {
        for (int i = 0; i < _reloads.Count; i++)
        {
            _reloads[i].Rooms[roomId] = new RoomNews { IsRemoved = true };
        }

        _ = _countedByList.Remove(roomId);
        bool overseen = this.FindRoom(roomId) is { IsOverseeReadOnly: true };
        _ = _rooms.RemoveAll(r => r.RoomId == roomId);
        if (overseen)
        {
            this.OverseenGone?.Invoke(roomId);
        }

        this.Gone?.Invoke(roomId);
    }

    public bool UpdateRoomReadState(Guid roomId, long lastReadSeq, int mentionCount)
    {
        for (int i = 0; i < _reloads.Count; i++)
        {
            RoomNews news = _reloads[i].For(roomId);
            news.ReadSeq = Math.Max(news.ReadSeq, lastReadSeq);
            news.ReadState = (lastReadSeq, mentionCount, news.Counted.Count);
        }

        int idx = _rooms.FindIndex(r => r.RoomId == roomId);
        if (idx < 0)
        {
            return false;
        }

        ConversationRoomItem r = _rooms[idx];
        this.Write(idx, r with
        {
            LastReadSeq = Math.Max(r.LastReadSeq, lastReadSeq),
            UnreadCount = lastReadSeq >= r.LastSeq ? 0 : r.UnreadCount,
            MentionCount = mentionCount,
        });
        return true;
    }

    /// <summary>
    /// Counts and previews a message that was put into a timeline.
    /// </summary>
    /// <param name="roomId">The room.</param>
    /// <param name="message">The message.</param>
    /// <param name="isUnknown">The timeline did not hold it.</param>
    /// <param name="isStale">The timeline holds a newer snapshot of it.</param>
    /// <param name="repliesToMyMessage">It quotes a message of mine.</param>
    /// <param name="activeRoomId">The open room.</param>
    /// <param name="isAtBottom">The reader is at the newest message.</param>
    /// <param name="loc">The strings of the preview.</param>
    public (bool IsNewMessage, string RoomTitle, bool IsNotificationSuppressed) ApplyMessage(
        Guid roomId,
        ChatMessageItem message,
        bool isUnknown,
        bool isStale,
        bool repliesToMyMessage,
        Guid activeRoomId,
        bool isAtBottom,
        LocalizationService loc)
    {
        int roomIdx = _rooms.FindIndex(r => r.RoomId == roomId);
        _previewText = loc;

        // A snapshot of an unknown message is "genuinely new" when it lies beyond the room head, or is still in its creation state (a message's
        // ModSeq equals its RoomSeq until something mutates it), which covers out-of-order delivery. An edit, recall or reaction push of an
        // older message that was never cached is still inserted by sequence, but never raises unread or a notification candidate.
        // A negative RoomSeq is older history prepended on demand (never new): it raises nothing, whatever its ModSeq is.
        // A row whose file an administrator removed is an old one that changed.
        bool isGenuinelyNew = isUnknown
            && message.RemovedFile == RemovedFileKind.None
            && message.RoomSeq >= 0
            && (roomIdx < 0 || message.RoomSeq == 0 || message.RoomSeq > _rooms[roomIdx].LastSeq || message.ModSeq <= message.RoomSeq);

        bool isSeen = activeRoomId == roomId && isAtBottom;
        long previousSeq = roomIdx >= 0 ? _rooms[roomIdx].LastSeq : 0;
        long shownSeq = roomIdx >= 0 ? _rooms[roomIdx].LastMessageSeq : 0;
        for (int i = 0; i < _reloads.Count; i++)
        {
            RoomNews news = _reloads[i].For(roomId);
            news.Head = Math.Max(news.Head, message.RoomSeq);
            if (isSeen)
            {
                news.ReadSeq = Math.Max(news.ReadSeq, message.RoomSeq);
            }

            if (isGenuinelyNew && !message.IsSystem && !message.IsMine && !isSeen)
            {
                news.Counted.Add((message.RoomSeq, message.MentionsMe && (message.RoomSeq == 0 || message.RoomSeq > previousSeq)));
                if (!message.IsFromCustomer)
                {
                    _ = _notFromCustomer.Add((roomId, message.RoomSeq));
                }
            }

            bool isNewest = message.RoomSeq == 0
                || (message.RoomSeq > 0 && (message.RoomSeq >= previousSeq || IsAtOrAfter(message.RoomSeq, shownSeq))
                    && (news.PreviewSeq is null or long.MaxValue || message.RoomSeq >= news.PreviewSeq));
            if (isNewest && !isStale && !message.IsSystem)
            {
                news.Preview = message;
                news.PreviewSeq = message.RoomSeq == 0 ? long.MaxValue : message.RoomSeq;
            }
        }

        string roomTitle = string.Empty;
        // A room event advances the sequence and nothing else, as the server counts it: no unread or preview. Only a due
        // reminder notifies, and only in a room the list holds.
        bool isSuppressed = message.IsSystem;
        if (roomIdx >= 0)
        {
            ConversationRoomItem room = _rooms[roomIdx];
            roomTitle = room.Title;
            isSuppressed = !IncomingNotificationPolicy.ShouldNotify(room, message, repliesToMyMessage);
            bool isInLoadedList = _countedByList.TryGetValue(roomId, out (long After, long Through) range)
                && message.RoomSeq > range.After && message.RoomSeq <= range.Through;
            // A customer's message pushed after the conversation was read up to it must not count again.
            bool isAlreadyRead = room.Section == WorkspaceSection.Omnichannel && message.RoomSeq > 0 && message.RoomSeq <= room.LastReadSeq;
            bool incrementUnread = isGenuinelyNew && message.RaisesUnread(room.Section) && !isInLoadedList && !isAlreadyRead && !isSeen;

            // A live mention of me bumps the badge once; a delta replay of history (RoomSeq <= LastSeq) never does. Muted rooms still count.
            bool incrementMention = incrementUnread && message.MentionsMe && message.RoomSeq > room.LastSeq;

            // Pushes can arrive out of RoomSeq order: an older message must not regress the preview.
            // The head also moves with edits and reactions, so the shown message's own sequence decides where it is known.
            bool isLatest = message.RoomSeq == 0 || (message.RoomSeq > 0 && (message.RoomSeq >= room.LastSeq || IsAtOrAfter(message.RoomSeq, room.LastMessageSeq)));
            ConversationRoomItem updated = room with
            {
                LastSeq = Math.Max(room.LastSeq, message.RoomSeq),
                LastReadSeq = isSeen ? Math.Max(room.LastReadSeq, message.RoomSeq) : room.LastReadSeq,
                UnreadCount = incrementUnread ? room.UnreadCount + 1 : room.UnreadCount,
                MentionCount = incrementMention ? room.MentionCount + 1 : room.MentionCount,
            };
            this.Write(roomIdx, isLatest && !isStale && !message.IsSystem ? WithLastMessage(updated, message, loc) : updated);
        }

        return (isGenuinelyNew, roomTitle, isSuppressed);
    }

    private static bool IsAtOrAfter(long seq, long shownSeq) => shownSeq > 0 && seq >= shownSeq;

    /// <summary>Previews the newest row left in a room after one was removed; <see langword="null"/> when none is left.</summary>
    public void ShowLastMessage(Guid roomId, long removedSeq, ChatMessageItem? last, LocalizationService loc)
    {
        // A list asked for before the removal may still preview the removed row. One that is ahead of it, or a row the
        // server never had, leaves the list's preview as the newer one.
        for (int i = 0; i < _reloads.Count && removedSeq > 0; i++)
        {
            RoomNews news = _reloads[i].For(roomId);
            if (removedSeq >= (news.PreviewSeq ?? 0))
            {
                news.Preview = null;
                news.PreviewSeq = removedSeq;
            }
        }

        int roomIdx = _rooms.FindIndex(r => r.RoomId == roomId);
        if (roomIdx >= 0)
        {
            ConversationRoomItem room = _rooms[roomIdx];
            _rooms[roomIdx] = last is not null
                ? WithLastMessage(room, last, loc)
                : WithoutPreview(room) with { LastMessageSeq = 0 };
        }
    }

    private static ConversationRoomItem WithoutPreview(ConversationRoomItem room)
        => room with
        {
            LastMessageSenderId = Guid.Empty,
            IsLastMessageSenderErased = false,
            LastMessageSenderPrefix = string.Empty,
            LastMessagePreview = string.Empty,
            IsLastMessageFileRemoved = false,
            LastMessageExpiresAtUtc = null,
        };

    // A row this device made carries no expiry: the room's setting gives it, as for a message kept here.
    private static DateTimeOffset? ExpiryOf(ConversationRoomItem room, ChatMessageItem last)
    {
        if (last.ExpiresAtUtc is { } told)
        {
            return told;
        }

        if (last.RoomSeq > 0 && last.RoomSeq == room.LastMessageSeq)
        {
            return room.LastMessageExpiresAtUtc;
        }

        return last.DeliveryState == MessageDeliveryState.Sent && room.DisappearingSeconds > 0
            ? last.CreatedAtUtc.AddSeconds(room.DisappearingSeconds)
            : null;
    }

    // Sent from the phone or another app: a preview names no sender for it.
    private static bool IsFromNoMember(ChatMessageItem message)
        => !message.IsMine && !message.IsFromCustomer && message.SenderId == Guid.Empty;

    // An internal room previews a pushed message as a loaded list does; a customer conversation keeps its own rules.
    private static ConversationRoomItem WithLastMessage(ConversationRoomItem room, ChatMessageItem last, LocalizationService loc)
    {
        if (room.Section != WorkspaceSection.InternalChat)
        {
            return room with
            {
                LastMessageSenderPrefix = last.IsInternalNote
                    ? loc.Get("PreviewInternalNotePrefix")
                    : IsFromNoMember(last) ? string.Empty : RoomPreviewText.SenderPrefix(last.IsMine, last.SenderName, loc),
                LastMessagePreview = last.IsRecalled ? loc.Get("MessageRecalledShort") : MessageBodyDisplay.Resolve(last.Body, room.ExternalChannel, loc),
                IsLastMessageFileRemoved = false,
                LastActivityAtUtc = last.CreatedAtUtc,
            };
        }

        LastMessageAttachmentKind attachment = RoomPreviewText.AttachmentKindOf(last);
        return room with
        {
            LastMessageSeq = last.RoomSeq,
            LastMessageExpiresAtUtc = ExpiryOf(room, last),
            LastMessageSenderId = last.SenderId,
            IsLastMessageSenderErased = last.IsSenderErased,
            LastMessageSenderPrefix = RoomPreviewText.SenderPrefix(last.IsMine, last.SenderName, loc),
            IsLastMessageFileRemoved = last.RemovedFile != RemovedFileKind.None,
            LastMessagePreview = RoomPreviewText.Body(last.IsRecalled, last.Body, attachment, room.ExternalChannel, loc),
            // A message the server has not numbered is timed by this device's clock, which must not order rooms.
            LastActivityAtUtc = last.RoomSeq > 0 ? last.CreatedAtUtc : room.LastActivityAtUtc,
        };
    }
}
