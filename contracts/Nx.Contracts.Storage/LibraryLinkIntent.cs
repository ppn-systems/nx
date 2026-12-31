// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Storage;

/// <summary>What the links of the file library are for.</summary>
public enum LibraryLinkIntent : byte
{
    /// <summary>Small pictures of a page; the links are to the originals.</summary>
    Tiles = 1,

    /// <summary>Opening one file.</summary>
    Open = 2,

    /// <summary>Saving one file.</summary>
    Download = 3,
}
