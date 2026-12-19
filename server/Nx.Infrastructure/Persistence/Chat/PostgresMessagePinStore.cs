// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long allocatedModSeq;
            using (NpgsqlCommand seqCmd = new(ChatSql.AllocateNextRoomSeq, session.Connection, session.Transaction))
            {
                _ = seqCmd.Parameters.AddWithValue(organizationId.Value);
                _ = seqCmd.Parameters.AddWithValue(roomId.Value);
                object? scalar = await seqCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (scalar is not long seqVal)
                {
                    return null;
                }

                allocatedModSeq = seqVal;
            }

            using NpgsqlCommand cmd = new(ChatSql.SetMessagePinned, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(messageId.Value);
            _ = cmd.Parameters.AddWithValue(isPinned ? nowUtc : DBNull.Value);
            _ = cmd.Parameters.AddWithValue(isPinned ? actorId.Value : DBNull.Value);
            _ = cmd.Parameters.AddWithValue(allocatedModSeq);

            MessageRecord? updated = null;
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    updated = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
                }
            }

            if (updated is null)
            {
                // Returning without CommitAsync makes OrganizationDbSession.DisposeAsync roll back, so the allocated seq is not consumed.
                return null;
            }

            updated = await ReactionAggregateReader.AttachNeutralAsync(session, organizationId, updated, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return updated;
        }
    }
}
