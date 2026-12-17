// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

/// <summary>
/// Metadata and preview summary for a message image or file attachment.
/// </summary>
public sealed record ChatAttachmentPreview
{
    /// <summary>Display file name of the attachment.</summary>
    public required string FileName { get; init; }

    /// <summary>Formatted human-readable file size label.</summary>
    public required string FileSizeLabel { get; init; }

    /// <summary>Preview card title shown when media preview is loaded.</summary>
    public required string PreviewTitle { get; init; }

    /// <summary>Preview card description shown when media preview is loaded.</summary>
    public required string PreviewSummary { get; init; }

    /// <summary>True when the attachment represents an image preview.</summary>
    public bool IsImage { get; init; } = true;
}
