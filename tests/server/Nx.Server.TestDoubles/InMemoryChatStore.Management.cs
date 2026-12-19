// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles;

public sealed partial class InMemoryChatStore
{
    private readonly Dictionary<(OrganizationId OrgId, BoardItemId ItemId), RoomBoardItemRecord> _boardItems = [];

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

    public Task<bool> RemoveRoomMemberAsync(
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

    public Task<RoomRecord?> UpdateRoomProfileAsync(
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
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) || room.ArchivedAt is not null)
            {
                return Task.FromResult<RoomRecord?>(null);
            }

            RoomRecord updated = room with
            {
                Name = name,
                Topic = topic,
                AvatarObjectId = avatarObjectId,
                MetadataVersion = room.MetadataVersion + 1,
            };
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
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) || room.ArchivedAt is not null)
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
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) || room.ArchivedAt is not null)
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

    public Task<bool> ClearRoomHistoryAsync(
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
                return Task.FromResult(false);
            }

            _members[(organizationId, roomId, memberId)] = existing with
            {
                ClearedBeforeSeq = Math.Max(existing.ClearedBeforeSeq, upToRoomSeq),
            };
            return Task.FromResult(true);
        }
    }

    public Task<int> ClearRoomHistoryForMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        _ = ct;
        lock (_gate)
        {
            int updated = 0;
            for (int i = 0; i < memberIds.Count; i++)
            {
                if (!_members.TryGetValue((organizationId, roomId, memberIds[i]), out RoomMemberRecord? existing))
                {
                    continue;
                }

                _members[(organizationId, roomId, memberIds[i])] = existing with
                {
                    ClearedBeforeSeq = Math.Max(existing.ClearedBeforeSeq, upToRoomSeq),
                };
                updated++;
            }

            return Task.FromResult(updated);
        }
    }

    public Task<MessageRecord?> SetMessagePinnedAsync(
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
                return Task.FromResult<MessageRecord?>(null);
            }

            DateTimeOffset now = _time.GetUtcNow();
            int idx = msgs.FindIndex(m => m.Id == messageId && m.RecalledAt is null && (m.ExpiresAt is not { } expiry || expiry > now));
            if (idx < 0)
            {
                return Task.FromResult<MessageRecord?>(null);
            }

            long nextModSeq = room.LastSeq + 1;
            _rooms[(organizationId, roomId)] = room with { LastSeq = nextModSeq };
            MessageRecord updated = msgs[idx] with
            {
                PinnedAt = isPinned ? nowUtc : null,
                ModSeq = nextModSeq,
            };
            msgs[idx] = updated;
            return Task.FromResult<MessageRecord?>(updated);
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

            string trimmedQuery = (query ?? string.Empty).Trim();
            DateTimeOffset nowUtc = _time.GetUtcNow();
            List<MessageRecord> matches =
            [
                .. msgs
                    .Where(m => m.RecalledAt is null
                        && m.Kind == MessageKind.User
                        && IsVisible(m, membership.ClearedBeforeSeq, nowUtc)
                        && (senderMemberId is null || m.SenderId == senderMemberId)
                        && (fromUtc is null || m.CreatedAt >= fromUtc)
                        && (toUtc is null || m.CreatedAt <= toUtc)
                        && (string.IsNullOrEmpty(trimmedQuery)
                            || (m.Body ?? string.Empty).Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase)
                            || m.AttachmentFileName.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase)))
                    .OrderByDescending(static m => m.RoomSeq)
                    .Take(Math.Clamp(limit, 1, 100)),
            ];
            return Task.FromResult<IReadOnlyList<MessageRecord>>(matches);
        }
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

    public Task<RoomBoardItemRecord?> UpsertRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        _ = ct;
        lock (_gate)
        {
            _boardItems[(organizationId, item.Id)] = item;
            return Task.FromResult<RoomBoardItemRecord?>(item);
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
