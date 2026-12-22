// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Socket.Connection;

/// <summary>
/// Centralized client build metadata reported during <c>WireHello</c> handshake.
/// </summary>
public static class ClientBuildInfo
{
    /// <summary>Current client protocol build stamp.</summary>
    public const string Version = "0.1.0";
}
