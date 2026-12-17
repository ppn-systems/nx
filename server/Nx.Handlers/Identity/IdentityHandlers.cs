// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nalix.Codec.Extensions;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles password/OIDC sign-in, device session authentication/rotation, sign-out,
/// member provisioning, and organization RBAC management packets.
/// </summary>
[PacketHandler("Nx.Identity")]
public sealed class IdentityHandlers
{
    private readonly IIdentitySessionService _identityService;
    private readonly ConnectionRegistry _registry;
    private readonly IRealtimePublisher _realtime;
    private readonly IChatRoomService? _chatService;

    internal IdentityHandlers(
        IIdentitySessionService identityService,
        ConnectionRegistry registry,
        IRealtimePublisher realtime,
        IChatRoomService? chatService = null)
    {
        ArgumentNullException.ThrowIfNull(identityService);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(realtime);

        _identityService = identityService;
        _registry = registry;
        _realtime = realtime;
        _chatService = chatService;
    }

    /// <summary>Opcode <c>0x1000</c>. Mints a single-use OIDC nonce bound to this connection.</summary>
    [PacketOpcode(IdentityOpCode.BeginOidcSignIn)]
    [PacketPermission(PermissionLevel.ESTABLISHED)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(5_000)]
    public ValueTask HandleBeginOidcSignInAsync(IPacketContext<BeginOidcSignIn> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        BeginOidcSignInOutcome outcome = _identityService.BeginOidcSignIn(context.Connection.ConnectionId);
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        PacketScope<BeginOidcSignInReply> lease = PacketFactory<BeginOidcSignInReply>.Acquire();
        try
        {
            BeginOidcSignInReply reply = lease.Value;
            reply.Status = outcome.Succeeded ? OpStatus.Ok : MapFailureToOpStatus(outcome.Failure);
            reply.Failure = MapFailure(outcome.Failure);
            reply.Nonce = outcome.Nonce;
            reply.ExpiresAtUnixMs = outcome.Succeeded ? outcome.ExpiresAtUtc.ToUnixTimeMilliseconds() : 0L;
            return sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>Opcode <c>0x1002</c>. Completes OIDC sign-in and issues a per-device <c>nxs_</c> session token.</summary>
    [PacketOpcode(IdentityOpCode.CompleteOidcSignIn)]
    [PacketPermission(PermissionLevel.ESTABLISHED)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 60)]
    [PacketTimeout(10_000)]
    public async ValueTask HandleCompleteOidcSignInAsync(IPacketContext<CompleteOidcSignIn> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        CompleteOidcSignInCommand command = BuildCommand(connection.ConnectionId, context.Packet);

        CompleteOidcSignInOutcome outcome = await _identityService
            .CompleteOidcSignInAsync(command, ct)
            .ConfigureAwait(false);

        if (outcome.Succeeded)
        {
            await this.BindAuthenticatedConnectionAsync(
                connection,
                outcome.OrganizationId,
                outcome.MemberId,
                outcome.DeviceSessionId,
                outcome.DeviceId,
                outcome.Role,
                outcome.Capabilities,
                outcome.Permissions,
                outcome.RevocationEpoch,
                ct).ConfigureAwait(false);
        }

        PacketScope<CompleteOidcSignInReply> lease = PacketFactory<CompleteOidcSignInReply>.Acquire();
        try
        {
            CompleteOidcSignInReply reply = lease.Value;
            reply.Status = outcome.Succeeded ? OpStatus.Ok : MapFailureToOpStatus(outcome.Failure);
            reply.Failure = MapFailure(outcome.Failure);
            reply.SessionToken = outcome.SessionToken;
            reply.OrganizationId = outcome.OrganizationId.Value;
            reply.MemberId = outcome.MemberId.Value;
            reply.DeviceSessionId = outcome.DeviceSessionId.Value;
            reply.DisplayName = outcome.DisplayName;
            reply.Role = MapRole(outcome.Role);
            reply.Capabilities = MapCapabilities(outcome.Capabilities);
            reply.HomeNodeWebSocketUrl = outcome.HomeWebSocketUrl;
            await sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease).ConfigureAwait(false);
        }
        catch
        {
            lease.Dispose();
            throw;
        }

        if (outcome.ShouldDisconnect)
        {
            connection.Disconnect("too many failed sign-in attempts");
        }
    }

