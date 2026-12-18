// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// PostgreSQL implementation of <see cref="IConnectorCommandStore"/> for connector commands, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresConnectorCommandStore : IConnectorCommandStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresConnectorCommandStore"/>.</summary>
    public PostgresConnectorCommandStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<ConnectorCommandRecord> CreateConnectorCommandAsync(
        ConnectorCommandRecord command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, command.OrganizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            using NpgsqlCommand cmd = new(OmnichannelSql.InsertConnectorCommand, session.Connection, session.Transaction);
            Add(cmd, command.OrganizationId.Value);
            Add(cmd, command.Id);
            Add(cmd, (short)command.ChannelKind);
            Add(cmd, command.ChannelAccountId);
            Add(cmd, (short)command.Kind);
            Add(cmd, (short)command.State);
            Add(cmd, command.RequestedByMemberId.Value);
            Add(cmd, command.ResultJson);
            Add(cmd, now);
            Add(cmd, command.ExpiresAt.ToUniversalTime());
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);

            return command with { CreatedAt = now, UpdatedAt = now };
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConnectorCommandRecord>> ClaimConnectorCommandsAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ClaimConnectorCommands, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, (short)kind);
            Add(cmd, limit);

            List<ConnectorCommandRecord> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadCommandAsync(reader, ct).ConfigureAwait(false));
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<int> ExpireStaleConnectorCommandsAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        TimeSpan grace,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(grace, TimeSpan.Zero);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ExpireStaleConnectorCommands, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, (short)kind);
            Add(cmd, grace.TotalSeconds);

            int expired = 0;
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    expired++;
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return expired;
        }
    }

    /// <inheritdoc />
    public async Task UpdateConnectorCommandAsync(
        OrganizationId organizationId,
        Guid commandId,
        ConnectorCommandState state,
        string resultJson,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resultJson);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.UpdateConnectorCommand, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, commandId);
            Add(cmd, (short)state);
            Add(cmd, resultJson);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<ConnectorCommandRecord?> GetConnectorCommandAsync(
        OrganizationId organizationId,
        Guid commandId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetConnectorCommand, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, commandId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await OmnichannelDataReaderMapper.ReadCommandAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }
    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
