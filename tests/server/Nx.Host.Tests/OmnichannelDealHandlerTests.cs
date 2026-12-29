// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.Deals;
using Nx.Handlers.Internal;
using Nx.Handlers.Omnichannel;
using Nx.Handlers.Security;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>The permission each deal request declares, and what a deal looks like on the wire.</summary>
public sealed class OmnichannelDealHandlerTests
{
    [Theory]
    [InlineData(OmnichannelOpCode.ListDealStages, Permissions.OmnichannelConversationRead)]
    [InlineData(OmnichannelOpCode.GetContactDeals, Permissions.OmnichannelConversationRead)]
    [InlineData(OmnichannelOpCode.UpsertDealStage, Permissions.OmnichannelConversationAssign)]
    [InlineData(OmnichannelOpCode.ArchiveDealStage, Permissions.OmnichannelConversationAssign)]
    [InlineData(OmnichannelOpCode.ReorderDealStages, Permissions.OmnichannelConversationAssign)]
    [InlineData(OmnichannelOpCode.OpenDeal, Permissions.OmnichannelConversationHandle)]
    [InlineData(OmnichannelOpCode.UpdateDeal, Permissions.OmnichannelConversationHandle)]
    [InlineData(OmnichannelOpCode.MoveDealStage, Permissions.OmnichannelConversationHandle)]
    [InlineData(OmnichannelOpCode.CloseDeal, Permissions.OmnichannelConversationHandle)]
    [InlineData(OmnichannelOpCode.ReopenDeal, Permissions.OmnichannelConversationHandle)]
    public void EachRequest_DeclaresItsPermission(ushort opcode, string permission)
    {
        MethodInfo handler = Assert.Single(
            typeof(OmnichannelDealHandlers).GetMethods(BindingFlags.Instance | BindingFlags.Public),
            m => m.GetCustomAttribute<PacketOpcodeAttribute>()?.OpCode == opcode);
        Assert.Equal(permission, handler.GetCustomAttribute<RequirePermissionAttribute>()?.Permission);
    }

    [Fact]
    public void ADeal_IsOnTheWireWithEveryField()
    {
        DealRecord deal = new()
        {
            Id = Guid.CreateVersion7(),
            ContactId = Guid.CreateVersion7(),
            StageId = Guid.CreateVersion7(),
            Need = "Cần",
            Amount = 0,
            Outcome = DealOutcome.Lost,
            LostReason = DealLostReason.Price,
            OpenedBy = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            OpenedAt = DateTimeOffset.FromUnixTimeMilliseconds(1),
            ChangedAt = DateTimeOffset.FromUnixTimeMilliseconds(2),
            ClosedAt = DateTimeOffset.FromUnixTimeMilliseconds(3),
            ClosedBy = Guid.CreateVersion7(),
            Version = 4,
        };

        DealWire wire = OmnichannelWireMapper.ToWire(deal);

        Assert.Equal(
            (deal.Id, deal.ContactId, deal.StageId, "Cần", 0L, DealOutcome.Lost, DealLostReason.Price),
            (wire.DealId, wire.ContactId, wire.StageId, wire.Need, wire.Amount, wire.Outcome, wire.LostReason));
        Assert.Equal(
            (deal.OpenedBy!.Value, deal.ChannelAccountId, 1L, 2L, 3L, deal.ClosedBy!.Value, 4L),
            (wire.OpenedByMemberId, wire.ChannelAccountId, wire.OpenedAtUnixMs, wire.ChangedAtUnixMs, wire.ClosedAtUnixMs, wire.ClosedByMemberId, wire.Version));
        DealWire bare = OmnichannelWireMapper.ToWire(deal with { Amount = null, OpenedBy = null, ClosedAt = null, ClosedBy = null });
        Assert.Equal((DealWire.NoAmount, Guid.Empty, 0L, Guid.Empty), (bare.Amount, bare.OpenedByMemberId, bare.ClosedAtUnixMs, bare.ClosedByMemberId));
    }
}
