// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Hosting;
using Nalix.Network.Connections;
using NSubstitute;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.Deals.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Deals;
using Nx.Handlers.Internal;
using Nx.Handlers.Omnichannel;
using Nx.Handlers.Security;
using Nx.Handlers.Session;
using Nx.Host.Composition;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Customers;

/// <summary>The permission each deal request declares, and what a deal looks like on the wire.</summary>
public sealed class OmnichannelDealHandlerTests
{
    [Theory]
    [InlineData(OmnichannelOpCode.ListDealStages, Permissions.OmnichannelConversationRead)]
    [InlineData(OmnichannelOpCode.GetContactDeals, Permissions.OmnichannelConversationRead)]
    [InlineData(OmnichannelOpCode.UpsertDealStage, Permissions.OmnichannelConversationRead)]
    [InlineData(OmnichannelOpCode.ArchiveDealStage, Permissions.OmnichannelConversationRead)]
    [InlineData(OmnichannelOpCode.ReorderDealStages, Permissions.OmnichannelConversationRead)]
    [InlineData(OmnichannelOpCode.OpenDeal, Permissions.OmnichannelConversationHandle)]
    [InlineData(OmnichannelOpCode.UpdateDeal, Permissions.OmnichannelConversationHandle)]
    [InlineData(OmnichannelOpCode.MoveDealStage, Permissions.OmnichannelConversationHandle)]
    [InlineData(OmnichannelOpCode.CloseDeal, Permissions.OmnichannelConversationHandle)]
    [InlineData(OmnichannelOpCode.ReopenDeal, Permissions.OmnichannelConversationHandle)]
    [InlineData(OmnichannelOpCode.ListDealPipelines, Permissions.OmnichannelConversationRead)]
    [InlineData(OmnichannelOpCode.UpsertDealPipeline, Permissions.OmnichannelConversationRead)]
    [InlineData(OmnichannelOpCode.ArchiveDealPipeline, Permissions.OmnichannelConversationRead)]
    [InlineData(OmnichannelOpCode.SetDefaultDealPipeline, Permissions.OmnichannelConversationAssign)]
    [InlineData(OmnichannelOpCode.ReorderDealPipelines, Permissions.OmnichannelConversationRead)]
    public void EachRequest_DeclaresItsPermission(ushort opcode, string permission)
    {
        MethodInfo handler = Assert.Single(
            typeof(OmnichannelDealHandlers).GetMethods(BindingFlags.Instance | BindingFlags.Public),
            m => m.GetCustomAttribute<PacketOpcodeAttribute>()?.OpCode == opcode);
        Assert.Equal(permission, handler.GetCustomAttribute<RequirePermissionAttribute>()?.Permission);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void ThePacketsOfDeals_AreAnsweredOnlyWithBothServices(bool deals, bool pipelines, bool mapped)
    {
        INetworkApplicationBuilder builder = Substitute.For<INetworkApplicationBuilder>();
        HostServices services = new()
        {
            OmnichannelDeals = deals ? Substitute.For<IDealService>() : null,
            OmnichannelDealPipelines = pipelines ? Substitute.For<IDealPipelineService>() : null,
        };

        using ConnectionHub hub = new();
        using ConnectionRegistry registry = new(hub);

        HandlerRegistration.Register(builder, registry, services, realtimePublisher: null);

        Assert.Equal(
            mapped,
            builder.ReceivedCalls().Any(static c => c.GetMethodInfo().GetGenericArguments().Contains(typeof(OmnichannelDealHandlers))));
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

    // Every bound of the list of pipelines at once, with names of the widest characters, fits the message a client accepts.
    [Fact]
    public void TheLargestListOfPipelines_FitsInOneReply()
    {
        const int ClientMaxMessageBytes = 10 * 1024 * 1024;
        string name = new('ộ', DealRules.NameMaxLength);
        DealPipelineRecord[] pipelines =
        [
            .. Enumerable.Range(0, DealRules.MaxActivePipelines + DealRules.MaxArchivedPipelinesListed).Select(_ => new DealPipelineRecord
            {
                Id = Guid.CreateVersion7(),
                Name = name,
                MemberIds = [.. Enumerable.Range(0, DealRules.MaxPipelineMembers).Select(static _ => Guid.CreateVersion7())],
                Stages = [.. Enumerable.Range(0, DealRules.MaxStagesListedPerPipeline).Select(_ => new DealStageRecord { Id = Guid.CreateVersion7(), Name = name })],
            }),
        ];

        using ListDealPipelinesReply reply = ListDealPipelinesReply.Create();
        reply.Pipelines = OmnichannelWireMapper.ToWire(pipelines);

        Assert.InRange(reply.Serialize().Length, 1, ClientMaxMessageBytes);
    }
}
