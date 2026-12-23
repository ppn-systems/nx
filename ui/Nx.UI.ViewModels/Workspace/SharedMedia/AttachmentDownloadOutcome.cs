// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>What became of one download.</summary>
public enum AttachmentDownloadOutcome
{
    /// <summary>It could not be downloaded or written; the member was told why.</summary>
    Failed,

    /// <summary>Nothing was written: the member cancelled, or the room blocks sharing.</summary>
    NotSaved,

    /// <summary>The file was written.</summary>
    Saved,
}
