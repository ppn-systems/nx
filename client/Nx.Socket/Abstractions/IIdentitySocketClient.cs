// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Identity;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Standalone password authentication, session management, member directory, profile, and RBAC operations.
/// </summary>
public interface IIdentitySocketClient
{
    /// <summary>Signs in with pre-provisioned organization slug, email, and password.</summary>
    Task<SignInWithPasswordOutcome> SignInWithPasswordAsync(
        string organizationSlug,
        string email,
        string password,
        Guid deviceId,
        string deviceName,
        CancellationToken ct = default);

    /// <summary>Authenticates and rotates an existing <c>nxs_</c> device session token after WireHello.</summary>
    Task<SessionAuthOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default);

    /// <summary>
    /// Signs out the current device session (or every device session when <paramref name="allDevices"/> is set).
    /// The reply is bounded to 3 seconds because the server may close the connection while handling the request.
    /// </summary>
    Task<OpStatus> SignOutSessionAsync(bool allDevices = false, CancellationToken ct = default);

    /// <summary>Revokes a specific device session (caller's own or, for admins, another member's).</summary>
    Task<OpStatus> RevokeDeviceSessionAsync(
        Guid targetMemberId,
        Guid targetDeviceSessionId,
        CancellationToken ct = default);

    /// <summary>Pre-provisions a member inside the caller's organization (<c>ExpiresAtUnixMs</c> 0 = permanent).</summary>
    Task<(OpStatus Status, Guid MemberId)> ProvisionMemberAsync(
        string email,
        string displayName,
        string initialPassword,
        bool mustChangePassword,
        RoleGrantWire[] roleGrants,
        CancellationToken ct = default);

    /// <summary>Changes the caller's own password.</summary>
    Task<OpStatus> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default);

    /// <summary>Lists all system and custom RBAC roles in the caller's organization.</summary>
    Task<(OpStatus Status, OrganizationRoleDefinitionWire[] Roles)> ListOrganizationRolesAsync(
        CancellationToken ct = default);

    /// <summary>Lists active members in the caller's organization.</summary>
    Task<(OpStatus Status, IReadOnlyList<OrganizationMemberSnapshot> Members)> ListOrganizationMembersAsync(
        CancellationToken ct = default);

    /// <summary>Creates or updates an organization RBAC role inside the caller's organization.</summary>
    Task<(OpStatus Status, Guid RoleId)> UpsertOrganizationRoleAsync(
        string slug,
        string displayName,
        short rolePriority,
        string[] permissions,
        string[]? inheritedRoleSlugs = null,
        CancellationToken ct = default);

    /// <summary>Deletes a custom (non-system) RBAC role inside the caller's organization.</summary>
    Task<OpStatus> DeleteOrganizationRoleAsync(string slug, CancellationToken ct = default);

    /// <summary>Replaces the RBAC roles assigned to a member in the caller's organization (<c>ExpiresAtUnixMs</c> 0 = permanent).</summary>
    Task<OpStatus> SetMemberRolesAsync(
        Guid targetMemberId,
        RoleGrantWire[] roleGrants,
        CancellationToken ct = default);

    /// <summary>Gets a member's profile inside the caller's organization.</summary>
    Task<(OpStatus Status, MemberProfileSnapshot? Profile)> GetMemberProfileAsync(
        Guid targetMemberId = default,
        CancellationToken ct = default);

    /// <summary>Updates the caller's own profile details and S3 avatar/cover references.</summary>
    Task<(OpStatus Status, MemberProfileSnapshot? Profile)> UpdateOwnProfileAsync(
        string displayName,
        string bioDescription,
        MemberGender gender,
        byte birthDay,
        byte birthMonth,
        short birthYear,
        string phoneNumber,
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct = default);

    /// <summary>Lists every member (any status) with roles, last seen and active device count.</summary>
    Task<(OpStatus Status, IReadOnlyList<AdminMemberSnapshot> Members)> ListMembersForAdminAsync(
        CancellationToken ct = default);

    /// <summary>Disables or re-enables a member account (disabling signs out all of its devices).</summary>
    Task<OpStatus> SetMemberDisabledAsync(Guid memberId, bool disabled, CancellationToken ct = default);

    /// <summary>Changes a member's display name and email.</summary>
    Task<OpStatus> UpdateMemberByAdminAsync(
        Guid memberId,
        string displayName,
        string email,
        CancellationToken ct = default);

    /// <summary>Sets a new password for a member (forces a change at next sign-in and signs out all devices).</summary>
    Task<OpStatus> ResetMemberPasswordAsync(Guid memberId, string newPassword, CancellationToken ct = default);

    /// <summary>Lists a member's device sessions.</summary>
    Task<(OpStatus Status, IReadOnlyList<DeviceSessionSnapshot> Sessions)> ListMemberDeviceSessionsAsync(
        Guid memberId,
        CancellationToken ct = default);

    /// <summary>Reads one page of the organization audit log, newest first.</summary>
    Task<(OpStatus Status, IReadOnlyList<AuditEntrySnapshot> Entries, bool HasMore)> ListAuditLogAsync(
        AuditLogFilter filter,
        CancellationToken ct = default);

    /// <summary>Reads the caller's own privacy-notice acknowledgement status; <see langword="null"/> on a non-<c>Ok</c> status.</summary>
    Task<PrivacyNoticeStatusSnapshot?> GetPrivacyNoticeStatusAsync(CancellationToken ct = default);

    /// <summary>Records that the caller read and accepted privacy-notice <paramref name="version"/>.</summary>
    Task<OpStatus> AcknowledgePrivacyNoticeAsync(int version, CancellationToken ct = default);

    /// <summary>
    /// Creates a data-subject request: export (<paramref name="kind"/> 1) or member erasure (2) for <paramref name="targetMemberId"/>,
    /// or customer-contact erasure (3) for <paramref name="targetContactId"/>. <paramref name="confirmation"/> is the typed
    /// confirmation for erasure kinds and is never stored by the client.
    /// </summary>
    Task<(OpStatus Status, Guid RequestId)> CreateDataSubjectRequestAsync(
        DataSubjectRequestKind kind,
        Guid targetMemberId,
        Guid targetContactId,
        string confirmation,
        CancellationToken ct = default);

    /// <summary>
    /// Creates an export (<paramref name="kind"/> 4) or anonymisation (5) request for one Zalo group sender of
    /// <paramref name="channelAccountId"/>. <paramref name="providerUserId"/> and <paramref name="confirmation"/> are never stored
    /// by the client.
    /// </summary>
    Task<(OpStatus Status, Guid RequestId)> CreateGroupSenderRequestAsync(
        DataSubjectRequestKind kind,
        Guid channelAccountId,
        string providerUserId,
        string confirmation,
        CancellationToken ct = default);

    /// <summary>Lists data-subject requests, newest first; pass the last request id as <paramref name="beforeRequestId"/> for the next page.</summary>
    Task<(OpStatus Status, IReadOnlyList<DataSubjectRequestSnapshot> Items)> ListDataSubjectRequestsAsync(
        int limit,
        Guid beforeRequestId,
        CancellationToken ct = default);

    /// <summary>Requests a short-lived download URL of a completed export; <see langword="null"/> on a non-<c>Ok</c> status.</summary>
    Task<(OpStatus Status, DataSubjectExportDownloadSnapshot? Download)> GetDataSubjectExportDownloadAsync(
        Guid requestId,
        CancellationToken ct = default);

    /// <summary>Subscribes to server pushes that revoke this device session.</summary>
    IDisposable SubscribeSessionRevoked(Action<SessionRevokeReason> callback);

    /// <summary>Subscribes to server pushes that replace the caller's effective permission nodes.</summary>
    IDisposable SubscribeMemberPermissionsChanged(Action<string[]> callback);

    /// <summary>Subscribes to the server-computed organization Admin/Owner flag carried by permission pushes.</summary>
    IDisposable SubscribeOrganizationAdminChanged(Action<bool> callback);
}
