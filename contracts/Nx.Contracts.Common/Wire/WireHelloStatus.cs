// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Common.Wire;

/// <summary>
/// Outcome of the <see cref="C2S.WireHello"/> protocol negotiation.
/// </summary>
public enum WireHelloStatus : byte
{
    /// <summary>Protocol version matched; session may proceed to authentication.</summary>
    Ok = 0,

    /// <summary>Client protocol version does not equal <see cref="WireProtocol.Version"/>.</summary>
    VersionMismatch = 1,

    /// <summary>Protocol hello was already completed on this connection.</summary>
    AlreadyNegotiated = 2,
}
