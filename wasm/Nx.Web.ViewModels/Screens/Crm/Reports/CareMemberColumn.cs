// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Crm.Reports;

/// <summary>A column the member table can be sorted by.</summary>
public enum CareMemberColumn
{
    /// <summary>Name.</summary>
    Name,

    /// <summary>Replies.</summary>
    Replies,

    /// <summary>Waits answered.</summary>
    AnsweredWaits,

    /// <summary>Median wait.</summary>
    MedianWait,

    /// <summary>Conversations assigned now.</summary>
    AssignedNow,
}
