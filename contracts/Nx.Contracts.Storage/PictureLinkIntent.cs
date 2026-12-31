// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Storage;

/// <summary>What a link to a picture is asked for.</summary>
public enum PictureLinkIntent : byte
{
    /// <summary>Show pictures in the list.</summary>
    Tiles = 1,

    /// <summary>Look at one picture.</summary>
    Open = 2,

    /// <summary>Save one picture.</summary>
    Download = 3,
}
