// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Resources;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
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
        => Assert.Equal(expected, Map(Snapshot(wire)).DeliveryState);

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
        => Assert.Equal(expected, Map(Snapshot(state) with { FailureReason = wire }).FailureReason);

    [Fact]
    public void DeliveryPillPartiallySentLabel_IsLocalizedInBothCultures()
    {
        ResourceManager rm = new("Nx.UI.Core.Resources.Strings", typeof(LocalizationService).Assembly);

        Assert.Equal("Gửi một phần", rm.GetString("DeliveryPillPartiallySentLabel", CultureInfo.GetCultureInfo("vi-VN")));
        Assert.Equal("Partially sent", rm.GetString("DeliveryPillPartiallySentLabel", CultureInfo.GetCultureInfo("en")));
    }

    private static ChatMessageItem Map(ChannelMessageSnapshot snapshot)
        => OmnichannelModelMapper.MapMessage(
            snapshot,
            new ConversationRoomItem
            {
                RoomId = snapshot.ConversationId,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = ChannelKind.ZaloPersonal,
                Title = "Khách",
            },
            Guid.NewGuid(),
            "Tôi",
            new Dictionary<Guid, string>());

    private static ChannelMessageSnapshot Snapshot(DeliveryState state)
        => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1,
            MessageDirection.Outbound,
            Guid.Empty,
            Guid.Empty,
            "xin chào",
            Guid.Empty,
            string.Empty,
            string.Empty,
            0,
            state,
            1_700_000_000_000,
            Guid.Empty,
            false,
            Reaction.None,
            Reaction.None);
}
