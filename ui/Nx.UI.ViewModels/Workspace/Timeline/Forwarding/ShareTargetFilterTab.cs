// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Timeline.Forwarding;

/// <summary>
/// Filter tab inside the Forward / Share message dialog.
/// </summary>
public enum ShareTargetFilterTab : byte
{
    /// <summary>All recent conversations.</summary>
    Recent = 0,

    /// <summary>Group and channel conversations only.</summary>
    Groups = 1,

    /// <summary>1-1 direct conversations only.</summary>
    Contacts = 2,
}
