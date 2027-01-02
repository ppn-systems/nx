// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Which page numbers the foot of a list shows.</summary>
public static class PageItems
{
    /// <summary>What stands for the pages left out between two numbers.</summary>
    public const int Gap = 0;

    /// <summary>
    /// The numbers to show for <paramref name="page"/> of <paramref name="pages"/>: at most seven items, the first and the
    /// last page always among them, a <see cref="Gap"/> where pages are left out.
    /// </summary>
    public static IReadOnlyList<int> Of(int page, int pages)
    {
        if (pages <= 7)
        {
            int[] all = new int[Math.Max(pages, 0)];
            for (int i = 0; i < all.Length; i++)
            {
                all[i] = i + 1;
            }

            return all;
        }

        if (page <= 4)
        {
            return [1, 2, 3, 4, 5, Gap, pages];
        }

        return page >= pages - 3
            ? [1, Gap, pages - 4, pages - 3, pages - 2, pages - 1, pages]
            : [1, Gap, page - 1, page, page + 1, Gap, pages];
    }
}
