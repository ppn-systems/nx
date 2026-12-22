// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nalix.Codec.Extensions;
using Nalix.Codec.Pooling;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles password sign-in, device session authentication/rotation, sign-out,
/// and device session revocation packets.
/// </summary>
[PacketHandler("Nx.Identity")]
public sealed class IdentityHandlers
{
    private readonly IIdentitySessionService _identityService;
    private readonly ConnectionRegistry _registry;
    private readonly IRealtimeGroupManager _realtimeGroups;
    private readonly IConnectionRoomBinder? _roomBinder;

    // Shared immutable outcomes for the "connection already bound / no connection state" rejections,
    // so these hot-path handlers do not allocate.
    private static readonly SignInWithPasswordOutcome s_signInRejected = new() { Succeeded = false, Failure = IdentityAuthFailure.InvalidRequest };
    private static readonly AuthenticateSessionOutcome s_authenticateRejected = new() { Succeeded = false, Failure = IdentityAuthFailure.InvalidRequest };

    private static readonly AuthenticateSessionOutcome s_authenticateBusy = new() { Succeeded = false, Failure = IdentityAuthFailure.RateLimited };

    // Static because the handler factory may build one instance per dispatch. Production assigns it from Startup using ResumeAdmissionSizing (derived from the node); this initializer is the fallback, and tests can shrink the gate.
    internal static ResumeAdmissionGate ResumeGate { get; set; } = new(ResumeAdmissionGate.DefaultMaxConcurrent, ResumeAdmissionGate.DefaultQueueWait, TimeProvider.System);

    internal IdentityHandlers(
        IIdentitySessionService identityService,
        ConnectionRegistry registry,
        IRealtimeGroupManager realtimeGroups,
        IConnectionRoomBinder? roomBinder = null)
    {
        ArgumentNullException.ThrowIfNull(identityService);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(realtimeGroups);

        _identityService = identityService;
        _registry = registry;
        _realtimeGroups = realtimeGroups;
        _roomBinder = roomBinder;
    }

    /// <summary>Opcode <c>0x100A</c>. Signs in with organization slug, email, and password. A connection already bound to an identity gets <see cref="OpStatus.Conflict"/> and is left unchanged.</summary>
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

