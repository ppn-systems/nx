// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles omnichannel routing packets (<c>0x4020–0x402A</c>): settings, agent availability, self-claim and cycle reset.
/// Every request is authorized by <see cref="RequirePermissionAttribute"/> and re-checked by the service.
/// </summary>
[PacketHandler("Nx.OmnichannelRouting")]
public sealed class OmnichannelRoutingHandlers
{
    private readonly IOmniRoutingService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelRoutingHandlers(IOmniRoutingService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4020</c>. Returns the routing settings and pool of a channel account.</summary>
    [PacketOpcode(OmnichannelOpCode.GetOmniRoutingSettings)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public async ValueTask HandleGetOmniRoutingSettingsAsync(IPacketContext<GetOmniRoutingSettings> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<GetOmniRoutingSettingsReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        OmniRoutingSettingsResult result = await _service.GetSettingsAsync(rc, context.Packet.ChannelAccountId, ct).ConfigureAwait(false);
        await PacketReplies.ReplyAsync<GetOmniRoutingSettingsReply, OmniRoutingSettingsResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                if (state.Status == OpStatus.Ok)
                {
                    reply.Settings = OmnichannelWireMapper.ToWire(state.Settings, state.Agents);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4022</c>. Replaces the routing settings and pool of a channel account.</summary>
    [PacketOpcode(OmnichannelOpCode.SetOmniRoutingSettings)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleSetOmniRoutingSettingsAsync(IPacketContext<SetOmniRoutingSettings> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SetOmniRoutingSettingsCommand command = OmnichannelWireMapper.ToCommand(context.Packet.Settings, context.Packet.ApplyNewWeightsNow);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, command),
            static (rc, state, ct) => state._service.SetSettingsAsync(rc, state.command, ct));
    }

    /// <summary>Opcode <c>0x4024</c>. Lists agent availability, presence and workload.</summary>
    [PacketOpcode(OmnichannelOpCode.ListOmniAgentAvailability)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public async ValueTask HandleListOmniAgentAvailabilityAsync(IPacketContext<ListOmniAgentAvailability> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<ListOmniAgentAvailabilityReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        OmniAgentAvailabilityResult result = await _service.ListAvailabilityAsync(rc, ct).ConfigureAwait(false);
        await PacketReplies.ReplyAsync<ListOmniAgentAvailabilityReply, OmniAgentAvailabilityResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Agents = state.Status == OpStatus.Ok ? OmnichannelWireMapper.ToWire(state.Agents) : [];
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4026</c>. Sets an agent's receive status.</summary>
    [PacketOpcode(OmnichannelOpCode.SetOmniAgentAvailability)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleSetOmniAgentAvailabilityAsync(IPacketContext<SetOmniAgentAvailability> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid memberId = context.Packet.MemberId;
        Nx.Domain.Omnichannel.Routing.AgentAvailability availability = OmnichannelWireMapper.ToDomain(context.Packet.Availability);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, memberId, availability),
            static (rc, state, ct) => state._service.SetAvailabilityAsync(rc, state.memberId, state.availability, ct));
    }

    /// <summary>Opcode <c>0x4028</c>. Takes an unassigned conversation (self-claim).</summary>
    [PacketOpcode(OmnichannelOpCode.TakeOmniConversation)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleTakeOmniConversationAsync(IPacketContext<TakeOmniConversation> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, conversationId),
            static (rc, state, ct) => state._service.TakeConversationAsync(rc, state.conversationId, ct));
    }

    /// <summary>Opcode <c>0x402A</c>. Restarts the weighted distribution cycle with the current weights.</summary>
    [PacketOpcode(OmnichannelOpCode.ResetOmniRoutingCycle)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleResetOmniRoutingCycleAsync(IPacketContext<ResetOmniRoutingCycle> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid channelAccountId = context.Packet.ChannelAccountId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, channelAccountId),
            static (rc, state, ct) => state._service.ResetCycleAsync(rc, state.channelAccountId, ct));
    }
}
