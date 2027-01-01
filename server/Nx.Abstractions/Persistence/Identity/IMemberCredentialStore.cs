// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// Segregated persistence port for provisioning member accounts and updating their profiles.
/// </summary>
public interface IMemberCredentialStore
{
    /// <summary>Creates a pre-provisioned member with password hash and RBAC roles inside <paramref name="organizationId"/>.</summary>
    Task CreateProvisionedMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>
    /// Creates a member like <see cref="CreateProvisionedMemberAsync"/> with roles a caller was allowed to give. Writes
    /// nothing and answers <see cref="OpStatus.Stale"/> when the committed role catalog no longer has the stamp
    /// <paramref name="decidedOn"/> of the catalog that was decided on, and <see cref="OpStatus.Conflict"/> when the e-mail
    /// is taken.
    /// </summary>
    Task<OpStatus> TryCreateMemberWithDecidedRolesAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        RoleCatalogStamp decidedOn,
        CancellationToken ct = default);

    /// <summary>
    /// Creates <paramref name="member"/> like <see cref="CreateProvisionedMemberAsync"/>, but only while
    /// <paramref name="organizationId"/> has no member row of any status. The check and the insert are one transaction,
    /// so concurrent callers create one member. Returns <see langword="false"/> without writing anything otherwise.
    /// </summary>
    Task<bool> TryCreateFirstMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>Whether <paramref name="organizationId"/> has any member row, disabled and erased ones included.</summary>
    Task<bool> HasAnyMemberAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>
    /// Updates a member's profile columns inside <paramref name="organizationId"/>. Returns <see cref="OpStatus.Invalid"/> and
    /// changes nothing when a new picture id is no longer a committed object of its purpose, and
    /// <see cref="OpStatus.NotFound"/> when there is no such member.
    /// </summary>
    Task<(OpStatus Status, MemberRecord? Member)> UpdateMemberProfileAsync(
        OrganizationId organizationId,
        MemberRecord updatedMember,
        CancellationToken ct = default);
}
