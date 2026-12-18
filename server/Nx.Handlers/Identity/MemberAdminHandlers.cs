// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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
/// Handles organization member administration packets (<c>0x1032–0x103B</c>): full member list, disable/enable,
/// admin edit, password reset and device session list.
/// </summary>
[PacketHandler("Nx.Identity.MemberAdmin")]
public sealed class MemberAdminHandlers
{
    private readonly IMemberAdminService _service;
    private readonly ConnectionRegistry _registry;

    internal MemberAdminHandlers(IMemberAdminService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x1032</c>. Lists every member of the caller's organization in any status.</summary>
    [PacketOpcode(IdentityOpCode.ListMembersForAdmin)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission]: a denial there is answered with MutationResult; MemberAdminService enforces
    // the member-administration permissions and replies ListMembersForAdminReply(Status = Forbidden).
    public async ValueTask HandleListMembersForAdminAsync(IPacketContext<ListMembersForAdmin> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await SendMembersReplyAsync(sender, OpStatus.Unauthorized, [], ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, IReadOnlyList<AdminMemberRow> rows) = await _service.ListMembersAsync(rc, ct).ConfigureAwait(false);
        await SendMembersReplyAsync(sender, status, IdentityWireMapper.ToWireAdminMembers(rows), ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x1034</c>. Disables or re-enables a member account.</summary>
    [PacketOpcode(IdentityOpCode.SetMemberDisabled)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationMemberDisable)]
    public ValueTask HandleSetMemberDisabledAsync(IPacketContext<SetMemberDisabled> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId target = new(context.Packet.TargetMemberId);
        bool disabled = context.Packet.Disabled;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, target, disabled),
            static (rc, state, ct) => state._service.SetDisabledAsync(rc, state.target, state.disabled, ct));
    }

    /// <summary>Opcode <c>0x1036</c>. Edits a member's display name and email.</summary>
    [PacketOpcode(IdentityOpCode.UpdateMemberByAdmin)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationMemberUpdate)]
    public ValueTask HandleUpdateMemberByAdminAsync(IPacketContext<UpdateMemberByAdmin> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId target = new(context.Packet.TargetMemberId);
        string displayName = context.Packet.DisplayName;
        string email = context.Packet.Email;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, target, displayName, email),
            static (rc, state, ct) => state._service.UpdateAsync(rc, state.target, state.displayName, state.email, ct));
    }

    /// <summary>Opcode <c>0x1038</c>. Resets a member's password and revokes their sessions.</summary>
    [PacketOpcode(IdentityOpCode.ResetMemberPassword)]
    [PacketPermission(PermissionLevel.TENANT_ADMINISTRATOR)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationMemberUpdate)]
    public ValueTask HandleResetMemberPasswordAsync(IPacketContext<ResetMemberPassword> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId target = new(context.Packet.TargetMemberId);
        string newPassword = context.Packet.NewPassword;
        // Drop the packet's reference to the plaintext as soon as it is captured for the service call.
        context.Packet.NewPassword = string.Empty;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, target, newPassword),
            static (rc, state, ct) => state._service.ResetPasswordAsync(rc, state.target, state.newPassword, ct));
    }

    /// <summary>Opcode <c>0x103A</c>. Lists the active device sessions of the caller or another member.</summary>
    [PacketOpcode(IdentityOpCode.ListMemberDeviceSessions)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission]: a denial there is answered with MutationResult; MemberAdminService enforces
    // session.manage_own / organization.session.revoke_any and replies ListMemberDeviceSessionsReply(Status = Forbidden).
    public async ValueTask HandleListMemberDeviceSessionsAsync(IPacketContext<ListMemberDeviceSessions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await SendSessionsReplyAsync(sender, OpStatus.Unauthorized, [], ct).ConfigureAwait(false);
            return;
        }

        MemberId target = new(context.Packet.TargetMemberId);
        (OpStatus status, IReadOnlyList<DeviceSessionRecord> sessions) = await _service
            .ListDeviceSessionsAsync(rc, target, ct)
            .ConfigureAwait(false);

        await SendSessionsReplyAsync(
            sender,
            status,
            IdentityWireMapper.ToWireDeviceSessions(sessions, rc.DeviceSessionId),
            ct).ConfigureAwait(false);
    }

    private static ValueTask SendMembersReplyAsync(
        IPacketSender sender,
        OpStatus status,
        AdminMemberWire[] members,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<ListMembersForAdminReply, (OpStatus Status, AdminMemberWire[] Members)>(
            sender,
            (status, members),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Members = state.Members;
            },
            ct);

    private static ValueTask SendSessionsReplyAsync(
        IPacketSender sender,
        OpStatus status,
        DeviceSessionWire[] sessions,
        CancellationToken ct)
        => PacketReplies.ReplyAsync<ListMemberDeviceSessionsReply, (OpStatus Status, DeviceSessionWire[] Sessions)>(
            sender,
            (status, sessions),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Sessions = state.Sessions;
            },
            ct);
}
