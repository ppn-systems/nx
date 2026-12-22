// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace;

/// <summary>The preferences the workspace applied last, read by the areas at use time.</summary>
internal sealed class WorkspacePreferenceState
{
    public WorkspacePreferences Current { get; set; } = new();
}
