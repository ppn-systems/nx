// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common.Wire;

namespace Nx.Socket.Connection;

/// <summary>
/// Outcome of connecting and negotiating <c>WireHello</c> with an Nx server.
/// </summary>
/// <param name="Status">Negotiation status returned by the server.</param>
/// <param name="RequiredVersion">Wire protocol version required by the server.</param>
public sealed record WireHelloOutcome(WireHelloStatus Status, ushort RequiredVersion)
{
    /// <summary>Gets a value indicating whether protocol negotiation succeeded.</summary>
    public bool IsOk => this.Status == WireHelloStatus.Ok;
}
