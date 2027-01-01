// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Common;

/// <summary>
/// Which part of a list a request asks for. By page number (from 1) an offset and a limit; by cursor (page <c>0</c>) the limit
/// as sent, for each list keeps its own default and cap there.
/// </summary>
public readonly record struct PageWindow
{
    /// <summary>Rows of a numbered page that names no limit.</summary>
    public const int DefaultLimit = 50;

    /// <summary>Most rows of a numbered page.</summary>
    public const int MaxLimit = 100;

    /// <summary>Numbered pages reach this many rows; behind them a list is filtered further.</summary>
    public const int RowCap = 10_000;

    private PageWindow(bool isNumbered, int offset, int limit)
    {
        this.IsNumbered = isNumbered;
        this.Offset = offset;
        this.Limit = limit;
    }

    /// <summary>Whether a page number was named.</summary>
    public bool IsNumbered { get; }

    /// <summary>Rows before the page; <c>0</c> by cursor.</summary>
    public int Offset { get; }

    /// <summary>Most rows of the page; by cursor the limit as sent.</summary>
    public int Limit { get; }

    /// <summary>
    /// Reads page, limit and whether any cursor field is set. Refused: a negative page, a page together with a cursor, and a page
    /// that ends behind <see cref="RowCap"/>.
    /// </summary>
    public static bool TryCreate(int page, int limit, bool hasCursor, out PageWindow window)
    {
        window = new PageWindow(false, 0, limit);
        if (page == 0)
        {
            return true;
        }

        int size = limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);
        if (page < 0 || hasCursor || (long)page * size > RowCap)
        {
            return false;
        }

        window = new PageWindow(true, (page - 1) * size, size);
        return true;
    }
}
