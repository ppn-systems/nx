// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Inbound;

/// <summary>Where an inbound provider row sits in the per-conversation <c>seq</c> space.</summary>
public enum InboundPlacement : byte
{
    /// <summary>The row takes <c>lastSeq + 1</c> and runs every derived effect.</summary>
    Appended = 0,

    /// <summary>The row is older than everything stored and takes a non-positive <c>seq</c> below the first stored row, with no derived effects.</summary>
    Prepended = 1,
}
