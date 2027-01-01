// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Identity.Members;

/// <summary>
/// Shared "caller may act on target member" authority decision: resolves the target's effective permissions once and
/// maps the pure <see cref="RoleAuthorizationPolicy"/> decision to a status. Lookup, self and erasure checks stay with callers.
/// </summary>
internal static class MemberTargetAuthorityGuard
{
    /// <summary>Returns <see cref="OpStatus.Ok"/> when the caller outranks the target and holds all its permissions; otherwise <see cref="OpStatus.Forbidden"/>.</summary>
    public static async Task<OpStatus> RequireAuthorityOverAsync(
        IMemberPermissionResolver permissionResolver,
        EffectivePermissionSet callerPermissions,
        MemberRecord target,
        CancellationToken ct = default)
    {
        EffectivePermissionSet targetPermissions = await permissionResolver
            .ResolveEffectivePermissionsAsync(target, ct)
            .ConfigureAwait(false);
        return RoleAuthorizationPolicy.CanActOnMemberPermissions(callerPermissions, targetPermissions)
            ? OpStatus.Ok
            : OpStatus.Forbidden;
    }
}
