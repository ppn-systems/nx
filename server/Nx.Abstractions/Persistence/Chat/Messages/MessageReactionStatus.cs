// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Outcome of a reaction write.
/// </summary>
public enum MessageReactionStatus
{
    /// <summary>The reaction changed, consumed one room sequence and committed.</summary>
    Updated = 0,

    /// <summary>The reaction already had the requested state; nothing was written.</summary>
    NoOp = 1,

    /// <summary>The room or message does not exist for the actor in the organization.</summary>
    NotFound = 2,

    /// <summary>The message cannot be reacted to (system, recalled, expired, or hidden for the caller).</summary>
    NotReactable = 3,
}
