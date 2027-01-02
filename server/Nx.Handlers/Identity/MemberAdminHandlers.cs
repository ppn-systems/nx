// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Identity.Members;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Members.S2C;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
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
    [PermissionCheckedByService(Permissions.OrganizationMemberRead, Permissions.OrganizationMemberUpdate, Permissions.OrganizationMemberDisable)]
    public ValueTask HandleListMembersForAdminAsync(IPacketContext<ListMembersForAdmin> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListMembersForAdmin, ListMembersForAdminReply, IMemberAdminService, (OpStatus Status, AdminMemberWire[] Members)>(
            context,
            this._registry,
            this._service,
            static async (rc, service, ct) =>
            {
                (OpStatus status, IReadOnlyList<AdminMemberRow> rows) = await service.ListMembersAsync(rc, ct).ConfigureAwait(false);
                return (status, IdentityWireMapper.ToWireAdminMembers(rows));
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Members = res.Members;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Members = [];
            });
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
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ResetMemberPassword, ResetMemberPasswordReply, (IMemberAdminService Service, MemberId Target, string NewPassword), PasswordWriteOutcome>(
            context,
            _registry,
            (_service, target, newPassword),
            static (rc, state, ct) => state.Service.ResetPasswordAsync(rc, state.Target, state.NewPassword, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.MinPasswordLength = res.MinPasswordLength;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.MinPasswordLength = 0;
            });
    }

    /// <summary>Opcode <c>0x103A</c>. Lists the active device sessions of the caller or another member.</summary>
    [PacketOpcode(IdentityOpCode.ListMemberDeviceSessions)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission]: a denial there is answered with MutationResult; MemberAdminService enforces
    // session.manage_own / organization.session.revoke_any and replies ListMemberDeviceSessionsReply(Status = Forbidden).
    [PermissionCheckedByService(Permissions.SessionManageOwn, Permissions.OrganizationSessionRevokeAny)]
    public ValueTask HandleListMemberDeviceSessionsAsync(IPacketContext<ListMemberDeviceSessions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MemberId target = new(context.Packet.TargetMemberId);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListMemberDeviceSessions, ListMemberDeviceSessionsReply, (IMemberAdminService Service, MemberId Target), (OpStatus Status, DeviceSessionWire[] Sessions)>(
            context,
            this._registry,
            (this._service, target),
            static async (rc, state, ct) =>
            {
                (OpStatus status, IReadOnlyList<DeviceSessionRecord> sessions) = await state.Service
                    .ListDeviceSessionsAsync(rc, state.Target, ct)
                    .ConfigureAwait(false);
                return (status, IdentityWireMapper.ToWireDeviceSessions(sessions, rc.DeviceSessionId));
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Sessions = res.Sessions;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Sessions = [];
            });
    }

}
