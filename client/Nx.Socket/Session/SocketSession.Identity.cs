// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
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
            .RequestAsync<SignInWithPasswordReply>(packet, DefaultRequestTimeoutMs, ct)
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
            reply.RoleSlugs is null ? [] : [.. reply.RoleSlugs],
            reply.EffectivePermissions is null ? [] : [.. reply.EffectivePermissions],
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
            .RequestAsync<AuthenticateSessionReply>(lease.Value, DefaultRequestTimeoutMs, ct)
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
            reply.Capabilities,
            reply.RoleSlugs is null ? [] : [.. reply.RoleSlugs],
            reply.EffectivePermissions is null ? [] : [.. reply.EffectivePermissions]);
    }

    /// <summary>Revokes a specific device session (caller's own or, for admins, another member's).</summary>
    public Task<OpStatus> RevokeDeviceSessionAsync(
        Guid targetMemberId,
        Guid targetDeviceSessionId,
        CancellationToken ct = default)
        => this.SendMutationAsync<RevokeDeviceSession>(
            packet =>
            {
                packet.TargetMemberId = targetMemberId;
                packet.TargetDeviceSessionId = targetDeviceSessionId;
            },
            ct);

    /// <summary>Pre-provisions a member inside the caller's organization.</summary>
    public async Task<(OpStatus Status, Guid MemberId)> ProvisionMemberAsync(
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
            .RequestAsync<ProvisionMemberReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.MemberId);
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
            .RequestAsync<MutationResult>(lease.Value, DefaultRequestTimeoutMs, ct)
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
            .RequestAsync<ListOrganizationRolesReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        OrganizationRoleDefinitionWire[] cloned = reply.Roles is null || reply.Roles.Length == 0
            ? []
            : new OrganizationRoleDefinitionWire[reply.Roles.Length];

        for (int i = 0; i < cloned.Length; i++)
        {
            OrganizationRoleDefinitionWire src = reply.Roles![i];
            cloned[i] = new OrganizationRoleDefinitionWire
            {
                RoleId = src.RoleId,
                Slug = src.Slug,
                DisplayName = src.DisplayName,
                Priority = src.Priority,
                AuthorityTier = src.AuthorityTier,
                IsSystem = src.IsSystem,
                Permissions = src.Permissions is null ? [] : [.. src.Permissions],
                Inherits = src.Inherits is null ? [] : [.. src.Inherits],
            };
        }

        return (reply.Status, cloned);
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
            .RequestAsync<UpsertCustomRoleReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.RoleId);
    }

    /// <summary>Deletes a custom (non-system) RBAC role inside the caller's organization.</summary>
    public Task<OpStatus> DeleteCustomRoleAsync(string slug, CancellationToken ct = default)
        => this.SendMutationAsync<DeleteCustomRole>(
            packet => PopulateDeleteCustomRole(packet, slug),
            ct);

    internal static void PopulateDeleteCustomRole(DeleteCustomRole packet, string? slug)
        => packet.Slug = slug ?? string.Empty;

    /// <summary>Subscribes to server pushes that revoke this device session.</summary>
    public IDisposable SubscribeSessionRevoked(Action<SessionRevokeReason> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<SessionRevoked>(pkt => callback(pkt.Reason));
    }

    /// <summary>Subscribes to server pushes that replace the caller's effective permission nodes.</summary>
    public IDisposable SubscribeMemberPermissionsChanged(Action<string[]> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<MemberPermissionsChanged>(
            pkt => callback(pkt.EffectivePermissions is null ? [] : [.. pkt.EffectivePermissions]));
    }

    /// <summary>Replaces the RBAC roles assigned to a member in the caller's organization.</summary>
    public Task<OpStatus> SetMemberRolesAsync(
        Guid targetMemberId,
        string[] roleSlugs,
        long[]? roleExpiresAtUnixMs = null,
        CancellationToken ct = default)
        => this.SendMutationAsync<SetMemberRoles>(
            packet =>
            {
                packet.TargetMemberId = targetMemberId;
                packet.RoleSlugs = roleSlugs ?? [];
                packet.RoleExpiresAtUnixMs = roleExpiresAtUnixMs ?? [];
            },
            ct);

    /// <summary>Lists active members in the caller's organization.</summary>
    public async Task<(OpStatus Status, IReadOnlyList<OrganizationMemberSnapshot> Members)> ListOrganizationMembersAsync(
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ListOrganizationMembers> lease = PacketFactory<ListOrganizationMembers>.Acquire();
        using ListOrganizationMembersReply reply = await this
            .RequestAsync<ListOrganizationMembersReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Members is null || reply.Members.Length == 0)
        {
            return (reply.Status, []);
        }

        OrganizationMemberSnapshot[] snapshots = new OrganizationMemberSnapshot[reply.Members.Length];
        for (int i = 0; i < snapshots.Length; i++)
        {
            OrganizationMemberWire wire = reply.Members[i];
            snapshots[i] = new OrganizationMemberSnapshot(
                wire.MemberId,
                wire.DisplayName ?? string.Empty,
                wire.Email ?? string.Empty,
                wire.AvatarObjectId);
        }

        return (reply.Status, snapshots);
    }

    /// <summary>Gets a member's profile inside the caller's organization.</summary>
    public async Task<(OpStatus Status, MemberProfileSnapshot? Profile)> GetMemberProfileAsync(
        Guid targetMemberId = default,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<GetMemberProfile> lease = PacketFactory<GetMemberProfile>.Acquire();
        lease.Value.TargetMemberId = targetMemberId;

        using GetMemberProfileReply reply = await this
            .RequestAsync<GetMemberProfileReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.Status == OpStatus.Ok ? CopyProfile(reply.Profile) : null);
    }

    /// <summary>Updates the caller's own profile details and S3 avatar/cover references.</summary>
    public async Task<(OpStatus Status, MemberProfileSnapshot? Profile)> UpdateOwnProfileAsync(
        string displayName,
        string bioDescription,
        MemberGender gender,
        byte birthDay,
        byte birthMonth,
        short birthYear,
        string phoneNumber,
        Guid avatarObjectId,
        Guid coverObjectId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<UpdateOwnProfile> lease = PacketFactory<UpdateOwnProfile>.Acquire();
        UpdateOwnProfile packet = lease.Value;
        packet.DisplayName = displayName ?? string.Empty;
        packet.BioDescription = bioDescription ?? string.Empty;
        packet.Gender = gender;
        packet.BirthDay = birthDay;
        packet.BirthMonth = birthMonth;
        packet.BirthYear = birthYear;
        packet.PhoneNumber = phoneNumber ?? string.Empty;
        packet.AvatarObjectId = avatarObjectId;
        packet.CoverObjectId = coverObjectId;

        using UpdateOwnProfileReply reply = await this
            .RequestAsync<UpdateOwnProfileReply>(packet, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.Status == OpStatus.Ok ? CopyProfile(reply.Profile) : null);
    }

    private static MemberProfileSnapshot CopyProfile(MemberProfileWire wire)
        => new(
            wire.MemberId,
            wire.DisplayName ?? string.Empty,
            wire.Email ?? string.Empty,
            wire.PhoneNumber ?? string.Empty,
            wire.BioDescription ?? string.Empty,
            wire.Gender,
            wire.BirthDay,
            wire.BirthMonth,
            wire.BirthYear,
            wire.AvatarObjectId,
            wire.CoverObjectId);
}
