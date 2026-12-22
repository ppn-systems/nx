// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nx.Abstractions.Realtime;

namespace Nx.Handlers.Session;

/// <summary><see cref="IOpenSessionConnections"/> over the <see cref="ConnectionRegistry"/> of this host.</summary>
internal sealed class OpenSessionConnections : IOpenSessionConnections
{
    private readonly ConnectionRegistry _registry;

    public OpenSessionConnections(ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    public IReadOnlyCollection<OpenSession> ListOpenSessions() => _registry.ListOpenSessions();

    public async Task CloseSessionAsync(OpenSession session, CancellationToken ct = default)
    {
        IReadOnlyList<IConnection> connections = _registry.FindConnectionsByDeviceSession(session.OrganizationId, session.MemberId, session.SessionId);
        foreach (IConnection connection in connections)
        {
            // The authentication gate keeps a sign-in of this connection from falling between the check and the disconnect.
            if (!_registry.TryGetAuthGate(connection.ConnectionId, out SemaphoreSlim? gate))
            {
                continue;
            }

            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                // No packet: the client reconnects, and its resume of the ended session answers why.
                if (_registry.TryClearPrincipal(connection.ConnectionId, session.SessionId) && !connection.IsDisposed)
                {
                    connection.Disconnect("session ended");
                }
            }
            finally
            {
                _ = gate.Release();
            }
        }
    }
}
