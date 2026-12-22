// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>
/// PostgreSQL implementation of <see cref="IMessagePinStore"/>.
/// </summary>
public sealed class PostgresMessagePinStore : IMessagePinStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMessagePinStore"/>.</summary>
    public PostgresMessagePinStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<MessageRecord?> SetMessagePinnedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        bool isPinned,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long? allocated = await ChatSessionQueries
                .AllocateNextRoomSeqFirstAsync(session, organizationId, roomId, ct)
                .ConfigureAwait(false);
            if (allocated is not { } modSeq)
            {
                return null;
            }

            MessageRecord updated;
            using (NpgsqlBatch batch = new(session.Connection, session.Transaction))
            {
                NpgsqlBatchCommand pin = batch.CreateBatchCommand();
                pin.CommandText = MessagePinSql.SetMessagePinned;
                _ = pin.Parameters.AddWithValue(organizationId.Value);
                _ = pin.Parameters.AddWithValue(roomId.Value);
                _ = pin.Parameters.AddWithValue(messageId.Value);
                _ = pin.Parameters.AddWithValue(isPinned ? nowUtc : DBNull.Value);
                _ = pin.Parameters.AddWithValue(isPinned ? actorId.Value : DBNull.Value);
                _ = pin.Parameters.AddWithValue(modSeq);
                batch.BatchCommands.Add(pin);
                _ = ReactionAggregateReader.AddNeutralAggregateCommand(batch, organizationId, roomId, messageId);

                NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        // No commit: OrganizationDbSession.DisposeAsync rolls back, so the allocated seq is not consumed.
                        return null;
                    }

                    updated = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> map = await ReactionAggregateReader
                        .ReadAggregatesAsync(reader, ct)
                        .ConfigureAwait(false);
                    updated = ReactionAggregateReader.ApplyNeutral(updated, map);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return updated;
        }
    }
}
