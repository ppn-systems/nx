// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Contacts;

/// <summary>
/// Relationship state between the signed-in member and another colleague in the same organization.
/// </summary>
public enum ContactRelationshipKind
{
    /// <summary>No friendship or pending request exists (treated as a stranger in 1-1 DMs).</summary>
    None = 0,

    /// <summary>Accepted intra-organization friend.</summary>
    Friend = 1,

    /// <summary>Colleague sent a pending friend request to the signed-in member.</summary>
    PendingIncoming = 2,

    /// <summary>Signed-in member sent a pending friend request to this colleague.</summary>
    PendingOutgoing = 3,
}
