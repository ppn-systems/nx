// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Omnichannel;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>The client group outbound policy must agree with the server <see cref="ConversationOutboundPolicy"/> for every action the client offers.</summary>
public sealed class GroupOutboundPolicyParityTests
{
    private static readonly ChannelKind?[] s_channels = [ChannelKind.ZaloPersonal, ChannelKind.FacebookPage, (ChannelKind)99, null];

    [Fact]
    public void ClientPolicy_EqualsServerPolicy_ForEveryKindCapabilityAndAction()
    {
        foreach (bool isGroup in new[] { false, true })
        {
            foreach (ChannelKind? channel in s_channels)
            {
                ConversationRoomItem room = new()
                {
                    RoomId = Guid.NewGuid(),
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    Title = "t",
                    ExternalChannel = channel,
                    IsGroup = isGroup,
                };

                foreach (AgentOutboundAction action in Enum.GetValues<AgentOutboundAction>().Where(a => a != AgentOutboundAction.Seen))
                {
                    bool client = action switch
                    {
                        AgentOutboundAction.Send => GroupConversationPolicy.AllowsSend(room),
                        AgentOutboundAction.Reaction => GroupConversationPolicy.AllowsReaction(room),
                        AgentOutboundAction.Recall => GroupConversationPolicy.AllowsRecall(room),
                        AgentOutboundAction.Seen => throw new NotSupportedException("Seen has no client policy: a group receipt is never offered."),
                        _ => throw new NotSupportedException($"Server action {action} has no client policy decision."),
                    };

                    if (channel is null && !isGroup)
                    {
                        // Internal chat is not an omnichannel conversation: the client always allows it.
                        Assert.True(client, $"internal {action}");
                        continue;
                    }

                    ChannelCapabilities capabilities = channel is ChannelKind k
                        ? ChannelCapabilitiesTable.For(k)
                        : ChannelCapabilities.Unsupported(ChannelKind.ZaloPersonal);
                    bool server = ConversationOutboundPolicy.AcceptsAgentOutbound(
                        isGroup ? ChannelConversationKind.Group : ChannelConversationKind.Direct,
                        capabilities,
                        action);

                    Assert.True(server == client, $"group={isGroup} channel={channel} action={action}");
                }
            }
        }
    }

    [Fact]
    public void Seen_IsAcceptedForAZaloGroupAndRefusedForOtherGroups_AndHasNoClientPolicyMethod()
    {
        ChannelCapabilities zalo = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal);

        Assert.True(ConversationOutboundPolicy.AcceptsAgentOutbound(ChannelConversationKind.Group, zalo, AgentOutboundAction.Seen));
        Assert.True(ConversationOutboundPolicy.AcceptsAgentOutbound(ChannelConversationKind.Direct, zalo, AgentOutboundAction.Seen));
        Assert.False(ConversationOutboundPolicy.AcceptsAgentOutbound(ChannelConversationKind.Group, ChannelCapabilitiesTable.For(ChannelKind.FacebookPage), AgentOutboundAction.Seen));
        Assert.False(ConversationOutboundPolicy.AcceptsAgentOutbound(ChannelConversationKind.Group, ChannelCapabilities.Unsupported(ChannelKind.ZaloPersonal), AgentOutboundAction.Seen));
        Assert.False(ConversationOutboundPolicy.AcceptsAgentOutbound((ChannelConversationKind)9, zalo, AgentOutboundAction.Seen));

        string[] methods = [.. typeof(GroupConversationPolicy)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(m => m.Name)
            .Order(StringComparer.Ordinal)];
        Assert.Equal(["AllowsReaction", "AllowsRecall", "AllowsSend"], methods);
    }
}
