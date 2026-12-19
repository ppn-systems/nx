// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Retention;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Retention;

/// <summary>
/// PostgreSQL implementation of <see cref="IRetentionStore"/>. Every method runs in one organization session (forced RLS) with a
/// transaction-local statement timeout; only the organization registry listing runs without a tenant context.
/// </summary>
public sealed class PostgresRetentionStore : IRetentionStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRetentionStore"/>.</summary>
    public PostgresRetentionStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrganizationRetentionState>> ListOrganizationRetentionStateAsync(CancellationToken ct = default)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.ListOrganizationRetentionState, connection);
            List<OrganizationRetentionState> items = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(new OrganizationRetentionState(new OrganizationId(reader.GetGuid(0)), reader.GetBoolean(1)));
                }
            }

            return items;
        }
    }

    /// <inheritdoc />
    public async Task<TombstoneBatchResult> TombstoneExpiredMessagesAsync(
        OrganizationId organizationId,
        DateTimeOffset expiredBefore,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.TombstoneExpiredMessages, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(expiredBefore.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            TombstoneBatchResult result = await this.RunTombstoneAsync(session, cmd, organizationId, now, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return result;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ClearedHistoryRoom>> ListClearedHistoryRoomsAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.ListClearedHistoryRooms, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(limit);

            List<ClearedHistoryRoom> rooms = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rooms.Add(new ClearedHistoryRoom(new RoomId(reader.GetGuid(0)), reader.GetInt64(1), reader.GetInt64(2)));
                }
            }

            return rooms;
        }
    }

    /// <inheritdoc />
    public async Task<TombstoneBatchResult> TombstoneClearedMessagesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        long fromExclusive,
        long toInclusive,
        DateTimeOffset now,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.TombstoneClearedMessages, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(fromExclusive);
            _ = cmd.Parameters.AddWithValue(toInclusive);
            _ = cmd.Parameters.AddWithValue(limit);

            TombstoneBatchResult result = await this.RunTombstoneAsync(session, cmd, organizationId, now, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return result;
        }
    }

    /// <inheritdoc />
    public async Task AdvanceRoomPurgeWatermarkAsync(OrganizationId organizationId, RoomId roomId, long newValue, CancellationToken ct = default)
    {
        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.AdvanceRoomPurgeWatermark, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(newValue);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeAuditLogAsync(
        OrganizationId organizationId,
        DateTimeOffset signInCutoff,
        DateTimeOffset auditCutoff,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgeAuditLog, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(signInCutoff.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(auditCutoff.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is int deleted ? deleted : 0;
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeDeviceSessionsAsync(OrganizationId organizationId, DateTimeOffset cutoff, int limit, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await this.OpenAsync(organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(RetentionSql.PurgeDeviceSessions, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(cutoff.ToUniversalTime());
            _ = cmd.Parameters.AddWithValue(limit);

            int deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return deleted;
        }
    }

    private async Task<OrganizationDbSession> OpenAsync(OrganizationId organizationId, CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        try
        {
            using NpgsqlCommand timeout = new(RetentionSql.SetStatementTimeout, session.Connection, session.Transaction);
            _ = await timeout.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Runs the tombstone statement, then queues the cleared attachments in the same transaction.</summary>
    private async Task<TombstoneBatchResult> RunTombstoneAsync(
        OrganizationDbSession session,
        NpgsqlCommand tombstone,
        OrganizationId organizationId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        int messages = 0;
        List<Guid> attachmentIds = [];
        NpgsqlDataReader reader = await tombstone.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                messages++;
                if (await reader.ReadNullableGuidAsync(0, ct).ConfigureAwait(false) is { } attachmentId)
                {
                    attachmentIds.Add(attachmentId);
                }
            }
        }

        int queued = 0;
        if (attachmentIds.Count > 0)
        {
            using NpgsqlCommand queue = new(RetentionSql.QueueUnreferencedChatAttachments, session.Connection, session.Transaction);
            _ = queue.Parameters.AddWithValue(organizationId.Value);
            _ = queue.Parameters.AddWithValue(attachmentIds.ToArray());
            _ = queue.Parameters.AddWithValue(now.ToUniversalTime());
            queued = await queue.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return new TombstoneBatchResult(messages, queued);
    }
}
