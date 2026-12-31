// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Conversations;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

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
                        AgentOutboundAction.Poll => GroupConversationPolicy.AllowsPoll(room),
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
}
