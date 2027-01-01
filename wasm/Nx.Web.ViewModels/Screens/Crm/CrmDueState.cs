// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>Where the due time of a task stands.</summary>
public enum CrmDueState
{
    /// <summary>Before now.</summary>
    Overdue = 0,

    /// <summary>From now to the end of the day.</summary>
    Today = 1,

    /// <summary>On a later day.</summary>
    Later = 2,
}
