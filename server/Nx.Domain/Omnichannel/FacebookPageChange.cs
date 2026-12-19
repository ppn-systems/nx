// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Outcome of connecting or disconnecting a Facebook Page channel account.</summary>
public enum FacebookPageChange
{
    /// <summary>The change was applied.</summary>
    Applied = 0,

    /// <summary>Nothing changed (already in the requested state).</summary>
    Unchanged = 1,

    /// <summary>The account does not exist, or is not a Facebook Page account of the organization.</summary>
    NotFound = 2,

    /// <summary>The Page id is already connected, here or in another organization.</summary>
    Conflict = 3,
}
