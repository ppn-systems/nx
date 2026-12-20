// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Omnichannel;

namespace Nx.Domain.Omnichannel;

/// <summary>
/// The single decision of which conversation kinds an agent may act on outbound. Until the group reply prompt lands, no
/// agent send, quote, reaction, recall or seen leaves for a group conversation; that prompt changes this one method.
/// </summary>
public static class ConversationOutboundPolicy
{
    /// <summary>Returns whether an agent send, quote, reaction, recall or seen may leave for a conversation of <paramref name="kind"/>.</summary>
    /// <param name="kind">The conversation kind.</param>
    /// <returns><see langword="true"/> for a direct conversation.</returns>
    public static bool AcceptsAgentOutbound(ChannelConversationKind kind) => kind == ChannelConversationKind.Direct;
}
