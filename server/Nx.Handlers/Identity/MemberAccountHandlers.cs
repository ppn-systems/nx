// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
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
/// Handles member provisioning, own-password change, member listing, and member profile packets.
/// </summary>
[PacketHandler("Nx.Identity.Members")]
public sealed class MemberAccountHandlers
{
    private readonly IMemberAccountService _members;
    private readonly ConnectionRegistry _registry;

    internal MemberAccountHandlers(IMemberAccountService members, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(registry);

        _members = members;
        _registry = registry;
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

        ProvisionMemberOutcome outcome = await _members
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
            (_members, command),
            static (rc, state, ct) => state._members.ChangeOwnPasswordAsync(rc, state.command, ct));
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

        (OpStatus status, IReadOnlyList<MemberRecord> members) = await _members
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

        MemberProfileOutcome outcome = await _members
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

        MemberProfileOutcome outcome = await _members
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
