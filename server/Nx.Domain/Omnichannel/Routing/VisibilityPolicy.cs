// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identity.Roles;

namespace Nx.Domain.Omnichannel.Routing;

/// <summary>Pure visibility rules for omnichannel conversations.</summary>
public static class VisibilityPolicy
{
    /// <summary>
    /// Whether the member sees every conversation and contact of the organization, whatever the visibility mode: those who
    /// may assign conversations do. Whether they may assign is a question of the permission itself.
    /// </summary>
    public static bool SeesEveryConversation(this EffectivePermissionSet permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return permissions.HasPermission(Permissions.OmnichannelConversationAssign);
    }

    /// <summary>
    /// Returns whether a member may see a conversation. Members who <see cref="SeesEveryConversation"/> see
    /// everything; others are limited by <paramref name="mode"/>.
    /// </summary>
    public static bool CanSee(VisibilityMode mode, bool canSeeAll, IReadOnlyList<Guid> assignees, Guid memberId)
    {
        ArgumentNullException.ThrowIfNull(assignees);
        if (canSeeAll || mode == VisibilityMode.All)
        {
            return true;
        }

        for (int i = 0; i < assignees.Count; i++)
        {
            if (assignees[i] == memberId)
            {
                return true;
            }
        }

        return mode == VisibilityMode.AssignedAndUnassigned && assignees.Count == 0;
    }
}
