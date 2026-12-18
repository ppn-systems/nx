// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// PostgreSQL implementation of <see cref="IOmnichannelStore"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed partial class PostgresOmnichannelStore : IOmnichannelStore
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresOmnichannelStore"/>.</summary>
    public PostgresOmnichannelStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)>> ListRegisteredChannelAccountsAsync(
        ChannelKind kind,
        CancellationToken ct = default)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ListRegisteredChannelAccounts, connection);
            Add(cmd, (short)kind);

            List<(OrganizationId OrganizationId, Guid ChannelAccountId)> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add((new OrganizationId(reader.GetGuid(1)), reader.GetGuid(0)));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ListOrganizationIds, connection);

            List<OrganizationId> ids = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    ids.Add(new OrganizationId(reader.GetGuid(0)));
                }
            }

            return ids;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OmniConversationRecord>> ListConversationsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.ListConversations, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, limit);

            List<OmniConversationRecord> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadConversationAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<OmniConversationRecord?> GetConversationAsync(
        OrganizationId organizationId,
        Guid conversationId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetConversation, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, conversationId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await OmnichannelDataReaderMapper.ReadConversationAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<OmniMessageRecord?> GetMessageAsync(
        OrganizationId organizationId,
        Guid messageId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetMessage, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, messageId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await OmnichannelDataReaderMapper.ReadMessageAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OmniMessageRecord>> GetConversationMessagesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(OmnichannelSql.GetConversationMessages, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, conversationId);
            Add(cmd, afterSeq);
            Add(cmd, limit);

            List<OmniMessageRecord> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadMessageAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return rows;
        }
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
