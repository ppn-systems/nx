// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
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
/// Handles OIDC sign-in, device session authentication/rotation, sign-out, and device revocation packets.
/// </summary>
[PacketHandler("Nx.Identity")]
public sealed class IdentityHandlers
{
    private readonly IIdentitySessionService _identityService;
    private readonly NxConnectionRegistry _registry;
    private readonly IRealtimePublisher _realtime;
    private readonly IChatRoomService? _chatService;

    internal IdentityHandlers(
        IIdentitySessionService identityService,
        NxConnectionRegistry registry,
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
            this.BindAuthenticatedConnection(
                connection,
                outcome.OrganizationId,
                outcome.MemberId,
                outcome.DeviceSessionId,
                outcome.DeviceId,
                outcome.Role,
                outcome.Capabilities,
                outcome.RevocationEpoch);

            await _realtime
                .JoinAuthenticatedGroupsAsync(connection.ConnectionId, outcome.OrganizationId, outcome.MemberId, ct)
                .ConfigureAwait(false);

            if (_chatService is not null && _registry.TryBuildRequestContext(connection, ct, out NxRequestContext rc))
            {
                await _chatService.BindConnectionRoomsAsync(rc, ct).ConfigureAwait(false);
            }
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
            this.BindAuthenticatedConnection(
                connection,
                outcome.OrganizationId,
                outcome.MemberId,
                outcome.DeviceSessionId,
                outcome.DeviceId,
                outcome.Role,
                outcome.Capabilities,
                outcome.RevocationEpoch);

            await _realtime
                .JoinAuthenticatedGroupsAsync(connection.ConnectionId, outcome.OrganizationId, outcome.MemberId, ct)
                .ConfigureAwait(false);

            if (_chatService is not null && _registry.TryBuildRequestContext(connection, ct, out NxRequestContext rc))
            {
                await _chatService.BindConnectionRoomsAsync(rc, ct).ConfigureAwait(false);
            }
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
    [NxRequire(NxPermissionKind.SessionManageOwn)]
    public async ValueTask HandleSignOutSessionAsync(IPacketContext<SignOutSession> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        bool allDevices = context.Packet.AllDevices;

        if (!_registry.TryBuildRequestContext(connection, ct, out NxRequestContext rc))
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
    [NxRequire(NxPermissionKind.SessionManageOwn)]
    public async ValueTask HandleRevokeDeviceSessionAsync(IPacketContext<RevokeDeviceSession> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        MemberId targetMemberId = new(context.Packet.TargetMemberId);
        DeviceSessionId targetSessionId = new(context.Packet.TargetDeviceSessionId);

        if (!_registry.TryBuildRequestContext(connection, ct, out NxRequestContext rc))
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

    private void BindAuthenticatedConnection(
        IConnection connection,
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId deviceSessionId,
        Guid deviceId,
        OrganizationRole role,
        OrganizationCapabilities capabilities,
        int revocationEpoch)
        => _registry.BindPrincipal(
            connection,
            new NxAuthenticatedPrincipal(
                organizationId,
                memberId,
                deviceSessionId,
                deviceId,
                role,
                capabilities,
                revocationEpoch));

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

    private static OpStatus MapFailureToOpStatus(IdentityAuthFailureReason reason)
        => reason switch
        {
            IdentityAuthFailureReason.None => OpStatus.Ok,
            IdentityAuthFailureReason.InvalidRequest => OpStatus.Invalid,
            IdentityAuthFailureReason.InvalidToken or IdentityAuthFailureReason.NonceMismatch or IdentityAuthFailureReason.SessionExpired or IdentityAuthFailureReason.SessionRevoked => OpStatus.Unauthorized,
            IdentityAuthFailureReason.TenantNotAllowed or IdentityAuthFailureReason.NotProvisioned or IdentityAuthFailureReason.AccountDisabled or IdentityAuthFailureReason.OrganizationSuspended or IdentityAuthFailureReason.ServerUnactivated => OpStatus.Forbidden,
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
