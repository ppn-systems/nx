// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Chat;
using Nx.Application.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Application.Omnichannel.Tags;

/// <summary>The one caller gate shared by the routing and caller access guards and the inbox, tag and quick-reply services.</summary>
internal static class ConversationAccess
{
    /// <summary>Requires an active caller holding <paramref name="permission"/>.</summary>
    public static async Task<OpStatus> GateAsync(
        IMemberDirectoryReader members,
        RequestContext context,
        string permission,
        CancellationToken ct)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(members, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(permission) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    /// <summary>Assigners see every contact; others need visibility of at least one of the contact's conversations.</summary>
    public static async Task<bool> CanSeeContactAsync(
        IInboxQueryStore inbox,
        RequestContext context,
        ContactProfile profile,
        CancellationToken ct)
    {
        if (context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            return true;
        }

        IReadOnlyList<Guid> all = profile.ConversationIds;
        for (int offset = 0; offset < all.Count; offset += InboxService.MaxBulkConversations)
        {
            Guid[] chunk = [.. all.Skip(offset).Take(InboxService.MaxBulkConversations)];
            IReadOnlyList<Guid> visible = await inbox
                .ListVisibleConversationIdsAsync(context.OrganizationId, context.MemberId, applyVisibility: true, chunk, ct)
                .ConfigureAwait(false);
            if (visible.Count > 0)
            {
                return true;
            }
        }

        return false;
    }
}
