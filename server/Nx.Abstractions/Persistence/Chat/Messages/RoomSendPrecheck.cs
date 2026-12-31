// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Everything <c>SendMessageAsync</c> needs to evaluate its pre-send checks, read in one transaction.
/// </summary>
/// <remarks>
/// Advisory read taken without a lock; <see cref="IRoomTimelineStore.AppendMessageAsync"/> re-validates under the room lock.
/// </remarks>
public sealed record RoomSendPrecheck
{
    /// <summary>Gets the room, or <see langword="null"/> when it does not exist in the organization.</summary>
    public RoomRecord? Room { get; init; }

    /// <summary>Gets the caller's membership row, or <see langword="null"/> when the caller is not a member.</summary>
    public RoomMemberRecord? Membership { get; init; }

    /// <summary>Gets whether the caller may message the peer; <see langword="null"/> unless the room is a direct room.</summary>
    public bool? DirectMessageAllowed { get; init; }

    /// <summary>Gets the status of the caller and of each mention candidate that exists in the organization.</summary>
    public IReadOnlyDictionary<MemberId, MemberStatus> MemberStatuses { get; init; } = new Dictionary<MemberId, MemberStatus>();
}
