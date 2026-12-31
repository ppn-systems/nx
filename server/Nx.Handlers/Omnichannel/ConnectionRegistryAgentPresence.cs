// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// <see cref="IAgentPresence"/> backed by the live connection registry: a member is online when at least one of
/// their authenticated connections is still open.
/// </summary>
internal sealed class ConnectionRegistryAgentPresence : IAgentPresence
{
    private readonly ConnectionRegistry _registry;

    public ConnectionRegistryAgentPresence(ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    /// <inheritdoc />
    public bool IsOnline(OrganizationId organizationId, MemberId memberId)
    {
        System.Collections.Generic.IReadOnlyList<Nalix.Abstractions.Networking.IConnection> connections =
            _registry.FindConnectionsByMember(organizationId, memberId);
        for (int i = 0; i < connections.Count; i++)
        {
            if (!connections[i].IsDisposed)
            {
                return true;
            }
        }

        return false;
    }
}
