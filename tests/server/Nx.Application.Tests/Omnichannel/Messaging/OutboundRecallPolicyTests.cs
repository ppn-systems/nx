// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Omnichannel.Messaging;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

/// <summary>Decision table of <see cref="OutboundRecallPolicy"/> (first matching rule wins).</summary>
public sealed class OutboundRecallPolicyTests
{
    private const long Hour = 3_600_000;
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_sender = Guid.Parse("01930000-0000-7000-8000-00000000f101");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000f102");

    // Columns: channel, direction, hasSender, state, providerIds, ageMs, recalled, callerIsSender, canAssign, expected.
    [Theory]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Sent, true, 60_000L, false, true, false, RecallDecision.Allowed)]
    [InlineData(ChannelKind.FacebookPage, MessageDirection.Outbound, true, DeliveryState.Sent, true, 60_000L, false, true, true, RecallDecision.ChannelUnsupported)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Inbound, false, DeliveryState.None, true, 60_000L, false, true, true, RecallDecision.NotRecallable)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.InternalNote, true, DeliveryState.None, false, 60_000L, false, true, true, RecallDecision.NotRecallable)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, false, DeliveryState.Sent, true, 60_000L, false, true, true, RecallDecision.NotRecallable)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Sent, true, 72 * Hour, true, true, false, RecallDecision.AlreadyRecalled)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Sent, true, 60_000L, true, false, false, RecallDecision.AlreadyRecalled)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Sent, true, 60_000L, false, false, false, RecallDecision.NotAuthorised)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Sent, true, 60_000L, false, false, true, RecallDecision.Allowed)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Pending, true, 60_000L, false, true, false, RecallDecision.NotDelivered)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Failed, true, 60_000L, false, true, false, RecallDecision.NotDelivered)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Sent, false, 60_000L, false, true, false, RecallDecision.NotDelivered)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Pending, true, 72 * Hour, false, true, false, RecallDecision.NotDelivered)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Sent, true, 24 * Hour, false, true, false, RecallDecision.Allowed)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Sent, true, (24 * Hour) + 1, false, true, false, RecallDecision.WindowExpired)]
    [InlineData(ChannelKind.ZaloPersonal, MessageDirection.Outbound, true, DeliveryState.Sent, true, -300_000L, false, true, false, RecallDecision.Allowed)]
    public void Decide_FollowsTheDecisionTable(
        ChannelKind channel,
        MessageDirection direction,
        bool hasSender,
        DeliveryState state,
        bool providerIds,
        long ageMs,
        bool recalled,
        bool callerIsSender,
        bool canAssign,
        RecallDecision expected)
    {
        RecallSubject subject = new(
            direction,
            hasSender ? s_sender : null,
            state,
            providerIds,
            s_now - TimeSpan.FromMilliseconds(ageMs),
            recalled ? s_now : null);

        Assert.Equal(expected, OutboundRecallPolicy.Decide(subject, ChannelCapabilitiesTable.For(channel), callerIsSender ? s_sender : s_other, canAssign, s_now));
    }

    [Fact]
    public void Decide_UsesTheCapabilityWindow_NotAConstant()
    {
        ChannelCapabilities oneHour = new(ChannelKind.ZaloPersonal, new RecallCapability(TimeSpan.FromHours(1)), null, [], AccountLinking.QrLogin, false, false, false, false, ChannelHistoryPaging.None, ExternalAccountIdFormat.Any, false);
        ChannelCapabilities none = new(ChannelKind.ZaloPersonal, null, null, [], AccountLinking.QrLogin, false, false, false, false, ChannelHistoryPaging.None, ExternalAccountIdFormat.Any, false);

        Assert.Equal(RecallDecision.Allowed, OutboundRecallPolicy.Decide(Sent(TimeSpan.FromHours(1)), oneHour, s_sender, false, s_now));
        Assert.Equal(RecallDecision.WindowExpired, OutboundRecallPolicy.Decide(Sent(TimeSpan.FromHours(1) + TimeSpan.FromMilliseconds(1)), oneHour, s_sender, false, s_now));
        Assert.Equal(RecallDecision.ChannelUnsupported, OutboundRecallPolicy.Decide(Sent(TimeSpan.FromSeconds(1)), none, s_sender, false, s_now));
    }

    private static RecallSubject Sent(TimeSpan age)
        => new(MessageDirection.Outbound, s_sender, DeliveryState.Sent, true, s_now - age, null);
}
