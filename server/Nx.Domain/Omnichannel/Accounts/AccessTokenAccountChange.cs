// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Accounts;

/// <summary>Outcome of connecting or disconnecting a channel account linked by access token.</summary>
public enum AccessTokenAccountChange
{
    /// <summary>The change was applied.</summary>
    Applied = 0,

    /// <summary>Nothing changed (already in the requested state).</summary>
    Unchanged = 1,

    /// <summary>The account does not exist, or is not an account of this kind in the organization.</summary>
    NotFound = 2,

    /// <summary>The external account id is already connected, here or in another organization.</summary>
    Conflict = 3,
}
