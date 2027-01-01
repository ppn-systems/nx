// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Common.Paging;

/// <summary>A request for a list that can be read by page number.</summary>
public interface IPagedRequest
{
    /// <summary>The page asked for, from 1; <c>0</c> reads by cursor.</summary>
    int Page { get; set; }

    /// <summary>Most rows of a page.</summary>
    int Limit { get; set; }
}
