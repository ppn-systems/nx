// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>
/// PostgreSQL implementation of <see cref="IChannelMessageStore"/> for reading omnichannel messages, using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresChannelMessageStore : IChannelMessageStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresChannelMessageStore"/>.</summary>
    public PostgresChannelMessageStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<ChannelMessageRecord?> GetMessageAsync(
        OrganizationId organizationId,
        Guid messageId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelMessageSql.GetMessage);
            Add(first, organizationId.Value);
            Add(first, messageId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await OmnichannelDataReaderMapper.ReadMessageAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChannelMessageRecord>> GetChangedMessagesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterModSeq,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelMessageSql.GetChangedMessages);
            Add(first, organizationId.Value);
            Add(first, conversationId);
            Add(first, afterModSeq);
            Add(first, limit);

            List<ChannelMessageRecord> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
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

    /// <inheritdoc />
    public async Task<ChannelMessageRecord?> GetMessageBySeqAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long seq,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelMessageSql.GetMessageBySeq);
            Add(first, organizationId.Value);
            Add(first, conversationId);
            Add(first, seq);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await OmnichannelDataReaderMapper.ReadMessageAsync(reader, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<string?> GetLatestInboundProviderMessageIdAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long afterSeq,
        long upToSeq,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelMessageSql.GetLatestInboundProviderMessageId);
            Add(first, organizationId.Value);
            Add(first, conversationId);
            Add(first, afterSeq);
            Add(first, upToSeq);
            return await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false) as string;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChannelMessageRecord>> GetOlderMessagesAsync(
        OrganizationId organizationId,
        Guid conversationId,
        long beforeSeq,
        int limit,
        CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelMessageSql.GetOlderMessages);
            Add(first, organizationId.Value);
            Add(first, conversationId);
            Add(first, beforeSeq);
            Add(first, limit);

            List<ChannelMessageRecord> rows = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await OmnichannelDataReaderMapper.ReadMessageAsync(reader, ct).ConfigureAwait(false));
                }
            }

            rows.Reverse();
            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<ProviderMessageAnchor?> GetOldestProviderMessageAnchorAsync(
        OrganizationId organizationId,
        Guid conversationId,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChannelMessageSql.GetOldestProviderMessageAnchor);
            Add(first, organizationId.Value);
            Add(first, conversationId);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? new ProviderMessageAnchor(
                        reader.GetString(0),
                        await reader.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false))
                    : null;
            }
        }
    }

    private static void Add(NpgsqlBatchCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
