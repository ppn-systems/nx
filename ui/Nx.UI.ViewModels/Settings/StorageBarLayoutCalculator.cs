// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Storage;

namespace Nx.UI.ViewModels.Settings;

internal static class StorageBarLayoutCalculator
{
    public const double DefaultTrackTotalWidth = 460.0;

    public static (double AppWidth, double OtherWidth, double FreeWidth) Compute(
        LocalStorageUsageSnapshot snapshot,
        double trackTotalWidth = DefaultTrackTotalWidth)
    {
        double total = Math.Max(1.0, snapshot.DriveCapacityBytes);
        double appWidth = snapshot.AppTotalBytes > 0
            ? Math.Max(8.0, trackTotalWidth * (snapshot.AppTotalBytes / total))
            : 0.0;
        double freeWidth = snapshot.DriveFreeBytes > 0
            ? Math.Max(8.0, trackTotalWidth * (snapshot.DriveFreeBytes / total))
            : 0.0;
        double otherWidth = Math.Max(0.0, trackTotalWidth - appWidth - freeWidth);
        return (appWidth, otherWidth, freeWidth);
    }
}
