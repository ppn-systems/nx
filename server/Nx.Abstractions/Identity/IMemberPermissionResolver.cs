// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Segregated application service resolving and refreshing runtime effective RBAC permissions.
/// </summary>
public interface IMemberPermissionResolver
{
    /// <summary>
    /// Resolves the effective RBAC permission set for <paramref name="member"/>,
    /// evaluating inheritance and filtering expired time-boxed role assignments.
    /// </summary>
    Task<EffectivePermissionSet> ResolveEffectivePermissionsAsync(
        MemberRecord member,
        CancellationToken ct = default);

    /// <summary>
    /// Recomputes live permissions for <paramref name="memberId"/>, updates summary columns + epoch,
    /// and pushes <c>MemberPermissionsChanged</c> to connected sessions.
    /// </summary>
    Task<EffectivePermissionSet> RefreshMemberPermissionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool forceEmptyWhenNoAssignments,
        CancellationToken ct = default);

    /// <summary>
    /// Checks whether <paramref name="currentPermissions"/> contains an expired time-boxed role grant at the current UTC instant,
    /// refreshing and pushing the updated permission snapshot if so; returns <see langword="null"/> when still valid.
    /// </summary>
    ValueTask<EffectivePermissionSet?> RefreshPermissionsIfExpiredAsync(
        OrganizationId organizationId,
        MemberId memberId,
        EffectivePermissionSet currentPermissions,
        CancellationToken ct = default);
}
