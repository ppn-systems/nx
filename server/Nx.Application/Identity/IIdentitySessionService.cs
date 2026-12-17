// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Application service orchestrating standalone password/OIDC sign-in, device session issuance/rotation,
/// pre-provisioned member creation, and organization RBAC management.
/// </summary>
public interface IIdentitySessionService
{
    /// <summary>Mints a single-use OIDC nonce bound to <paramref name="connectionKey"/>.</summary>
    BeginOidcSignInOutcome BeginOidcSignIn(ulong connectionKey);

    /// <summary>Completes OIDC sign-in for a pre-provisioned member/invite and issues a device session.</summary>
    Task<CompleteOidcSignInOutcome> CompleteOidcSignInAsync(
        CompleteOidcSignInCommand command,
        CancellationToken ct = default);

    /// <summary>Signs in a pre-provisioned member using organization slug, email, and password.</summary>
    Task<SignInWithPasswordOutcome> SignInWithPasswordAsync(
        SignInWithPasswordCommand command,
        CancellationToken ct = default);

    /// <summary>Authenticates and rotates an existing <c>nxs_</c> device session token.</summary>
    Task<AuthenticateSessionOutcome> AuthenticateSessionAsync(
        string sessionToken,
        System.Guid deviceId,
        CancellationToken ct = default);

    /// <summary>Signs out either the caller's current device session or all active sessions for the caller.</summary>
    Task SignOutAsync(
        RequestContext context,
        bool allDevices,
        CancellationToken ct = default);

    /// <summary>Revokes a specific device session inside the caller's organization.</summary>
    Task<RevokeSessionStatus> RevokeDeviceSessionAsync(
        RequestContext context,
        MemberId targetMemberId,
        DeviceSessionId targetSessionId,
        CancellationToken ct = default);

    /// <summary>Pre-provisions a member account inside the caller's organization.</summary>
    Task<ProvisionMemberOutcome> ProvisionMemberAsync(
        RequestContext context,
        ProvisionMemberCommand command,
        CancellationToken ct = default);

    /// <summary>Changes the authenticated caller's own password.</summary>
    Task<RbacOperationStatus> ChangeOwnPasswordAsync(
        RequestContext context,
        ChangeOwnPasswordCommand command,
        CancellationToken ct = default);

    /// <summary>Lists all system and custom RBAC roles in the caller's organization.</summary>
    Task<IReadOnlyList<OrganizationRoleDefinition>> ListOrganizationRolesAsync(
        RequestContext context,
        CancellationToken ct = default);

    /// <summary>Creates or updates a custom RBAC role inside the caller's organization.</summary>
    Task<UpsertCustomRoleOutcome> UpsertCustomRoleAsync(
        RequestContext context,
        UpsertCustomRoleCommand command,
        CancellationToken ct = default);

    /// <summary>Deletes a custom (non-system) RBAC role inside the caller's organization.</summary>
    Task<RbacOperationStatus> DeleteCustomRoleAsync(
        RequestContext context,
        string slug,
        CancellationToken ct = default);

    /// <summary>Replaces the RBAC roles assigned to <paramref name="targetMemberId"/>.</summary>
    Task<RbacOperationStatus> SetMemberRolesAsync(
        RequestContext context,
        MemberId targetMemberId,
        IReadOnlyList<string> roleSlugs,
        IReadOnlyList<DateTimeOffset?>? roleExpiresAtUtc = null,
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
