// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Infrastructure.Persistence.Omnichannel.Conversations;

/// <summary>
/// PostgreSQL implementation of <see cref="IConversationMarkerStore"/>. One transaction writes the effective value and the push
/// intent; the marker row is locked first, so concurrent intents of one conversation are applied one after another. It stores
/// no thread id and no text: the connector reads the provider thread id from the conversation row.
/// </summary>
public sealed class PostgresConversationMarkerStore : IConversationMarkerStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresConversationMarkerStore"/>.</summary>
    public PostgresConversationMarkerStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<ConversationMarkerRecordResult> RecordMarkerIntentAsync(
        OrganizationId organizationId,
        Guid conversationId,
        ConversationMarkerChange change,
        MemberId requestedBy,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            Guid channelAccountId;
            string? ownerUid;
            using (NpgsqlCommand load = new(ConversationMarkerSql.LoadConversation, session.Connection, session.Transaction))
            {
                Add(load, organizationId.Value);
                Add(load, conversationId);
                NpgsqlDataReader reader = await load.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return ConversationMarkerRecordResult.ConversationNotFound;
                    }

                    channelAccountId = reader.GetGuid(0);
                    ownerUid = await reader.IsDBNullAsync(1, ct).ConfigureAwait(false) ? null : reader.GetString(1);
                }
            }

            if (string.IsNullOrEmpty(ownerUid))
            {
                return ConversationMarkerRecordResult.AccountNotLinked;
            }

            using (NpgsqlCommand ensure = new(ConversationMarkerSql.EnsureMarker, session.Connection, session.Transaction))
            {
                Add(ensure, organizationId.Value);
                Add(ensure, conversationId);
                _ = await ensure.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            bool oldPinned;
            DateTimeOffset? oldMutedUntil;
            bool oldManualUnread;
            using (NpgsqlCommand lockRow = new(ConversationMarkerSql.LockMarker, session.Connection, session.Transaction))
            {
                Add(lockRow, organizationId.Value);
                Add(lockRow, conversationId);
                NpgsqlDataReader reader = await lockRow.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    _ = await reader.ReadAsync(ct).ConfigureAwait(false);
                    oldPinned = reader.GetBoolean(0);
                    oldMutedUntil = await reader.IsDBNullAsync(1, ct).ConfigureAwait(false)
                        ? null
                        : await reader.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false);
                    oldManualUnread = reader.GetBoolean(2);
                }
            }

            DateTimeOffset? desiredUntil = change.Kind == ConversationMarkerKind.Mute && change.Enabled
                ? change.MuteUntil?.ToUniversalTime()
                : null;

            using (NpgsqlCommand apply = new(ConversationMarkerSql.ApplyMarker, session.Connection, session.Transaction))
            {
                Add(apply, organizationId.Value);
                Add(apply, conversationId);
                Add(apply, (short)change.Kind);
                Add(apply, change.Kind != ConversationMarkerKind.Mute && change.Enabled);
                Add(apply, desiredUntil);
                Add(apply, (short)ConversationMarkerKind.Pin);
                Add(apply, (short)ConversationMarkerKind.Mute);
                Add(apply, (short)ConversationMarkerKind.ManualUnread);
                _ = await apply.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            bool previousEnabled = oldManualUnread;
            DateTimeOffset? previousUntil = null;
            if (change.Kind == ConversationMarkerKind.Pin)
            {
                previousEnabled = oldPinned;
            }
            else if (change.Kind == ConversationMarkerKind.Mute)
            {
                previousEnabled = oldMutedUntil is not null;
                previousUntil = oldMutedUntil;
            }

            using (NpgsqlCommand push = new(ConversationMarkerSql.UpsertPush, session.Connection, session.Transaction))
            {
                Add(push, organizationId.Value);
                Add(push, conversationId);
                Add(push, (short)change.Kind);
                Add(push, channelAccountId);
                Add(push, ownerUid);
                Add(push, change.Enabled);
                Add(push, desiredUntil);
                Add(push, previousEnabled);
                Add(push, previousUntil);
                Add(push, requestedBy.Value);
                _ = await push.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return ConversationMarkerRecordResult.Recorded;
        }
    }

    /// <inheritdoc />
    public async Task<ConversationMarkerState?> GetMarkerStateAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ConversationMarkerSql.GetState, session.Connection, session.Transaction);
            Add(cmd, organizationId.Value);
            Add(cmd, conversationId);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return new ConversationMarkerState
                {
                    Pinned = reader.GetBoolean(0),
                    MutedUntil = await reader.IsDBNullAsync(1, ct).ConfigureAwait(false)
                        ? null
                        : await reader.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false),
                    ManualUnread = reader.GetBoolean(2),
                };
            }
        }
    }

    private static void Add(NpgsqlCommand cmd, object? value)
        => _ = cmd.Parameters.AddWithValue(value ?? DBNull.Value);
}
