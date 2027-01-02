// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Contracts.Omnichannel.Customers.S2C;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles the packets of the list of customers in care (`0x40D0–0x40D5`). Each has a typed reply and carries no
/// <c>[RequirePermission]</c>: the service enforces the node and replies with the typed packet carrying <c>Forbidden</c>.
/// Names and notes are never logged.
/// </summary>
[PacketHandler("Nx.Omnichannel.Customers")]
public sealed class OmnichannelCustomerHandlers
{
    private readonly ICustomerListService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelCustomerHandlers(ICustomerListService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x40D0</c>. Reads a page of the customers in care.</summary>
    [PacketOpcode(OmnichannelOpCode.ListCustomers)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleListAsync(IPacketContext<ListCustomers> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ListCustomers packet = context.Packet;
        (CustomerListFilter Filter, Guid Stage, bool Mine, long EndOfDay, Guid AfterContact, bool AfterHasFollowUp, long AfterAt, int Limit, Guid Pipeline) asked =
            (packet.Filter, packet.StageId, packet.Mine, packet.EndOfDayAtUnixMs, packet.AfterContactId, packet.AfterHasFollowUp, packet.AfterAtUnixMs, packet.Limit, packet.PipelineId);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, asked),
            static (rc, state, ct) => state._service.ListAsync(rc, Read(state.asked), ct),
            static (ListCustomersReply reply, CustomerListResult state) =>
            {
                reply.Status = state.Status;
                reply.Customers = CustomerWireMapper.ToWire(state.Page?.Customers ?? []);
                reply.HasMore = state.Page?.HasMore ?? false;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40D2</c>. Reads the totals of the customers in care.</summary>
    [PacketOpcode(OmnichannelOpCode.GetCustomerTotals)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleTotalsAsync(IPacketContext<GetCustomerTotals> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        bool mine = context.Packet.Mine;
        long endOfDay = context.Packet.EndOfDayAtUnixMs;
        Guid pipelineId = context.Packet.PipelineId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, mine, endOfDay, pipelineId),
            static (rc, state, ct) => state._service.CountAsync(rc, state.mine, state.endOfDay, state.pipelineId, ct),
            static (GetCustomerTotalsReply reply, CustomerTotalsResult state) =>
            {
                reply.Status = state.Status;
                reply.All = state.Totals?.All ?? 0;
                reply.Overdue = state.Totals?.Overdue ?? 0;
                reply.Today = state.Totals?.Today ?? 0;
                reply.WithoutFollowUp = state.Totals?.WithoutFollowUp ?? 0;
                reply.Stages = CustomerWireMapper.ToWire(state.Totals?.Stages ?? []);
                reply.WithoutDeal = state.Totals?.WithoutDeal ?? 0;
                reply.Won = state.Totals?.Won ?? 0;
                reply.Lost = state.Totals?.Lost ?? 0;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x40D4</c>. Reads a page of the deals closed lately.</summary>
    [PacketOpcode(OmnichannelOpCode.ListClosedDeals)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [PermissionCheckedByService(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleListClosedAsync(IPacketContext<ListClosedDeals> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ListClosedDeals packet = context.Packet;
        (DealOutcome Outcome, Guid Pipeline, bool Mine, Guid AfterDeal, long AfterClosedAt, int Limit) asked =
            (packet.Outcome, packet.PipelineId, packet.Mine, packet.AfterDealId, packet.AfterClosedAtUnixMs, packet.Limit);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, asked),
            static (rc, state, ct) => state._service.ListClosedAsync(rc, Read(state.asked), ct),
            static (ListClosedDealsReply reply, CustomerListResult state) =>
            {
                reply.Status = state.Status;
                reply.Customers = CustomerWireMapper.ToWire(state.Page?.Customers ?? []);
                reply.HasMore = state.Page?.HasMore ?? false;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    private static CustomerListRequest Read((CustomerListFilter Filter, Guid Stage, bool Mine, long EndOfDay, Guid AfterContact, bool AfterHasFollowUp, long AfterAt, int Limit, Guid Pipeline) asked)
        => new(asked.Filter, asked.Stage, asked.Mine, asked.EndOfDay, asked.AfterContact, asked.AfterHasFollowUp, asked.AfterAt, asked.Limit)
        {
            PipelineId = asked.Pipeline,
        };

    private static ClosedDealListRequest Read((DealOutcome Outcome, Guid Pipeline, bool Mine, Guid AfterDeal, long AfterClosedAt, int Limit) asked)
        => new(asked.Outcome, asked.Pipeline, asked.Mine, asked.AfterDeal, asked.AfterClosedAt, asked.Limit);
}
