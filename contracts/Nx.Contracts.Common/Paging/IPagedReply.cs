// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Common.Paging;

/// <summary>A reply that tells how many rows there are.</summary>
public interface IPagedReply
{
    /// <summary>How many rows match.</summary>
    int Total { get; set; }

    /// <summary>Whether more than <see cref="Total"/> match.</summary>
    bool TotalIsMore { get; set; }
}
