// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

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
    public Task<ConnectorCommandRecord> CreateConnectorCommandAsync(
        ConnectorCommandRecord command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        return this.InsertCommandAsync(command, audit: null, ct);
    }

    /// <inheritdoc />
    public Task<ConnectorCommandRecord> CreateAuditedConnectorCommandAsync(
        ConnectorCommandRecord command,
        AuditLogEntry audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(audit);

        return this.InsertCommandAsync(command, audit, ct);
    }

    private async Task<ConnectorCommandRecord> InsertCommandAsync(
        ConnectorCommandRecord command,
        AuditLogEntry? audit,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, command.OrganizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            NpgsqlBatchCommand first = session.CreateFirstCommand(ConnectorCommandSql.InsertConnectorCommand);
            Add(first, command.OrganizationId.Value);
            Add(first, command.Id);
            Add(first, (short)command.ChannelKind);
            Add(first, command.ChannelAccountId);
            Add(first, (short)command.Kind);
            Add(first, (short)command.State);
            Add(first, command.RequestedByMemberId.Value);
            Add(first, command.PayloadJson);
            Add(first, now);
            Add(first, command.ExpiresAt.ToUniversalTime());
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            if (audit is not null)
            {
                await AuditLogWriter.InsertAuditLogAsync(session, command.OrganizationId, audit, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);

            return command with { CreatedAt = now, UpdatedAt = now };
        }
    }

    /// <inheritdoc />
    public async Task<ConnectorCommandClaim> ClaimConnectorCommandsAsync(
        OrganizationId organizationId,
        ChannelKind kind,
        int limit,
        TimeSpan expireGrace,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfLessThan(expireGrace, TimeSpan.Zero);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            int expired = 0;
            using (NpgsqlCommand expire = new(ConnectorCommandSql.ExpireStaleConnectorCommands, session.Connection, session.Transaction))
            {
                Add(expire, organizationId.Value);
                Add(expire, (short)kind);
                Add(expire, expireGrace.TotalSeconds);

                NpgsqlDataReader expiredReader = await expire.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (expiredReader.ConfigureAwait(false))
                {
                    while (await expiredReader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        expired++;
                    }
                }
            }

            List<ConnectorCommandRecord> rows = [];
            using (NpgsqlCommand claim = new(ConnectorCommandSql.ClaimConnectorCommands, session.Connection, session.Transaction))
            {
                Add(claim, organizationId.Value);
                Add(claim, (short)kind);
                Add(claim, limit);

                NpgsqlDataReader reader = await claim.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        rows.Add(await OmnichannelDataReaderMapper.ReadCommandAsync(reader, ct).ConfigureAwait(false));
                    }
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new ConnectorCommandClaim(rows, expired);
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
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ConnectorCommandSql.UpdateConnectorCommand);
            Add(first, organizationId.Value);
            Add(first, commandId);
            Add(first, (short)state);
            Add(first, resultJson);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task ReleaseConnectorCommandAsync(
        OrganizationId organizationId,
        Guid commandId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ConnectorCommandSql.ReleaseConnectorCommand);
            Add(first, organizationId.Value);
            Add(first, commandId);
            _ = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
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
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ConnectorCommandSql.GetConnectorCommand);
            Add(first, organizationId.Value);
            Add(first, commandId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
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

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
