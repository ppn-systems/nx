// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>What a record page has to show.</summary>
public enum StaffRecordState
{
    /// <summary>Not answered yet.</summary>
    Loading = 0,

    /// <summary>The record is there.</summary>
    Ready,

    /// <summary>It was deleted or never was.</summary>
    NotFound,

    /// <summary>It could not be read.</summary>
    Failed,
}
