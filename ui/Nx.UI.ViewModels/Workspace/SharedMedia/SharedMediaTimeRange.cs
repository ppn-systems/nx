// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>Relative time window offered by the shared-media Time filter.</summary>
public enum SharedMediaTimeRange
{
    /// <summary>No time restriction.</summary>
    All = 0,

    /// <summary>Items from the last 7 days.</summary>
    Last7Days = 1,

    /// <summary>Items from the last 30 days.</summary>
    Last30Days = 2,

    /// <summary>Items from the last 3 months.</summary>
    Last3Months = 3,

    /// <summary>Items whose local send date lies within the picked from/to dates, both inclusive.</summary>
    Custom = 4,
}
