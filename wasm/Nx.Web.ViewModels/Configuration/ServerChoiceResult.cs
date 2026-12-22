// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Configuration;

/// <summary>Outcome of asking <see cref="ServerSelection"/> to switch to a typed server address.</summary>
public enum ServerChoiceResult
{
    /// <summary>The address was normalised, stored and is now the selected server.</summary>
    Accepted = 0,

    /// <summary>The address is empty, too long or not a valid server address.</summary>
    Invalid = 1,

    /// <summary>The address needs <c>ws://</c> but the portal page itself is not on a loopback host.</summary>
    InsecureTransport = 2,
}
