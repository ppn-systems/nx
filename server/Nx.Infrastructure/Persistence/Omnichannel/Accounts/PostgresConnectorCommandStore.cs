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
            first.AddValue(command.OrganizationId.Value);
            first.AddValue(command.Id);
            first.AddValue((short)command.ChannelKind);
            first.AddValue(command.ChannelAccountId);
            first.AddValue((short)command.Kind);
            first.AddValue((short)command.State);
            first.AddValue(command.RequestedByMemberId.Value);
            first.AddValue(command.PayloadJson);
            first.AddValue(now);
            first.AddValue(command.ExpiresAt.ToUniversalTime());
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
                expire.AddValue(organizationId.Value);
                expire.AddValue((short)kind);
                expire.AddValue(expireGrace.TotalSeconds);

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
                claim.AddValue(organizationId.Value);
                claim.AddValue((short)kind);
                claim.AddValue(limit);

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
            first.AddValue(organizationId.Value);
            first.AddValue(commandId);
            first.AddValue((short)state);
            first.AddValue(resultJson);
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
            first.AddValue(organizationId.Value);
            first.AddValue(commandId);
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
            first.AddValue(organizationId.Value);
            first.AddValue(commandId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await OmnichannelDataReaderMapper.ReadCommandAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }
}
