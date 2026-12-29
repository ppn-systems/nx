// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Application.Omnichannel.Inbox;

/// <summary>Who may see a contact: the rule of reading one, shared by everything that hangs off a contact.</summary>
internal static class ContactVisibility
{
    /// <summary>Assigners see every contact; others need visibility of at least one of the contact's conversations.</summary>
    public static async Task<bool> CanSeeAsync(IInboxQueryStore inbox, RequestContext context, ContactProfile profile, CancellationToken ct)
    {
        if (CallerAccessGuard.HasAssign(context))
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
