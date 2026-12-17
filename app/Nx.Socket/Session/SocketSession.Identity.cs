// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;
using Nx.Socket.Identity;

namespace Nx.Socket.Session;

public sealed partial class SocketSession
{
    /// <summary>Mints a single-use server OIDC nonce bound to this connection.</summary>
    public async Task<BeginSignInOutcome> BeginOidcSignInAsync(
        OidcProvider provider,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<BeginOidcSignIn> lease = PacketFactory<BeginOidcSignIn>.Acquire();
        lease.Value.Provider = provider;

        using BeginOidcSignInReply reply = await this
            .RequestAsync<BeginOidcSignInReply>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        return new BeginSignInOutcome(reply.Status, reply.Failure, reply.Nonce, reply.ExpiresAtUnixMs);
    }

    /// <summary>Completes OIDC sign-in on this negotiated connection and marks it authenticated on success.</summary>
    public async Task<CompleteSignInOutcome> CompleteOidcSignInAsync(
        OidcProvider provider,
        string idToken,
        string authorizationCode,
        string codeVerifier,
        string redirectUri,
        Guid deviceId,
        string deviceName,
        string organizationSlugHint = "",
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<CompleteOidcSignIn> lease = PacketFactory<CompleteOidcSignIn>.Acquire();
        CompleteOidcSignIn packet = lease.Value;
        packet.Provider = provider;
        packet.IdToken = idToken ?? string.Empty;
        packet.AuthorizationCode = authorizationCode ?? string.Empty;
        packet.CodeVerifier = codeVerifier ?? string.Empty;
        packet.RedirectUri = redirectUri ?? string.Empty;
        packet.DeviceId = deviceId;
        packet.DeviceName = deviceName ?? string.Empty;
        packet.OrganizationSlugHint = organizationSlugHint ?? string.Empty;

        using CompleteOidcSignInReply reply = await this
            .RequestAsync<CompleteOidcSignInReply>(packet, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _isAuthenticated = true;
        }

        return new CompleteSignInOutcome(
            reply.Status,
            reply.Failure,
            reply.SessionToken,
            reply.OrganizationId,
            reply.MemberId,
            reply.DeviceSessionId,
            reply.DisplayName,
            reply.Role,
            reply.Capabilities,
            reply.HomeNodeWebSocketUrl);
    }

    /// <summary>Signs in with pre-provisioned organization slug, email, and password.</summary>
    public async Task<SignInWithPasswordOutcome> SignInWithPasswordAsync(
        string organizationSlug,
        string email,
        string password,
        Guid deviceId,
        string deviceName,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SignInWithPassword> lease = PacketFactory<SignInWithPassword>.Acquire();
        SignInWithPassword packet = lease.Value;
        packet.OrganizationSlug = organizationSlug ?? string.Empty;
        packet.Email = email ?? string.Empty;
        packet.Password = password ?? string.Empty;
        packet.DeviceId = deviceId;
        packet.DeviceName = deviceName ?? string.Empty;

        using SignInWithPasswordReply reply = await this
            .RequestAsync<SignInWithPasswordReply>(packet, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _isAuthenticated = true;
        }

        return new SignInWithPasswordOutcome(
            reply.Status,
            reply.Failure,
            reply.SessionToken,
            reply.OrganizationId,
            reply.MemberId,
            reply.DeviceSessionId,
            reply.DisplayName,
            reply.Role,
            reply.Capabilities,
            reply.RoleSlugs,
            reply.EffectivePermissions,
            reply.MustChangePassword,
            reply.HomeNodeWebSocketUrl);
    }

    /// <summary>Authenticates and rotates an existing <c>nxs_</c> device session token after <c>WireHello</c>.</summary>
    public async Task<SessionAuthOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<AuthenticateSession> lease = PacketFactory<AuthenticateSession>.Acquire();
        lease.Value.SessionToken = sessionToken ?? string.Empty;
        lease.Value.DeviceId = deviceId;

