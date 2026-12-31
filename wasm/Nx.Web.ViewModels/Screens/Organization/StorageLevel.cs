// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Socket.Storage;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>How full the organization's storage is against the limit that applies.</summary>
public sealed record StorageLevel(long UsedBytes, long LimitBytes)
{
    /// <summary>From this part of the limit on, the portal warns.</summary>
    public const int WarningPercent = 80;

    /// <summary>The use as a whole part of the limit, rounded down; 0 without a limit.</summary>
    public int Percent => this.LimitBytes <= 0 ? 0 : (int)Math.Min(this.UsedBytes * 100.0 / this.LimitBytes, int.MaxValue);

    /// <summary>A limit applies and the use is at least <see cref="WarningPercent"/> of it.</summary>
    public bool IsNearLimit => this.LimitBytes > 0 && this.Percent >= WarningPercent;

    /// <summary>A limit applies and nothing more fits.</summary>
    public bool IsFull => this.LimitBytes > 0 && this.UsedBytes >= this.LimitBytes;

    /// <summary>
    /// The level of the figures: the stored files against the lower of the organization's limit and the operator's ceiling
    /// (0 when neither is set). Unfinished uploads count only against the member who holds them, so they are left out.
    /// </summary>
    public static StorageLevel Of(StorageUsageSnapshot usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        long limit = usage.LimitBytes > 0 && usage.CeilingBytes > 0
            ? Math.Min(usage.LimitBytes, usage.CeilingBytes)
            : Math.Max(usage.LimitBytes, usage.CeilingBytes);
        return new StorageLevel(usage.TotalBytes - usage.PendingBytes, limit);
    }
}
