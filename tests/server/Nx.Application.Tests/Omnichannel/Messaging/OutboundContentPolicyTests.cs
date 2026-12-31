// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Omnichannel.Messaging;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

/// <summary>Decision table of <see cref="OutboundContentPolicy"/>.</summary>
public sealed class OutboundContentPolicyTests
{
    private const long ZaloMax = 25L * 1024 * 1024;
    private const long MessengerMax = 20L * 1024 * 1024;

    // Columns: channel, contentType, sizeBytes, bodyLength, expected.
    [Theory]
    [InlineData(ChannelKind.ZaloPersonal, "image/png", 1L, 0, OutboundContentDecision.Accepted)]
    [InlineData(ChannelKind.ZaloPersonal, "image/png", 1L, 1, OutboundContentDecision.Accepted)]
    [InlineData(ChannelKind.ZaloPersonal, "application/pdf", 1L, 1, OutboundContentDecision.AcceptedWithSplitCaption)]
    [InlineData(ChannelKind.ZaloPersonal, "image/webp", ZaloMax, 0, OutboundContentDecision.Accepted)]
    [InlineData(ChannelKind.ZaloPersonal, "image/webp", ZaloMax + 1, 0, OutboundContentDecision.Rejected)]
    [InlineData(ChannelKind.ZaloPersonal, "image/bmp", 1L, 0, OutboundContentDecision.Rejected)]
    [InlineData(ChannelKind.ZaloPersonal, "application/pdf", 1L, 100_000, OutboundContentDecision.AcceptedWithSplitCaption)]
    [InlineData(ChannelKind.FacebookPage, "image/png", 1L, 2000, OutboundContentDecision.AcceptedWithSplitCaption)]
    [InlineData(ChannelKind.FacebookPage, "image/png", 1L, 2001, OutboundContentDecision.Rejected)]
    [InlineData(ChannelKind.FacebookPage, "image/png", 1L, 0, OutboundContentDecision.Accepted)]
    [InlineData(ChannelKind.FacebookPage, "image/webp", 1L, 0, OutboundContentDecision.Rejected)]
    [InlineData(ChannelKind.FacebookPage, "image/png", MessengerMax + 1, 0, OutboundContentDecision.Rejected)]
    [InlineData(ChannelKind.ZaloPersonal, null, 1L, 0, OutboundContentDecision.Rejected)]
    [InlineData((ChannelKind)99, "image/png", 1L, 0, OutboundContentDecision.Rejected)]
    public void Evaluate_FollowsTheDecisionTable(ChannelKind channel, string? contentType, long sizeBytes, int bodyLength, OutboundContentDecision expected)
        => Assert.Equal(expected, OutboundContentPolicy.Evaluate(ChannelCapabilitiesTable.For(channel), contentType, sizeBytes, bodyLength));
}
