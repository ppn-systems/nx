// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;

namespace Nx.Satellites.Runtime.Ports;

/// <summary>Explicit (no reflection) registry of channel connectors; capabilities resolve by interface cast.</summary>
public sealed class ConnectorRegistry
{
    private readonly Dictionary<ChannelKind, IChannelConnector> _connectors = [];

    /// <summary>Creates the registry; a duplicate <see cref="IChannelConnector.Kind"/> throws.</summary>
    public ConnectorRegistry(IEnumerable<IChannelConnector> connectors)
    {
        ArgumentNullException.ThrowIfNull(connectors);
        foreach (IChannelConnector connector in connectors)
        {
            if (!_connectors.TryAdd(connector.Kind, connector))
            {
                throw new ArgumentException("A connector is already registered for the channel kind.", nameof(connectors));
            }
        }
    }

    /// <summary>Gets the connector of a kind.</summary>
    /// <exception cref="KeyNotFoundException">No connector is registered for the kind.</exception>
    public IChannelConnector Get(ChannelKind kind) => _connectors[kind];

    /// <summary>Gets a capability of the connector of a kind, or <see langword="null"/>.</summary>
    public TCapability? As<TCapability>(ChannelKind kind)
        where TCapability : class
        => _connectors.TryGetValue(kind, out IChannelConnector? connector) ? connector as TCapability : null;
}
