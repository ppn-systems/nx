// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Infrastructure.Persistence.Omnichannel.Conversations;

/// <summary>
/// PostgreSQL implementation of <see cref="IGroupParticipantStore"/>, deriving participants from inbound group messages
/// under transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresGroupParticipantStore : IGroupParticipantStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresGroupParticipantStore"/>.</summary>
    public PostgresGroupParticipantStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GroupParticipant>> ListAsync(
        OrganizationId organizationId,
        Guid conversationId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(GroupParticipantSql.ListByConversation);
            Add(first, organizationId.Value);
            Add(first, conversationId);
            Add(first, limit);

            List<GroupParticipant> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(new GroupParticipant(
                        reader.GetString(0),
                        reader.GetString(1),
                        await reader.GetFieldValueAsync<DateTimeOffset>(2, ct).ConfigureAwait(false)));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> FilterKnownSendersAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<string> providerUserIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(providerUserIds);
        if (providerUserIds.Count == 0)
        {
            return [];
        }

        string[] ids = new string[providerUserIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = providerUserIds[i];
        }

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(GroupParticipantSql.FilterKnownSenders);
            Add(first, organizationId.Value);
            Add(first, conversationId);
            Add(first, ids);

            List<string> known = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    known.Add(reader.GetString(0));
                }
            }

            return known;
        }
    }

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
