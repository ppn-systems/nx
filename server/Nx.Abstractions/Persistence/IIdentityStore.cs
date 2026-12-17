// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Persistence port for organization-isolated identity, invite, device-session, and audit records.
/// Every tenant-scoped operation requires <see cref="OrganizationId"/> as its first parameter.
/// </summary>
public interface IIdentityStore
{
    /// <summary>Looks up an existing immutable external identity binding.</summary>
    Task<ExternalIdentityBinding?> FindExternalIdentityAsync(
        IdentityProviderKind provider,
        string issuerKey,
        string subject,
        CancellationToken ct = default);

    /// <summary>Lists candidate organizations matching an IdP domain/tenant and optional slug hint for first-time invite binding.</summary>
    Task<IReadOnlyList<OrganizationRecord>> ListCandidateOrganizationsForSignInAsync(
        IdentityProviderKind provider,
        string? googleHostedDomain,
        string? entraTenantId,
        string? slugHint,
        CancellationToken ct = default);

    /// <summary>Gets an organization by identifier.</summary>
    Task<OrganizationRecord?> GetOrganizationAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Gets an organization by unique lowercase slug.</summary>
    Task<OrganizationRecord?> GetOrganizationBySlugAsync(string slug, CancellationToken ct = default);

    /// <summary>Finds a member by normalized email strictly inside <paramref name="organizationId"/>.</summary>
    Task<MemberRecord?> FindMemberByEmailAsync(
        OrganizationId organizationId,
        string normalizedEmail,
        CancellationToken ct = default);

    /// <summary>Resolves the owning organization and device session identifier for a presented token hash.</summary>
    Task<DeviceSessionTokenMatch?> ResolveSessionByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default);

    /// <summary>Gets a member strictly inside <paramref name="organizationId"/>.</summary>
    Task<MemberRecord?> GetMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>Finds an unconsumed, non-expired invite by normalized email strictly inside <paramref name="organizationId"/>.</summary>
    Task<AccountInviteRecord?> FindPendingInviteByEmailAsync(
        OrganizationId organizationId,
        string normalizedEmail,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically marks the invite consumed, activates the member, binds the external identity,
    /// creates/replaces the device session, and records an audit entry inside <paramref name="organizationId"/>.
    /// </summary>
    Task<DeviceSessionRecord> CompleteFirstSignInFromInviteAsync(
        OrganizationId organizationId,
        InviteId inviteId,
        ExternalIdentityRecord identity,
        DeviceSessionRecord newSession,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically updates external identity last-seen timestamp, creates/replaces the device session,
    /// and records an audit entry inside <paramref name="organizationId"/>.
    /// </summary>
    Task<DeviceSessionRecord> CreateOrReplaceDeviceSessionAsync(
        OrganizationId organizationId,
        ExternalIdentityRecord updatedIdentity,
        DeviceSessionRecord newSession,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>Gets a device session strictly inside <paramref name="organizationId"/>.</summary>
    Task<DeviceSessionRecord?> GetDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        CancellationToken ct = default);

    /// <summary>
    /// Atomically rotates the active token hash while retaining the previous hash for the overlap window
    /// and shifting up to three retired hashes for reuse/theft detection.
    /// </summary>
    Task<DeviceSessionRecord?> RotateDeviceSessionTokenAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        byte[] expectedCurrentTokenHash,
        byte[] newTokenHash,
        DateTimeOffset prevValidUntil,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        CancellationToken ct = default);

    /// <summary>Updates last-seen and idle expiration timestamps when authenticating with an overlap token.</summary>
    Task TouchDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        DateTimeOffset nowUtc,
        DateTimeOffset newIdleExpiresAt,
        CancellationToken ct = default);

    /// <summary>Revokes a single device session strictly inside <paramref name="organizationId"/> and records an audit entry.</summary>
    Task<bool> RevokeDeviceSessionAsync(
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        MemberId? requiredOwnerMemberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>Revokes all active device sessions for <paramref name="memberId"/> inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<DeviceSessionId>> RevokeAllMemberSessionsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>Revokes all active device sessions across <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<(MemberId MemberId, DeviceSessionId SessionId)>> RevokeAllOrganizationSessionsAsync(
        OrganizationId organizationId,
        SessionRevokeReason reason,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Creates or updates an organization tenant record.</summary>
    Task UpsertOrganizationAsync(OrganizationRecord organization, CancellationToken ct = default);

    /// <summary>Creates an invited member and its single-use invite strictly inside <paramref name="organizationId"/>.</summary>
    Task CreateInvitedMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        AccountInviteRecord invite,
        CancellationToken ct = default);

    /// <summary>Lists recent audit log entries strictly inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<AuditLogEntry>> ListAuditLogsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Creates a pre-provisioned member with password hash, optional invite, and RBAC roles inside <paramref name="organizationId"/>.</summary>
    Task CreateProvisionedMemberAsync(
        OrganizationId organizationId,
        MemberRecord member,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        AccountInviteRecord? optionalInvite,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);

    /// <summary>Activates an invited member if needed, creates/replaces a device session, and records an audit entry.</summary>
    Task<DeviceSessionRecord> CompletePasswordSignInAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool activateMember,
        DeviceSessionRecord newSession,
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

    /// <summary>Replaces all RBAC roles assigned to <paramref name="targetMemberId"/> and bumps <c>permission_epoch</c>.</summary>
    Task<int> SetMemberRolesAsync(
        OrganizationId organizationId,
        MemberId targetMemberId,
        IReadOnlyList<MemberRoleAssignment> roleAssignments,
        OrganizationRole summaryRole,
        OrganizationCapabilities summaryCapabilities,
        AuditLogEntry auditEntry,
        CancellationToken ct = default);
}
