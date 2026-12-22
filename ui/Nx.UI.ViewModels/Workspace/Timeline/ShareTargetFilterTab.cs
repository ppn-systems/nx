// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>
/// Filter tab inside the Forward / Share message modal.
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
