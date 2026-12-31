// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.Crm;

/// <summary>What the customers are read for, which decides what an empty pipeline means.</summary>
public enum CrmSurface
{
    /// <summary>The member's own tasks: never a pipeline and never a closed deal.</summary>
    Tasks = 0,

    /// <summary>The list: without a pipeline it shows every one.</summary>
    List = 1,

    /// <summary>The board: without a pipeline it shows the default one, with the closed deals.</summary>
    Board = 2,
}
