// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>
/// Request of a <c>CreateConversationPoll</c> connector command: what the agent typed. The connector and the expiry
/// overwrite it.
/// </summary>
public sealed record PollCreateRequest
{
    /// <summary>Group conversation.</summary>
    public Guid ConversationId { get; init; }

    /// <summary>Provider group id.</summary>
    public string? ThreadId { get; init; }

    /// <summary>Question of the new poll.</summary>
    public string? Question { get; init; }

    /// <summary>Options of the new poll.</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>Whether several options of the new poll can be chosen.</summary>
    public bool Multiple { get; init; }

    /// <summary>Whether the new poll hides who voted.</summary>
    public bool Anonymous { get; init; }
}
