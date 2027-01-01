// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Application.Chat;
using Nx.Application.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Application.Omnichannel;

/// <summary>The one permission check of a caller, shared by the routing and caller access guards and the contact, tag and quick-reply services.</summary>
internal static class OmnichannelAccess
{
    /// <summary>Requires an active caller holding <paramref name="permission"/>.</summary>
    public static async Task<OpStatus> RequirePermissionAsync(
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

    /// <summary>
    /// The one rule of who sees a contact. Assigners see every contact; others need visibility of one of its conversations,
    /// and a contact without any conversation is seen by the member who added it. <c>ContactVisibilitySqlColumns</c> is the same
    /// rule inside a statement.
    /// </summary>
    public static async Task<bool> CanSeeContactAsync(
        IInboxStore inbox,
        RequestContext context,
        ContactProfile profile,
        CancellationToken ct)
    {
        if (context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign))
        {
            return true;
        }

        if (profile.ConversationIds.Count == 0)
        {
            return profile.CreatedByMemberId == context.MemberId.Value;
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
        IInboxStore inbox,
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<Guid> conversationIds,
        bool firstFound,
        CancellationToken ct)
    {
        List<Guid> found = [];
        for (int offset = 0; offset < conversationIds.Count && !(firstFound && found.Count > 0); offset += ContactService.MaxBulkConversations)
        {
            Guid[] chunk = [.. conversationIds.Skip(offset).Take(ContactService.MaxBulkConversations)];
            found.AddRange(await inbox
                .ListVisibleConversationIdsAsync(organizationId, memberId, applyVisibility: true, chunk, ct)
                .ConfigureAwait(false));
        }

        return found;
    }
}
