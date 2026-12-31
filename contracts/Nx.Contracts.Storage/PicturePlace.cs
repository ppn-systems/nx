// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Storage;

/// <summary>Kind of room a picture was sent in.</summary>
public enum PicturePlace : byte
{
    /// <summary>Filter only: every kind.</summary>
    Any = 0,

    /// <summary>A public or private channel.</summary>
    Channel = 1,

    /// <summary>A 1-1 conversation.</summary>
    Direct = 2,
}
