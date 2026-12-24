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
/// PostgreSQL implementation of <see cref="IRoomBoardStore"/>.
/// </summary>
public sealed class PostgresRoomBoardStore : IRoomBoardStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRoomBoardStore"/>.</summary>
    public PostgresRoomBoardStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomBoardItemRecord>> ListRoomBoardItemsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomBoardSql.ListRoomBoardItems);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);

            List<RoomBoardItemRecord> items = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    items.Add(await ChatDataReaderMapper.ReadBoardItemAsync(reader, overrideAuthorName: null, ct).ConfigureAwait(false));
                }
            }

            return items;
        }
    }

    /// <inheritdoc />
    public async Task<(RoomBoardItemRecord? Item, bool BoardFull)> UpsertRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomBoardSql.UpsertRoomBoardItem);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(item.Id.Value);
            _ = first.Parameters.AddWithValue(item.RoomId.Value);
            _ = first.Parameters.AddWithValue(item.AuthorId.Value);
            _ = first.Parameters.AddWithValue((short)item.Kind);
            _ = first.Parameters.AddWithValue(item.Title);
            _ = first.Parameters.AddWithValue(item.Content);
            _ = first.Parameters.AddWithValue((object?)item.DueAt ?? DBNull.Value);
            _ = first.Parameters.AddWithValue(item.IsPinned);
            _ = first.Parameters.AddWithValue(item.CreatedAt);
            _ = first.Parameters.AddWithValue(item.UpdatedAt);
            _ = first.Parameters.AddWithValue(ChatDomainPolicy.MaxBoardItemsPerRoom);

            RoomBoardItemRecord? saved = null;
            bool boardFull = false;
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    if (await reader.IsDBNullAsync(0, ct).ConfigureAwait(false))
                    {
                        // Nothing stored: an id in use belongs to another room, a new one met a full board.
                        boardFull = !reader.GetBoolean(reader.GetOrdinal("id_in_use"));
                    }
                    else
                    {
                        saved = await ChatDataReaderMapper.ReadBoardItemAsync(reader, item.AuthorName, ct).ConfigureAwait(false);
                    }
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return (saved, boardFull);
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomBoardSql.DeleteRoomBoardItem);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(itemId.Value);

            object? scalar = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }
}
