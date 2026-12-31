// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Storage;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence;

/// <summary>PostgreSQL implementation of <see cref="IPictureLibraryStore"/> with per-organization isolation and RLS.</summary>
public sealed class PostgresPictureLibraryStore : IPictureLibraryStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresPictureLibraryStore"/>.</summary>
    public PostgresPictureLibraryStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PictureRow>?> ListAsync(
        OrganizationId organizationId,
        PictureListFilter filter,
        DateTimeOffset nowUtc,
        Func<IReadOnlyList<PictureRow>, AuditLogEntry> audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool biggest = filter.Sort == PictureSort.Biggest;
            object after;
            Guid afterId = filter.AfterMessageId;
            if (afterId == Guid.Empty)
            {
                // Before any row: Npgsql sends the largest time as infinity.
                after = biggest ? long.MaxValue : DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
                afterId = Guid.AllBitsSet;
            }
            else if (biggest)
            {
                after = filter.AfterSizeBytes;
            }
            else
            {
                using NpgsqlCommand cursor = new(PictureLibrarySql.GetCursorTime, db.Connection, db.Transaction);
                _ = cursor.Parameters.AddWithValue(organizationId.Value);
                _ = cursor.Parameters.AddWithValue(afterId);
                if (await cursor.ExecuteScalarAsync(ct).ConfigureAwait(false) is not DateTime time)
                {
                    return null;
                }

                after = time;
            }

            List<PictureRow> rows = [];
            using (NpgsqlCommand command = new(Statement(filter), db.Connection, db.Transaction))
            {
                _ = command.Parameters.AddWithValue(organizationId.Value);
                _ = command.Parameters.AddWithValue(nowUtc.UtcDateTime);
                _ = command.Parameters.AddWithValue(filter.FromUtc?.UtcDateTime ?? DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc));
                _ = command.Parameters.AddWithValue(filter.ToUtc?.UtcDateTime ?? DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc));
                _ = command.Parameters.AddWithValue(filter.MinSizeBytes);
                _ = command.Parameters.AddWithValue(Kinds(filter.Place));
                _ = command.Parameters.AddWithValue(after);
                _ = command.Parameters.AddWithValue(afterId);
                _ = command.Parameters.AddWithValue(filter.Limit);
                if (filter.RoomId != Guid.Empty)
                {
                    _ = command.Parameters.AddWithValue(filter.RoomId);
                }

                if (filter.SenderId != Guid.Empty)
                {
                    _ = command.Parameters.AddWithValue(filter.SenderId);
                }

                NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        rows.Add(new PictureRow
                        {
                            MessageId = reader.GetGuid(0),
                            ObjectId = reader.GetGuid(1),
                            RoomId = reader.GetGuid(2),
                            Place = reader.GetBoolean(3) ? PicturePlace.Direct : PicturePlace.Channel,
                            PlaceName = reader.GetString(4),
                            PlaceIsArchived = reader.GetBoolean(5),
                            PlaceIsDeleted = reader.GetBoolean(6),
                            SenderId = reader.GetGuid(7),
                            SenderName = reader.GetString(8),
                            SenderIsErased = reader.GetBoolean(9),
                            SentAtUtc = await reader.GetFieldValueAsync<DateTimeOffset>(10, ct).ConfigureAwait(false),
                            SizeBytes = reader.GetInt64(11),
                            Width = reader.GetInt32(12),
                            Height = reader.GetInt32(13),
                            ContentType = reader.GetString(14),
                            HasText = reader.GetBoolean(15),
                            IsAlsoElsewhere = reader.GetBoolean(16),
                        });
                    }
                }
            }

            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit(rows), ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PictureSource>> ReadForLinksAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> messageIds,
        DateTimeOffset nowUtc,
        Func<IReadOnlyList<PictureSource>, IReadOnlyList<AuditLogEntry>> audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<PictureSource> rows = [];
            using (NpgsqlCommand command = new(PictureLibrarySql.ListForLinks, db.Connection, db.Transaction))
            {
                _ = command.Parameters.AddWithValue(organizationId.Value);
                _ = command.Parameters.AddWithValue(nowUtc.UtcDateTime);
                _ = command.Parameters.AddWithValue(messageIds.ToArray());
                NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        rows.Add(new PictureSource
                        {
                            MessageId = reader.GetGuid(0),
                            RoomId = reader.GetGuid(1),
                            SenderId = reader.GetGuid(2),
                            SharingBlocked = reader.GetBoolean(3),
                            ObjectId = new StorageObjectId(reader.GetGuid(4)),
                            ObjectKey = reader.GetString(5),
                            ContentType = reader.GetString(6),
                            SizeBytes = reader.GetInt64(7),
                            FileName = reader.GetString(8),
                        });
                    }
                }
            }

            IReadOnlyList<AuditLogEntry> entries = audit(rows);
            for (int i = 0; i < entries.Count; i++)
            {
                await AuditLogWriter.InsertAuditLogAsync(db, organizationId, entries[i], ct).ConfigureAwait(false);
            }

            await db.CommitAsync(ct).ConfigureAwait(false);
            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<PictureFigures> GetFiguresAsync(
        OrganizationId organizationId,
        DateTimeOffset nowUtc,
        int senders,
        int places,
        CancellationToken ct = default)
    {
        PictureTotal channels = default;
        PictureTotal direct = default;
        List<PictureSenderSum> senderSums = [];
        List<PicturePlaceSum> placeSums = [];

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(PictureLibrarySql.GetFigures, db.Connection, db.Transaction);
            _ = command.Parameters.AddWithValue(organizationId.Value);
            _ = command.Parameters.AddWithValue(nowUtc.UtcDateTime);
            _ = command.Parameters.AddWithValue(senders);
            _ = command.Parameters.AddWithValue(places);
            NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    int kind = reader.GetInt32(0);
                    long count = reader.GetInt64(7);
                    long bytes = reader.GetInt64(8);
                    if (kind == 1)
                    {
                        if (reader.GetBoolean(2))
                        {
                            direct = new PictureTotal(count, bytes);
                        }
                        else
                        {
                            channels = new PictureTotal(count, bytes);
                        }
                    }
                    else if (kind == 2)
                    {
                        senderSums.Add(new PictureSenderSum(reader.GetGuid(1), reader.GetString(3), reader.GetBoolean(5), count, bytes));
                    }
                    else
                    {
                        placeSums.Add(new PicturePlaceSum(
                            reader.GetGuid(1),
                            reader.GetBoolean(2) ? PicturePlace.Direct : PicturePlace.Channel,
                            reader.GetString(3),
                            reader.GetString(4),
                            reader.GetBoolean(5),
                            reader.GetBoolean(6),
                            count,
                            bytes));
                    }
                }
            }
        }

        return new PictureFigures(channels, direct, senderSums, placeSums);
    }

    /// <inheritdoc />
    public async Task RecordAsync(OrganizationId organizationId, AuditLogEntry audit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            await AuditLogWriter.InsertAuditLogAsync(db, organizationId, audit, ct).ConfigureAwait(false);
            await db.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    private static string Statement(PictureListFilter filter)
    {
        bool biggest = filter.Sort == PictureSort.Biggest;
        if (filter.RoomId != Guid.Empty)
        {
            return filter.SenderId != Guid.Empty
                ? (biggest ? PictureLibrarySql.ListBiggestOfRoomAndSender : PictureLibrarySql.ListNewestOfRoomAndSender)
                : (biggest ? PictureLibrarySql.ListBiggestOfRoom : PictureLibrarySql.ListNewestOfRoom);
        }

        if (filter.SenderId != Guid.Empty)
        {
            return biggest ? PictureLibrarySql.ListBiggestOfSender : PictureLibrarySql.ListNewestOfSender;
        }

        if (filter.Place == PicturePlace.Channel)
        {
            return biggest ? PictureLibrarySql.ListBiggestOfChannels : PictureLibrarySql.ListNewestOfChannels;
        }

        return biggest ? PictureLibrarySql.ListBiggest : PictureLibrarySql.ListNewest;
    }

    private static short[] Kinds(PicturePlace place) => place switch
    {
        PicturePlace.Direct => [(short)RoomKind.Direct],
        PicturePlace.Channel => [(short)RoomKind.PublicChannel, (short)RoomKind.PrivateChannel],
        PicturePlace.Any => [(short)RoomKind.Direct, (short)RoomKind.PublicChannel, (short)RoomKind.PrivateChannel],
        _ => throw new ArgumentOutOfRangeException(nameof(place), place, null),
    };
}
