// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// The rooms of one scope: what pushes changed since a revision, preferences, mutes, read state and the last message
/// shown for each. It knows nothing of timelines; a caller says what a message was to its room.
/// </summary>
internal sealed class RoomList : IRoomMuteStore
{
    private readonly List<ConversationRoomItem> _rooms = [];

    // What pushes changed, by revision, so that a reload that started earlier cannot undo it. A null room is a removal.
    private readonly Dictionary<Guid, (long Revision, ConversationRoomItem? Room)> _pushed = [];

    // Rooms the member added here (created or opened), which a reload that started earlier does not list yet.
    private readonly Dictionary<Guid, long> _added = [];

    /// <summary>Taken before a reload of the room list and handed to <see cref="Reconcile"/> with its result.</summary>
    public long Revision { get; private set; }

    public IReadOnlyList<ConversationRoomItem> Rooms => _rooms;

    public void Replace(IReadOnlyList<ConversationRoomItem> rooms)
    {
        if (!ReferenceEquals(rooms, _rooms))
        {
            _rooms.Clear();
            _rooms.AddRange(rooms);
        }
    }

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

    public void Remove(Guid roomId)
    {
        _pushed[roomId] = (++this.Revision, null);
        _ = _added.Remove(roomId);
        _ = _rooms.RemoveAll(r => r.RoomId == roomId);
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

        // A snapshot of an unknown message is "genuinely new" when it lies beyond the room head, or is still in its creation state (a message's
        // ModSeq equals its RoomSeq until something mutates it), which covers out-of-order delivery. An edit, recall or reaction push of an
        // older message that was never cached is still inserted by sequence, but never raises unread or a notification candidate.
        // A negative RoomSeq is older history prepended on demand (never new): it raises nothing, whatever its ModSeq is.
        bool isGenuinelyNew = isUnknown
            && message.RoomSeq >= 0
            && (roomIdx < 0 || message.RoomSeq == 0 || message.RoomSeq > _rooms[roomIdx].LastSeq || message.ModSeq <= message.RoomSeq);

        string roomTitle = string.Empty;
        bool isSuppressed = false;
        if (roomIdx >= 0)
        {
            ConversationRoomItem room = _rooms[roomIdx];
            roomTitle = room.Title;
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
            _rooms[roomIdx] = isLatest && !isStale ? WithLastMessage(updated, message, loc) : updated;
        }

        return (isGenuinelyNew, roomTitle, isSuppressed);
    }

    /// <summary>Previews the newest row left in a room after one was removed; <see langword="null"/> when none is left.</summary>
    public void ShowLastMessage(Guid roomId, ChatMessageItem? last, LocalizationService loc)
    {
        int roomIdx = _rooms.FindIndex(r => r.RoomId == roomId);
        if (roomIdx >= 0)
        {
            ConversationRoomItem room = _rooms[roomIdx];
            _rooms[roomIdx] = last is not null
                ? WithLastMessage(room, last, loc)
                : room with
                {
                    LastMessageSenderPrefix = string.Empty,
                    LastMessagePreview = string.Empty,
                };
        }
    }

    private static ConversationRoomItem WithLastMessage(ConversationRoomItem room, ChatMessageItem last, LocalizationService loc)
        => room with
        {
            LastMessageSenderPrefix = last.IsInternalNote
                ? loc.Get("PreviewInternalNotePrefix")
                : (last.IsMine ? loc.Get("PreviewSelfPrefix") : last.SenderName + ": "),
            LastMessagePreview = last.IsRecalled ? loc.Get("MessageRecalledShort") : MessageBodyDisplay.Resolve(last.Body, room.ExternalChannel, loc),
            LastActivityAtUtc = last.CreatedAtUtc,
        };
}
