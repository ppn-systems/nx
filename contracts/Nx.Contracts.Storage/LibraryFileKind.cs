// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Storage;

/// <summary>Kind of a file, by its declared content type.</summary>
public enum LibraryFileKind : byte
{
    /// <summary>Every kind; only as a filter.</summary>
    Any = 0,

    /// <summary>A picture.</summary>
    Picture = 1,

    /// <summary>A video.</summary>
    Video = 2,

    /// <summary>A sound.</summary>
    Audio = 3,

    /// <summary>Everything else.</summary>
    Document = 4,
}
