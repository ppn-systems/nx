// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Nx.UI.Core.Messages;

/// <summary>The state of a poll as the client holds it, kept with its message. The question is the message text.</summary>
public sealed record PollItem
{
    /// <summary>Option texts in the order they were written.</summary>
    public required IReadOnlyList<string> Options { get; init; }

    /// <summary>Votes per option, in the order of <see cref="Options"/>.</summary>
    public required IReadOnlyList<int> Counts { get; init; }

    /// <summary>Members who voted.</summary>
    public int VoterCount { get; init; }

    /// <summary>Whether a member may pick more than one option.</summary>
    public bool Multiple { get; init; }

    /// <summary>Whether nobody can see who voted.</summary>
    public bool Anonymous { get; init; }

    /// <summary>UTC end time, or <see langword="null"/>.</summary>
    public DateTimeOffset? ClosesAtUtc { get; init; }

    /// <summary>UTC time somebody closed it, or <see langword="null"/>.</summary>
    public DateTimeOffset? ClosedAtUtc { get; init; }

    /// <summary>Raised by the server with every change.</summary>
    public long Version { get; init; }

    /// <summary>The member's choice, one bit per option; <see langword="null"/> when the server did not say.</summary>
    public int? ViewerMask { get; init; }

    /// <summary>
    /// The version of the state that said <see cref="ViewerMask"/>, when a later state without it was taken since;
    /// <see langword="null"/> when it is <see cref="Version"/>, as in everything stored before this was kept.
    /// </summary>
    public long? ChoiceVersion { get; init; }

    // How new the choice is; null when there is none.
    private long? ChoiceAt => this.ViewerMask is null ? null : this.ChoiceVersion ?? this.Version;

    /// <summary>Whether the poll takes no more votes at <paramref name="nowUtc"/>.</summary>
    public bool IsClosedAt(DateTimeOffset nowUtc) => this.ClosedAtUtc is not null || (this.ClosesAtUtc is { } end && end <= nowUtc);

    /// <summary>
    /// What to hold after <paramref name="incoming"/> arrived. Counts, end and options come from the higher
    /// <see cref="Version"/>. The member's choice comes from the newest state that said it, so a reply that a later
    /// push passed still sets it, and an older reply does not undo a newer one.
    /// </summary>
    public static PollItem? Merge(PollItem? held, PollItem? incoming)
    {
        if (held is null || incoming is null)
        {
            return incoming ?? held;
        }

        PollItem newer = incoming.Version < held.Version ? held : incoming;
        PollItem said = incoming.ChoiceAt is { } at && !(held.ChoiceAt > at) ? incoming : held;
        PollItem merged = newer with
        {
            ViewerMask = said.ViewerMask,
            ChoiceVersion = said.ChoiceAt is { } choice && choice != newer.Version ? choice : null,
        };

        // The instance that already says it, so that a caller can tell that nothing changed.
        return merged.Equals(newer) ? newer : merged;
    }

    /// <inheritdoc />
    public bool Equals(PollItem? other)
        => other is not null
            && this.Version == other.Version
            && this.ViewerMask == other.ViewerMask
            && this.ChoiceAt == other.ChoiceAt
            && this.VoterCount == other.VoterCount
            && this.Multiple == other.Multiple
            && this.Anonymous == other.Anonymous
            && this.ClosesAtUtc == other.ClosesAtUtc
            && this.ClosedAtUtc == other.ClosedAtUtc
            && this.Options.SequenceEqual(other.Options)
            && this.Counts.SequenceEqual(other.Counts);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(this.Version, this.ViewerMask, this.VoterCount, this.Options.Count);
}
