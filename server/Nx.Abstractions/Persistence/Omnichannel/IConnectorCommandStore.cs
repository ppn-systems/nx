// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>
/// Persistence port for connector commands exchanged between the host and the connector satellites.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IConnectorCommandStore
{
    /// <summary>Creates a connector command.</summary>
    Task<ConnectorCommandRecord> CreateConnectorCommandAsync(ConnectorCommandRecord command, CancellationToken ct = default);

    /// <summary>Claims pending, unexpired commands for one connector kind.</summary>
    Task<IReadOnlyList<ConnectorCommandRecord>> ClaimConnectorCommandsAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        int limit,
        CancellationToken ct = default);

    /// <summary>Updates a command's state and result JSON.</summary>
    Task UpdateConnectorCommandAsync(
        OrganizationId organizationId,
        Guid commandId,
        ConnectorCommandState state,
        string resultJson,
        CancellationToken ct = default);

    /// <summary>Gets one connector command, or <see langword="null"/>.</summary>
    Task<ConnectorCommandRecord?> GetConnectorCommandAsync(OrganizationId organizationId, Guid commandId, CancellationToken ct = default);

    /// <summary>Expires pending or running connector commands that are past <c>expires_at</c> plus <paramref name="grace"/>.</summary>
    Task<int> ExpireStaleConnectorCommandsAsync(OrganizationId organizationId, ChannelKind kind, TimeSpan grace, CancellationToken ct = default);
}
