// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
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

        IReadOnlyList<Guid> visible = await ListVisibleAsync(inbox, context.OrganizationId, context.MemberId, profile.ConversationIds, firstFound: true, ct)
            .ConfigureAwait(false);
        return visible.Count > 0;
    }

    /// <summary>
    /// Those of the conversations that a member without the assign permission sees; with <paramref name="firstFound"/>, only
    /// up to the first chunk that holds one.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> ListVisibleAsync(
        IInboxQueryStore inbox,
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<Guid> conversationIds,
        bool firstFound,
        CancellationToken ct)
    {
        List<Guid> found = [];
        for (int offset = 0; offset < conversationIds.Count && !(firstFound && found.Count > 0); offset += InboxService.MaxBulkConversations)
        {
            Guid[] chunk = [.. conversationIds.Skip(offset).Take(InboxService.MaxBulkConversations)];
            found.AddRange(await inbox
                .ListVisibleConversationIdsAsync(organizationId, memberId, applyVisibility: true, chunk, ct)
                .ConfigureAwait(false));
        }

        return found;
    }
}
