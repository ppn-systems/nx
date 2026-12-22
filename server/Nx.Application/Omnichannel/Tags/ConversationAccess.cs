// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Application.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Identity;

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
}
