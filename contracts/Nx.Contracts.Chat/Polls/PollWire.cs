// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Chat.Polls;

/// <summary>
/// The state of one poll. It never carries another member's id: who voted leaves the server only through <see cref="C2S.ListPollVoters"/>.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class PollWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static PollWire Create() => new();

    /// <summary>Option texts in the order they were written.</summary>
    [SerializeOrder(0)]
    public string[] Options { get; set; } = [];

    /// <summary>Votes per option, in the order of <see cref="Options"/>.</summary>
    [SerializeOrder(1)]
    public int[] Counts { get; set; } = [];

    /// <summary>Members who voted.</summary>
    [SerializeOrder(2)]
    public int VoterCount { get; set; }

    /// <summary>Whether a member may pick more than one option.</summary>
    [SerializeOrder(3)]
    public bool Multiple { get; set; }

    /// <summary>Whether nobody can see who voted.</summary>
    [SerializeOrder(4)]
    public bool Anonymous { get; set; }

    /// <summary>End time in UTC Unix milliseconds, or <c>0</c> without one.</summary>
    [SerializeOrder(5)]
    public long ClosesAtUnixMs { get; set; }

    /// <summary>When somebody closed it, in UTC Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(6)]
    public long ClosedAtUnixMs { get; set; }

    /// <summary>Raised by every committed change of a vote and by closing. A client ignores an older one.</summary>
    [SerializeOrder(7)]
    public long Version { get; set; }

    /// <summary>The receiving member's choice, one bit per option; meaningful only with <see cref="HasViewerMask"/>.</summary>
    [SerializeOrder(8)]
    public int ViewerMask { get; set; }

    /// <summary>Whether <see cref="ViewerMask"/> is present. A push to a room carries none, and the client keeps the one it holds.</summary>
    [SerializeOrder(9)]
    public bool HasViewerMask { get; set; }
}
