// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Application service managing organization system/custom RBAC roles, inheritance DAG validation,
/// permission-subset anti-escalation, time-boxed assignments, and live permission fan-out.
/// </summary>
public interface IOrganizationRbacService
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

    /// <summary>Lists all system and custom roles in <paramref name="context"/>'s organization.</summary>
    Task<IReadOnlyList<OrganizationRoleDefinition>> ListRolesAsync(
        RequestContext context,
        CancellationToken ct = default);

    /// <summary>
    /// Creates or updates a custom RBAC role with strict priority, inheritance DAG validation,
    /// permission-subset anti-escalation, and live fan-out to transitively affected members.
    /// </summary>
    Task<UpsertCustomRoleOutcome> UpsertCustomRoleAsync(
        RequestContext context,
        UpsertCustomRoleCommand command,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes a custom (non-system) RBAC role if unused as a parent, caller holds its permissions and
    /// strictly higher priority, and pushes live permission updates to affected members.
    /// </summary>
    Task<OpStatus> DeleteCustomRoleAsync(
        RequestContext context,
        string slug,
        CancellationToken ct = default);

    /// <summary>Replaces all RBAC roles assigned to <paramref name="targetMemberId"/> and pushes live permission updates.</summary>
    Task<OpStatus> SetMemberRolesAsync(
        RequestContext context,
        MemberId targetMemberId,
        IReadOnlyList<string> roleSlugs,
        IReadOnlyList<DateTimeOffset?>? roleExpiresAtUtc = null,
        CancellationToken ct = default);
}
