// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Conversations;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

/// <summary>The single outbound decision: direct always, group for send, reaction, recall and seen on a channel with the Groups capability; undefined kinds and actions fail closed.</summary>
public sealed class ConversationOutboundPolicyTests
{
    private static readonly ChannelCapabilities s_zalo = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal);
    private static readonly ChannelCapabilities s_facebook = ChannelCapabilitiesTable.For(ChannelKind.FacebookPage);

    [Theory]
    [InlineData(AgentOutboundAction.Send)]
    [InlineData(AgentOutboundAction.Reaction)]
    [InlineData(AgentOutboundAction.Recall)]
    [InlineData(AgentOutboundAction.Seen)]
    public void Direct_IsAcceptedForEveryActionOnEveryRow(AgentOutboundAction action)
    {
        Assert.True(ConversationOutboundPolicy.AcceptsAgentOutbound(ChannelConversationKind.Direct, s_zalo, action));
        Assert.True(ConversationOutboundPolicy.AcceptsAgentOutbound(ChannelConversationKind.Direct, s_facebook, action));
    }

    [Theory]
    [InlineData(AgentOutboundAction.Send, true)]
    [InlineData(AgentOutboundAction.Reaction, true)]
    [InlineData(AgentOutboundAction.Recall, true)]
    [InlineData(AgentOutboundAction.Seen, true)]
    public void ZaloGroup_IsAcceptedForSendReactionRecallAndSeen(AgentOutboundAction action, bool expected)
        => Assert.Equal(expected, ConversationOutboundPolicy.AcceptsAgentOutbound(ChannelConversationKind.Group, s_zalo, action));

    [Fact]
    public void ZaloGroup_RefusesAnUndefinedAction()
        => Assert.False(ConversationOutboundPolicy.AcceptsAgentOutbound(ChannelConversationKind.Group, s_zalo, (AgentOutboundAction)99));

    [Theory]
    [InlineData(AgentOutboundAction.Send)]
    [InlineData(AgentOutboundAction.Reaction)]
    [InlineData(AgentOutboundAction.Recall)]
    [InlineData(AgentOutboundAction.Seen)]
    public void FacebookGroup_IsRefusedForEveryAction(AgentOutboundAction action)
        => Assert.False(ConversationOutboundPolicy.AcceptsAgentOutbound(ChannelConversationKind.Group, s_facebook, action));

    [Theory]
    [InlineData(AgentOutboundAction.Send)]
    [InlineData(AgentOutboundAction.Reaction)]
    [InlineData(AgentOutboundAction.Recall)]
    [InlineData(AgentOutboundAction.Seen)]
    public void GroupWithUnsupportedCapabilities_IsRefused(AgentOutboundAction action)
        => Assert.False(ConversationOutboundPolicy.AcceptsAgentOutbound(
            ChannelConversationKind.Group,
            ChannelCapabilities.Unsupported(ChannelKind.ZaloPersonal),
            action));

    [Theory]
    [InlineData(AgentOutboundAction.Send)]
    [InlineData(AgentOutboundAction.Reaction)]
    [InlineData(AgentOutboundAction.Recall)]
    [InlineData(AgentOutboundAction.Seen)]
    public void UndefinedKind_FailsClosedOnEveryRow(AgentOutboundAction action)
    {
        Assert.False(ConversationOutboundPolicy.AcceptsAgentOutbound((ChannelConversationKind)9, s_zalo, action));
        Assert.False(ConversationOutboundPolicy.AcceptsAgentOutbound((ChannelConversationKind)9, s_facebook, action));
    }

    [Fact]
    public void IsGroup_IsTrueOnlyForTheGroupKind()
    {
        Assert.True(ConversationOutboundPolicy.IsGroup(ChannelConversationKind.Group));
        Assert.False(ConversationOutboundPolicy.IsGroup(ChannelConversationKind.Direct));
    }
}
