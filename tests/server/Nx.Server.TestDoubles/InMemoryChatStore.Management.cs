// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles;

public sealed partial class InMemoryChatStore
{
    private readonly Dictionary<(OrganizationId OrganizationId, BoardItemId ItemId), RoomBoardItemRecord> _boardItems = [];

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
        DateTimeOffset archivedAtUtc,
        CancellationToken ct = default)
    {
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
            if (!_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? existing))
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
            if (!_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? existing))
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
            if (!_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member)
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
            return Task.FromResult<MessagePinResult?>(new MessagePinResult(updated, this.HiddenFrom(updated)));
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
                if (organization != organizationId || member != memberId || !_messages.TryGetValue((organization, room), out List<MessageRecord>? msgs))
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
        string[] tokens = SearchTokens(trimmedQuery);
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

    private static string[] SearchTokens(string query)
        => [.. query
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(static t => new string([.. Fold(t).Where(char.IsLetterOrDigit)]))
            .Where(static t => t.Length > 0)];

    private static bool MatchesPrefixTokens(string body, string[] tokens)
    {
        string[] words = [.. Fold(body)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(static w => new string([.. w.Where(char.IsLetterOrDigit)]))];
        return tokens.All(token => words.Any(word => word.StartsWith(token, StringComparison.Ordinal)));
    }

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
                        MetadataVersion = room.MetadataVersion,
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

    public Task<(RoomBoardItemRecord? Item, bool BoardFull)> UpsertRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        _ = ct;
        lock (_gate)
        {
            if (_boardItems.TryGetValue((organizationId, item.Id), out RoomBoardItemRecord? existing))
            {
                if (existing.RoomId != item.RoomId)
                {
                    return Task.FromResult<(RoomBoardItemRecord?, bool)>((null, false));
                }
            }
            else if (_boardItems.Values.Count(b => b.OrganizationId == organizationId && b.RoomId == item.RoomId)
                >= ChatDomainPolicy.MaxBoardItemsPerRoom)
            {
                return Task.FromResult<(RoomBoardItemRecord?, bool)>((null, true));
            }

            _boardItems[(organizationId, item.Id)] = item;
            return Task.FromResult<(RoomBoardItemRecord?, bool)>((item, false));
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
