// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Roles;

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

    /// <summary>Lists distinct member identifiers in <paramref name="organizationId"/> holding a live assignment to any role in <paramref name="roleIds"/>.</summary>
    Task<IReadOnlyList<MemberId>> ListMembersByRolesAsync(
        OrganizationId organizationId,
        IReadOnlyList<RoleId> roleIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Creates (<c>role.Revision == 0</c>) or updates a custom RBAC role inside <paramref name="organizationId"/>. Returns
    /// <see langword="null"/> and writes nothing when a creation's slug is taken, or when the stored role of an update is
    /// gone or no longer at <c>role.Revision</c>.
    /// </summary>
    /// <remarks>
    /// Here and in the other role writes, <c>decidedOn</c> is the stamp of the catalog the caller decided on. When the
    /// committed catalog has another one, nothing is written and the result says the catalog changed. The comparison is
    /// made while no other role can be written. <see langword="null"/> is for a write that rests on no such decision.
    /// </remarks>
    Task<RoleUpsertOutcome> UpsertOrganizationRoleAsync(
        OrganizationId organizationId,
        OrganizationRoleDefinition role,
        AuditLogEntry auditEntry,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes a non-system custom RBAC role inside <paramref name="organizationId"/> and returns the members that held a live
    /// assignment to it when it was deleted; no holders list (<see langword="null"/>) when nothing was deleted, because the catalog changed, the role is gone or
    /// no longer at <paramref name="revision"/>.
    /// </summary>
    Task<RoleDeleteOutcome> DeleteCustomOrganizationRoleAsync(
        OrganizationId organizationId,
        RoleId roleId,
        string slug,
        long revision,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct = default);

    /// <summary>
    /// Replaces all RBAC roles assigned to <paramref name="targetMemberId"/> and bumps <c>permission_epoch</c>.
    /// The stored summary is computed from the new assignments and the committed role catalog in the same transaction.
    /// Returns <c>Conflict</c> without writing anything when <paramref name="keepsPermanentOwnerRole"/> is false and the target is
    /// an active owner while no other active owner holds the role without an expiry, and <c>Stale</c> when
    /// <paramref name="basedOn"/> is given and the stored grants that have not expired are not those.
    /// </summary>
    Task<SetMemberRolesOutcome> SetMemberRolesAsync(
        OrganizationId organizationId,
        MemberId targetMemberId,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        bool keepsPermanentOwnerRole,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        IReadOnlyList<MemberRoleGrant>? basedOn,
        RoleCatalogStamp? decidedOn,
        CancellationToken ct = default);

    /// <summary>
    /// Reads <paramref name="memberId"/>'s role assignments and, only when there is at least one, the whole role catalog,
    /// in one tenant-scoped read-only transaction.
    /// </summary>
    Task<MemberPermissionInputs> LoadMemberPermissionInputsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);
}
