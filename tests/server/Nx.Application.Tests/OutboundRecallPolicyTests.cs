// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using Xunit;

namespace Nx.Application.Tests;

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
            channel,
            direction,
            hasSender ? s_sender : null,
            state,
            providerIds,
            s_now - TimeSpan.FromMilliseconds(ageMs),
            recalled ? s_now : null);

        Assert.Equal(expected, OutboundRecallPolicy.Decide(subject, callerIsSender ? s_sender : s_other, canAssign, s_now));
    }

    [Fact]
    public void ZaloRecallWindow_IsTwentyFourHours()
        => Assert.Equal(TimeSpan.FromHours(24), OutboundRecallPolicy.ZaloRecallWindow);
}
