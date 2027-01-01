// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Identity.Organizations;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Settings.C2S;
using Nx.Contracts.Identity.Settings.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles organization settings packets (<c>0x1050–0x105C</c>).
/// Every packet requires the explicit <c>organization.settings.manage</c> permission.
/// </summary>
[PacketHandler("Nx.Identity.OrganizationSettings")]
public sealed class OrganizationSettingsHandlers
{
    private readonly IOrganizationSettingsService _service;
    private readonly ConnectionRegistry _registry;

    internal OrganizationSettingsHandlers(IOrganizationSettingsService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);

        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x1050</c>. Reads the organization's chat privacy settings.</summary>
    [PacketOpcode(IdentityOpCode.GetOrganizationChatSettings)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission]: OrganizationScopeMiddleware would answer with MutationResult; the service enforces
    // organization.settings.manage and the reply carries Status = Forbidden.
    [PermissionCheckedByService(Permissions.OrganizationSettingsManage)]
    public ValueTask HandleGetOrganizationChatSettingsAsync(IPacketContext<GetOrganizationChatSettings> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetOrganizationChatSettings, GetOrganizationChatSettingsReply, IOrganizationSettingsService, (OpStatus Status, bool Enabled)>(
            context,
            _registry,
            _service,
            static async (rc, service, ct) =>
            {
                (OpStatus status, bool enabled) = await service.GetChatSettingsAsync(rc, ct).ConfigureAwait(false);
                return (status, status == OpStatus.Ok && enabled);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.ChatReceiptsEnabled = res.Enabled;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.ChatReceiptsEnabled = false;
            });
    }

    /// <summary>Opcode <c>0x1052</c>. Switches typing indicators and read receipts on or off for the organization.</summary>
    [PacketOpcode(IdentityOpCode.SetChatReceiptsEnabled)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationSettingsManage)]
    public ValueTask HandleSetChatReceiptsEnabledAsync(IPacketContext<SetChatReceiptsEnabled> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        bool enabled = context.Packet.Enabled;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, enabled),
            static (rc, state, ct) => state._service.SetChatReceiptsEnabledAsync(rc, state.enabled, ct));
    }

    /// <summary>Opcode <c>0x1056</c>. Renames the organization.</summary>
    [PacketOpcode(IdentityOpCode.SetOrganizationName)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationSettingsManage)]
    public ValueTask HandleSetOrganizationNameAsync(IPacketContext<SetOrganizationName> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string name = context.Packet.Name;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, name),
            static (rc, state, ct) => state._service.RenameAsync(rc, state.name, ct));
    }

    /// <summary>Opcode <c>0x1058</c>. Sets, replaces or removes the organization logo.</summary>
    [PacketOpcode(IdentityOpCode.SetOrganizationLogo)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationSettingsManage)]
    public ValueTask HandleSetOrganizationLogoAsync(IPacketContext<SetOrganizationLogo> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        StorageObjectId? logo = context.Packet.ObjectId == Guid.Empty ? null : new StorageObjectId(context.Packet.ObjectId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, logo),
            static (rc, state, ct) => state._service.SetLogoAsync(rc, state.logo, ct));
    }

    /// <summary>Opcode <c>0x105A</c>. Reads the organization's sign-in rules.</summary>
    [PacketOpcode(IdentityOpCode.GetOrganizationSignInRules)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationSettingsManage)]
    public ValueTask HandleGetOrganizationSignInRulesAsync(IPacketContext<GetOrganizationSignInRules> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetOrganizationSignInRules, GetOrganizationSignInRulesReply, IOrganizationSettingsService, (OpStatus Status, SignInRules Rules, int Version)>(
            context,
            _registry,
            _service,
            static (rc, service, ct) => service.GetSignInRulesAsync(rc, ct),
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.MinPasswordLength = res.Rules.MinPasswordLength;
                reply.SessionIdleDays = res.Rules.SessionIdleDays;
                reply.SessionMaxDays = res.Rules.SessionMaxDays;
                reply.MaxDevices = res.Rules.MaxDevices;
                reply.Version = res.Version;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.MinPasswordLength = 0;
                reply.SessionIdleDays = 0;
                reply.SessionMaxDays = 0;
                reply.MaxDevices = 0;
                reply.Version = 0;
            });
    }

    /// <summary>Opcode <c>0x105C</c>. Replaces the organization's sign-in rules.</summary>
    [PacketOpcode(IdentityOpCode.SetOrganizationSignInRules)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 60)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OrganizationSettingsManage)]
    public ValueTask HandleSetOrganizationSignInRulesAsync(IPacketContext<SetOrganizationSignInRules> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        SetOrganizationSignInRules packet = context.Packet;
        SignInRules rules = new(packet.MinPasswordLength, packet.SessionIdleDays, packet.SessionMaxDays, packet.MaxDevices);
        int expectedVersion = packet.ExpectedVersion;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, rules, expectedVersion),
            static (rc, state, ct) => state._service.SetSignInRulesAsync(rc, state.rules, state.expectedVersion, ct));
    }
}
