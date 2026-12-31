// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Infrastructure.Persistence.Omnichannel.Conversations;

/// <summary>
/// PostgreSQL implementation of <see cref="IConversationMarkerPushStore"/>: the connector side of the marker outbox. Claiming
/// uses <c>FOR UPDATE SKIP LOCKED</c> under a short lease; every completing statement is guarded by the intent version, so a newer
/// intent that replaced the row while it was in flight is never lost.
/// </summary>
public sealed class PostgresConversationMarkerPushStore : IConversationMarkerPushStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresConversationMarkerPushStore"/>.</summary>
    public PostgresConversationMarkerPushStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationMarkerPush>> ClaimDueMarkerPushesAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ConversationMarkerSql.ClaimDue, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, channelAccountId);
            Add(cmd, limit);
            Add(cmd, ConversationMarkerPolicy.ClaimLease.TotalSeconds);

            List<ConversationMarkerPush> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(new ConversationMarkerPush
                    {
                        OrganizationId = organizationId,
                        ConversationId = reader.GetGuid(0),
                        ChannelAccountId = reader.GetGuid(1),
                        Kind = (ConversationMarkerKind)(byte)reader.GetInt16(2),
                        OwnerProviderUid = reader.GetString(3),
                        ProviderThreadId = reader.GetString(4),
                        ConversationKind = (ChannelConversationKind)(byte)reader.GetInt16(5),
                        DesiredEnabled = reader.GetBoolean(6),
                        DesiredUntil = await reader.IsDBNullAsync(7, ct).ConfigureAwait(false)
                            ? null
                            : await reader.GetFieldValueAsync<DateTimeOffset>(7, ct).ConfigureAwait(false),
                        IntentVersion = reader.GetInt64(8),
                        Attempts = reader.GetInt16(9),
                        CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
                    });
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }
    }

    /// <inheritdoc />
    public Task CompleteMarkerPushAsync(OrganizationId organizationId, Guid conversationId, ConversationMarkerKind kind, long intentVersion, CancellationToken ct = default)
        => this.ExecuteGuardedAsync(ConversationMarkerSql.Complete, organizationId, conversationId, kind, intentVersion, [], ct);

    /// <inheritdoc />
    public Task FailMarkerPushAsync(
        OrganizationId organizationId,
        Guid conversationId,
        ConversationMarkerKind kind,
        long intentVersion,
        string errorCode,
        DateTimeOffset nextAttemptAt,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        return this.ExecuteGuardedAsync(ConversationMarkerSql.Fail, organizationId, conversationId, kind, intentVersion, [errorCode, nextAttemptAt.ToUniversalTime()], ct);
    }

    /// <inheritdoc />
    public Task ReleaseMarkerPushAsync(OrganizationId organizationId, Guid conversationId, ConversationMarkerKind kind, long intentVersion, DateTimeOffset nextAttemptAt, CancellationToken ct = default)
        => this.ExecuteGuardedAsync(ConversationMarkerSql.Release, organizationId, conversationId, kind, intentVersion, [nextAttemptAt.ToUniversalTime()], ct);

    /// <inheritdoc />
    public Task RevertMarkerPushAsync(OrganizationId organizationId, Guid conversationId, ConversationMarkerKind kind, long intentVersion, string errorCode, CancellationToken ct = default)
    {
        // The row is deleted, so the closed-set code is not stored; the caller logs it.
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        return this.ExecuteGuardedAsync(ConversationMarkerSql.Revert, organizationId, conversationId, kind, intentVersion, [(short)ConversationMarkerKind.Pin, (short)ConversationMarkerKind.Mute, (short)ConversationMarkerKind.ManualUnread], ct);
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);

    private async Task ExecuteGuardedAsync(
        string sql,
        OrganizationId organizationId,
        Guid conversationId,
        ConversationMarkerKind kind,
        long intentVersion,
        object[] extra,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, conversationId);
            Add(cmd, (short)kind);
            Add(cmd, intentVersion);
            foreach (object value in extra)
            {
                Add(cmd, value);
            }

            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }
}
