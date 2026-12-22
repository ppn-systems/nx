// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Text;

/// <summary>Coarse kind of a shared-media attachment used by the media storage panel.</summary>
public enum SharedMediaKind
{
    /// <summary>Anything not covered by another kind (archives, text, audio, unknown).</summary>
    Other = 0,

    /// <summary>Still image.</summary>
    Image = 1,

    /// <summary>Video playable by the timeline.</summary>
    Video = 2,

    /// <summary>PDF document.</summary>
    Pdf = 3,

    /// <summary>Word processing document.</summary>
    Word = 4,

    /// <summary>Presentation.</summary>
    PowerPoint = 5,

    /// <summary>Spreadsheet or CSV.</summary>
    Excel = 6,
}