        OpStatus rejectedStatus = OpStatus.Ok;
        SignInWithPasswordOutcome outcome;
        if (!_registry.TryGetAuthGate(connection.ConnectionId, out SemaphoreSlim? gate))
        {
            rejectedStatus = OpStatus.Unauthorized;
            outcome = s_signInRejected;
        }
        else
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_registry.TryGetPrincipal(connection.ConnectionId, out _))
                {
                    // One identity per connection: reject, never rebind, never call the service.
                    rejectedStatus = OpStatus.Conflict;
                    outcome = s_signInRejected;
                }
                else
                {
                    outcome = await _identityService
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
                }
            }
            finally
            {
                _ = gate.Release();
            }
        }

        PacketScope<SignInWithPasswordReply> lease = PacketFactory<SignInWithPasswordReply>.Acquire();
        try
        {
            SignInWithPasswordReply reply = lease.Value;
            reply.Status = outcome.Succeeded ? OpStatus.Ok : rejectedStatus != OpStatus.Ok ? rejectedStatus : MapFailureToOpStatus(outcome.Failure);
            reply.Failure = outcome.Failure;
            reply.SessionToken = outcome.SessionToken;
            reply.Principal = IdentityWireMapper.ToPrincipalWire(outcome.OrganizationId.Value, outcome.MemberId.Value, outcome.DeviceSessionId.Value, outcome.DisplayName, outcome.Succeeded ? outcome.Permissions : EffectivePermissionSet.Empty);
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

    /// <summary>Opcode <c>0x1004</c>. Authenticates an existing <c>nxs_</c> token after <c>WireHello</c> and rotates it. A connection already bound to an identity gets <see cref="OpStatus.Conflict"/> and the token is not rotated.</summary>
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

        OpStatus rejectedStatus = OpStatus.Ok;
        AuthenticateSessionOutcome outcome;
        if (!_registry.TryGetAuthGate(connection.ConnectionId, out SemaphoreSlim? gate))
        {
            rejectedStatus = OpStatus.Unauthorized;
            outcome = s_authenticateRejected;
        }
        else
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_registry.TryGetPrincipal(connection.ConnectionId, out _))
                {
                    // One identity per connection: reject before the service rotates the token.
                    rejectedStatus = OpStatus.Conflict;
                    outcome = s_authenticateRejected;
                }
                else
                {
                    // Read the static once so a test swap cannot split enter and release.
                    ResumeAdmissionGate gateOfNode = ResumeGate;
                    if (!await gateOfNode.TryEnterAsync(ct).ConfigureAwait(false))
                    {
                        outcome = s_authenticateBusy;
                    }
                    else
                    {
                        try
                        {
                            outcome = await _identityService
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
                        }
                        finally
                        {
                            gateOfNode.Release();
                        }
                    }
                }
            }
            finally
            {
                _ = gate.Release();
            }
        }

        PacketScope<AuthenticateSessionReply> lease = PacketFactory<AuthenticateSessionReply>.Acquire();
        try
        {
            AuthenticateSessionReply reply = lease.Value;
            reply.Status = outcome.Succeeded ? OpStatus.Ok : rejectedStatus != OpStatus.Ok ? rejectedStatus : MapFailureToOpStatus(outcome.Failure);
            reply.Failure = outcome.Failure;
            reply.RotatedSessionToken = outcome.RotatedSessionToken;
            reply.Principal = IdentityWireMapper.ToPrincipalWire(outcome.OrganizationId.Value, outcome.MemberId.Value, outcome.DeviceSessionId.Value, outcome.DisplayName, outcome.Succeeded ? outcome.Permissions : EffectivePermissionSet.Empty);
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
    public ValueTask HandleSignOutSessionAsync(IPacketContext<SignOutSession> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        bool allDevices = context.Packet.AllDevices;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_identityService, allDevices),
            static async (rc, state, ct) =>
            {
                await state._identityService.SignOutAsync(rc, state.allDevices, ct).ConfigureAwait(false);
                return OpStatus.Ok;
            });
    }

    /// <summary>Opcode <c>0x1008</c>. Revokes a specific device session inside the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.RevokeDeviceSession)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 5)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleRevokeDeviceSessionAsync(IPacketContext<RevokeDeviceSession> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId targetMemberId = new(context.Packet.TargetMemberId);
        DeviceSessionId targetSessionId = new(context.Packet.TargetDeviceSessionId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_identityService, targetMemberId, targetSessionId),
            static (rc, state, ct) => state._identityService.RevokeDeviceSessionAsync(rc, state.targetMemberId, state.targetSessionId, ct));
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

        await _realtimeGroups
            .JoinAuthenticatedGroupsAsync(connection.ConnectionId, organizationId, memberId, ct)
            .ConfigureAwait(false);

        if (_roomBinder is not null && _registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await _roomBinder.BindConnectionRoomsAsync(rc, ct).ConfigureAwait(false);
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

    private static OpStatus MapFailureToOpStatus(IdentityAuthFailure reason)
        => reason switch
        {
            IdentityAuthFailure.None => OpStatus.Ok,
            IdentityAuthFailure.InvalidRequest => OpStatus.Invalid,
            IdentityAuthFailure.SessionExpired or IdentityAuthFailure.SessionRevoked or IdentityAuthFailure.InvalidCredentials => OpStatus.Unauthorized,
            IdentityAuthFailure.NotProvisioned or IdentityAuthFailure.AccountDisabled or IdentityAuthFailure.OrganizationSuspended or IdentityAuthFailure.PasswordChangeRequired or IdentityAuthFailure.InsufficientRolePriority => OpStatus.Forbidden,
            IdentityAuthFailure.RateLimited => OpStatus.RateLimited,
            _ => OpStatus.Fault,
        };
}
