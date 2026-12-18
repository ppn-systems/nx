// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Segregated persistence port for provisioning member accounts and updating password credentials.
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

    /// <summary>Updates a member's password hash and clears/sets <c>must_change_password</c> inside <paramref name="organizationId"/>.</summary>
    Task UpdateMemberPasswordAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string newPasswordHash,
        bool mustChangePassword,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically disables a member, revokes all their sessions with <paramref name="reason"/>, and commits
    /// <paramref name="auditEntry"/>. Returns <see cref="MemberMutationStatus.Conflict"/> (nothing written) when the member is
    /// the last active holder of the Owner system role, and <see cref="MemberMutationStatus.Unchanged"/> when already disabled.
    /// </summary>
    Task<MemberMutationOutcome> DisableMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically moves a disabled member back to active and commits <paramref name="auditEntry"/>.
    /// Returns <see cref="MemberMutationStatus.Unchanged"/> when the member is not disabled.
    /// </summary>
    Task<MemberMutationOutcome> EnableMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically sets a member's display name and normalized email and commits <paramref name="auditEntry"/>.
    /// Returns <see cref="MemberMutationStatus.Conflict"/> when another member already uses the email.
    /// </summary>
    Task<MemberMutationOutcome> UpdateMemberIdentityAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string displayName,
        string emailNormalized,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically sets a new password hash with <c>must_change_password = true</c>, revokes all the member's sessions with
    /// <paramref name="reason"/>, and commits <paramref name="auditEntry"/>.
    /// </summary>
    Task<MemberMutationOutcome> ResetMemberPasswordAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string newPasswordHash,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>Updates a member's profile columns inside <paramref name="organizationId"/>.</summary>
    Task<MemberRecord?> UpdateMemberProfileAsync(
        OrganizationId organizationId,
        MemberRecord updatedMember,
        CancellationToken ct = default);
}
