// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Omnichannel;

/// <summary>One option of a poll of a platform's group, as it was last read.</summary>
public sealed record ChannelPollOptionItem(string Text, int Votes, bool Chosen);

/// <summary>
/// The poll of a message in a platform's group: a mirror of the platform, read only when a member asks. It names no
/// voter. <see cref="Options"/> is empty until the results were read.
/// </summary>
public sealed record ChannelPollItem
{
    /// <summary>The options read, in the platform's order.</summary>
    public IReadOnlyList<ChannelPollOptionItem> Options { get; init; } = [];

    /// <summary>Whether the platform has more options than are kept.</summary>
    public bool OptionsCut { get; init; }

    /// <summary>Whether a voter may choose several options.</summary>
    public bool Multiple { get; init; }

    /// <summary>Whether the platform hides who voted.</summary>
    public bool Anonymous { get; init; }

    /// <summary>Whether the platform hides the results.</summary>
    public bool ResultHidden { get; init; }

    /// <summary>Whether the organization's own account made the poll.</summary>
    public bool IsOwn { get; init; }

    /// <summary>Whether the poll was ended.</summary>
    public bool IsClosed { get; init; }

    /// <summary>Whether something changed on the platform since the last read.</summary>
    public bool IsOutdated { get; init; }

    /// <summary>When the poll ends by itself; <see langword="null"/> when it does not.</summary>
    public DateTimeOffset? ClosesAtUtc { get; init; }

    /// <summary>When the last read started; <see langword="null"/> before the first one.</summary>
    public DateTimeOffset? RefreshedAtUtc { get; init; }

    /// <summary>Rises with every read the server applied.</summary>
    public int Version { get; init; }

    /// <summary>The member who created it from Nx; empty for a poll made on the platform.</summary>
    public Guid CreatedByMemberId { get; init; }

    /// <summary>The member whose vote from Nx was the last one the read followed; empty when none did.</summary>
    public Guid LastVoteMemberId { get; init; }

    /// <summary>When that vote was read back.</summary>
    public DateTimeOffset? LastVoteAtUtc { get; init; }

    /// <summary>Whether the poll takes no more votes at <paramref name="nowUtc"/>.</summary>
    public bool IsClosedAt(DateTimeOffset nowUtc) => this.IsClosed || this.ClosesAtUtc <= nowUtc;

    /// <summary>
    /// The state to show when <paramref name="next"/> arrives over <paramref name="held"/>. An older version never
    /// replaces a newer one. The server marks a poll outdated without raising its version, so of one version the mark
    /// is never taken back.
    /// </summary>
    public static ChannelPollItem? Merge(ChannelPollItem? held, ChannelPollItem? next)
    {
        if (held is null || next is null)
        {
            return next ?? held;
        }

        if (next.Version != held.Version)
        {
            return next.Version > held.Version ? next : held;
        }

        ChannelPollItem merged = held.IsOutdated && !next.IsOutdated ? next with { IsOutdated = true } : next;
        return merged.Equals(held) ? held : merged;
    }

    /// <inheritdoc />
    public bool Equals(ChannelPollItem? other)
        => other is not null
            && this.OptionsCut == other.OptionsCut
            && this.Multiple == other.Multiple
            && this.Anonymous == other.Anonymous
            && this.ResultHidden == other.ResultHidden
            && this.IsOwn == other.IsOwn
            && this.IsClosed == other.IsClosed
            && this.IsOutdated == other.IsOutdated
            && this.ClosesAtUtc == other.ClosesAtUtc
            && this.RefreshedAtUtc == other.RefreshedAtUtc
            && this.Version == other.Version
            && this.CreatedByMemberId == other.CreatedByMemberId
            && this.LastVoteMemberId == other.LastVoteMemberId
            && this.LastVoteAtUtc == other.LastVoteAtUtc
            && this.Options.SequenceEqual(other.Options);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(this.Version, this.IsOutdated, this.Options.Count);
}

/// <summary>
/// The answer to a press of the results button. <see cref="Finished"/> is set only while a read is on its way: true when
/// it stored the results, false when it failed or no answer came in time.
/// </summary>
public sealed record ChannelPollRefresh(OpStatus Status, Task<bool>? Finished = null);

/// <summary>A new poll for a platform's group, as the member typed it.</summary>
public sealed record NewChannelPoll(string Question, IReadOnlyList<string> Options, bool Multiple, bool Anonymous);

/// <summary>How a vote, an end or a create came out.</summary>
public enum ChannelPollActResult
{
    /// <summary>The platform did it.</summary>
    Done,

    /// <summary>The poll had changed, so nothing was sent.</summary>
    Changed,

    /// <summary>Somebody else's request for this poll is on its way.</summary>
    Busy,

    /// <summary>The account has used up its requests for now.</summary>
    Limited,

    /// <summary>The platform did not accept it.</summary>
    Refused,

    /// <summary>Whether the platform received it is not known; it is not sent again.</summary>
    Unknown,

    /// <summary>Nothing reached the platform.</summary>
    NotSent,
}
