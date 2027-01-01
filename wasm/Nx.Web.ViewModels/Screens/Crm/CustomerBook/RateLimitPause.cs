// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Socket.Connection;

namespace Nx.Web.ViewModels.Screens.Crm.CustomerBook;

/// <summary>
/// A long file goes in many packets, faster than the server takes them. A refused one never reached its handler, so the
/// same packet is asked again after a short wait, a bounded number of times.
/// </summary>
internal static class RateLimitPause
{
    /// <summary>The most waits in a row for one packet.</summary>
    public const int MaxWaits = 10;

    /// <summary>One wait.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(500);

    /// <summary>Whether <paramref name="ex"/> is the server refusing a packet for coming too fast.</summary>
    public static bool IsRateLimited(Exception ex) => RequestRejectionMapper.ToStatus(ex) == OpStatus.RateLimited;
}
