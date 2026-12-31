// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel.Messages;

/// <summary>
/// The poll of a channel message: a mirror of the provider's poll as last read. It names no voter and carries no provider id.
/// The four option arrays have the same length; they are empty until somebody asked for the results.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelPollWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static ChannelPollWire Create() => new();

    /// <summary>Whether the message is a poll; every other member is at its default when it is not.</summary>
    [SerializeOrder(0)]
    public bool HasPoll { get; set; }

    /// <summary>Option texts in the provider's order.</summary>
    [SerializeOrder(1)]
    public string[] Options { get; set; } = [];

    /// <summary>Votes of each option.</summary>
    [SerializeOrder(2)]
    public int[] Counts { get; set; } = [];

    /// <summary>Whether the connected account chose each option.</summary>
    [SerializeOrder(3)]
    public bool[] Chosen { get; set; } = [];

    /// <summary>Whether the poll has more options than are kept.</summary>
    [SerializeOrder(4)]
    public bool OptionsCut { get; set; }

    /// <summary>Whether several options can be chosen.</summary>
    [SerializeOrder(5)]
    public bool Multiple { get; set; }

    /// <summary>Whether the provider hides who voted.</summary>
    [SerializeOrder(6)]
    public bool Anonymous { get; set; }

    /// <summary>Whether the provider hides the results from this account.</summary>
    [SerializeOrder(7)]
    public bool ResultHidden { get; set; }

    /// <summary>Whether the connected account created the poll.</summary>
    [SerializeOrder(8)]
    public bool IsOwn { get; set; }

    /// <summary>Whether the poll has ended.</summary>
    [SerializeOrder(9)]
    public bool IsClosed { get; set; }

    /// <summary>Whether something happened to the poll after it was last read.</summary>
    [SerializeOrder(10)]
    public bool IsOutdated { get; set; }

    /// <summary>When the poll ends by itself, or 0 for no end time.</summary>
    [SerializeOrder(11)]
    public long ClosesAtUnixMs { get; set; }

    /// <summary>When the results were last read, or 0 when they never were.</summary>
    [SerializeOrder(12)]
    public long RefreshedAtUnixMs { get; set; }

    /// <summary>Rises by one with every read that was stored; a lower value never replaces a higher one.</summary>
    [SerializeOrder(13)]
    public int Version { get; set; }

    /// <summary>The member who created the poll from Nx; empty for one made elsewhere.</summary>
    [SerializeOrder(14)]
    public Guid CreatedByMemberId { get; set; }

    /// <summary>The member who last voted from Nx; empty when nobody did.</summary>
    [SerializeOrder(15)]
    public Guid LastVoteMemberId { get; set; }

    /// <summary>When that member voted, or 0.</summary>
    [SerializeOrder(16)]
    public long LastVoteAtUnixMs { get; set; }
}
