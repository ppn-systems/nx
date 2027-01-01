// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;

namespace Nx.Abstractions.Persistence.Omnichannel.Accounts;

/// <summary>
/// Persistence port for connector commands exchanged between the host and the connector satellites.
/// Every tenant method takes <see cref="OrganizationId"/> first and runs under forced row-level security.
/// </summary>
public interface IConnectorCommandStore
{
    /// <summary>Creates a connector command.</summary>
    Task<ConnectorCommandRecord> CreateConnectorCommandAsync(ConnectorCommandRecord command, CancellationToken ct = default);

    /// <summary>
    /// Creates a connector command and writes <paramref name="audit"/> in the same transaction: both are stored or neither is.
    /// </summary>
    Task<ConnectorCommandRecord> CreateAuditedConnectorCommandAsync(ConnectorCommandRecord command, AuditLogEntry audit, CancellationToken ct = default);

    /// <summary>
    /// In one transaction first expires pending or running commands past <c>expires_at</c> plus <paramref name="expireGrace"/>,
    /// then claims up to <paramref name="limit"/> pending unexpired commands for one connector kind.
    /// </summary>
    Task<ConnectorCommandClaim> ClaimConnectorCommandsAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        int limit,
        TimeSpan expireGrace,
        CancellationToken ct = default);

    /// <summary>Updates a command's state and result JSON.</summary>
    Task UpdateConnectorCommandAsync(
        OrganizationId organizationId,
        Guid commandId,
        ConnectorCommandState state,
        string resultJson,
        CancellationToken ct = default);

    /// <summary>
    /// Gives a claimed command that did nothing back to pending, so that the next claim takes it unless it has expired.
    /// Only a running command changes.
    /// </summary>
    Task ReleaseConnectorCommandAsync(OrganizationId organizationId, Guid commandId, CancellationToken ct = default);

    /// <summary>Gets one connector command, or <see langword="null"/>.</summary>
    Task<ConnectorCommandRecord?> GetConnectorCommandAsync(OrganizationId organizationId, Guid commandId, CancellationToken ct = default);
}
