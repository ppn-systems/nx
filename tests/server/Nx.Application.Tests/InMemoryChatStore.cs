// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Application.Tests;

internal sealed class InMemoryChatStore : IChatStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly Dictionary<(OrganizationId OrgId, RoomId RoomId), RoomRecord> _rooms = [];
    private readonly Dictionary<(OrganizationId OrgId, RoomId RoomId, MemberId MemberId), RoomMemberRecord> _members = [];
    private readonly Dictionary<(OrganizationId OrgId, RoomId RoomId), List<MessageRecord>> _messages = [];
    private readonly List<NotificationOutboxEntry> _outbox = [];

    public void SeedRoom(RoomRecord room, params RoomMemberRecord[] members)
    {
        lock (_gate)
        {
            _rooms[(room.OrganizationId, room.Id)] = room;
            if (!_messages.ContainsKey((room.OrganizationId, room.Id)))
            {
                _messages[(room.OrganizationId, room.Id)] = [];
            }

            for (int i = 0; i < members.Length; i++)
            {
                RoomMemberRecord member = members[i];
                _members[(member.OrganizationId, member.RoomId, member.MemberId)] = member;
            }
        }
    }

    public Task<RoomRecord?> GetRoomAsync(OrganizationId organizationId, RoomId roomId, CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _ = _rooms.TryGetValue((organizationId, roomId), out RoomRecord? room);
            return Task.FromResult(room);
        }
    }

    public Task<RoomMemberRecord?> GetRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _ = _members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member);
            return Task.FromResult(member);
        }
    }

    public Task<IReadOnlyList<RoomMemberRecord>> ListRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<RoomMemberRecord> list =
            [
                .. _members.Values.Where(m => m.OrganizationId == organizationId && m.RoomId == roomId),
            ];
            return Task.FromResult<IReadOnlyList<RoomMemberRecord>>(list);
        }
    }

    public Task<IReadOnlyList<RoomId>> ListMemberRoomIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<RoomId> list =
            [
                .. _members.Values
                    .Where(m => m.OrganizationId == organizationId && m.MemberId == memberId)
                    .Select(static m => m.RoomId),
            ];
            return Task.FromResult<IReadOnlyList<RoomId>>(list);
        }
    }

    public Task<(RoomRecord Room, bool Created)> OpenOrCreateDirectRoomAsync(
        OrganizationId organizationId,
        RoomId candidateRoomId,
        MemberId callerId,
        MemberId peerId,
        MemberId directLow,
        MemberId directHigh,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = peerId;
        _ = ct;

        lock (_gate)
        {
            RoomRecord? existing = _rooms.Values.FirstOrDefault(r =>
                r.OrganizationId == organizationId
                && r.Kind == RoomKind.Direct
                && r.DirectLowMemberId == directLow
                && r.DirectHighMemberId == directHigh);

            if (existing is not null)
            {
                return Task.FromResult((existing, false));
            }

            RoomRecord created = new()
            {
                OrganizationId = organizationId,
                Id = candidateRoomId,
                Kind = RoomKind.Direct,
                DirectLowMemberId = directLow,
                DirectHighMemberId = directHigh,
                LastSeq = 0,
                MetadataVersion = 1,
                MemberCount = 2,
                PostPolicy = RoomPostPolicy.AllMembers,
                CreatedBy = callerId,
                CreatedAt = nowUtc,
            };

            _rooms[(organizationId, created.Id)] = created;
            _messages[(organizationId, created.Id)] = [];
            _members[(organizationId, created.Id, directLow)] = new RoomMemberRecord
            {
                OrganizationId = organizationId,
                RoomId = created.Id,
                MemberId = directLow,
                Role = RoomMemberRole.Member,
                JoinedAt = nowUtc,
                JoinedSeq = 0,
            };
            _members[(organizationId, created.Id, directHigh)] = new RoomMemberRecord
            {
                OrganizationId = organizationId,
                RoomId = created.Id,
                MemberId = directHigh,
                Role = RoomMemberRole.Member,
                JoinedAt = nowUtc,
                JoinedSeq = 0,
            };

            return Task.FromResult((created, true));
        }
    }

    public Task<RoomRecord> CreateChannelAsync(
        OrganizationId organizationId,
        RoomRecord room,
        IReadOnlyList<RoomMemberRecord> initialMembers,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _rooms[(organizationId, room.Id)] = room;
            _messages[(organizationId, room.Id)] = [];
            for (int i = 0; i < initialMembers.Count; i++)
            {
                RoomMemberRecord member = initialMembers[i];
                _members[(organizationId, room.Id, member.MemberId)] = member;
            }

            return Task.FromResult(room);
        }
    }

    public Task<(bool Joined, int MetadataVersion)> JoinPublicChannelAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room))
            {
                return Task.FromResult((false, 0));
            }

            if (_members.ContainsKey((organizationId, roomId, memberId)))
            {
                return Task.FromResult((false, room.MetadataVersion));
            }

            _members[(organizationId, roomId, memberId)] = new RoomMemberRecord
            {
                OrganizationId = organizationId,
                RoomId = roomId,
                MemberId = memberId,
                Role = RoomMemberRole.Member,
                JoinedAt = nowUtc,
                JoinedSeq = room.LastSeq,
            };
            _rooms[(organizationId, roomId)] = room with { MemberCount = room.MemberCount + 1 };
            return Task.FromResult((true, room.MetadataVersion));
        }
    }

    public Task<IReadOnlyList<MemberId>> AddRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room))
            {
                return Task.FromResult<IReadOnlyList<MemberId>>([]);
            }

            List<MemberId> added = [];
            for (int i = 0; i < memberIds.Count; i++)
            {
                MemberId memberId = memberIds[i];
                if (_members.ContainsKey((organizationId, roomId, memberId)))
                {
                    continue;
                }

                _members[(organizationId, roomId, memberId)] = new RoomMemberRecord
                {
                    OrganizationId = organizationId,
                    RoomId = roomId,
                    MemberId = memberId,
                    Role = RoomMemberRole.Member,
                    JoinedAt = nowUtc,
                    JoinedSeq = room.LastSeq,
                };
                added.Add(memberId);
            }

            if (added.Count > 0)
            {
                _rooms[(organizationId, roomId)] = room with { MemberCount = room.MemberCount + added.Count };
            }

            return Task.FromResult<IReadOnlyList<MemberId>>(added);
        }
    }

    public Task<bool> LeaveRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_members.Remove((organizationId, roomId, memberId)))
            {
                return Task.FromResult(false);
            }

            if (_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room))
            {
                _rooms[(organizationId, roomId)] = room with { MemberCount = Math.Max(0, room.MemberCount - 1) };
            }

            return Task.FromResult(true);
        }
    }

    public Task<ChatStoreAppendResult> AppendMessageAsync(
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        Func<Guid> outboxIdFactory,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (request.ClientMessageId is { } clientMsgId)
            {
                foreach (KeyValuePair<(OrganizationId OrgId, RoomId RoomId), List<MessageRecord>> kv in _messages)
                {
                    if (kv.Key.OrgId != organizationId)
                    {
                        continue;
                    }

                    MessageRecord? existing = kv.Value.FirstOrDefault(m =>
                        m.SenderId == request.SenderId && m.ClientMessageId == clientMsgId);
                    if (existing is not null)
                    {
                        return Task.FromResult(new ChatStoreAppendResult
                        {
                            Status = ChatStoreAppendStatus.Duplicate,
                            Message = existing,
                        });
                    }
                }
            }

            if (!_rooms.TryGetValue((organizationId, request.RoomId), out RoomRecord? room))
            {
                return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.RoomNotFound });
            }

            if (room.ArchivedAt is not null)
            {
                return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.RoomArchived });
            }

            if (!_members.TryGetValue((organizationId, request.RoomId, request.SenderId), out RoomMemberRecord? senderMembership))
            {
                return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.NotMember });
            }

            if (room.PostPolicy == RoomPostPolicy.ModeratorsOnly
                && senderMembership.Role == RoomMemberRole.Member)
            {
                return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.PostForbidden });
            }

            List<MessageRecord> roomMessages = _messages[(organizationId, request.RoomId)];
            MemberId? replyTargetSenderId = null;
            if (request.ReplyToMessageId is { } replyToId)
            {
                MessageRecord? target = roomMessages.FirstOrDefault(m => m.Id == replyToId);
                if (target is null)
                {
                    return Task.FromResult(new ChatStoreAppendResult { Status = ChatStoreAppendStatus.InvalidReplyTarget });
                }

                replyTargetSenderId = target.SenderId;
            }

            long nextSeq = room.LastSeq + 1;
            _rooms[(organizationId, request.RoomId)] = room with { LastSeq = nextSeq };

            List<MemberId> appliedMentions = [];
            HashSet<MemberId> mentionedSet = [];
            for (int i = 0; i < request.MentionIds.Count; i++)
            {
                MemberId mentionedId = request.MentionIds[i];
                if (mentionedId == request.SenderId
                    || !_members.TryGetValue((organizationId, request.RoomId, mentionedId), out RoomMemberRecord? targetMember)
                    || !mentionedSet.Add(mentionedId))
                {
                    continue;
                }

                appliedMentions.Add(mentionedId);
                _members[(organizationId, request.RoomId, mentionedId)] = targetMember with
                {
                    MentionCount = targetMember.MentionCount + 1,
                };
            }

            MessageRecord committed = new()
            {
                OrganizationId = organizationId,
                Id = request.CandidateMessageId,
                RoomId = request.RoomId,
                RoomSeq = nextSeq,
                ModSeq = nextSeq,
                SenderId = request.SenderId,
                ClientMessageId = request.ClientMessageId,
                Kind = request.Kind,
                ReplyToMessageId = request.ReplyToMessageId,
                Body = request.Body,
                MentionIds = appliedMentions,
                MentionAll = request.MentionAll,
                CreatedAt = request.NowUtc,
            };

            roomMessages.Add(committed);

            foreach (RoomMemberRecord member in _members.Values
                .Where(m => m.OrganizationId == organizationId && m.RoomId == request.RoomId)
                .ToArray())
            {
                if (member.MemberId == request.SenderId)
                {
                    continue;
                }

                if (member.MutedUntil is { } mutedUntil && mutedUntil > request.NowUtc)
                {
                    continue;
                }

                NotificationReason? reason = EvaluateNotificationReason(
                    room.Kind,
                    member,
                    mentionedSet.Contains(member.MemberId),
                    request.MentionAll,
                    replyTargetSenderId == member.MemberId);

                if (reason is not null)
                {
                    _outbox.Add(new NotificationOutboxEntry
                    {
                        OrganizationId = organizationId,
                        Id = outboxIdFactory(),
                        MemberId = member.MemberId,
                        RoomId = request.RoomId,
                        RoomSeq = nextSeq,
                        Reason = reason.Value,
                        DueAt = request.NowUtc,
                    });
                }
            }

            return Task.FromResult(new ChatStoreAppendResult
            {
                Status = ChatStoreAppendStatus.Appended,
                Message = committed,
            });
        }
    }

    public Task<(long LastReadSeq, int MentionCount)?> MarkRoomReadAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room)
                || !_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member))
            {
                return Task.FromResult<(long LastReadSeq, int MentionCount)?>(null);
            }

            long clamped = Math.Max(member.LastReadSeq, Math.Min(upToRoomSeq, room.LastSeq));
            List<MessageRecord> roomMessages = _messages[(organizationId, roomId)];
            int remainingMentions = roomMessages.Count(m =>
                m.RoomSeq > clamped
                && m.RecalledAt is null
                && m.MentionIds.Contains(memberId));

            _members[(organizationId, roomId, memberId)] = member with
            {
                LastReadSeq = clamped,
                MentionCount = remainingMentions,
            };

            return Task.FromResult<(long LastReadSeq, int MentionCount)?>((clamped, remainingMentions));
        }
    }

    public Task<IReadOnlyList<RoomSummaryRecord>> SyncRoomsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<RoomSummaryRecord> summaries = [];
            foreach (RoomMemberRecord membership in _members.Values
                .Where(m => m.OrganizationId == organizationId && m.MemberId == memberId))
            {
                RoomRecord room = _rooms[(organizationId, membership.RoomId)];
                if (room.ArchivedAt is not null)
                {
                    continue;
                }

                List<MessageRecord> msgs = _messages[(organizationId, membership.RoomId)];
                int unreadCapped = Math.Min(
                    100,
                    msgs.Count(m =>
                        m.RoomSeq > membership.LastReadSeq
                        && m.Kind == MessageKind.User
                        && m.RecalledAt is null
                        && m.SenderId != memberId));

                int allMentionsCapped = Math.Min(
                    100,
                    msgs.Count(m =>
                        m.RoomSeq > membership.LastReadSeq
                        && m.MentionAll
                        && m.RecalledAt is null
                        && m.SenderId != memberId));

                MemberId? peerId = room.Kind == RoomKind.Direct
                    ? (room.DirectLowMemberId == memberId ? room.DirectHighMemberId : room.DirectLowMemberId)
                    : null;

                summaries.Add(new RoomSummaryRecord
                {
                    RoomId = room.Id,
                    Kind = room.Kind,
                    Name = room.Name ?? string.Empty,
                    Topic = room.Topic ?? string.Empty,
                    PeerMemberId = peerId,
                    LastSeq = room.LastSeq,
                    MetadataVersion = room.MetadataVersion,
                    MemberCount = room.MemberCount,
                    MyRole = membership.Role,
                    LastReadSeq = membership.LastReadSeq,
                    MentionCount = membership.MentionCount,
                    UnreadCountCapped = unreadCapped,
                    AllMentionCountCapped = allMentionsCapped,
                });
            }

            summaries.Sort(static (a, b) =>
            {
                int seqCmp = b.LastSeq.CompareTo(a.LastSeq);
                return seqCmp != 0 ? seqCmp : a.RoomId.Value.CompareTo(b.RoomId.Value);
            });

            return Task.FromResult<IReadOnlyList<RoomSummaryRecord>>(summaries);
        }
    }

    public Task<(long HeadSeq, bool Limited, IReadOnlyList<MessageRecord> Messages)> SyncRoomDeltaAsync(
        OrganizationId organizationId,
        RoomId roomId,
        long sinceModSeq,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            long headSeq = _rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) ? room.LastSeq : 0L;
            List<MessageRecord> all = _messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs)
                ? msgs
                : [];

            List<MessageRecord> delta =
            [
                .. all.Where(m => m.ModSeq > sinceModSeq).OrderBy(static m => m.ModSeq).Take(limit + 1),
            ];

            bool limited = delta.Count > limit;
            IReadOnlyList<MessageRecord> result = limited
                ? [.. all.OrderByDescending(static m => m.RoomSeq).Take(limit).Reverse()]
                : delta;

            return Task.FromResult((headSeq, limited, result));
        }
    }

    public Task<(bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryBeforeAsync(
        OrganizationId organizationId,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<MessageRecord> all = _messages.TryGetValue((organizationId, roomId), out List<MessageRecord>? msgs)
                ? msgs
                : [];

            List<MessageRecord> page =
            [
                .. all.Where(m => m.RoomSeq < beforeRoomSeq).OrderByDescending(static m => m.RoomSeq).Take(limit + 1),
            ];

            bool hasMore = page.Count > limit;
            if (hasMore)
            {
                page.RemoveAt(page.Count - 1);
            }

            page.Reverse();
            return Task.FromResult<(bool HasMore, IReadOnlyList<MessageRecord> Messages)>((hasMore, page));
        }
    }

    public Task<IReadOnlyList<NotificationOutboxEntry>> ListNotificationOutboxAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<NotificationOutboxEntry> list =
            [
                .. _outbox.Where(e => e.OrganizationId == organizationId).Take(limit),
            ];
            return Task.FromResult<IReadOnlyList<NotificationOutboxEntry>>(list);
        }
    }

    public void MuteMemberInRoom(OrganizationId organizationId, RoomId roomId, MemberId memberId, DateTimeOffset mutedUntil)
    {
        lock (_gate)
        {
            if (_members.TryGetValue((organizationId, roomId, memberId), out RoomMemberRecord? member))
            {
                _members[(organizationId, roomId, memberId)] = member with { MutedUntil = mutedUntil };
            }
        }
    }

    private static NotificationReason? EvaluateNotificationReason(
        RoomKind roomKind,
        RoomMemberRecord recipient,
        bool isDirectMention,
        bool isMentionAll,
        bool isQuoteReply)
    {
        NotifyLevel effectiveLevel = recipient.NotifyLevel == NotifyLevel.Default
            ? (roomKind is RoomKind.Direct or RoomKind.PrivateChannel ? NotifyLevel.All : NotifyLevel.Mentions)
            : recipient.NotifyLevel;

        if (effectiveLevel == NotifyLevel.None)
        {
            return isDirectMention ? NotificationReason.DirectMention : null;
        }

        if (isDirectMention)
        {
            return NotificationReason.DirectMention;
        }

        if (isQuoteReply)
        {
            return NotificationReason.QuoteReply;
        }

        if (isMentionAll)
        {
            return NotificationReason.MentionAll;
        }

        if (roomKind == RoomKind.Direct)
        {
            return NotificationReason.DirectMessage;
        }

        return effectiveLevel == NotifyLevel.All ? NotificationReason.ChannelMessage : null;
    }
}