    /// <summary>Opcode <c>0x100A</c>. Signs in with organization slug, email, and password.</summary>
    [PacketOpcode(IdentityOpCode.SignInWithPassword)]
    [PacketPermission(PermissionLevel.ESTABLISHED)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(10_000)]
    public async ValueTask HandleSignInWithPasswordAsync(IPacketContext<SignInWithPassword> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        SignInWithPasswordCommand command = BuildPasswordSignInCommand(connection.ConnectionId, context.Packet);

        SignInWithPasswordOutcome outcome = await _identityService
            .SignInWithPasswordAsync(command, ct)
            .ConfigureAwait(false);

        if (outcome.Succeeded)
        {
            await this.BindAuthenticatedConnectionAsync(
                connection,
                outcome.OrganizationId,
                outcome.MemberId,
                outcome.DeviceSessionId,
                outcome.DeviceId,
                outcome.Role,
                outcome.Capabilities,
                outcome.Permissions,
                outcome.RevocationEpoch,
                ct).ConfigureAwait(false);
        }

        PacketScope<SignInWithPasswordReply> lease = PacketFactory<SignInWithPasswordReply>.Acquire();
        try
        {
            SignInWithPasswordReply reply = lease.Value;
            reply.Status = outcome.Succeeded ? OpStatus.Ok : MapFailureToOpStatus(outcome.Failure);
            reply.Failure = MapFailure(outcome.Failure);
            reply.SessionToken = outcome.SessionToken;
            reply.OrganizationId = outcome.OrganizationId.Value;
            reply.MemberId = outcome.MemberId.Value;
            reply.DeviceSessionId = outcome.DeviceSessionId.Value;
            reply.DisplayName = outcome.DisplayName;
            reply.Role = MapRole(outcome.Role);
            reply.Capabilities = MapCapabilities(outcome.Capabilities);
            reply.RoleSlugs = [.. outcome.Permissions.RoleSlugs];
            reply.EffectivePermissions = [.. outcome.Permissions.FlattenedPermissions];
            reply.MustChangePassword = outcome.MustChangePassword;
            reply.HomeNodeWebSocketUrl = outcome.HomeWebSocketUrl;
            await sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease).ConfigureAwait(false);
        }
        catch
        {
            lease.Dispose();
            throw;
        }

