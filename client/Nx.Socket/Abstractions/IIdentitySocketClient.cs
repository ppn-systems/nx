// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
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

    /// <summary>Revokes a specific device session (caller's own or, for admins, another member's).</summary>
    Task<OpStatus> RevokeDeviceSessionAsync(
        Guid targetMemberId,
        Guid targetDeviceSessionId,
        CancellationToken ct = default);

    /// <summary>Pre-provisions a member inside the caller's organization.</summary>
    Task<(OpStatus Status, Guid MemberId)> ProvisionMemberAsync(
        string email,
        string displayName,
        string initialPassword,
        bool mustChangePassword,
        string[] roleSlugs,
        long[]? roleExpiresAtUnixMs = null,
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

    /// <summary>Creates or updates a custom RBAC role inside the caller's organization.</summary>
    Task<(OpStatus Status, Guid RoleId)> UpsertCustomRoleAsync(
        string slug,
        string displayName,
        short rolePriority,
        string[] permissions,
        string[]? inheritedRoleSlugs = null,
        CancellationToken ct = default);

    /// <summary>Deletes a custom (non-system) RBAC role inside the caller's organization.</summary>
    Task<OpStatus> DeleteCustomRoleAsync(string slug, CancellationToken ct = default);

    /// <summary>Replaces the RBAC roles assigned to a member in the caller's organization.</summary>
    Task<OpStatus> SetMemberRolesAsync(
        Guid targetMemberId,
        string[] roleSlugs,
        long[]? roleExpiresAtUnixMs = null,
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

    /// <summary>Subscribes to server pushes that revoke this device session.</summary>
    IDisposable SubscribeSessionRevoked(Action<SessionRevokeReason> callback);

    /// <summary>Subscribes to server pushes that replace the caller's effective permission nodes.</summary>
    IDisposable SubscribeMemberPermissionsChanged(Action<string[]> callback);
}
