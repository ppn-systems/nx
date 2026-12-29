// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.FollowUps;

/// <summary>What the agent means to do at the time of a follow-up. Persisted: values are never renumbered.</summary>
public enum FollowUpKind : byte
{
    /// <summary>Write to the customer.</summary>
    Message = 1,

    /// <summary>Call the customer.</summary>
    Call = 2,

    /// <summary>Meet the customer.</summary>
    Meet = 3,

    /// <summary>Anything else; the note says what.</summary>
    Other = 4,
}
