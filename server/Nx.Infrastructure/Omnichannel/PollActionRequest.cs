// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Infrastructure.Omnichannel;

/// <summary>
/// Request of one poll act in its connector command. A vote and an end hold ids and what the agent saw; a create holds what
/// the agent typed. The connector and the expiry overwrite it.
/// </summary>
public sealed record PollActionRequest
{
    /// <summary>Group conversation.</summary>
    public Guid ConversationId { get; init; }

    /// <summary>Provider group id, for a create.</summary>
    public string? ThreadId { get; init; }

    /// <summary>Provider poll id, for a vote and an end.</summary>
    public long ProviderPollId { get; init; }

    /// <summary>Sequence of the poll's message, for a vote and an end.</summary>
    public long Seq { get; init; }

    /// <summary>Every option id the agent saw, for a vote.</summary>
    public IReadOnlyList<long> OptionIds { get; init; } = [];

    /// <summary>The account's choice the agent saw, in the order of <see cref="OptionIds"/>.</summary>
    public IReadOnlyList<bool> Chosen { get; init; } = [];

    /// <summary>The option ids to choose; empty takes the choice back.</summary>
    public IReadOnlyList<long> Wish { get; init; } = [];

    /// <summary>Question of a create.</summary>
    public string? Question { get; init; }

    /// <summary>Options of a create.</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>Whether several options of the new poll can be chosen.</summary>
    public bool Multiple { get; init; }

    /// <summary>Whether the new poll hides who voted.</summary>
    public bool Anonymous { get; init; }
}
