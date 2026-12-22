// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using Nalix.Abstractions.Networking;

namespace Nx.Handlers.Session;

internal sealed class ConnectionState
{
    public required IConnection Connection { get; init; }

    public AuthenticatedPrincipal? Principal { get; set; }

    /// <summary>Serializes the check-and-bind of authentication handlers so a connection binds at most one identity.</summary>
    public SemaphoreSlim AuthGate { get; } = new(1, 1);
}
