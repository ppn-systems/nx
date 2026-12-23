// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Proxies;

/// <summary>
/// Protocol of an egress proxy. There is no TLS kind: a TLS proxy needs its name for the handshake, and a connector
/// connects by checked address.
/// </summary>
public enum EgressProxyKind : byte
{
    /// <summary>Not set.</summary>
    Unspecified = 0,

    /// <summary>HTTP proxy (<c>CONNECT</c>).</summary>
    Http = 1,

    /// <summary>SOCKS version 5 proxy.</summary>
    Socks5 = 2,
}
