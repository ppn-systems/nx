// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>What the record of a customer is being asked for.</summary>
public enum CustomerRecordEditor
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>The need and the amount.</summary>
    Need = 1,

    /// <summary>The amount of a won deal.</summary>
    Won = 2,

    /// <summary>The reason a deal was lost.</summary>
    Lost = 3,
}
