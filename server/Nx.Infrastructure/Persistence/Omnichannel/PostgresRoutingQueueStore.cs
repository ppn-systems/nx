// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IRoutingQueueStore"/>: hand-written AOT-safe Npgsql commands under
/// forced row-level security.
/// </summary>
public sealed class PostgresRoutingQueueStore : IRoutingQueueStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRoutingQueueStore"/>.</summary>
    public PostgresRoutingQueueStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<QueuedConversation>> ListQueuedConversationsAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoutingSql.ListQueuedConversations);
            RoutingSessionQueries.Add(first, organizationId.Value);
            RoutingSessionQueries.Add(first, channelAccountId);
            RoutingSessionQueries.Add(first, limit);

            List<QueuedConversation> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    DateTimeOffset? waiting = await reader.IsDBNullAsync(2, ct).ConfigureAwait(false)
                        ? null
                        : await reader.GetFieldValueAsync<DateTimeOffset>(2, ct).ConfigureAwait(false);
                    rows.Add(new QueuedConversation(reader.GetGuid(0), reader.GetGuid(1), waiting));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> ListAutoRoutedAccountsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoutingSql.ListAutoRoutedAccounts);
            RoutingSessionQueries.Add(first, organizationId.Value);

            List<Guid> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(reader.GetGuid(0));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EscalationCandidate>> ListEscalationCandidatesAsync(
        OrganizationId organizationId,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoutingSql.ListEscalationCandidates);
            RoutingSessionQueries.Add(first, organizationId.Value);
            RoutingSessionQueries.Add(first, now.ToUniversalTime());
            RoutingSessionQueries.Add(first, limit);

            List<EscalationCandidate> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    Guid[] assignees = await reader.GetFieldValueAsync<Guid[]>(3, ct).ConfigureAwait(false);
                    rows.Add(new EscalationCandidate(reader.GetGuid(0), reader.GetGuid(1), reader.GetInt32(2), assignees));
                }
            }

            return rows;
        }
    }
}
