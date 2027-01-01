// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Pins how the outbound delivery state of a snapshot folds into the client delivery state.</summary>
public sealed class OmnichannelDeliveryStateMappingTests
{
    [Theory]
    [InlineData(DeliveryState.Pending, MessageDeliveryState.Sent)]
    [InlineData(DeliveryState.Sent, MessageDeliveryState.Sent)]
    [InlineData(DeliveryState.Failed, MessageDeliveryState.Failed)]
    [InlineData(DeliveryState.PartiallySent, MessageDeliveryState.PartiallySent)]
    public void MapMessage_DeliveryState_MapsToClientState(DeliveryState wire, MessageDeliveryState expected)
        => Assert.Equal(expected, ChannelSnapshots.Map(Snapshot(wire)).DeliveryState);

    [Theory]
    [InlineData(DeliveryState.Failed, DeliveryFailureReason.ReplyWindowClosed, MessageFailureReason.ReplyWindowClosed)]
    [InlineData(DeliveryState.Failed, DeliveryFailureReason.Throttled, MessageFailureReason.Throttled)]
    [InlineData(DeliveryState.Failed, DeliveryFailureReason.AccountReconnectRequired, MessageFailureReason.AccountReconnectRequired)]
    [InlineData(DeliveryState.Failed, DeliveryFailureReason.RecipientUnreachable, MessageFailureReason.RecipientUnreachable)]
    [InlineData(DeliveryState.Failed, DeliveryFailureReason.AttachmentRefused, MessageFailureReason.AttachmentRefused)]
    [InlineData(DeliveryState.PartiallySent, DeliveryFailureReason.OutcomeUnknown, MessageFailureReason.OutcomeUnknown)]
    [InlineData(DeliveryState.Failed, DeliveryFailureReason.Other, MessageFailureReason.Other)]
    [InlineData(DeliveryState.Failed, DeliveryFailureReason.None, MessageFailureReason.Other)]
    [InlineData(DeliveryState.Failed, (DeliveryFailureReason)200, MessageFailureReason.Other)]
    [InlineData(DeliveryState.Sent, DeliveryFailureReason.Throttled, MessageFailureReason.None)]
    public void MapMessage_FailureReason_MapsToClientReason(DeliveryState state, DeliveryFailureReason wire, MessageFailureReason expected)
        => Assert.Equal(expected, ChannelSnapshots.Map(Snapshot(state) with { FailureReason = wire }).FailureReason);

    private static ChannelMessageSnapshot Snapshot(DeliveryState state)
        => ChannelSnapshots.Msg(Guid.NewGuid(), 1, direction: MessageDirection.Outbound) with { DeliveryState = state };
}
