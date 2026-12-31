// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Messages;

/// <summary>
/// File payload selected by the user via a platform file picker.
/// </summary>
public sealed record PickedMediaFile
{
    /// <summary>Original file name.</summary>
    public required string FileName { get; init; }

    /// <summary>MIME content type.</summary>
    public required string ContentType { get; init; }

    /// <summary>Raw file bytes.</summary>
    public required byte[] Data { get; init; }

    /// <summary>Optional image pixel width.</summary>
    public int ImageWidth { get; init; }

    /// <summary>Optional image pixel height.</summary>
    public int ImageHeight { get; init; }
}
