// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>
/// PostgreSQL implementation of <see cref="INotificationOutboxStore"/>.
/// </summary>
public sealed class PostgresNotificationOutboxStore : INotificationOutboxStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresNotificationOutboxStore"/>.</summary>
    public PostgresNotificationOutboxStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<NotificationOutboxEntry>> ListNotificationOutboxAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.ListNotificationOutbox);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(Math.Clamp(limit, 1, 500));

            List<NotificationOutboxEntry> entries = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    entries.Add(new NotificationOutboxEntry
                    {
                        OrganizationId = new OrganizationId(reader.GetGuid(0)),
                        Id = reader.GetGuid(1),
                        MemberId = new MemberId(reader.GetGuid(2)),
                        RoomId = new RoomId(reader.GetGuid(3)),
                        RoomSeq = reader.GetInt64(4),
                        Reason = (NotificationReason)reader.GetInt16(5),
                        Attempts = reader.GetInt16(6),
                        DueAt = await reader.GetFieldValueAsync<DateTimeOffset>(7, ct).ConfigureAwait(false),
                    });
                }
            }

            return entries;
        }
    }
}
