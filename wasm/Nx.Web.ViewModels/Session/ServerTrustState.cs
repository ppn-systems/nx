// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Session;

/// <summary>Result of resolving which server key the portal may connect with.</summary>
public enum ServerTrustState
{
    /// <summary>A key is known (configured, stored or just confirmed); connecting is allowed.</summary>
    Pinned = 0,

    /// <summary>No key is known; the user must confirm the displayed fingerprint.</summary>
    ConfirmationRequired = 1,

    /// <summary>The user declined the fingerprint; nothing was stored and nothing connects.</summary>
    Declined = 2,

    /// <summary>The server presented a different key than the stored one; only an explicit forget leads to a new prompt.</summary>
    Mismatch = 3,

    /// <summary>No key is known and the server could not be reached to learn one.</summary>
    Unreachable = 4,
}
