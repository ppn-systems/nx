// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// Segregated persistence port for organization RBAC role definitions and member role assignments.
/// </summary>
public interface IOrganizationRoleStore
{
    /// <summary>Seeds built-in system RBAC roles idempotently for <paramref name="organizationId"/>.</summary>
    Task EnsureSystemRolesSeededAsync(
        OrganizationId organizationId,
        IReadOnlyList<OrganizationRoleDefinition> systemRoles,
        CancellationToken ct = default);

    /// <summary>Lists all system and custom RBAC roles in <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<OrganizationRoleDefinition>> ListOrganizationRolesAsync(
        OrganizationId organizationId,
        CancellationToken ct = default);

    /// <summary>Lists all RBAC role assignments (including optional expiration timestamps) for <paramref name="memberId"/> in <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<MemberAssignedRole>> ListMemberRoleAssignmentsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Lists all RBAC role assignments for every member in <paramref name="memberIds"/> inside <paramref name="organizationId"/> in one read.
    /// Empty input returns an empty list without touching the store.
    /// </summary>
    Task<IReadOnlyList<(MemberId MemberId, MemberAssignedRole Assignment)>> ListMemberRoleAssignmentsForMembersAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default);

    /// <summary>Lists distinct member identifiers in <paramref name="organizationId"/> holding a live assignment to any role in <paramref name="roleIds"/>.</summary>
    Task<IReadOnlyList<MemberId>> ListMembersByRolesAsync(
        OrganizationId organizationId,
        IReadOnlyList<RoleId> roleIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Updates a member's summary role/capabilities and bumps <c>permission_epoch</c> without altering <c>member_role</c>.</summary>
    Task<int> UpdateMemberRoleSummaryAndBumpEpochAsync(
        OrganizationId organizationId,
        MemberId memberId,
        OrganizationRole summaryRole,
        OrganizationCapabilities summaryCapabilities,
        CancellationToken ct = default);

    /// <summary>
    /// Updates the summary role/capabilities of every member in <paramref name="updates"/> and bumps each <c>permission_epoch</c> in one write.
    /// Returns one entry per updated row; a member id that matches no row is absent. Empty input returns an empty list without touching the store.
    /// </summary>
    Task<IReadOnlyList<(MemberId MemberId, int PermissionEpoch)>> UpdateMemberRoleSummariesAndBumpEpochAsync(
        OrganizationId organizationId,
        IReadOnlyList<MemberRoleSummaryUpdate> updates,
        CancellationToken ct = default);

    /// <summary>Creates or updates a custom RBAC role inside <paramref name="organizationId"/>.</summary>
    Task<OrganizationRoleDefinition> UpsertOrganizationRoleAsync(
        OrganizationId organizationId,
        OrganizationRoleDefinition role,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>Deletes a non-system custom RBAC role inside <paramref name="organizationId"/>.</summary>
    Task<bool> DeleteCustomOrganizationRoleAsync(
        OrganizationId organizationId,
        string slug,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>
    /// Replaces all RBAC roles assigned to <paramref name="targetMemberId"/> and bumps <c>permission_epoch</c>.
    /// Returns <c>Conflict</c> without writing anything when <paramref name="keepsOwnerRole"/> is false and the target is the only active owner.
    /// </summary>
    Task<SetMemberRolesOutcome> SetMemberRolesAsync(
        OrganizationId organizationId,
        MemberId targetMemberId,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        OrganizationRole summaryRole,
        OrganizationCapabilities summaryCapabilities,
        bool keepsOwnerRole,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);
}
