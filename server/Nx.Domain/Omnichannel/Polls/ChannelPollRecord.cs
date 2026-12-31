// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Polls;

/// <summary>
/// The stored mirror of a provider poll, beside its message. It holds no voter and no creator of the provider; the two members it names are members of Nx who acted. The four option lists have the same
/// length and stay empty until the results were read once.
/// </summary>
public sealed record ChannelPollRecord
{
    /// <summary>Provider poll id. Never leaves the server side.</summary>
    public required long ProviderPollId { get; init; }

    /// <summary>Provider option ids, in the order of the texts. Never leave the server side.</summary>
    public IReadOnlyList<long> OptionIds { get; init; } = [];

    /// <summary>The member who created the poll from Nx, or <see langword="null"/>.</summary>
    public Guid? CreatedByMemberId { get; init; }

    /// <summary>The member who last voted from Nx, or <see langword="null"/>.</summary>
    public Guid? LastVoteMemberId { get; init; }

    /// <summary>When that member voted.</summary>
    public DateTimeOffset? LastVoteAt { get; init; }

    /// <summary>Option texts.</summary>
    public IReadOnlyList<string> OptionTexts { get; init; } = [];

    /// <summary>Votes of each option.</summary>
    public IReadOnlyList<int> OptionCounts { get; init; } = [];

    /// <summary>Whether the connected account chose each option.</summary>
    public IReadOnlyList<bool> OptionChosen { get; init; } = [];

    /// <summary>Whether the provider's poll has more options than are kept.</summary>
    public bool OptionsCut { get; init; }

    /// <summary>Whether several options can be chosen.</summary>
    public bool IsMultiple { get; init; }

    /// <summary>Whether the provider hides who voted.</summary>
    public bool IsAnonymous { get; init; }

    /// <summary>Whether the provider hides the results from this account.</summary>
    public bool IsResultHidden { get; init; }

    /// <summary>Whether the connected account created the poll.</summary>
    public bool IsOwn { get; init; }

    /// <summary>Whether the poll has ended.</summary>
    public bool IsClosed { get; init; }

    /// <summary>Whether something happened to the poll after it was last read.</summary>
    public bool IsOutdated { get; init; }

    /// <summary>When the poll ends by itself, or <see langword="null"/>.</summary>
    public DateTimeOffset? ClosesAt { get; init; }

    /// <summary>When the read that is stored started, or <see langword="null"/> when there was none.</summary>
    public DateTimeOffset? RefreshedAt { get; init; }

    /// <summary>Rises by one with every stored read.</summary>
    public int Version { get; init; }
}
