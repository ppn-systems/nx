// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>
/// Request of a <c>VoteConversationPoll</c> or <c>EndConversationPoll</c> connector command: ids and what the agent saw. The
/// connector and the expiry overwrite it.
/// </summary>
public sealed record PollChoiceRequest
{
    /// <summary>Group conversation.</summary>
    public Guid ConversationId { get; init; }

    /// <summary>Provider poll id.</summary>
    public long ProviderPollId { get; init; }

    /// <summary>Sequence of the poll's message.</summary>
    public long Seq { get; init; }

    /// <summary>Every option id the agent saw, for a vote.</summary>
    public IReadOnlyList<long> OptionIds { get; init; } = [];

    /// <summary>The account's choice the agent saw, in the order of <see cref="OptionIds"/>.</summary>
    public IReadOnlyList<bool> Chosen { get; init; } = [];

    /// <summary>The option ids to choose; empty takes the choice back.</summary>
    public IReadOnlyList<long> Wish { get; init; } = [];
}
