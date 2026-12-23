// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles;

public sealed partial class InMemoryChatStore
{
    private readonly Dictionary<(OrganizationId OrganizationId, MemberId MemberId), bool> _allowStrangerMessages = [];
    private readonly Dictionary<(OrganizationId OrganizationId, MemberId Low, MemberId High), DateTimeOffset> _friendships = [];
    private readonly Dictionary<(OrganizationId OrganizationId, FriendRequestId Id), FriendRequestRecord> _friendRequests = [];
    private readonly Dictionary<(OrganizationId OrganizationId, RoomInvitationId Id), RoomInvitationRecord> _roomInvitations = [];

    // Double-only state: the records no longer expose recipient/invitee, so the double keeps them privately.
    private readonly Dictionary<(OrganizationId OrganizationId, FriendRequestId Id), MemberId> _friendRequestRecipients = [];
    private readonly Dictionary<(OrganizationId OrganizationId, RoomInvitationId Id), MemberId> _roomInvitees = [];

    private MemberId RecipientOf(FriendRequestRecord record)
        => _friendRequestRecipients.GetValueOrDefault((record.OrganizationId, record.Id));

    private MemberId InviteeOf(RoomInvitationRecord record)
        => _roomInvitees.GetValueOrDefault((record.OrganizationId, record.Id));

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

