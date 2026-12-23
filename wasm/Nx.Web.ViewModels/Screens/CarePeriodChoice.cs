// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens;

/// <summary>The period of the statistics page.</summary>
public enum CarePeriodChoice
{
    /// <summary>Today.</summary>
    Today,

    /// <summary>The last 7 days, today included.</summary>
    Week,

    /// <summary>The last 30 days.</summary>
    Month,

    /// <summary>The last 90 days.</summary>
    Quarter,

    /// <summary>Days the member picks.</summary>
    Own,
}
