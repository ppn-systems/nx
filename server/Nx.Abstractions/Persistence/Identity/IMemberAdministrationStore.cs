// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// Segregated persistence port for administrator-driven member mutations (disable, enable, identity update, password reset).
/// </summary>
public interface IMemberAdministrationStore
{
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
    /// Atomically writes a member's display name and normalized email and commits the audit row. A null value leaves that
    /// column alone, and only a column whose stored value differs, read under the member's row lock, is written.
    /// <paramref name="auditFor"/> gets whether the name and whether the email really change. Returns
    /// <see cref="MemberMutationStatus.Unchanged"/>, with no audit row, when neither does, and
    /// <see cref="MemberMutationStatus.Conflict"/> when another member already uses the email.
    /// </summary>
    Task<MemberMutationOutcome> UpdateMemberIdentityAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string? displayName,
        string? emailNormalized,
        Func<bool, bool, AuditLogEntry> auditFor,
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
}
