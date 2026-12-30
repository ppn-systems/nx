// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Customers;

/// <summary>Limits of the list of customers in care.</summary>
public static class CustomerListRules
{
    /// <summary>Most rows of a page.</summary>
    public const int PageSize = 50;

    /// <summary>How far back the closed deals of the list reach.</summary>
    public static readonly TimeSpan ClosedWindow = TimeSpan.FromDays(30);

    /// <summary>How far ahead the end of a caller's day may lie: a day, and the hours a clock change can add.</summary>
    public static readonly TimeSpan MaxDayAhead = TimeSpan.FromHours(26);

    /// <summary>A request for no particular number gets a full page.</summary>
    public static int ClampLimit(int limit) => limit <= 0 ? PageSize : Math.Min(limit, PageSize);

    /// <summary>Reads the end of the caller's day: after <paramref name="now"/> and at most <see cref="MaxDayAhead"/> later.</summary>
    public static bool TryReadEndOfDay(long unixMs, DateTimeOffset now, out DateTimeOffset endOfDay)
    {
        endOfDay = default;
        if (unixMs <= now.ToUnixTimeMilliseconds() || unixMs > (now + MaxDayAhead).ToUnixTimeMilliseconds())
        {
            return false;
        }

        endOfDay = DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
        return true;
    }
}
