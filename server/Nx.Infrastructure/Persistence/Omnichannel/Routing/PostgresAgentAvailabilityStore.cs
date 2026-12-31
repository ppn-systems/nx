// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Omnichannel.Routing;

/// <summary>
/// PostgreSQL implementation of <see cref="IAgentAvailabilityStore"/>: hand-written AOT-safe Npgsql commands under
/// forced row-level security.
/// </summary>
public sealed class PostgresAgentAvailabilityStore : IAgentAvailabilityStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresAgentAvailabilityStore"/>.</summary>
    public PostgresAgentAvailabilityStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<AgentAvailability> GetAvailabilityAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoutingSql.GetAvailability);
            RoutingSessionQueries.Add(first, organizationId.Value);
            RoutingSessionQueries.Add(first, memberId.Value);
            object? scalar = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            return scalar is short value ? (AgentAvailability)value : AgentAvailability.Available;
        }
    }

    /// <inheritdoc />
    public async Task SetAvailabilityAsync(
        OrganizationId organizationId,
        MemberId memberId,
        AgentAvailability availability,
        MemberId updatedBy,
        AuditLogEntry? audit = null,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();

            // A member without a row is available. The default row is written first so that there is a row to lock:
            // two changes at once then cannot both see the old status and both write an audit row.
            await RoutingSessionQueries.ExecuteAsync(
                session,
                RoutingSql.InsertDefaultAvailability,
                ct,
                organizationId.Value,
                memberId.Value,
                now,
                updatedBy.Value).ConfigureAwait(false);
            AgentAvailability current;
            using (NpgsqlCommand read = new(RoutingSql.LockAvailability, session.Connection, session.Transaction))
            {
                _ = read.Parameters.AddWithValue(organizationId.Value);
                _ = read.Parameters.AddWithValue(memberId.Value);
                current = (AgentAvailability)(short)(await read.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
            }

            await RoutingSessionQueries.ExecuteAsync(
                session,
                RoutingSql.UpsertAvailability,
                ct,
                organizationId.Value,
                memberId.Value,
                (short)availability,
                now,
                updatedBy.Value).ConfigureAwait(false);
            if (audit is not null && current != availability)
            {
                await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AgentStatus>> ListAvailabilityAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoutingSql.ListAvailability);
            RoutingSessionQueries.Add(first, organizationId.Value);

            List<AgentStatus> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(new AgentStatus(reader.GetGuid(0), (AgentAvailability)(byte)reader.GetInt16(1)));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AgentLoad>> GetLoadsAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await RoutingSessionQueries.ReadLoadsAsync(session, organizationId, memberIds, ct).ConfigureAwait(false);
        }
    }
}
