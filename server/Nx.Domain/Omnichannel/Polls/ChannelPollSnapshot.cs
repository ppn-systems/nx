// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Polls;

/// <summary>The results of a poll as one provider read gave them, already cleaned and cut to what is stored.</summary>
public sealed record ChannelPollSnapshot
{
    /// <summary>Most options a stored poll keeps.</summary>
    public const int MaxOptions = 50;

    /// <summary>Longest stored option text, in UTF-16 code units.</summary>
    public const int MaxOptionTextLength = 300;

    /// <summary>Longest stored question, in UTF-16 code units.</summary>
    public const int MaxQuestionLength = 1000;

    /// <summary>Provider poll id.</summary>
    public required long ProviderPollId { get; init; }

    /// <summary>Provider option ids.</summary>
    public required IReadOnlyList<long> OptionIds { get; init; }

    /// <summary>Option texts.</summary>
    public required IReadOnlyList<string> OptionTexts { get; init; }

    /// <summary>Votes of each option.</summary>
    public required IReadOnlyList<int> OptionCounts { get; init; }

    /// <summary>Whether the connected account chose each option.</summary>
    public required IReadOnlyList<bool> OptionChosen { get; init; }

    /// <summary>Whether options were left out.</summary>
    public bool OptionsCut { get; init; }

    /// <summary>Whether several options can be chosen.</summary>
    public bool IsMultiple { get; init; }

    /// <summary>Whether the provider hides who voted.</summary>
    public bool IsAnonymous { get; init; }

    /// <summary>Whether the provider hides the results.</summary>
    public bool IsResultHidden { get; init; }

    /// <summary>Whether the connected account created the poll.</summary>
    public bool IsOwn { get; init; }

    /// <summary>Whether the poll has ended.</summary>
    public bool IsClosed { get; init; }

    /// <summary>When the poll ends by itself.</summary>
    public DateTimeOffset? ClosesAt { get; init; }

    /// <summary>The member whose vote this read followed, or <see langword="null"/> for a plain read.</summary>
    public Guid? VotedByMemberId { get; init; }

    /// <summary>When the read started; what happened to the poll later leaves it outdated.</summary>
    public required DateTimeOffset ReadStartedAt { get; init; }
}
