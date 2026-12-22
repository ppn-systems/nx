// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Omnichannel;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Internal;

/// <summary>The one place that maps a conversation shape to a Zalo thread type.</summary>
internal static class ZaloThreadTypes
{
    /// <summary>Direct thread, used by outbound paths that always address a one-to-one conversation.</summary>
    public static ZaloThreadType Direct => ForConversation(false);

    /// <summary>Thread type for a conversation that is, or is not, a group.</summary>
    public static ZaloThreadType ForConversation(bool isGroup)
        => isGroup ? ZaloThreadType.Group : ZaloThreadType.User;

    /// <summary>Thread type for a conversation of the given kind; the single kind-to-thread-type step of every outbound call.</summary>
    /// <param name="kind">The conversation kind.</param>
    /// <returns>The group type for a group conversation, the user type otherwise.</returns>
    public static ZaloThreadType ForKind(ChannelConversationKind kind) => ForConversation(ConversationOutboundPolicy.IsGroup(kind));

    /// <summary>Returns whether a delivered message belongs to a group thread.</summary>
    /// <param name="type">The provider thread type.</param>
    /// <returns><see langword="true"/> for a group thread.</returns>
    public static bool IsGroup(ZaloThreadType type) => type == ZaloThreadType.Group;
}
