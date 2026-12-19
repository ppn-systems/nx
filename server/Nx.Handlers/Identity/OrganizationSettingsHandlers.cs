// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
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
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Identity;

/// <summary>
/// Handles organization chat privacy settings packets (<c>0x1050–0x1052</c>).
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

        this._service = service;
        this._registry = registry;
    }

    /// <summary>Opcode <c>0x1050</c>. Reads the organization's chat privacy settings.</summary>
    [PacketOpcode(IdentityOpCode.GetOrganizationChatSettings)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 60)]
    [PacketTimeout(5_000)]
    // No [RequirePermission]: OrganizationScopeMiddleware would answer with MutationResult; the service enforces
    // organization.settings.manage and the reply carries Status = Forbidden.
    public async ValueTask HandleGetOrganizationChatSettingsAsync(IPacketContext<GetOrganizationChatSettings> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CancellationToken ct = context.CancellationToken;
        if (!this._registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await ReplyGetAsync(context.Sender, OpStatus.Unauthorized, false, ct).ConfigureAwait(false);
            return;
        }

        (OpStatus status, bool enabled) = await this._service.GetChatSettingsAsync(rc, ct).ConfigureAwait(false);
        await ReplyGetAsync(context.Sender, status, status == OpStatus.Ok && enabled, ct).ConfigureAwait(false);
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
            this._registry,
            (this._service, enabled),
            static (rc, state, ct) => state._service.SetChatReceiptsEnabledAsync(rc, state.enabled, ct));
    }

    private static ValueTask ReplyGetAsync(IPacketSender sender, OpStatus status, bool enabled, CancellationToken ct)
        => PacketReplies.ReplyAsync<GetOrganizationChatSettingsReply, (OpStatus Status, bool Enabled)>(
            sender,
            (status, enabled),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.ChatReceiptsEnabled = state.Enabled;
            },
            ct);
}
