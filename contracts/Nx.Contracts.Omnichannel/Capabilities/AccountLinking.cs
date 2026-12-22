// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Capabilities;

/// <summary>How an account of a channel is linked to its provider.</summary>
public enum AccountLinking
{
    /// <summary>No linking flow exists (only the unsupported row).</summary>
    None = 0,

    /// <summary>The agent scans a QR code and a connector session holds the login (Zalo personal).</summary>
    QrLogin = 1,

    /// <summary>A stored access token links the account and no connector session exists (Facebook Page).</summary>
    AccessToken = 2,
}
