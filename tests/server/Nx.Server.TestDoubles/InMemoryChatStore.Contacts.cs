// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles;

public sealed partial class InMemoryChatStore
{
    private readonly Dictionary<(OrganizationId OrgId, MemberId MemberId), bool> _allowStrangerMessages = [];
    private readonly Dictionary<(OrganizationId OrgId, MemberId Low, MemberId High), DateTimeOffset> _friendships = [];
    private readonly Dictionary<(OrganizationId OrgId, FriendRequestId Id), FriendRequestRecord> _friendRequests = [];
    private readonly Dictionary<(OrganizationId OrgId, RoomInvitationId Id), RoomInvitationRecord> _roomInvitations = [];

    public Task<bool> GetAllowStrangerMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            return Task.FromResult(!_allowStrangerMessages.TryGetValue((organizationId, memberId), out bool allowed) || allowed);
        }
    }

    public Task SetAllowStrangerMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool allowStrangerMessages,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            _allowStrangerMessages[(organizationId, memberId)] = allowStrangerMessages;
            return Task.CompletedTask;
        }
    }

    public Task<bool> CanSendDirectMessageAsync(
        OrganizationId organizationId,
        MemberId senderId,
        MemberId recipientId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            (MemberId low, MemberId high) = ChatDomainPolicy.OrderDirectPairCanonical(senderId, recipientId);
            if (_friendships.ContainsKey((organizationId, low, high)))
            {
                return Task.FromResult(true);
            }

            return Task.FromResult(!_allowStrangerMessages.TryGetValue((organizationId, recipientId), out bool allowed) || allowed);
        }
    }

    public Task<bool> AreFriendsAsync(
        OrganizationId organizationId,
        MemberId memberA,
        MemberId memberB,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            (MemberId low, MemberId high) = ChatDomainPolicy.OrderDirectPairCanonical(memberA, memberB);
            return Task.FromResult(_friendships.ContainsKey((organizationId, low, high)));
        }
    }

    public Task<IReadOnlyList<FriendContactRecord>> ListFriendsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<FriendContactRecord> result = [];
            foreach (KeyValuePair<(OrganizationId OrgId, MemberId Low, MemberId High), DateTimeOffset> kv in _friendships)
            {
                if (kv.Key.OrgId != organizationId || (kv.Key.Low != memberId && kv.Key.High != memberId))
                {
                    continue;
                }

                MemberId peerId = kv.Key.Low == memberId ? kv.Key.High : kv.Key.Low;
                result.Add(new FriendContactRecord
                {
                    OrganizationId = organizationId,
                    MemberId = peerId,
                    DisplayName = peerId.Value.ToString("N")[..6],
                    Email = string.Empty,
                    FriendedAt = kv.Value,
                });
            }

            return Task.FromResult<IReadOnlyList<FriendContactRecord>>(result);
        }
    }

    public Task<IReadOnlyList<FriendRequestRecord>> ListIncomingFriendRequestsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<FriendRequestRecord> result =
            [
                .. _friendRequests.Values
                    .Where(r => r.OrganizationId == organizationId
                        && r.RecipientId == memberId
                        && r.Status == FriendRequestStatus.Pending)
                    .OrderByDescending(static r => r.CreatedAt),
            ];
            return Task.FromResult<IReadOnlyList<FriendRequestRecord>>(result);
        }
    }

    public Task<IReadOnlyList<FriendRequestRecord>> ListOutgoingFriendRequestsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<FriendRequestRecord> result =
            [
                .. _friendRequests.Values
                    .Where(r => r.OrganizationId == organizationId
                        && r.SenderId == memberId
                        && r.Status == FriendRequestStatus.Pending)
                    .OrderByDescending(static r => r.CreatedAt),
            ];
            return Task.FromResult<IReadOnlyList<FriendRequestRecord>>(result);
        }
    }

    public Task<(bool Created, bool AutoAccepted, bool AlreadyFriends, FriendRequestId RequestId)> CreateOrAutoAcceptFriendRequestAsync(
        OrganizationId organizationId,
        FriendRequestId candidateRequestId,
        MemberId senderId,
        MemberId recipientId,
        string greeting,
        string source,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            (MemberId low, MemberId high) = ChatDomainPolicy.OrderDirectPairCanonical(senderId, recipientId);
            if (_friendships.ContainsKey((organizationId, low, high)))
            {
                return Task.FromResult((false, false, true, FriendRequestId.Empty));
            }

            FriendRequestRecord? existing = _friendRequests.Values.FirstOrDefault(r =>
                r.OrganizationId == organizationId
                && r.Status == FriendRequestStatus.Pending
                && ((r.SenderId == senderId && r.RecipientId == recipientId)
                    || (r.SenderId == recipientId && r.RecipientId == senderId)));

            if (existing is not null)
            {
                if (existing.SenderId == recipientId)
                {
                    _friendRequests[(organizationId, existing.Id)] = existing with { Status = FriendRequestStatus.Accepted };
                    _friendships[(organizationId, low, high)] = nowUtc;
                    return Task.FromResult((false, true, false, existing.Id));
                }

                return Task.FromResult((false, false, false, existing.Id));
            }

            FriendRequestRecord record = new()
            {
                OrganizationId = organizationId,
                Id = candidateRequestId,
                SenderId = senderId,
                RecipientId = recipientId,
                PeerMemberId = recipientId,
                PeerDisplayName = recipientId.Value.ToString("N")[..6],
                PeerEmail = string.Empty,
                Greeting = greeting,
                Source = source,
                Status = FriendRequestStatus.Pending,
                CreatedAt = nowUtc,
            };

            _friendRequests[(organizationId, candidateRequestId)] = record;
            return Task.FromResult((true, false, false, candidateRequestId));
        }
    }

    public Task<(bool Updated, MemberId SenderId)> RespondFriendRequestAsync(
        OrganizationId organizationId,
        FriendRequestId requestId,
        MemberId recipientId,
        bool accept,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_friendRequests.TryGetValue((organizationId, requestId), out FriendRequestRecord? existing)
                || existing.RecipientId != recipientId
                || existing.Status != FriendRequestStatus.Pending)
            {
                return Task.FromResult((false, MemberId.Empty));
            }

            _friendRequests[(organizationId, requestId)] = existing with
            {
                Status = accept ? FriendRequestStatus.Accepted : FriendRequestStatus.Rejected,
            };

            if (accept)
            {
                (MemberId low, MemberId high) = ChatDomainPolicy.OrderDirectPairCanonical(existing.SenderId, recipientId);
                _friendships[(organizationId, low, high)] = nowUtc;
            }

            return Task.FromResult((true, existing.SenderId));
        }
    }

    public Task<(bool Cancelled, MemberId RecipientId)> CancelFriendRequestAsync(
        OrganizationId organizationId,
        FriendRequestId requestId,
        MemberId senderId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = nowUtc;
        _ = ct;
        lock (_gate)
        {
            if (!_friendRequests.TryGetValue((organizationId, requestId), out FriendRequestRecord? existing)
                || existing.SenderId != senderId
                || existing.Status != FriendRequestStatus.Pending)
            {
                return Task.FromResult((false, MemberId.Empty));
            }

            _friendRequests[(organizationId, requestId)] = existing with { Status = FriendRequestStatus.Cancelled };
            return Task.FromResult((true, existing.RecipientId));
        }
    }

    public Task<bool> RemoveFriendAsync(
        OrganizationId organizationId,
        MemberId memberId,
        MemberId peerMemberId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            (MemberId low, MemberId high) = ChatDomainPolicy.OrderDirectPairCanonical(memberId, peerMemberId);
            return Task.FromResult(_friendships.Remove((organizationId, low, high)));
        }
    }

    public Task<IReadOnlyList<RoomInvitationRecord>> ListPendingRoomInvitationsAsync(
        OrganizationId organizationId,
        MemberId inviteeId,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            List<RoomInvitationRecord> result =
            [
                .. _roomInvitations.Values
                    .Where(i => i.OrganizationId == organizationId
                        && i.InviteeId == inviteeId
                        && i.Status == RoomInvitationStatus.Pending)
                    .OrderByDescending(static i => i.CreatedAt),
            ];
            return Task.FromResult<IReadOnlyList<RoomInvitationRecord>>(result);
        }
    }

    public Task<(bool Created, RoomInvitationId InvitationId)> CreateRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId candidateInvitationId,
        RoomId roomId,
        MemberId inviterId,
        MemberId inviteeId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            bool exists = _roomInvitations.Values.Any(i =>
                i.OrganizationId == organizationId
                && i.RoomId == roomId
                && i.InviteeId == inviteeId
                && i.Status == RoomInvitationStatus.Pending);

            if (exists)
            {
                return Task.FromResult((false, RoomInvitationId.Empty));
            }

            string roomName = _rooms.TryGetValue((organizationId, roomId), out RoomRecord? room)
                ? (room.Name ?? string.Empty)
                : string.Empty;
            int memberCount = room?.MemberCount ?? 0;

            RoomInvitationRecord record = new()
            {
                OrganizationId = organizationId,
                Id = candidateInvitationId,
                RoomId = roomId,
                RoomName = roomName,
                RoomAvatarObjectId = room?.AvatarObjectId,
                MemberCount = memberCount,
                InviterId = inviterId,
                InviterDisplayName = inviterId.Value.ToString("N")[..6],
                InviteeId = inviteeId,
                Status = RoomInvitationStatus.Pending,
                CreatedAt = nowUtc,
            };

            _roomInvitations[(organizationId, candidateInvitationId)] = record;
            return Task.FromResult((true, candidateInvitationId));
        }
    }

    public Task<(bool Updated, RoomId RoomId, MemberId InviterId)> RespondRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId invitationId,
        MemberId inviteeId,
        bool accept,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = nowUtc;
        _ = ct;
        lock (_gate)
        {
            if (!_roomInvitations.TryGetValue((organizationId, invitationId), out RoomInvitationRecord? existing)
                || existing.InviteeId != inviteeId
                || existing.Status != RoomInvitationStatus.Pending)
            {
                return Task.FromResult((false, RoomId.Empty, MemberId.Empty));
            }

            _roomInvitations[(organizationId, invitationId)] = existing with
            {
                Status = accept ? RoomInvitationStatus.Accepted : RoomInvitationStatus.Rejected,
            };

            return Task.FromResult((true, existing.RoomId, existing.InviterId));
        }
    }

    public Task<RoomInvitationAcceptResult> AcceptRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId invitationId,
        MemberId inviteeId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        _ = ct;
        lock (_gate)
        {
            if (!_roomInvitations.TryGetValue((organizationId, invitationId), out RoomInvitationRecord? existing)
                || existing.InviteeId != inviteeId
                || existing.Status != RoomInvitationStatus.Pending)
            {
                return Task.FromResult(RoomInvitationAcceptResult.NotFound);
            }

            if (!_rooms.TryGetValue((organizationId, existing.RoomId), out RoomRecord? room) || room.ArchivedAt is not null)
            {
                return Task.FromResult(RoomInvitationAcceptResult.RoomUnavailable);
            }

            _roomInvitations[(organizationId, invitationId)] = existing with { Status = RoomInvitationStatus.Accepted };

            bool added = !_members.ContainsKey((organizationId, existing.RoomId, inviteeId));
            if (added)
            {
                _members[(organizationId, existing.RoomId, inviteeId)] = new RoomMemberRecord
                {
                    OrganizationId = organizationId,
                    RoomId = existing.RoomId,
                    MemberId = inviteeId,
                    Role = RoomMemberRole.Member,
                    JoinedAt = nowUtc,
                    JoinedSeq = room.LastSeq,
                };
                _rooms[(organizationId, existing.RoomId)] = room with { MemberCount = room.MemberCount + 1 };
            }

            return Task.FromResult(new RoomInvitationAcceptResult
            {
                Status = RoomInvitationAcceptStatus.Accepted,
                RoomId = existing.RoomId,
                InviterId = existing.InviterId,
                MemberAdded = added,
                RoomLastSeq = room.LastSeq,
                RoomMetadataVersion = room.MetadataVersion,
                AllowNewMemberHistory = room.AllowNewMemberHistory,
            });
        }
    }
}
