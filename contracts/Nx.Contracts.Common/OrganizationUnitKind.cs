// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Common;

/// <summary>
/// Kind of an organization unit whose members are mirrored into one managed private channel.
/// Values are stable: append, never renumber.
/// </summary>
public enum OrganizationUnitKind : byte
{
    /// <summary>Not an organization unit room (only used by room summaries of non-managed rooms).</summary>
    None = 0,

    /// <summary>A class.</summary>
    Class = 1,

    /// <summary>A campus.</summary>
    Campus = 2,

    /// <summary>A team.</summary>
    Team = 3,
}
