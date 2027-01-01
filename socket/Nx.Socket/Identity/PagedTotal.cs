// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Socket.Identity;

/// <summary>How many rows a list has.</summary>
/// <param name="Total">The count.</param>
/// <param name="IsMore">Whether more than <paramref name="Total"/> match.</param>
public readonly record struct PagedTotal(int Total, bool IsMore);
