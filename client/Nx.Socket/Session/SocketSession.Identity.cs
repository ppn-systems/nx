// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Audit.C2S;
using Nx.Contracts.Identity.Audit.S2C;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.DataSubjects.C2S;
using Nx.Contracts.Identity.DataSubjects.S2C;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Contracts.Identity.Privacy.C2S;
using Nx.Contracts.Identity.Privacy.S2C;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Roles.C2S;
using Nx.Contracts.Identity.Roles.S2C;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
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
        PopulateSignInWithPassword(lease.Value, organizationSlug, email, password, deviceId, deviceName);
        SignInWithPassword packet = lease.Value;

        using SignInWithPasswordReply reply = await this
            .RequestAsync<SignInWithPasswordReply>(packet, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _isAuthenticated = true;
        }

        (Guid organizationId, Guid memberId, Guid deviceSessionId, string displayName, string[] roleSlugs, string[] effectivePermissions, bool isOrganizationAdmin) = ReadPrincipal(reply.Principal);
        return new SignInWithPasswordOutcome(
            reply.Status,
            reply.Failure,
            reply.SessionToken,
            organizationId,
            memberId,
            deviceSessionId,
            displayName,
            roleSlugs,
            effectivePermissions,
            reply.MustChangePassword,
            reply.HomeNodeWebSocketUrl,
            isOrganizationAdmin);
    }

    /// <summary>
    /// Fills a sign-in packet. Slug and email are trimmed here because the service trims before checking the length,
    /// while the wire bounds are exact: stray whitespace must never push a valid value over the bound. The password is sent as typed.
    /// </summary>
    internal static void PopulateSignInWithPassword(
        SignInWithPassword packet,
        string? organizationSlug,
        string? email,
        string? password,
        Guid deviceId,
        string? deviceName)
    {
        packet.OrganizationSlug = organizationSlug?.Trim() ?? string.Empty;
        packet.Email = email?.Trim() ?? string.Empty;
        packet.Password = password ?? string.Empty;
        packet.DeviceId = deviceId;
        packet.DeviceName = deviceName ?? string.Empty;
    }

    /// <summary>Fills a session-authentication packet; the token is trimmed so whitespace cannot exceed the exact wire bound.</summary>
    internal static void PopulateAuthenticateSession(AuthenticateSession packet, string? sessionToken, Guid deviceId)
    {
        packet.SessionToken = sessionToken?.Trim() ?? string.Empty;
        packet.DeviceId = deviceId;
    }

    /// <summary>Authenticates and rotates an existing <c>nxs_</c> device session token after <c>WireHello</c>.</summary>
    public async Task<SessionAuthOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<AuthenticateSession> lease = PacketFactory<AuthenticateSession>.Acquire();
        PopulateAuthenticateSession(lease.Value, sessionToken, deviceId);

        using AuthenticateSessionReply reply = await this
            .RequestAsync<AuthenticateSessionReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _isAuthenticated = true;
        }

        (Guid organizationId, Guid memberId, Guid deviceSessionId, string displayName, string[] roleSlugs, string[] effectivePermissions, bool isOrganizationAdmin) = ReadPrincipal(reply.Principal);
        return new SessionAuthOutcome(
            reply.Status,
            reply.Failure,
            reply.RotatedSessionToken,
            organizationId,
            memberId,
            deviceSessionId,
            displayName,
            roleSlugs,
            effectivePermissions,
            isOrganizationAdmin);
    }

    /// <summary>Copies a <see cref="SessionPrincipalWire"/> into plain values; a null wire yields empty values.</summary>
    internal static (Guid OrganizationId, Guid MemberId, Guid DeviceSessionId, string DisplayName, string[] RoleSlugs, string[] EffectivePermissions, bool IsOrganizationAdmin) ReadPrincipal(SessionPrincipalWire? wire)
        => wire is null
            ? (Guid.Empty, Guid.Empty, Guid.Empty, string.Empty, [], [], false)
            : (
                wire.OrganizationId,
                wire.MemberId,
                wire.DeviceSessionId,
                wire.DisplayName ?? string.Empty,
                wire.RoleSlugs is null ? [] : [.. wire.RoleSlugs],
                wire.EffectivePermissions is null ? [] : [.. wire.EffectivePermissions],
                wire.IsOrganizationAdmin);

    /// <inheritdoc />
    public Task<OpStatus> SignOutSessionAsync(bool allDevices = false, CancellationToken ct = default)
        => this.SendMutationAsync<SignOutSession>(
            p => PopulateSignOutSession(p, allDevices),
            ct, SignOutTimeoutMs);

    internal static void PopulateSignOutSession(SignOutSession packet, bool allDevices)
        => packet.AllDevices = allDevices;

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
        RoleGrantWire[] roleGrants,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<ProvisionMember> lease = PacketFactory<ProvisionMember>.Acquire();
        lease.Value.Email = email ?? string.Empty;
        lease.Value.DisplayName = displayName ?? string.Empty;
        lease.Value.InitialPassword = initialPassword ?? string.Empty;
        lease.Value.MustChangePassword = mustChangePassword;
        lease.Value.RoleGrants = roleGrants ?? [];

        using ProvisionMemberReply reply = await this
            .RequestAsync<ProvisionMemberReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.MemberId);
    }

    /// <summary>Changes the caller's own password.</summary>
    public Task<OpStatus> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default)
        => this.SendMutationAsync<ChangeOwnPassword>(
            p =>
            {
                p.CurrentPassword = currentPassword ?? string.Empty;
                p.NewPassword = newPassword ?? string.Empty;
                p.RevokeOtherSessions = revokeOtherSessions;
            },
            ct);

    /// <inheritdoc />
    public async Task<PrivacyNoticeStatusSnapshot?> GetPrivacyNoticeStatusAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<GetPrivacyNoticeStatus> lease = PacketFactory<GetPrivacyNoticeStatus>.Acquire();
        using GetPrivacyNoticeStatusReply reply = await this
            .RequestAsync<GetPrivacyNoticeStatusReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Status != OpStatus.Ok)
        {
            return null;
        }

        return new PrivacyNoticeStatusSnapshot(
            reply.CurrentVersion,
            reply.AcknowledgedVersion,
            reply.AcknowledgedAtUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(reply.AcknowledgedAtUnixMs) : null);
    }

    /// <inheritdoc />
    public Task<OpStatus> AcknowledgePrivacyNoticeAsync(int version, CancellationToken ct = default)
        => this.SendMutationAsync<AcknowledgePrivacyNotice>(
            p => p.Version = version,
            ct);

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
                IsSystem = src.IsSystem,
                Permissions = src.Permissions is null ? [] : [.. src.Permissions],
                Inherits = src.Inherits is null ? [] : [.. src.Inherits],
            };
        }

        return (reply.Status, cloned);
    }

    /// <summary>Creates or updates an organization RBAC role inside the caller's organization.</summary>
    public async Task<(OpStatus Status, Guid RoleId)> UpsertOrganizationRoleAsync(
        string slug,
        string displayName,
        short rolePriority,
        string[] permissions,
        string[]? inheritedRoleSlugs = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<UpsertOrganizationRole> lease = PacketFactory<UpsertOrganizationRole>.Acquire();
        lease.Value.Slug = slug ?? string.Empty;
        lease.Value.DisplayName = displayName ?? string.Empty;
        lease.Value.RolePriority = rolePriority;
        lease.Value.Permissions = permissions ?? [];
        lease.Value.Inherits = inheritedRoleSlugs ?? [];

        using UpsertOrganizationRoleReply reply = await this
            .RequestAsync<UpsertOrganizationRoleReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.RoleId);
    }

    /// <summary>Deletes a custom (non-system) RBAC role inside the caller's organization.</summary>
    public Task<OpStatus> DeleteOrganizationRoleAsync(string slug, CancellationToken ct = default)
        => this.SendMutationAsync<DeleteOrganizationRole>(
            packet => PopulateDeleteOrganizationRole(packet, slug),
            ct);

    internal static void PopulateDeleteOrganizationRole(DeleteOrganizationRole packet, string? slug)
        => packet.Slug = slug ?? string.Empty;

    /// <summary>Subscribes to server pushes that revoke this device session.</summary>
    public IDisposable SubscribeSessionRevoked(Action<SessionRevokeReason> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<SessionRevokedEvent>(pkt => callback(pkt.Reason));
    }

    /// <summary>Subscribes to server pushes that replace the caller's effective permission nodes.</summary>
    public IDisposable SubscribeMemberPermissionsChanged(Action<string[]> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<MemberPermissionsChangedEvent>(
            pkt => callback(pkt.EffectivePermissions is null ? [] : [.. pkt.EffectivePermissions]));
    }

    /// <summary>Subscribes to the server-computed organization Admin/Owner flag carried by permission pushes.</summary>
    public IDisposable SubscribeOrganizationAdminChanged(Action<bool> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return this.Subscribe<MemberPermissionsChangedEvent>(pkt => callback(pkt.IsOrganizationAdmin));
    }

    /// <summary>Replaces the RBAC roles assigned to a member in the caller's organization.</summary>
    public Task<OpStatus> SetMemberRolesAsync(
        Guid targetMemberId,
        RoleGrantWire[] roleGrants,
        CancellationToken ct = default)
        => this.SendMutationAsync<SetMemberRoles>(
            packet =>
            {
                packet.TargetMemberId = targetMemberId;
                packet.RoleGrants = roleGrants ?? [];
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

    /// <summary>Lists every member (any status) with roles, last seen and active device count.</summary>
    public Task<(OpStatus Status, IReadOnlyList<AdminMemberSnapshot> Members)> ListMembersForAdminAsync(
        CancellationToken ct = default)
        => this.RequestPooledAsync<ListMembersForAdmin, ListMembersForAdminReply, (OpStatus, IReadOnlyList<AdminMemberSnapshot>)>(
            static _ => { },
            static reply => (reply.Status, CopyAdminMembers(reply.Members)),
            ct);

    /// <summary>Disables or re-enables a member account (disabling signs out all of its devices).</summary>
    public Task<OpStatus> SetMemberDisabledAsync(Guid memberId, bool disabled, CancellationToken ct = default)
        => this.SendMutationAsync<SetMemberDisabled>(packet => PopulateSetMemberDisabled(packet, memberId, disabled), ct);

    /// <summary>Changes a member's display name and email.</summary>
    public Task<OpStatus> UpdateMemberByAdminAsync(
        Guid memberId,
        string displayName,
        string email,
        CancellationToken ct = default)
        => this.SendMutationAsync<UpdateMemberByAdmin>(
            packet => PopulateUpdateMemberByAdmin(packet, memberId, displayName, email),
            ct);

    /// <summary>Sets a new password for a member (forces a change at next sign-in and signs out all devices).</summary>
    public Task<OpStatus> ResetMemberPasswordAsync(Guid memberId, string newPassword, CancellationToken ct = default)
        => this.SendMutationAsync<ResetMemberPassword>(
            packet => PopulateResetMemberPassword(packet, memberId, newPassword),
            ct);

    /// <summary>Lists a member's device sessions.</summary>
    public Task<(OpStatus Status, IReadOnlyList<DeviceSessionSnapshot> Sessions)> ListMemberDeviceSessionsAsync(
        Guid memberId,
        CancellationToken ct = default)
        => this.RequestPooledAsync<ListMemberDeviceSessions, ListMemberDeviceSessionsReply, (OpStatus, IReadOnlyList<DeviceSessionSnapshot>)>(
            packet => packet.TargetMemberId = memberId,
            static reply => (reply.Status, CopyDeviceSessions(reply.Sessions)),
            ct);

    /// <summary>Reads one page of the organization audit log, newest first.</summary>
    public Task<(OpStatus Status, IReadOnlyList<AuditEntrySnapshot> Entries, bool HasMore)> ListAuditLogAsync(
        AuditLogFilter filter,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return this.RequestPooledAsync<ListAuditLog, ListAuditLogReply, (OpStatus, IReadOnlyList<AuditEntrySnapshot>, bool)>(
            packet => PopulateListAuditLog(packet, filter),
            static reply => (reply.Status, CopyAuditEntries(reply.Entries), reply.HasMore),
            ct);
    }

    /// <summary>Creates a data-subject request.</summary>
    public Task<(OpStatus Status, Guid RequestId)> CreateDataSubjectRequestAsync(
        DataSubjectRequestKind kind,
        Guid targetMemberId,
        Guid targetContactId,
        string confirmation,
        CancellationToken ct = default)
        => this.RequestPooledAsync<CreateDataSubjectRequest, CreateDataSubjectRequestReply, (OpStatus, Guid)>(
            packet => PopulateCreateDataSubjectRequest(packet, kind, targetMemberId, targetContactId, confirmation),
            static reply => (reply.Status, reply.RequestId),
            ct);

    /// <summary>Creates an export or anonymisation request for one Zalo group sender.</summary>
    public Task<(OpStatus Status, Guid RequestId)> CreateGroupSenderRequestAsync(
        DataSubjectRequestKind kind,
        Guid channelAccountId,
        string providerUserId,
        string confirmation,
        CancellationToken ct = default)
        => this.RequestPooledAsync<CreateDataSubjectRequest, CreateDataSubjectRequestReply, (OpStatus, Guid)>(
            packet => PopulateCreateGroupSenderRequest(packet, kind, channelAccountId, providerUserId, confirmation),
            static reply => (reply.Status, reply.RequestId),
            ct);

    /// <summary>Lists data-subject requests, newest first.</summary>
    public Task<(OpStatus Status, IReadOnlyList<DataSubjectRequestSnapshot> Items)> ListDataSubjectRequestsAsync(
        int limit,
        Guid beforeRequestId,
        CancellationToken ct = default)
        => this.RequestPooledAsync<ListDataSubjectRequests, ListDataSubjectRequestsReply, (OpStatus, IReadOnlyList<DataSubjectRequestSnapshot>)>(
            packet =>
            {
                packet.Limit = limit;
                packet.BeforeRequestId = beforeRequestId;
            },
            static reply => (reply.Status, CopyDataSubjectRequests(reply.Items)),
            ct);

    /// <summary>Requests a short-lived export download URL.</summary>
    public Task<(OpStatus Status, DataSubjectExportDownloadSnapshot? Download)> GetDataSubjectExportDownloadAsync(
        Guid requestId,
        CancellationToken ct = default)
        => this.RequestPooledAsync<GetDataSubjectExportDownload, GetDataSubjectExportDownloadReply, (OpStatus, DataSubjectExportDownloadSnapshot?)>(
            packet => packet.RequestId = requestId,
            static reply => (
                reply.Status,
                reply.Status == OpStatus.Ok
                    ? new DataSubjectExportDownloadSnapshot(reply.Url ?? string.Empty, reply.ExpiresAtUnixMs, reply.FileName ?? string.Empty)
                    : null),
            ct);

    internal static void PopulateCreateGroupSenderRequest(
        CreateDataSubjectRequest packet,
        DataSubjectRequestKind kind,
        Guid channelAccountId,
        string? providerUserId,
        string? confirmation)
    {
        packet.Kind = kind;
        packet.TargetMemberId = Guid.Empty;
        packet.TargetContactId = Guid.Empty;
        packet.TargetChannelAccountId = channelAccountId;
        packet.TargetProviderUserId = providerUserId?.Trim() ?? string.Empty;
        packet.Confirmation = confirmation ?? string.Empty;
    }

    internal static void PopulateCreateDataSubjectRequest(
        CreateDataSubjectRequest packet,
        DataSubjectRequestKind kind,
        Guid targetMemberId,
        Guid targetContactId,
        string? confirmation)
    {
        packet.Kind = kind;
        packet.TargetMemberId = targetMemberId;
        packet.TargetContactId = targetContactId;
        packet.Confirmation = confirmation ?? string.Empty;
    }

    internal static DataSubjectRequestSnapshot[] CopyDataSubjectRequests(DataSubjectRequestWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        DataSubjectRequestSnapshot[] result = new DataSubjectRequestSnapshot[wires.Length];
        for (int i = 0; i < result.Length; i++)
        {
            DataSubjectRequestWire w = wires[i];
            result[i] = new DataSubjectRequestSnapshot(
                w.RequestId,
                w.Kind,
                w.Status,
                w.SubjectMemberId,
                w.RequestedAtUnixMs,
                w.DueAtUnixMs,
                w.ExpiresAtUnixMs,
                w.ResultSizeBytes,
                w.IsOverdue);
        }

        return result;
    }

    internal static void PopulateSetMemberDisabled(SetMemberDisabled packet, Guid memberId, bool disabled)
    {
        packet.TargetMemberId = memberId;
        packet.Disabled = disabled;
    }

    internal static void PopulateUpdateMemberByAdmin(UpdateMemberByAdmin packet, Guid memberId, string? displayName, string? email)
    {
        packet.TargetMemberId = memberId;
        packet.DisplayName = displayName ?? string.Empty;
        packet.Email = email ?? string.Empty;
    }

    internal static void PopulateResetMemberPassword(ResetMemberPassword packet, Guid memberId, string? newPassword)
    {
        packet.TargetMemberId = memberId;
        packet.NewPassword = newPassword ?? string.Empty;
    }

    internal static void PopulateListAuditLog(ListAuditLog packet, AuditLogFilter filter)
    {
        packet.ActorMemberId = filter.ActorMemberId;
        packet.Action = filter.Action;
        packet.TargetMemberId = filter.TargetMemberId;
        packet.FromUnixMs = filter.FromUnixMs;
        packet.ToUnixMs = filter.ToUnixMs;
        packet.BeforeId = filter.BeforeId;
        packet.Limit = filter.Limit;
    }

    internal static AdminMemberSnapshot[] CopyAdminMembers(AdminMemberWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        AdminMemberSnapshot[] result = new AdminMemberSnapshot[wires.Length];
        for (int i = 0; i < result.Length; i++)
        {
            AdminMemberWire wire = wires[i];
            result[i] = new AdminMemberSnapshot(
                wire.MemberId,
                wire.DisplayName ?? string.Empty,
                wire.Email ?? string.Empty,
                wire.Status,
                wire.MustChangePassword,
                wire.RoleSlugs is null ? [] : [.. wire.RoleSlugs],
                wire.LastSeenAtUnixMs,
                wire.CreatedAtUnixMs,
                wire.ActiveSessionCount);
        }

        return result;
    }

    internal static DeviceSessionSnapshot[] CopyDeviceSessions(DeviceSessionWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        DeviceSessionSnapshot[] result = new DeviceSessionSnapshot[wires.Length];
        for (int i = 0; i < result.Length; i++)
        {
            DeviceSessionWire wire = wires[i];
            result[i] = new DeviceSessionSnapshot(
                wire.DeviceSessionId,
                wire.DeviceName ?? string.Empty,
                wire.CreatedAtUnixMs,
                wire.LastSeenAtUnixMs,
                wire.IsCurrent);
        }

        return result;
    }

    internal static AuditEntrySnapshot[] CopyAuditEntries(AuditEntryWire[]? wires)
    {
        if (wires is null || wires.Length == 0)
        {
            return [];
        }

        AuditEntrySnapshot[] result = new AuditEntrySnapshot[wires.Length];
        for (int i = 0; i < result.Length; i++)
        {
            AuditEntryWire wire = wires[i];
            result[i] = new AuditEntrySnapshot(
                wire.Id,
                wire.CreatedAtUnixMs,
                wire.Action,
                wire.ActorMemberId,
                wire.ActorDisplayName ?? string.Empty,
                wire.TargetKind,
                wire.TargetId,
                wire.TargetMemberId,
                wire.TargetDisplayName ?? string.Empty,
                wire.Detail ?? string.Empty);
        }

        return result;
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
