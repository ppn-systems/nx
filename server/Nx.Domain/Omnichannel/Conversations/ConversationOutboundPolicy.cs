// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>
/// The single decision of which conversation kinds an agent may act on outbound. A direct conversation accepts every
/// action; a group conversation accepts send, reaction, recall and seen only when the channel's capability row has
/// <c>Groups</c>; polls are for a group with <c>Polls</c> only. An undefined conversation kind or an undefined action fails closed.
/// </summary>
public static class ConversationOutboundPolicy
{
    /// <summary>Returns whether an agent <paramref name="action"/> may leave for a conversation of <paramref name="kind"/>.</summary>
    /// <param name="kind">The conversation kind.</param>
    /// <param name="capabilities">The capability row of the conversation's channel.</param>
    /// <param name="action">The outbound action.</param>
    /// <returns><see langword="true"/> when the action may be delivered; an undefined kind or action fails closed.</returns>
    public static bool AcceptsAgentOutbound(ChannelConversationKind kind, ChannelCapabilities capabilities, AgentOutboundAction action)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        return kind switch
        {
            // Polls exist in groups only.
            ChannelConversationKind.Direct => action != AgentOutboundAction.Poll,
            ChannelConversationKind.Group when action == AgentOutboundAction.Poll => capabilities.Groups && capabilities.Polls,
            ChannelConversationKind.Group => capabilities.Groups && action is AgentOutboundAction.Send or AgentOutboundAction.Reaction or AgentOutboundAction.Recall or AgentOutboundAction.Seen,
            _ => false,
        };
    }

    /// <summary>Returns whether <paramref name="kind"/> is a group conversation.</summary>
    /// <param name="kind">The conversation kind.</param>
    /// <returns><see langword="true"/> for a group conversation.</returns>
    public static bool IsGroup(ChannelConversationKind kind) => kind == ChannelConversationKind.Group;
}
