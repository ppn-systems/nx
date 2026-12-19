// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>
/// PostgreSQL implementation of <see cref="IMessageSearchStore"/>.
/// </summary>
public sealed class PostgresMessageSearchStore : IMessageSearchStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMessageSearchStore"/>.</summary>
    public PostgresMessageSearchStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MessageRecord>> SearchRoomMessagesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        string? query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before = null,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.SearchRoomMessages);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue((query ?? string.Empty).Trim());
            AddFilters(first, senderMemberId, fromUtc, toUtc, limit, before);

            List<MessageRecord> rows = await ReadRowsAsync(session, ct).ConfigureAwait(false);
            IReadOnlyList<MessageRecord> hydrated = await ChatSessionQueries.AttachMentionsAsync(session, organizationId, roomId, rows, ct).ConfigureAwait(false);
            return await ReactionAggregateReader.AttachPageAsync(session, organizationId, hydrated, memberId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MessageRecord>> SearchMessagesAllRoomsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string? query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before = null,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.SearchMessagesAllRooms);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue((query ?? string.Empty).Trim());
            AddFilters(first, senderMemberId, fromUtc, toUtc, limit, before);

            List<MessageRecord> rows = await ReadRowsAsync(session, ct).ConfigureAwait(false);
            IReadOnlyList<MessageRecord> hydrated = await AttachMentionsPerRoomAsync(session, organizationId, rows, ct).ConfigureAwait(false);
            return await ReactionAggregateReader.AttachPageAsync(session, organizationId, hydrated, memberId, ct).ConfigureAwait(false);
        }
    }

    private static void AddFilters(
        NpgsqlBatchCommand command,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before)
    {
        _ = command.Parameters.Add(new NpgsqlParameter<Guid?> { NpgsqlDbType = NpgsqlDbType.Uuid, Value = senderMemberId is { } s ? s.Value : null });
        _ = command.Parameters.Add(new NpgsqlParameter<DateTimeOffset?> { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = fromUtc });
        _ = command.Parameters.Add(new NpgsqlParameter<DateTimeOffset?> { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = toUtc });
        _ = command.Parameters.AddWithValue(Math.Clamp(limit, 1, ChatDomainPolicy.MaxSearchLimit));
        _ = command.Parameters.Add(new NpgsqlParameter<DateTimeOffset?> { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = before is { } b ? b.CreatedAtUtc : null });
        _ = command.Parameters.Add(new NpgsqlParameter<Guid?> { NpgsqlDbType = NpgsqlDbType.Uuid, Value = before is { } c ? c.MessageId.Value : null });
    }

    private static async Task<List<MessageRecord>> ReadRowsAsync(OrganizationDbSession session, CancellationToken ct)
    {
        List<MessageRecord> rows = [];
        NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false));
            }
        }

        return rows;
    }

    private static async Task<IReadOnlyList<MessageRecord>> AttachMentionsPerRoomAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        List<MessageRecord> rows,
        CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return rows;
        }

        Guid[] roomIds = new Guid[rows.Count];
        long[] seqs = new long[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            roomIds[i] = rows[i].RoomId.Value;
            seqs[i] = rows[i].RoomSeq;
        }

        Dictionary<(Guid RoomId, long Seq), List<MemberId>> mentions = [];
        using (NpgsqlCommand cmd = new(ChatSql.ListMessageMentionsForRoomSeqs, session.Connection, session.Transaction))
        {
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = roomIds, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = seqs, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    (Guid RoomId, long Seq) key = (reader.GetGuid(0), reader.GetInt64(1));
                    if (!mentions.TryGetValue(key, out List<MemberId>? list))
                    {
                        list = [];
                        mentions[key] = list;
                    }

                    list.Add(new MemberId(reader.GetGuid(2)));
                }
            }
        }

        for (int i = 0; i < rows.Count; i++)
        {
            MessageRecord m = rows[i];
            if (m.RecalledAt is null && mentions.TryGetValue((m.RoomId.Value, m.RoomSeq), out List<MemberId>? list))
            {
                rows[i] = m with { MentionIds = list };
            }
        }

        return rows;
    }
}