        using AuthenticateSessionReply reply = await this
            .RequestAsync<AuthenticateSessionReply>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _isAuthenticated = true;
        }

        return new SessionAuthOutcome(
            reply.Status,
            reply.Failure,
            reply.RotatedSessionToken,
            reply.OrganizationId,
            reply.MemberId,
            reply.DeviceSessionId,
            reply.DisplayName,
            reply.Role,
            reply.Capabilities);
    }

    /// <summary>Signs out the current device session or all active sessions for the authenticated member.</summary>
    public async Task<OpStatus> SignOutAsync(bool allDevices = false, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SignOutSession> lease = PacketFactory<SignOutSession>.Acquire();
        lease.Value.AllDevices = allDevices;

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _isAuthenticated = false;
        }

        return reply.Status;
    }

    /// <summary>Revokes a specific device session (caller's own or, for admins, another member's).</summary>
    public async Task<OpStatus> RevokeDeviceSessionAsync(
        Guid targetMemberId,
        Guid targetDeviceSessionId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<RevokeDeviceSession> lease = PacketFactory<RevokeDeviceSession>.Acquire();
        lease.Value.TargetMemberId = targetMemberId;
        lease.Value.TargetDeviceSessionId = targetDeviceSessionId;

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    /// <summary>Pre-provisions a member inside the caller's organization.</summary>
    public async Task<(OpStatus Status, Guid MemberId, string InviteToken)> ProvisionMemberAsync(
        string email,
        string displayName,
        string initialPassword,
        bool mustChangePassword,
        string[] roleSlugs,
        long[]? roleExpiresAtUnixMs = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ProvisionMember> lease = PacketFactory<ProvisionMember>.Acquire();
        lease.Value.Email = email ?? string.Empty;
        lease.Value.DisplayName = displayName ?? string.Empty;
        lease.Value.InitialPassword = initialPassword ?? string.Empty;
        lease.Value.MustChangePassword = mustChangePassword;
        lease.Value.RoleSlugs = roleSlugs ?? [];
        lease.Value.RoleExpiresAtUnixMs = roleExpiresAtUnixMs ?? [];

        using ProvisionMemberReply reply = await this
            .RequestAsync<ProvisionMemberReply>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.MemberId, reply.InviteToken);
    }

    /// <summary>Changes the caller's own password.</summary>
    public async Task<OpStatus> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ChangeOwnPassword> lease = PacketFactory<ChangeOwnPassword>.Acquire();
        lease.Value.CurrentPassword = currentPassword ?? string.Empty;
        lease.Value.NewPassword = newPassword ?? string.Empty;
        lease.Value.RevokeOtherSessions = revokeOtherSessions;

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    /// <summary>Lists all system and custom RBAC roles in the caller's organization.</summary>
    public async Task<(OpStatus Status, OrganizationRoleDefinitionWire[] Roles)> ListOrganizationRolesAsync(
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ListOrganizationRoles> lease = PacketFactory<ListOrganizationRoles>.Acquire();
        using ListOrganizationRolesReply reply = await this
            .RequestAsync<ListOrganizationRolesReply>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.Roles);
    }

    /// <summary>Creates or updates a custom RBAC role inside the caller's organization.</summary>
    public async Task<(OpStatus Status, Guid RoleId)> UpsertCustomRoleAsync(
        string slug,
        string displayName,
        short rolePriority,
        string[] permissions,
        string[]? inheritedRoleSlugs = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<UpsertCustomRole> lease = PacketFactory<UpsertCustomRole>.Acquire();
        lease.Value.Slug = slug ?? string.Empty;
        lease.Value.DisplayName = displayName ?? string.Empty;
        lease.Value.RolePriority = rolePriority;
        lease.Value.Permissions = permissions ?? [];
        lease.Value.Inherits = inheritedRoleSlugs ?? [];

        using UpsertCustomRoleReply reply = await this
            .RequestAsync<UpsertCustomRoleReply>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.RoleId);
    }

    /// <summary>Deletes a custom (non-system) RBAC role inside the caller's organization.</summary>
    public async Task<OpStatus> DeleteCustomRoleAsync(string slug, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<DeleteCustomRole> lease = PacketFactory<DeleteCustomRole>.Acquire();
        lease.Value.Slug = slug ?? string.Empty;

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    /// <summary>Replaces the RBAC roles assigned to a member in the caller's organization.</summary>
    public async Task<OpStatus> SetMemberRolesAsync(
        Guid targetMemberId,
        string[] roleSlugs,
        long[]? roleExpiresAtUnixMs = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SetMemberRoles> lease = PacketFactory<SetMemberRoles>.Acquire();
        lease.Value.TargetMemberId = targetMemberId;
        lease.Value.RoleSlugs = roleSlugs ?? [];
        lease.Value.RoleExpiresAtUnixMs = roleExpiresAtUnixMs ?? [];

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }
}
