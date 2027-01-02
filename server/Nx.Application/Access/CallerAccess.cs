// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identity.Members;

namespace Nx.Application.Access;

/// <summary>Who asks, and whether they may: the checks of a caller that the application services share.</summary>
internal static class CallerAccess
{
    /// <summary>
    /// Requires an identified caller holding <paramref name="permission"/>, as the connection's snapshot says; nothing is
    /// read. Answers <see cref="OpStatus.Unauthorized"/> without an identity and <see cref="OpStatus.Forbidden"/> without
    /// the permission.
    /// </summary>
    public static OpStatus RequirePermission(RequestContext context, string permission)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(permission) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    /// <summary>
    /// Requires a caller whose member is read as active and who holds <paramref name="permission"/>. Answers
    /// <see cref="OpStatus.Unauthorized"/> for a caller who is not an active member and <see cref="OpStatus.Forbidden"/>
    /// without the permission.
    /// </summary>
    public static async Task<OpStatus> RequireActivePermissionAsync(
        IMemberDirectoryReader members,
        RequestContext context,
        string permission,
        CancellationToken ct)
    {
        MemberRecord? caller = await GetActiveCallerAsync(members, context, ct).ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(permission) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    /// <summary>The member of the caller when it is identified and active, otherwise <see langword="null"/>.</summary>
    public static async Task<MemberRecord?> GetActiveCallerAsync(
        IMemberDirectoryReader members,
        RequestContext context,
        CancellationToken ct)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return null;
        }

        MemberRecord? member = await members
            .GetMemberAsync(context.OrganizationId, context.MemberId, ct)
            .ConfigureAwait(false);

        return member is not null && member.Status == MemberStatus.Active ? member : null;
    }
}
