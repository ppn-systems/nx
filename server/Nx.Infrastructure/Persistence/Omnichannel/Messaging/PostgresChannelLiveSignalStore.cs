// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>PostgreSQL implementation of <see cref="IChannelLiveSignalStore"/>.</summary>
public sealed class PostgresChannelLiveSignalStore : IChannelLiveSignalStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresChannelLiveSignalStore"/>.</summary>
    public PostgresChannelLiveSignalStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task PublishLiveSignalAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        string providerThreadId,
        int signalKind,
        string summaryCode,
        long timestampUnixMs,
        CancellationToken ct = default)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenReadAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlCommand command = db.CreateCommand(
                ChannelLiveSignalSql.PublishLiveSignal,
                organizationId.Value,
                channelAccountId,
                providerThreadId ?? string.Empty,
                signalKind,
                summaryCode ?? string.Empty,
                timestampUnixMs);
            await using (command.ConfigureAwait(false))
            {
                _ = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
            }
        }
    }
}