    public bool CanSendDirectMessage(
        OrganizationId organizationId,
        MemberId senderId,
        MemberId recipientId)
    {
        lock (_gate)
        {
            (MemberId low, MemberId high) = ChatDomainPolicy.OrderDirectPairCanonical(senderId, recipientId);
            if (_friendships.ContainsKey((organizationId, low, high)))
            {
                return true;
            }

            return !_allowStrangerMessages.TryGetValue((organizationId, recipientId), out bool allowed) || allowed;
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
            foreach (KeyValuePair<(OrganizationId OrganizationId, MemberId Low, MemberId High), DateTimeOffset> kv in _friendships)
            {
                if (kv.Key.OrganizationId != organizationId || (kv.Key.Low != memberId && kv.Key.High != memberId))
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
                        && this.RecipientOf(r) == memberId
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
                && ((r.SenderId == senderId && this.RecipientOf(r) == recipientId)
                    || (r.SenderId == recipientId && this.RecipientOf(r) == senderId)));

            CounterRequestOutcome outcome = FriendRequestTransitions.ResolveCounterRequest(
                existing is not null,
                existing?.SenderId ?? MemberId.Empty,
                recipientId);
            if (existing is not null)
            {
                if (outcome == CounterRequestOutcome.AutoAccept)
                {
                    _friendRequests[(organizationId, existing.Id)] = existing with
                    {
                        Status = FriendRequestTransitions.Decide(
                            FriendRequestStatus.Pending,
                            FriendRequestActor.Recipient,
                            FriendRequestAction.Accept).NewStatus,
                    };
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
                PeerMemberId = recipientId,
                PeerDisplayName = recipientId.Value.ToString("N")[..6],
                PeerEmail = string.Empty,
                Greeting = greeting,
                Source = source,
                Status = FriendRequestStatus.Pending,
                CreatedAt = nowUtc,
            };

            _friendRequests[(organizationId, candidateRequestId)] = record;
            _friendRequestRecipients[(organizationId, candidateRequestId)] = recipientId;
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
            if (!_friendRequests.TryGetValue((organizationId, requestId), out FriendRequestRecord? existing))
            {
                return Task.FromResult((false, MemberId.Empty));
            }

            FriendRequestTransition decision = FriendRequestTransitions.Decide(
                existing.Status,
                FriendRequestTransitions.ResolveActor(recipientId, existing.SenderId, this.RecipientOf(existing)),
                FriendRequestTransitions.ActionFor(accept));
            if (!decision.Allowed)
            {
                return Task.FromResult((false, MemberId.Empty));
            }

            _friendRequests[(organizationId, requestId)] = existing with { Status = decision.NewStatus };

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
            if (!_friendRequests.TryGetValue((organizationId, requestId), out FriendRequestRecord? existing))
            {
                return Task.FromResult((false, MemberId.Empty));
            }

            FriendRequestTransition decision = FriendRequestTransitions.Decide(
                existing.Status,
                FriendRequestTransitions.ResolveActor(senderId, existing.SenderId, this.RecipientOf(existing)),
                FriendRequestAction.Cancel);
            if (!decision.Allowed)
            {
                return Task.FromResult((false, MemberId.Empty));
            }

            _friendRequests[(organizationId, requestId)] = existing with { Status = decision.NewStatus };
            return Task.FromResult((true, this.RecipientOf(existing)));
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

    /// <summary>
    /// Writes a pending invitation as it is, also for a member of the room: the store no longer writes one, but rows written
    /// before can still hold it.
    /// </summary>
    public RoomInvitationId SeedRoomInvitation(OrganizationId organizationId, RoomId roomId, MemberId inviterId, MemberId inviteeId, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            RoomInvitationId id = RoomInvitationId.NewVersion7();
            this.AddPendingInvitation(_rooms[(organizationId, roomId)], id, inviterId, inviteeId, nowUtc);
            return id;
        }
    }

    // Called under _gate.
    private void AddPendingInvitation(RoomRecord room, RoomInvitationId id, MemberId inviterId, MemberId inviteeId, DateTimeOffset nowUtc)
    {
        _roomInvitations[(room.OrganizationId, id)] = new RoomInvitationRecord
        {
            OrganizationId = room.OrganizationId,
            Id = id,
            RoomId = room.Id,
            RoomName = room.Name ?? string.Empty,
            RoomAvatarObjectId = room.AvatarObjectId,
            MemberCount = room.MemberCount,
            InviterId = inviterId,
            InviterDisplayName = inviterId.Value.ToString("N")[..6],
            Status = RoomInvitationStatus.Pending,
            CreatedAt = nowUtc,
        };
        _roomInvitees[(room.OrganizationId, id)] = inviteeId;
    }

    // Called under _gate by the membership writes, like the SQL that closes a pending invitation in their transaction.
    private RoomInvitationId ClosePendingInvitation(OrganizationId organizationId, RoomId roomId, MemberId inviteeId, RoomInvitationStatus status)
    {
        RoomInvitationRecord? pending = _roomInvitations.Values.FirstOrDefault(i =>
            i.OrganizationId == organizationId
            && i.RoomId == roomId
            && this.InviteeOf(i) == inviteeId
            && i.Status == RoomInvitationStatus.Pending);
        if (pending is null)
        {
            return RoomInvitationId.Empty;
        }

        _roomInvitations[(organizationId, pending.Id)] = pending with { Status = status };
        return pending.Id;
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
                        && this.InviteeOf(i) == inviteeId
                        && i.Status == RoomInvitationStatus.Pending)
                    .OrderByDescending(static i => i.CreatedAt),
            ];
            return Task.FromResult<IReadOnlyList<RoomInvitationRecord>>(result);
        }
    }

    public Task<(RoomInvitationCreateStatus Status, RoomInvitationId InvitationId)> CreateRoomInvitationAsync(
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
            if (!_rooms.TryGetValue((organizationId, roomId), out RoomRecord? room))
            {
                return Task.FromResult((RoomInvitationCreateStatus.RoomNotFound, RoomInvitationId.Empty));
            }

            if (room.ArchivedAt is not null)
            {
                return Task.FromResult((RoomInvitationCreateStatus.RoomArchived, RoomInvitationId.Empty));
            }

            if (_members.ContainsKey((organizationId, roomId, inviteeId)))
            {
                return Task.FromResult((RoomInvitationCreateStatus.AlreadyMember, RoomInvitationId.Empty));
            }

            bool exists = _roomInvitations.Values.Any(i =>
                i.OrganizationId == organizationId
                && i.RoomId == roomId
                && this.InviteeOf(i) == inviteeId
                && i.Status == RoomInvitationStatus.Pending);

            if (exists)
            {
                return Task.FromResult((RoomInvitationCreateStatus.AlreadyInvited, RoomInvitationId.Empty));
            }

            this.AddPendingInvitation(room, candidateInvitationId, inviterId, inviteeId, nowUtc);
            return Task.FromResult((RoomInvitationCreateStatus.Created, candidateInvitationId));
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
            if (!_roomInvitations.TryGetValue((organizationId, invitationId), out RoomInvitationRecord? existing))
            {
                return Task.FromResult((false, RoomId.Empty, MemberId.Empty));
            }

            RoomInvitationTransition decision = RoomInvitationTransitions.Decide(
                existing.Status,
                RoomInvitationTransitions.ResolveActor(inviteeId, existing.InviterId, this.InviteeOf(existing)),
                RoomInvitationTransitions.ActionFor(accept));
            if (!decision.Allowed)
            {
                return Task.FromResult((false, RoomId.Empty, MemberId.Empty));
            }

            _roomInvitations[(organizationId, invitationId)] = existing with { Status = decision.NewStatus };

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
            if (!_roomInvitations.TryGetValue((organizationId, invitationId), out RoomInvitationRecord? existing))
            {
                return Task.FromResult(RoomInvitationAcceptResult.NotFound);
            }

            RoomInvitationTransition decision = RoomInvitationTransitions.Decide(
                existing.Status,
                RoomInvitationTransitions.ResolveActor(inviteeId, existing.InviterId, this.InviteeOf(existing)),
                RoomInvitationAction.Accept);
            if (!decision.Allowed)
            {
                return Task.FromResult(RoomInvitationAcceptResult.NotFound);
            }

            if (!_rooms.TryGetValue((organizationId, existing.RoomId), out RoomRecord? room) || room.ArchivedAt is not null)
            {
                return Task.FromResult(RoomInvitationAcceptResult.RoomUnavailable);
            }

            _roomInvitations[(organizationId, invitationId)] = existing with { Status = decision.NewStatus };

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
                    ClearedBeforeSeq = this.ClearedOnJoin(room),
                };
                _rooms[(organizationId, existing.RoomId)] = room with { MemberCount = room.MemberCount + 1 };
            }

            return Task.FromResult(new RoomInvitationAcceptResult
            {
                Status = RoomInvitationAcceptStatus.Accepted,
                RoomId = existing.RoomId,
                InviterId = existing.InviterId,
                RoomMetadataVersion = room.MetadataVersion,
            });
        }
    }
}
