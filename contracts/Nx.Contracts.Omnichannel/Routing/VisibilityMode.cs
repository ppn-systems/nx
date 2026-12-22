// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Routing;

/// <summary>
/// Which conversations an agent can see.
/// </summary>
public enum VisibilityMode : byte
{
    /// <summary>All conversations of the channel account.</summary>
    All = 1,
    /// <summary>Own and unassigned conversations only.</summary>
    AssignedAndUnassigned = 2,
    /// <summary>Own conversations only.</summary>
    AssignedOnly = 3,
}
