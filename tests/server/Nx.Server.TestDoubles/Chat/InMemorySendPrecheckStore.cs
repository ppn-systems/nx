// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Contacts;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;

namespace Nx.Server.TestDoubles.Chat;

/// <summary>Composes the in-memory room, direct-message policy and member doubles into one <see cref="IRoomSendPrecheckStore"/>.</summary>
public sealed class InMemorySendPrecheckStore : IRoomSendPrecheckStore
{
    private readonly IRoomStore _rooms;
    private readonly InMemoryChatStore _directMessagePolicy;
    private readonly IMemberDirectoryReader _members;

    /// <summary>Initializes a new <see cref="InMemorySendPrecheckStore"/>.</summary>
    public InMemorySendPrecheckStore(IRoomStore rooms, IDirectMessagePolicyStore directMessagePolicy, IMemberDirectoryReader members)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(directMessagePolicy);
        ArgumentNullException.ThrowIfNull(members);
        _rooms = rooms;
        _directMessagePolicy = directMessagePolicy as InMemoryChatStore
            ?? throw new InvalidOperationException("InMemorySendPrecheckStore requires an InMemoryChatStore policy store.");
        _members = members;
    }

    /// <inheritdoc />
    public async Task<RoomSendPrecheck> GetSendPrecheckAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId callerId,
        IReadOnlyList<MemberId> mentionCandidates,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mentionCandidates);
        RoomRecord? room = await _rooms.GetRoomAsync(organizationId, roomId, ct).ConfigureAwait(false);
        RoomMemberRecord? membership = await _rooms.GetRoomMemberAsync(organizationId, roomId, callerId, ct).ConfigureAwait(false);

        Dictionary<MemberId, MemberStatus> statuses = [];
        MemberRecord? caller = await _members.GetMemberAsync(organizationId, callerId, ct).ConfigureAwait(false);
        if (caller is not null)
        {
            statuses[callerId] = caller.Status;
        }

        for (int i = 0; i < mentionCandidates.Count; i++)
        {
            MemberId id = mentionCandidates[i];
            if (statuses.ContainsKey(id))
            {
                continue;
            }

            MemberRecord? member = await _members.GetMemberAsync(organizationId, id, ct).ConfigureAwait(false);
            if (member is not null)
            {
                statuses[id] = member.Status;
            }
        }

        bool? directAllowed = null;
        if (room is { Kind: RoomKind.Direct })
        {
            InMemoryChatStore chat = _rooms as InMemoryChatStore
                ?? throw new InvalidOperationException("InMemorySendPrecheckStore requires an InMemoryChatStore room store to resolve direct peers.");
            if (chat.TryGetDirectPeer(organizationId, room.Id, callerId, out MemberId recipientId) && !recipientId.IsEmpty)
            {
                directAllowed = _directMessagePolicy.CanSendDirectMessage(organizationId, callerId, recipientId);
            }
        }

        return new RoomSendPrecheck
        {
            Room = room,
            Membership = membership,
            DirectMessageAllowed = directAllowed,
            MemberStatuses = statuses,
        };
    }
}
