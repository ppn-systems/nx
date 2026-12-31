// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>The kind of outbound action an agent asks a channel to perform on a conversation.</summary>
public enum AgentOutboundAction
{
    /// <summary>Send a message: text, attachment or quote-reply.</summary>
    Send = 0,

    /// <summary>React to a message.</summary>
    Reaction = 1,

    /// <summary>Recall (undo) a message sent by the account.</summary>
    Recall = 2,

    /// <summary>Mark the conversation seen up to a message.</summary>
    Seen = 3,

    /// <summary>Vote in, end or create a poll of a group.</summary>
    Poll = 4,
}
