// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Contacts;

/// <summary>
/// Result of sending an intra-organization friend request.
/// </summary>
public sealed record SendFriendRequestResult
{
    /// <summary>Operation outcome status.</summary>
    public required OpStatus Status { get; init; }

    /// <summary>Created friend request identifier, or <see cref="FriendRequestId.Empty"/>.</summary>
    public FriendRequestId RequestId { get; init; }

    /// <summary>True when a reciprocal pending request was automatically accepted.</summary>
    public bool AutoAccepted { get; init; }
}
