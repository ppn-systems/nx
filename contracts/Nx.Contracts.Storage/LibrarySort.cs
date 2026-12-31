// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Storage;

/// <summary>Order of the file library.</summary>
public enum LibrarySort : byte
{
    /// <summary>Newest file first.</summary>
    Newest = 1,

    /// <summary>Biggest file first.</summary>
    Biggest = 2,
}
