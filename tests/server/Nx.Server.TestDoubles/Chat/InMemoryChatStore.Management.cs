// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles.Chat;

public sealed partial class InMemoryChatStore
{
    private readonly Dictionary<(OrganizationId OrganizationId, BoardItemId ItemId), RoomBoardItemRecord> _boardItems = [];
    private readonly HashSet<(OrganizationId OrganizationId, BoardItemId ItemId)> _firedReminders = [];

    public Task<IReadOnlyList<RoomMemberSummaryRecord>> ListRoomMemberSummariesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<RoomMemberSummaryRecord> result =
            [
                .. _members.Values
                    .Where(m => m.OrganizationId == organizationId && m.RoomId == roomId)
                    .OrderByDescending(static m => m.Role)
                    .Select(static m => new RoomMemberSummaryRecord
                    {
                        MemberId = m.MemberId,
                        DisplayName = m.MemberId.Value.ToString("N")[..6],
                        Role = m.Role,
                        JoinedAt = m.JoinedAt,
                    }),
            ];
            return Task.FromResult<IReadOnlyList<RoomMemberSummaryRecord>>(result);
        }
    }

    public Task<(bool Removed, RoomInvitationId CancelledInvitationId)> RemoveRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId targetMemberId,
        CancellationToken ct = default)
        => this.LeaveRoomAsync(organizationId, roomId, targetMemberId, ct);

    public Task<bool> SetRoomMemberRoleAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_members.TryGetValue((organizationId, roomId, targetMemberId), out RoomMemberRecord? existing))
            {
                return Task.FromResult(false);
            }

            _members[(organizationId, roomId, targetMemberId)] = existing with { Role = role };
            return Task.FromResult(true);
        }
    }

    public Task<(OpStatus Status, RoomRecord? Room)> UpdateRoomProfileAsync(
        OrganizationId organizationId,
        RoomId roomId,
        string name,
        string? topic,
        StorageObjectId? avatarObjectId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) || room.ArchivedAt is not null || room.ClosedAt is not null)
            {
                return Task.FromResult<(OpStatus, RoomRecord?)>((OpStatus.NotFound, null));
            }

            RoomRecord updated = room with
            {
                Name = name,
                Topic = topic,
                AvatarObjectId = avatarObjectId ?? room.AvatarObjectId,
                MetadataVersion = room.MetadataVersion + 1,
            };
            _rooms[(organizationId, roomId)] = updated;
            return Task.FromResult<(OpStatus, RoomRecord?)>((OpStatus.Ok, updated));
        }
    }

    public Task<RoomRecord?> SetRoomSharingBlockedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        bool isBlocked,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) || room.ArchivedAt is not null || room.ClosedAt is not null)
            {
                return Task.FromResult<RoomRecord?>(null);
            }

            RoomRecord updated = room with { IsSharingBlocked = isBlocked, MetadataVersion = room.MetadataVersion + 1 };
            _rooms[(organizationId, roomId)] = updated;
            return Task.FromResult<RoomRecord?>(updated);
        }
    }

    public Task<RoomRecord?> UpdateRoomManagementAsync(
        OrganizationId organizationId,
        RoomId roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) || room.ArchivedAt is not null || room.ClosedAt is not null)
            {
                return Task.FromResult<RoomRecord?>(null);
            }

            RoomRecord updated = room with
            {
                MemberPermissions = memberPermissions,
                HighlightAdminMessages = highlightAdminMessages,
                AllowNewMemberHistory = allowNewMemberHistory,
                DisappearingSeconds = disappearingSeconds,
                PostPolicy = memberPermissions.HasFlag(RoomMemberPermissions.SendMessages)
                    ? RoomPostPolicy.AllMembers
                    : RoomPostPolicy.ModeratorsOnly,
                MetadataVersion = room.MetadataVersion + 1,
            };
            _rooms[(organizationId, roomId)] = updated;
            return Task.FromResult<RoomRecord?>(updated);
        }
    }

    public Task<IReadOnlyList<MemberId>> DeleteRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        DateTimeOffset archivedAtUtc,
        CancellationToken ct = default)
    {
        _ = actorId;
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) || room.ArchivedAt is not null || room.ClosedAt is not null)
            {
                return Task.FromResult<IReadOnlyList<MemberId>>([]);
            }

            _rooms[(organizationId, roomId)] = room with
            {
                ArchivedAt = archivedAtUtc,
                MetadataVersion = room.MetadataVersion + 1,
            };

            List<MemberId> memberIds =
            [
                .. _members.Values
                    .Where(m => m.OrganizationId == organizationId && m.RoomId == roomId)
                    .Select(static m => m.MemberId),
            ];
            return Task.FromResult<IReadOnlyList<MemberId>>(memberIds);
        }
    }

    public Task<ClearedForEveryone> ClearHistoryForEveryoneAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        OrganizationRole actorRole,
        long upToRoomSeq,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) || room.ArchivedAt is not null)
            {
                return Task.FromResult(new ClearedForEveryone(OpStatus.NotFound, [], null));
            }

            _ = _members.TryGetValue((organizationId, roomId, actorId), out RoomMemberRecord? actor);
            OpStatus allowed = RoomAuthorizer.ResolveClearHistoryForEveryone(actorRole, room, actor, upToRoomSeq);
            if (allowed != OpStatus.Ok)
            {
                return Task.FromResult(new ClearedForEveryone(allowed, [], null));
            }

            bool changed = _historyFloors.GetValueOrDefault((organizationId, roomId)) < upToRoomSeq;
            _historyFloors[(organizationId, roomId)] = Math.Max(_historyFloors.GetValueOrDefault((organizationId, roomId)), upToRoomSeq);
            List<RoomMemberRecord> members = [.. _members.Values.Where(m => m.OrganizationId == organizationId && m.RoomId == roomId)];
            foreach (RoomMemberRecord member in members)
            {
                if (member.ClearedBeforeSeq < upToRoomSeq)
                {
                    changed = true;
                    RoomMemberRecord after = member with { ClearedBeforeSeq = upToRoomSeq };
                    _members[(organizationId, roomId, member.MemberId)] = after with
                    {
                        MentionCount = this.CountOwnMentions(organizationId, _messages[(organizationId, roomId)], after, nowUtc),
                    };
                }
            }

            return Task.FromResult(changed
                ? new ClearedForEveryone(
                    OpStatus.Ok,
                    [.. members.Select(static m => m.MemberId)],
                    this.AppendEventLocked(organizationId, roomId, actorId, RoomSystemEventCodes.HistoryCleared, nowUtc))
                : new ClearedForEveryone(OpStatus.Ok, [], null));
        }
    }

    public Task<bool> SetRoomPreferenceAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        bool isPinned,
        DateTimeOffset? pinnedAtUtc,
        DateTimeOffset? mutedUntilUtc,
        bool isHidden,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (this.IsDeletedRoomLocked(organizationId, roomId)
                || !_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? existing))
            {
                return Task.FromResult(false);
            }

            _members[(organizationId, roomId, memberId)] = existing with
            {
                IsPinned = isPinned,
                PinnedAt = pinnedAtUtc,
                MutedUntil = mutedUntilUtc,
                IsHidden = isHidden,
            };
            return Task.FromResult(true);
        }
    }

    public Task<HistoryHideOutcome> ClearRoomHistoryAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (this.IsDeletedRoomLocked(organizationId, roomId)
                || !_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? existing))
            {
                return Task.FromResult(HistoryHideOutcome.NotFound);
            }

            long cleared = Math.Max(existing.ClearedBeforeSeq, upToRoomSeq);
            RoomMemberRecord after = existing with { ClearedBeforeSeq = cleared };
            _members[(organizationId, roomId, memberId)] = after with
            {
                MentionCount = this.CountOwnMentions(organizationId, _messages[(organizationId, roomId)], after, _time.GetUtcNow()),
            };
            return Task.FromResult(cleared > existing.ClearedBeforeSeq ? HistoryHideOutcome.Changed : HistoryHideOutcome.Unchanged);
        }
    }

    private readonly HashSet<(OrganizationId Organization, MemberId Member, MessageId Message)> _hiddenMessages = [];

    public Task<HistoryHideOutcome> HideMessageForMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        MessageId messageId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = nowUtc;
        _ = ct;
        lock (_gate)
        {
            if (this.IsDeletedRoomLocked(organizationId, roomId)
                || !_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member)
                || !_messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs)
                || !msgs.Exists(m => m.Id == messageId))
            {
                return Task.FromResult(HistoryHideOutcome.NotFound);
            }

            if (!_hiddenMessages.Add((organizationId, memberId, messageId)))
            {
                return Task.FromResult(HistoryHideOutcome.Unchanged);
            }

            _members[(organizationId, roomId, memberId)] = member with
            {
                MentionCount = this.CountOwnMentions(organizationId, msgs, member, _time.GetUtcNow()),
            };
            return Task.FromResult(HistoryHideOutcome.Changed);
        }
    }

    public Task<MessagePinResult?> SetMessagePinnedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        bool isPinned,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = actorId;
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room)
                || !_messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs))
            {
                return Task.FromResult<MessagePinResult?>(null);
            }

            DateTimeOffset now = _time.GetUtcNow();
            int idx = room.ClosedAt is not null ? -1 : msgs.FindIndex(m => m.Id == messageId && m.Kind == MessageKind.User && m.RecalledAt is null && (m.ExpiresAt is not { } expiry || expiry > now));
            if (idx < 0)
            {
                return Task.FromResult<MessagePinResult?>(null);
            }

            long nextModSeq = room.LastSeq + 1;
            _rooms[(organizationId, roomId)] = room with { LastSeq = nextModSeq };
            MessageRecord updated = msgs[idx] with
            {
                PinnedAt = isPinned ? nowUtc : null,
                ModSeq = nextModSeq,
            };
            msgs[idx] = updated;
            return Task.FromResult<MessagePinResult?>(new MessagePinResult(this.WithPoll(updated, viewer: null), this.HiddenFrom(updated)));
        }
    }

    public Task<IReadOnlyList<MessageRecord>> SearchRoomMessagesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        string? query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before = null,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? membership)
                || !_messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs))
            {
                return Task.FromResult<IReadOnlyList<MessageRecord>>([]);
            }

            return Task.FromResult(this.AttachReactions(organizationId, memberId, this.SearchLocked(msgs, membership, query, senderMemberId, fromUtc, toUtc, limit, before, allowEmptyQuery: true, matchFileName: true)));
        }
    }

    public Task<IReadOnlyList<MessageRecord>> SearchMessagesAllRoomsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string? query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before = null,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<MessageRecord> all = [];
            foreach (((OrganizationId organization, RoomId room, MemberId member), RoomMemberRecord membership) in _members)
            {
                if (organization != organizationId || member != memberId || this.IsDeletedRoomLocked(organization, room) || !_messages.TryGetValue((organization, room), out List<MessageRecord>? msgs))
                {
                    continue;
                }

                all.AddRange(this.SearchLocked(msgs, membership, query, senderMemberId, fromUtc, toUtc, 100, before, allowEmptyQuery: false, matchFileName: false));
            }

            IReadOnlyList<MessageRecord> page =
            [
                .. all
                    .OrderByDescending(static m => TruncateToMilliseconds(m.CreatedAt))
                    .ThenByDescending(static m => m.Id.Value)
                    .Take(Math.Clamp(limit, 1, 100)),
            ];
            return Task.FromResult(this.AttachReactions(organizationId, memberId, page));
        }
    }

    private IReadOnlyList<MessageRecord> SearchLocked(
        List<MessageRecord> msgs,
        RoomMemberRecord membership,
        string? query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before,
        bool allowEmptyQuery,
        bool matchFileName)
    {
        string trimmedQuery = (query ?? string.Empty).Trim();
        string[][] tokens = SearchTokens(trimmedQuery);
        DateTimeOffset nowUtc = _time.GetUtcNow();
        bool emptyQuery = trimmedQuery.Length == 0;
        return
        [
            .. msgs
                .Where(m => m.RecalledAt is null
                    && m.Kind == MessageKind.User
                    && IsVisible(m, membership.ClearedBeforeSeq, nowUtc)
                    && (senderMemberId is null || m.SenderId == senderMemberId)
                    && (fromUtc is null || m.CreatedAt >= fromUtc)
                    && (toUtc is null || m.CreatedAt <= toUtc)
                    && (before is null
                        || TruncateToMilliseconds(m.CreatedAt) < before.Value.CreatedAtUtc
                        || (TruncateToMilliseconds(m.CreatedAt) == before.Value.CreatedAtUtc && m.Id.Value.CompareTo(before.Value.MessageId.Value) < 0))
                    && (emptyQuery
                        ? allowEmptyQuery
                        : (tokens.Length > 0 && MatchesPrefixTokens(m.Body ?? string.Empty, tokens))
                            || (matchFileName && Fold(m.AttachmentFileName).Contains(Fold(trimmedQuery), StringComparison.Ordinal))))
                .OrderByDescending(static m => TruncateToMilliseconds(m.CreatedAt))
                .ThenByDescending(static m => m.Id.Value)
                .Take(Math.Clamp(limit, 1, 100)),
        ];
    }

    private static DateTimeOffset TruncateToMilliseconds(DateTimeOffset value)
        => new(value.UtcTicks - (value.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);

    // The rules of nx_search_query and search_tsv as far as service tests need them: the parts of one typed word follow each
    // other, the last one as a prefix, or are written together; all words must match; a body also counts with a letter split
    // from the digit after it. The joining of numbers written with separators is proven on PostgreSQL only.
    private static string[][] SearchTokens(string query)
        => [.. query
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(SearchParts)
            .Where(static parts => parts.Length > 0)];

    private static string[] SearchParts(string text)
        => new string([.. Fold(text).Select(static c => char.IsLetterOrDigit(c) ? c : ' ')])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static bool MatchesPrefixTokens(string body, string[][] tokens)
    {
        string[] words = SearchParts(body);
        string[] split = [.. words.SelectMany(SplitLetterFromDigit)];
        return tokens.All(parts => MatchesWord(words, parts) || MatchesWord(split, parts));
    }

    private static bool MatchesWord(string[] words, string[] parts)
        => words.Any(word => word.StartsWith(string.Concat(parts), StringComparison.Ordinal))
            || Enumerable.Range(0, Math.Max(0, words.Length - parts.Length + 1)).Any(start =>
                words.AsSpan(start, parts.Length - 1).SequenceEqual(parts.AsSpan(0, parts.Length - 1))
                && words[start + parts.Length - 1].StartsWith(parts[^1], StringComparison.Ordinal));

    private static string[] SplitLetterFromDigit(string word)
        => string.Concat(word.Select((c, i) => i > 0 && char.IsDigit(c) && char.IsLetter(word[i - 1]) ? $" {c}" : $"{c}"))
            .Split(' ');

    /// <summary>Lower-cases and strips Vietnamese diacritics (including the stroked d) to mirror the nx_vi text-search configuration.</summary>
    private static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        System.Text.StringBuilder builder = new(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            _ = builder.Append(c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }

    public Task<IReadOnlyList<RoomSummaryRecord>> ListMutualGroupsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        MemberId peerId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<RoomSummaryRecord> mutual = [];
            foreach (RoomRecord room in _rooms.Values)
            {
                if (room.OrganizationId != organizationId || room.ArchivedAt is not null || room.Kind == RoomKind.Direct)
                {
                    continue;
                }

                if (_members.TryGetValue((organizationId, room.Id, callerId), out RoomMemberRecord? selfMembership)
                    && _members.ContainsKey((organizationId, room.Id, peerId)))
                {
                    mutual.Add(new RoomSummaryRecord
                    {
                        RoomId = room.Id,
                        Kind = room.Kind,
                        Name = room.Name ?? string.Empty,
                        Topic = room.Topic ?? string.Empty,
                        LastSeq = room.LastSeq,
                        MemberCount = room.MemberCount,
                        MyRole = selfMembership.Role,
                        LastReadSeq = selfMembership.LastReadSeq,
                        MentionCount = selfMembership.MentionCount,
                        AvatarObjectId = room.AvatarObjectId,
                    });
                }
            }

            return Task.FromResult<IReadOnlyList<RoomSummaryRecord>>(mutual);
        }
    }

    public Task<IReadOnlyList<RoomBoardItemRecord>> ListRoomBoardItemsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<RoomBoardItemRecord> items =
            [
                .. _boardItems.Values
                    .Where(b => b.OrganizationId == organizationId && b.RoomId == roomId)
                    .OrderByDescending(static b => b.IsPinned)
                    .ThenByDescending(static b => b.UpdatedAt),
            ];
            return Task.FromResult<IReadOnlyList<RoomBoardItemRecord>>(items);
        }
    }

    public Task<RoomBoardItemRecord?> GetRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            return Task.FromResult(
                _boardItems.TryGetValue((organizationId, itemId), out RoomBoardItemRecord? item) && item.RoomId == roomId ? item : null);
        }
    }

    public Task<(RoomBoardItemRecord? Item, bool BoardFull)> CreateRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        _ = ct;
        lock (_gate)
        {
            if (_boardItems.Values.Count(b => b.OrganizationId == organizationId && b.RoomId == item.RoomId)
                >= ChatDomainPolicy.MaxBoardItemsPerRoom)
            {
                return Task.FromResult<(RoomBoardItemRecord?, bool)>((null, true));
            }

            bool added = _boardItems.TryAdd((organizationId, item.Id), item);
            return Task.FromResult<(RoomBoardItemRecord?, bool)>((added ? item : null, false));
        }
    }

    public Task<RoomBoardItemRecord?> UpdateRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        bool keepDueAt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        _ = ct;
        lock (_gate)
        {
            if (!_boardItems.TryGetValue((organizationId, item.Id), out RoomBoardItemRecord? existing) || existing.RoomId != item.RoomId)
            {
                return Task.FromResult<RoomBoardItemRecord?>(null);
            }

            RoomBoardItemRecord updated = item with
            {
                AuthorId = existing.AuthorId,
                AuthorName = existing.AuthorName,
                CreatedAt = existing.CreatedAt,
                DueAt = keepDueAt ? existing.DueAt : item.DueAt,
            };
            if (updated.DueAt != existing.DueAt)
            {
                _ = _firedReminders.Remove((organizationId, item.Id));
            }

            _boardItems[(organizationId, item.Id)] = updated;
            return Task.FromResult<RoomBoardItemRecord?>(updated);
        }
    }

    public Task<IReadOnlyList<DueReminder>> ListDueRemindersAsync(
        OrganizationId organizationId,
        DateTimeOffset now,
        DueReminder? after,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<DueReminder> due =
            [
                .. _boardItems.Values
                    .Where(b => b.OrganizationId == organizationId && b.Kind == RoomBoardItemKind.Reminder
                        && b.DueAt <= now && !_firedReminders.Contains((organizationId, b.Id)))
                    .Select(static b => new DueReminder(b.Id, b.RoomId, b.DueAt!.Value))
                    .Where(d => after is not { } last
                        || d.DueAt > last.DueAt
                        || (d.DueAt == last.DueAt && d.ItemId.Value.CompareTo(last.ItemId.Value) > 0))
                    .OrderBy(static d => d.DueAt)
                    .ThenBy(static d => d.ItemId.Value)
                    .Take(limit),
            ];
            return Task.FromResult<IReadOnlyList<DueReminder>>(due);
        }
    }

    // The direct-message rule is left to the PostgreSQL store and its tests: the double alerts both members.
    public Task<MessageRecord?> FireReminderAsync(
        OrganizationId organizationId,
        DueReminder reminder,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_boardItems.TryGetValue((organizationId, reminder.ItemId), out RoomBoardItemRecord? item)
                || item.RoomId != reminder.RoomId
                || item.DueAt is not { } dueAt
                || dueAt > now
                || !_rooms.TryGetValue((organizationId, reminder.RoomId), out RoomRecord? room)
                || !_firedReminders.Add((organizationId, reminder.ItemId))
                || room.ClosedAt is not null
                || room.ArchivedAt is not null
                || ReminderPolicy.IsTooLate(dueAt, now))
            {
                return Task.FromResult<MessageRecord?>(null);
            }

            long seq = room.LastSeq + 1;
            MessageRecord line = new()
            {
                OrganizationId = organizationId,
                Id = MessageId.NewVersion7(),
                RoomId = reminder.RoomId,
                RoomSeq = seq,
                ModSeq = seq,
                SenderId = item.AuthorId,
                Kind = MessageKind.System,
                Body = RoomSystemEventCodes.ReminderDue,
                CreatedAt = now,
            };
            _messages[(organizationId, reminder.RoomId)].Add(line);
            _rooms[(organizationId, reminder.RoomId)] = room with { LastSeq = seq };
            RoomMemberRecord[] members = [.. _members.Values.Where(m => m.OrganizationId == organizationId && m.RoomId == reminder.RoomId)];
            foreach (MemberId member in ReminderPolicy.Recipients(members, item.AuthorId, now))
            {
                _outbox.Add(new NotificationOutboxEntry
                {
                    OrganizationId = organizationId,
                    Id = Guid.CreateVersion7(),
                    MemberId = member,
                    RoomId = reminder.RoomId,
                    RoomSeq = seq,
                    Reason = NotificationReason.ReminderDue,
                });
            }

            return Task.FromResult<MessageRecord?>(line);
        }
    }

    public Task<bool> DeleteRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (_boardItems.TryGetValue((organizationId, itemId), out RoomBoardItemRecord? existing)
                && existing.RoomId == roomId)
            {
                return Task.FromResult(_boardItems.Remove((organizationId, itemId)));
            }

            return Task.FromResult(false);
        }
    }
}
