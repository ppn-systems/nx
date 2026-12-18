// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RoutingSql.ListQueuedConversations, session.Connection, session.Transaction);
            RoutingSessionQueries.Add(cmd, organizationId.Value);
            RoutingSessionQueries.Add(cmd, channelAccountId);
            RoutingSessionQueries.Add(cmd, limit);

            List<QueuedConversation> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RoutingSql.ListAutoRoutedAccounts, session.Connection, session.Transaction);
            RoutingSessionQueries.Add(cmd, organizationId.Value);

            List<Guid> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RoutingSql.ListEscalationCandidates, session.Connection, session.Transaction);
            RoutingSessionQueries.Add(cmd, organizationId.Value);
            RoutingSessionQueries.Add(cmd, now.ToUniversalTime());
            RoutingSessionQueries.Add(cmd, limit);

            List<EscalationCandidate> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(new EscalationCandidate(reader.GetGuid(0), reader.GetGuid(1), reader.GetInt32(2)));
                }
            }

            return rows;
        }
    }
}