        if (outcome.ShouldDisconnect)
        {
            connection.Disconnect("too many failed sign-in attempts");
        }
    }

    /// <summary>Opcode <c>0x1004</c>. Authenticates an existing <c>nxs_</c> token after <c>WireHello</c> and rotates it.</summary>
    [PacketOpcode(IdentityOpCode.AuthenticateSession)]
    [PacketPermission(PermissionLevel.ESTABLISHED)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    public async ValueTask HandleAuthenticateSessionAsync(IPacketContext<AuthenticateSession> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        string sessionToken = context.Packet.SessionToken;
        Guid deviceId = context.Packet.DeviceId;

        AuthenticateSessionOutcome outcome = await _identityService
            .AuthenticateSessionAsync(sessionToken, deviceId, ct)
            .ConfigureAwait(false);

        if (outcome.Succeeded)
        {
            await this.BindAuthenticatedConnectionAsync(
                connection,
                outcome.OrganizationId,
                outcome.MemberId,
                outcome.DeviceSessionId,
                outcome.DeviceId,
                outcome.Role,
                outcome.Capabilities,
                outcome.Permissions,
                outcome.RevocationEpoch,
                ct).ConfigureAwait(false);
        }

        PacketScope<AuthenticateSessionReply> lease = PacketFactory<AuthenticateSessionReply>.Acquire();
        try
        {
            AuthenticateSessionReply reply = lease.Value;
            reply.Status = outcome.Succeeded ? OpStatus.Ok : MapFailureToOpStatus(outcome.Failure);
            reply.Failure = MapFailure(outcome.Failure);
            reply.RotatedSessionToken = outcome.RotatedSessionToken;
            reply.OrganizationId = outcome.OrganizationId.Value;
            reply.MemberId = outcome.MemberId.Value;
            reply.DeviceSessionId = outcome.DeviceSessionId.Value;
            reply.DisplayName = outcome.DisplayName;
            reply.Role = MapRole(outcome.Role);
            reply.Capabilities = MapCapabilities(outcome.Capabilities);
            await sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease).ConfigureAwait(false);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>Opcode <c>0x1006</c>. Signs out the caller's current device or all devices.</summary>
    [PacketOpcode(IdentityOpCode.SignOutSession)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 5)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleSignOutSessionAsync(IPacketContext<SignOutSession> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        bool allDevices = context.Packet.AllDevices;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, IdentityOpCode.SignOutSession, ct)
                .ConfigureAwait(false);
            return;
        }

        await _identityService.SignOutAsync(rc, allDevices, ct).ConfigureAwait(false);
        await PacketReplies.SendMutationAsync(sender, OpStatus.Ok, IdentityOpCode.SignOutSession, ct)
            .ConfigureAwait(false);

        if (allDevices)
        {
            await _realtime
                .DisconnectMemberAsync(rc.OrganizationId, rc.MemberId, SessionRevokeReason.UserSignOut, ct)
                .ConfigureAwait(false);
        }
        else
        {
            await _realtime
                .DisconnectDeviceSessionAsync(rc.OrganizationId, rc.MemberId, rc.DeviceSessionId, SessionRevokeReason.UserSignOut, ct)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Opcode <c>0x1008</c>. Revokes a specific device session inside the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.RevokeDeviceSession)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 5)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleRevokeDeviceSessionAsync(IPacketContext<RevokeDeviceSession> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        MemberId targetMemberId = new(context.Packet.TargetMemberId);
        DeviceSessionId targetSessionId = new(context.Packet.TargetDeviceSessionId);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, IdentityOpCode.RevokeDeviceSession, ct)
                .ConfigureAwait(false);
            return;
        }

        RevokeSessionStatus status = await _identityService
            .RevokeDeviceSessionAsync(rc, targetMemberId, targetSessionId, ct)
            .ConfigureAwait(false);

        OpStatus opStatus = status switch
        {
            RevokeSessionStatus.Revoked => OpStatus.Ok,
            RevokeSessionStatus.Forbidden => OpStatus.Forbidden,
            RevokeSessionStatus.NotFound => OpStatus.NotFound,
            _ => OpStatus.Fault,
        };

        await PacketReplies.SendMutationAsync(sender, opStatus, IdentityOpCode.RevokeDeviceSession, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x100C</c>. Pre-provisions a member account inside the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.ProvisionMember)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationMemberCreate)]
    public async ValueTask HandleProvisionMemberAsync(IPacketContext<ProvisionMember> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        ProvisionMemberCommand command = BuildProvisionMemberCommand(context.Packet);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendProvisionReplyAsync(sender, OpStatus.Unauthorized, Guid.Empty, string.Empty, ct).ConfigureAwait(false);
            return;
        }

        ProvisionMemberOutcome outcome = await _identityService
            .ProvisionMemberAsync(rc, command, ct)
            .ConfigureAwait(false);

        await SendProvisionReplyAsync(
            sender,
            MapRbacStatus(outcome.Status),
            outcome.MemberId.Value,
            outcome.InviteToken,
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x100E</c>. Changes the authenticated caller's own password.</summary>
    [PacketOpcode(IdentityOpCode.ChangeOwnPassword)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.PasswordChangeOwn)]
    public async ValueTask HandleChangeOwnPasswordAsync(IPacketContext<ChangeOwnPassword> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        ChangeOwnPasswordCommand command = BuildChangePasswordCommand(context.Packet);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, IdentityOpCode.ChangeOwnPassword, ct)
                .ConfigureAwait(false);
            return;
        }

        RbacOperationStatus status = await _identityService
            .ChangeOwnPasswordAsync(rc, command, ct)
            .ConfigureAwait(false);

        await PacketReplies.SendMutationAsync(sender, MapRbacStatus(status), IdentityOpCode.ChangeOwnPassword, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1010</c>. Lists all system and custom RBAC roles in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.ListOrganizationRoles)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleRead)]
    public async ValueTask HandleListOrganizationRolesAsync(IPacketContext<ListOrganizationRoles> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendListRolesReplyAsync(sender, OpStatus.Unauthorized, [], ct).ConfigureAwait(false);
            return;
        }

        IReadOnlyList<OrganizationRoleDefinition> roles = await _identityService
            .ListOrganizationRolesAsync(rc, ct)
            .ConfigureAwait(false);

        OrganizationRoleDefinitionWire[] wireRoles = ToWireRoles(roles);

        await SendListRolesReplyAsync(sender, OpStatus.Ok, wireRoles, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1012</c>. Creates or updates a custom RBAC role in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.UpsertCustomRole)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleManage)]
    public async ValueTask HandleUpsertCustomRoleAsync(IPacketContext<UpsertCustomRole> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        UpsertCustomRoleCommand command = BuildUpsertRoleCommand(context.Packet);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendUpsertRoleReplyAsync(sender, OpStatus.Unauthorized, Guid.Empty, ct).ConfigureAwait(false);
            return;
        }

        UpsertCustomRoleOutcome outcome = await _identityService
            .UpsertCustomRoleAsync(rc, command, ct)
            .ConfigureAwait(false);

        await SendUpsertRoleReplyAsync(sender, MapRbacStatus(outcome.Status), outcome.RoleId.Value, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1014</c>. Deletes a custom (non-system) RBAC role in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.DeleteCustomRole)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleManage)]
    public async ValueTask HandleDeleteCustomRoleAsync(IPacketContext<DeleteCustomRole> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        string slug = context.Packet.Slug;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, IdentityOpCode.DeleteCustomRole, ct)
                .ConfigureAwait(false);
            return;
        }

        RbacOperationStatus status = await _identityService
            .DeleteCustomRoleAsync(rc, slug, ct)
            .ConfigureAwait(false);

        await PacketReplies.SendMutationAsync(sender, MapRbacStatus(status), IdentityOpCode.DeleteCustomRole, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1016</c>. Replaces the RBAC roles assigned to a member in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.SetMemberRoles)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationRoleAssign)]
    public async ValueTask HandleSetMemberRolesAsync(IPacketContext<SetMemberRoles> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        MemberId targetMemberId = new(context.Packet.TargetMemberId);
        string[] roleSlugs = context.Packet.RoleSlugs;

        if (!TryParseRoleExpiries(context.Packet.RoleExpiresAtUnixMs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Invalid, IdentityOpCode.SetMemberRoles, ct)
                .ConfigureAwait(false);
            return;
        }

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await PacketReplies.SendMutationAsync(sender, OpStatus.Unauthorized, IdentityOpCode.SetMemberRoles, ct)
                .ConfigureAwait(false);
            return;
        }

        RbacOperationStatus status = await _identityService
            .SetMemberRolesAsync(rc, targetMemberId, roleSlugs, expiresAtUtc, ct)
            .ConfigureAwait(false);

        await PacketReplies.SendMutationAsync(sender, MapRbacStatus(status), IdentityOpCode.SetMemberRoles, ct)
            .ConfigureAwait(false);
    }

    private async Task BindAuthenticatedConnectionAsync(
        IConnection connection,
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId deviceSessionId,
        Guid deviceId,
        OrganizationRole role,
        OrganizationCapabilities capabilities,
        EffectivePermissionSet permissions,
        int revocationEpoch,
        CancellationToken ct)
    {
        _registry.BindPrincipal(
            connection,
            new AuthenticatedPrincipal(
                organizationId,
                memberId,
                deviceSessionId,
                deviceId,
                role,
                capabilities,
                permissions,
                revocationEpoch));

        await _realtime
            .JoinAuthenticatedGroupsAsync(connection.ConnectionId, organizationId, memberId, ct)
            .ConfigureAwait(false);

        if (_chatService is not null && _registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await _chatService.BindConnectionRoomsAsync(rc, ct).ConfigureAwait(false);
        }
    }

    private static ValueTask SendProvisionReplyAsync(
        IPacketSender sender,
        OpStatus status,
        Guid memberId,
        string inviteToken,
        CancellationToken ct)
    {
        PacketScope<ProvisionMemberReply> lease = PacketFactory<ProvisionMemberReply>.Acquire();
        try
        {
            ProvisionMemberReply reply = lease.Value;
            reply.Status = status;
            reply.MemberId = memberId;
            reply.InviteToken = inviteToken;
            return sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private static ValueTask SendListRolesReplyAsync(
        IPacketSender sender,
        OpStatus status,
        OrganizationRoleDefinitionWire[] roles,
        CancellationToken ct)
    {
        PacketScope<ListOrganizationRolesReply> lease = PacketFactory<ListOrganizationRolesReply>.Acquire();
        try
        {
            ListOrganizationRolesReply reply = lease.Value;
            reply.Status = status;
            reply.Roles = roles;
            return sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private static ValueTask SendUpsertRoleReplyAsync(
        IPacketSender sender,
        OpStatus status,
        Guid roleId,
        CancellationToken ct)
    {
        PacketScope<UpsertCustomRoleReply> lease = PacketFactory<UpsertCustomRoleReply>.Acquire();
        try
        {
            UpsertCustomRoleReply reply = lease.Value;
            reply.Status = status;
            reply.RoleId = roleId;
            return sender.ReplyAsync(reply, ct).DisposeOnCompletionAsync(lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private static SignInWithPasswordCommand BuildPasswordSignInCommand(ulong connectionId, SignInWithPassword packet)
        => new()
        {
            ConnectionKey = connectionId,
            OrganizationSlug = packet.OrganizationSlug,
            Email = packet.Email,
            Password = packet.Password,
            DeviceId = packet.DeviceId,
            DeviceName = packet.DeviceName,
        };

    private static ProvisionMemberCommand BuildProvisionMemberCommand(ProvisionMember packet)
    {
        _ = TryParseRoleExpiries(packet.RoleExpiresAtUnixMs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc);
        return new ProvisionMemberCommand
        {
            Email = packet.Email,
            DisplayName = packet.DisplayName,
            InitialPassword = packet.InitialPassword,
            MustChangePassword = packet.MustChangePassword,
            RoleSlugs = packet.RoleSlugs,
            RoleExpiresAtUtc = expiresAtUtc ?? [],
        };
    }

    private static bool TryParseRoleExpiries(long[]? unixMsArray, out IReadOnlyList<DateTimeOffset?>? parsed)
    {
        if (unixMsArray is null || unixMsArray.Length == 0)
        {
            parsed = null;
            return true;
        }

        DateTimeOffset?[] result = new DateTimeOffset?[unixMsArray.Length];
        for (int i = 0; i < unixMsArray.Length; i++)
        {
            long ms = unixMsArray[i];
            if (ms < 0)
            {
                parsed = null;
                return false;
            }

            result[i] = ms == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(ms);
        }

        parsed = result;
        return true;
    }

    private static ChangeOwnPasswordCommand BuildChangePasswordCommand(ChangeOwnPassword packet)
        => new()
        {
            CurrentPassword = packet.CurrentPassword,
            NewPassword = packet.NewPassword,
            RevokeOtherSessions = packet.RevokeOtherSessions,
        };

    private static UpsertCustomRoleCommand BuildUpsertRoleCommand(UpsertCustomRole packet)
        => new()
        {
            Slug = packet.Slug,
            DisplayName = packet.DisplayName,
            Priority = packet.RolePriority,
            Permissions = packet.Permissions,
            Inherits = packet.Inherits,
        };

    private static OrganizationRoleDefinitionWire[] ToWireRoles(IReadOnlyList<OrganizationRoleDefinition> roles)
    {
        OrganizationRoleDefinitionWire[] wireRoles = new OrganizationRoleDefinitionWire[roles.Count];
        for (int i = 0; i < roles.Count; i++)
        {
            OrganizationRoleDefinition role = roles[i];
            wireRoles[i] = new OrganizationRoleDefinitionWire
            {
                RoleId = role.Id.Value,
                Slug = role.Slug,
                DisplayName = role.DisplayName,
                Priority = role.Priority,
                AuthorityTier = (byte)role.AuthorityTier,
                IsSystem = role.IsSystem,
                Permissions = [.. role.Permissions],
                Inherits = [.. role.Inherits],
            };
        }

        return wireRoles;
    }

    private static CompleteOidcSignInCommand BuildCommand(ulong connectionId, CompleteOidcSignIn packet)
        => new()
        {
            ConnectionKey = connectionId,
            Provider = packet.Provider == OidcProvider.Google
                ? IdentityProviderKind.Google
                : IdentityProviderKind.MicrosoftEntra,
            IdToken = packet.IdToken,
            AuthorizationCode = packet.AuthorizationCode,
            CodeVerifier = packet.CodeVerifier,
            RedirectUri = packet.RedirectUri,
            DeviceId = packet.DeviceId,
            DeviceName = packet.DeviceName,
            OrganizationSlugHint = packet.OrganizationSlugHint,
        };

    private static OpStatus MapRbacStatus(RbacOperationStatus status)
        => status switch
        {
            RbacOperationStatus.Ok => OpStatus.Ok,
            RbacOperationStatus.Invalid => OpStatus.Invalid,
            RbacOperationStatus.NotFound => OpStatus.NotFound,
            RbacOperationStatus.Conflict => OpStatus.Conflict,
            RbacOperationStatus.Forbidden => OpStatus.Forbidden,
            _ => OpStatus.Fault,
        };

    private static OpStatus MapFailureToOpStatus(IdentityAuthFailureReason reason)
        => reason switch
        {
            IdentityAuthFailureReason.None => OpStatus.Ok,
            IdentityAuthFailureReason.InvalidRequest => OpStatus.Invalid,
            IdentityAuthFailureReason.InvalidToken or IdentityAuthFailureReason.NonceMismatch or IdentityAuthFailureReason.SessionExpired or IdentityAuthFailureReason.SessionRevoked or IdentityAuthFailureReason.InvalidCredentials => OpStatus.Unauthorized,
            IdentityAuthFailureReason.TenantNotAllowed or IdentityAuthFailureReason.NotProvisioned or IdentityAuthFailureReason.AccountDisabled or IdentityAuthFailureReason.OrganizationSuspended or IdentityAuthFailureReason.ServerUnactivated or IdentityAuthFailureReason.PasswordChangeRequired or IdentityAuthFailureReason.InsufficientRolePriority => OpStatus.Forbidden,
            IdentityAuthFailureReason.RegistryUnavailable => OpStatus.Unavailable,
            IdentityAuthFailureReason.RateLimited => OpStatus.RateLimited,
            _ => OpStatus.Fault,
        };

    private static IdentityAuthFailure MapFailure(IdentityAuthFailureReason reason)
        => reason switch
        {
            IdentityAuthFailureReason.None => IdentityAuthFailure.None,
            IdentityAuthFailureReason.InvalidRequest => IdentityAuthFailure.InvalidRequest,
            IdentityAuthFailureReason.InvalidToken => IdentityAuthFailure.InvalidToken,
            IdentityAuthFailureReason.NonceMismatch => IdentityAuthFailure.NonceMismatch,
            IdentityAuthFailureReason.TenantNotAllowed => IdentityAuthFailure.TenantNotAllowed,
            IdentityAuthFailureReason.NotProvisioned => IdentityAuthFailure.NotProvisioned,
            IdentityAuthFailureReason.AccountDisabled => IdentityAuthFailure.AccountDisabled,
            IdentityAuthFailureReason.OrganizationSuspended => IdentityAuthFailure.OrganizationSuspended,
            IdentityAuthFailureReason.ServerUnactivated => IdentityAuthFailure.ServerUnactivated,
            IdentityAuthFailureReason.RegistryUnavailable => IdentityAuthFailure.RegistryUnavailable,
            IdentityAuthFailureReason.SessionExpired => IdentityAuthFailure.SessionExpired,
            IdentityAuthFailureReason.SessionRevoked => IdentityAuthFailure.SessionRevoked,
            IdentityAuthFailureReason.RateLimited => IdentityAuthFailure.RateLimited,
            IdentityAuthFailureReason.InvalidCredentials => IdentityAuthFailure.InvalidCredentials,
            IdentityAuthFailureReason.PasswordChangeRequired => IdentityAuthFailure.PasswordChangeRequired,
            IdentityAuthFailureReason.InsufficientRolePriority => IdentityAuthFailure.InsufficientRolePriority,
            _ => IdentityAuthFailure.InvalidRequest,
        };

    private static OrganizationRoleWire MapRole(OrganizationRole role)
        => role switch
        {
            OrganizationRole.Guest => OrganizationRoleWire.Guest,
            OrganizationRole.Member => OrganizationRoleWire.Member,
            OrganizationRole.Admin => OrganizationRoleWire.Admin,
            OrganizationRole.Owner => OrganizationRoleWire.Owner,
            _ => OrganizationRoleWire.Guest,
        };

    private static OrganizationCapabilitiesWire MapCapabilities(OrganizationCapabilities capabilities)
        => (OrganizationCapabilitiesWire)(ushort)capabilities;
}
