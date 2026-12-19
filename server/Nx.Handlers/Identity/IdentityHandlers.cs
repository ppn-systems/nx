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
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Realtime;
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
/// Handles password sign-in, device session authentication/rotation, sign-out,
/// member provisioning, and organization RBAC management packets.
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

        if (!TryBuildProvisionMemberCommand(context.Packet, out ProvisionMemberCommand command))
        {
            await SendProvisionReplyAsync(sender, OpStatus.Invalid, Guid.Empty, ct).ConfigureAwait(false);
            return;
        }

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendProvisionReplyAsync(sender, OpStatus.Unauthorized, Guid.Empty, ct).ConfigureAwait(false);
            return;
        }

        ProvisionMemberOutcome outcome = await _identityService
            .ProvisionMemberAsync(rc, command, ct)
            .ConfigureAwait(false);

        await SendProvisionReplyAsync(
            sender,
            outcome.Status,
            outcome.MemberId.Value,
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x100E</c>. Changes the authenticated caller's own password.</summary>
    [PacketOpcode(IdentityOpCode.ChangeOwnPassword)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.PasswordChangeOwn)]
    public ValueTask HandleChangeOwnPasswordAsync(IPacketContext<ChangeOwnPassword> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        ChangeOwnPasswordCommand command = BuildChangePasswordCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_identityService, command),
            static (rc, state, ct) => state._identityService.ChangeOwnPasswordAsync(rc, state.command, ct));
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

    private static ValueTask SendProvisionReplyAsync(
        IPacketSender sender,
        OpStatus status,
        Guid memberId,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<ProvisionMemberReply, (OpStatus Status, Guid MemberId)>(
            sender,
            (status, memberId),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.MemberId = state.MemberId;
            },
            ct);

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

    private static bool TryBuildProvisionMemberCommand(ProvisionMember packet, out ProvisionMemberCommand command)
    {
        if (!IdentityWireMapper.TryToRoleGrants(packet.RoleGrants, out string[] slugs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc))
        {
            command = null!;
            return false;
        }

        command = new ProvisionMemberCommand
        {
            Email = packet.Email,
            DisplayName = packet.DisplayName,
            InitialPassword = packet.InitialPassword,
            MustChangePassword = packet.MustChangePassword,
            RoleSlugs = slugs,
            RoleExpiresAtUtc = expiresAtUtc ?? [],
        };
        return true;
    }

    private static ChangeOwnPasswordCommand BuildChangePasswordCommand(ChangeOwnPassword packet)
        => new()
        {
            CurrentPassword = packet.CurrentPassword,
            NewPassword = packet.NewPassword,
            RevokeOtherSessions = packet.RevokeOtherSessions,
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

    /// <summary>Opcode <c>0x1018</c>. Lists active members in the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.ListOrganizationMembers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationMemberRead)]
    public async ValueTask HandleListOrganizationMembersAsync(IPacketContext<ListOrganizationMembers> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendListMembersReplyAsync(sender, OpStatus.Unauthorized, [], ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, IReadOnlyList<MemberRecord> members) = await _identityService
            .ListOrganizationMembersAsync(rc, ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok)
        {
            await SendListMembersReplyAsync(sender, status, [], ct).ConfigureAwait(false);
            return;
        }

        OrganizationMemberWire[] wires = IdentityWireMapper.ToWireMembers(members);
        await SendListMembersReplyAsync(sender, OpStatus.Ok, wires, ct).ConfigureAwait(false);
    }

    private static ValueTask SendListMembersReplyAsync(
        IPacketSender sender,
        OpStatus status,
        OrganizationMemberWire[] members,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<ListOrganizationMembersReply, (OpStatus Status, OrganizationMemberWire[] Members)>(
            sender,
            (status, members),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Members = state.Members;
            },
            ct);

    /// <summary>Opcode <c>0x101A</c>. Gets a member's profile inside the caller's organization.</summary>
    [PacketOpcode(IdentityOpCode.GetMemberProfile)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleGetMemberProfileAsync(IPacketContext<GetMemberProfile> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        MemberId? targetId = context.Packet.TargetMemberId == Guid.Empty ? null : new MemberId(context.Packet.TargetMemberId);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendGetMemberProfileReplyAsync(sender, OpStatus.Unauthorized, MemberProfileWire.Create(), ct)
                .ConfigureAwait(false);
            return;
        }

        MemberProfileOutcome outcome = await _identityService
            .GetMemberProfileAsync(rc, targetId, ct)
            .ConfigureAwait(false);

        MemberProfileWire wire = outcome.Status == OpStatus.Ok && outcome.Member is not null
            ? IdentityWireMapper.ToWireProfile(outcome.Member)
            : MemberProfileWire.Create();

        await SendGetMemberProfileReplyAsync(sender, outcome.Status, wire, ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x101C</c>. Updates the caller's own profile information and S3 avatar/cover references.</summary>
    [PacketOpcode(IdentityOpCode.UpdateOwnProfile)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(15, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleUpdateOwnProfileAsync(IPacketContext<UpdateOwnProfile> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        UpdateOwnProfileCommand command = IdentityWireMapper.ToUpdateProfileCommand(context.Packet);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendUpdateOwnProfileReplyAsync(sender, OpStatus.Unauthorized, MemberProfileWire.Create(), ct)
                .ConfigureAwait(false);
            return;
        }

        MemberProfileOutcome outcome = await _identityService
            .UpdateOwnProfileAsync(rc, command, ct)
            .ConfigureAwait(false);

        MemberProfileWire wire = outcome.Status == OpStatus.Ok && outcome.Member is not null
            ? IdentityWireMapper.ToWireProfile(outcome.Member)
            : MemberProfileWire.Create();

        await SendUpdateOwnProfileReplyAsync(sender, outcome.Status, wire, ct).ConfigureAwait(false);
    }

    private static ValueTask SendGetMemberProfileReplyAsync(
        IPacketSender sender,
        OpStatus status,
        MemberProfileWire profile,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<GetMemberProfileReply, (OpStatus Status, MemberProfileWire Profile)>(
            sender,
            (status, profile),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Profile = state.Profile;
            },
            ct);

    private static ValueTask SendUpdateOwnProfileReplyAsync(
        IPacketSender sender,
        OpStatus status,
        MemberProfileWire profile,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<UpdateOwnProfileReply, (OpStatus Status, MemberProfileWire Profile)>(
            sender,
            (status, profile),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Profile = state.Profile;
            },
            ct);
}
