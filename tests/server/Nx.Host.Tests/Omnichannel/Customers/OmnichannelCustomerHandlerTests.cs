// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Domain.Omnichannel.Customers;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.FollowUps;
using Nx.Handlers.Internal;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Customers;

/// <summary>What a customer in care looks like on the wire.</summary>
public sealed class OmnichannelCustomerHandlerTests
{
    [Fact]
    public void ACustomer_IsOnTheWireWithEveryField_AndWhatIsMissingAsEmpty()
    {
        CustomerRecord full = new()
        {
            ContactId = Guid.CreateVersion7(),
            DisplayName = "Khách",
            ConversationId = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.FacebookPage,
            AssigneeMemberIds = [Guid.CreateVersion7()],
            LastMessageAt = DateTimeOffset.FromUnixTimeMilliseconds(5),
            Deal = new DealRecord { Id = Guid.CreateVersion7(), ChangedAt = DateTimeOffset.FromUnixTimeMilliseconds(6) },
            FollowUp = new FollowUpRecord
            {
                Id = Guid.CreateVersion7(),
                ContactId = Guid.CreateVersion7(),
                ConversationId = Guid.CreateVersion7(),
                Kind = default,
                DueAt = DateTimeOffset.FromUnixTimeMilliseconds(7),
                MemberId = Guid.CreateVersion7(),
                CreatedByMemberId = Guid.CreateVersion7(),
                CreatedAt = DateTimeOffset.UnixEpoch,
                Version = 1,
            },
        };

        CustomerWire[] wire = OmnichannelWireMapper.ToWire([full, new CustomerRecord { ContactId = Guid.CreateVersion7(), DisplayName = "Trống" }]);

        Assert.Equal(
            (full.ContactId, "Khách", full.ConversationId, ChannelKind.FacebookPage, 5L, full.Deal.Id, full.FollowUp.Id),
            (wire[0].ContactId, wire[0].DisplayName, wire[0].ConversationId, wire[0].ChannelKind, wire[0].LastMessageAtUnixMs, wire[0].Deal.DealId, wire[0].FollowUp.FollowUpId));
        Assert.Equal(full.AssigneeMemberIds, wire[0].AssigneeMemberIds);
        Assert.Equal((0L, Guid.Empty, Guid.Empty), (wire[1].LastMessageAtUnixMs, wire[1].Deal.DealId, wire[1].FollowUp.FollowUpId));

        Guid stage = Guid.CreateVersion7();
        CustomerStageTotalWire total = Assert.Single(OmnichannelWireMapper.ToWire([new CustomerStageTotal(stage, 3, 400)]));
        Assert.Equal((stage, 3, 400L), (total.StageId, total.OpenDeals, total.Amount));
    }
}
