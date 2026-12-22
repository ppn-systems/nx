// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Workspace;

/// <summary>The preferences the workspace applied last, read by the areas at use time.</summary>
internal sealed class WorkspacePreferenceState
{
    public WorkspacePreferences Current { get; set; } = new();

    public bool ShowSelfOnlineStatus { get; set; } = true;
}
