// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Configuration;

/// <summary>
/// Result classification of validating <see cref="ServerOptions"/>.
/// </summary>
public enum ServerConfigStatus
{
    /// <summary>The configuration can be used to connect.</summary>
    Valid = 0,

    /// <summary>The WebSocket URL is non-empty but not an absolute <c>ws://</c> or <c>wss://</c> URL.</summary>
    InvalidUrl = 1,

    /// <summary>The pinned server public key is empty or is not 64 hexadecimal characters.</summary>
    InvalidPublicKey = 2,

    /// <summary>A plain <c>ws://</c> URL is configured but the page is not served from a loopback host.</summary>
    InsecureTransport = 3,

    /// <summary>The configuration file could not be downloaded (offline); the portal waits and retries.</summary>
    Unavailable = 4,

    /// <summary>No default server is configured (empty URL); the portal asks the user to choose one.</summary>
    NoDefaultServer = 5,
}
