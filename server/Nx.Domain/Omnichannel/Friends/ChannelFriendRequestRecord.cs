// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>
/// One friend lookup or friend request of a channel account. It never holds a phone, a display name or a greeting.
/// </summary>
public sealed record ChannelFriendRequestRecord
{
    /// <summary>Owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Row identifier; equals the connector command id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Channel account that performs the lookup or request.</summary>
    public required Guid ChannelAccountId { get; init; }

    /// <summary>Row kind.</summary>
    public required ChannelFriendRequestKind Kind { get; init; }

    /// <summary>Progress or outcome.</summary>
    public required ChannelFriendRequestStatus Status { get; init; }

    /// <summary>Provider user id of the found user (pseudonymous; kept for the cooldown), when known.</summary>
    public string? ProviderUserId { get; init; }

    /// <summary>For a send, the lookup row it follows.</summary>
    public Guid? RelatedRequestId { get; init; }

    /// <summary>For an answer, the conversation of the card.</summary>
    public Guid? ConversationId { get; init; }

    /// <summary>For an answer, the message sequence of the card.</summary>
    public long? Seq { get; init; }

    /// <summary>Member that started the lookup or request.</summary>
    public required MemberId RequestedByMemberId { get; init; }

    /// <summary>Short snake_case failure code; never provider text.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>UTC creation time.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>UTC last update time.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }
}
