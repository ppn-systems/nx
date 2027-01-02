// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Storage;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Storage;

/// <summary>PostgreSQL implementation of <see cref="IFileLibraryStore"/> with per-organization isolation and RLS.</summary>
public sealed class PostgresFileLibraryStore : IFileLibraryStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresFileLibraryStore"/>.</summary>
    public PostgresFileLibraryStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<LibraryFileRow>?> ListAsync(
        OrganizationId organizationId,
        LibraryListFilter filter,
        DateTimeOffset nowUtc,
        Func<IReadOnlyList<LibraryFileRow>, AuditLogEntry> audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            bool biggest = filter.Sort == LibrarySort.Biggest;
            object after;
            Guid afterId = filter.AfterObjectId;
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
                using NpgsqlCommand cursor = new(FileLibrarySql.GetCursorTime, db.Connection, db.Transaction);
                _ = cursor.Parameters.AddWithValue(organizationId.Value);
                _ = cursor.Parameters.AddWithValue(afterId);
                if (await cursor.ExecuteScalarAsync(ct).ConfigureAwait(false) is not DateTime time)
                {
                    return null;
                }

                after = time;
            }

            List<LibraryFileRow> rows = [];
            using (NpgsqlCommand command = new(Statement(filter), db.Connection, db.Transaction))
            {
                _ = command.Parameters.AddWithValue(organizationId.Value);
                _ = command.Parameters.AddWithValue(nowUtc.UtcDateTime);
                _ = command.Parameters.AddWithValue(filter.FromUtc?.UtcDateTime ?? DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc));
                _ = command.Parameters.AddWithValue(filter.ToUtc?.UtcDateTime ?? DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc));
                _ = command.Parameters.AddWithValue(filter.MinSizeBytes);
                _ = command.Parameters.AddWithValue(Places(filter.Place));
                _ = command.Parameters.AddWithValue(Kinds(filter.Kind));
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

                if (filter.ConversationId != Guid.Empty)
                {
                    _ = command.Parameters.AddWithValue(filter.ConversationId);
                }

                if (filter.SenderContactId != Guid.Empty)
                {
                    _ = command.Parameters.AddWithValue(filter.SenderContactId);
                }

                NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        rows.Add(new LibraryFileRow
                        {
                            ObjectId = reader.GetGuid(0),
                            MessageId = Id(reader, 1),
                            Place = (LibraryPlace)reader.GetInt32(2),
                            Kind = (LibraryFileKind)reader.GetInt32(3),
                            PlaceId = Id(reader, 4),
                            PlaceName = reader.GetString(5),
                            PlaceIsArchived = reader.GetBoolean(6),
                            PlaceIsDeleted = reader.GetBoolean(7),
                            SenderId = reader.GetBoolean(11) ? Guid.Empty : Id(reader, 8),
                            SenderName = reader.GetString(9),
                            SenderIsErased = reader.GetBoolean(10),
                            SenderIsCustomer = reader.GetBoolean(11),
                            CreatedAtUtc = await reader.GetFieldValueAsync<DateTimeOffset>(12, ct).ConfigureAwait(false),
                            SizeBytes = reader.GetInt64(13),
                            Width = reader.GetInt32(14),
                            Height = reader.GetInt32(15),
                            ContentType = reader.GetString(16),
                            FileName = reader.GetString(17),
                            HasText = reader.GetBoolean(18),
                            IsAlsoElsewhere = reader.GetBoolean(19),
                            RoomKind = Room(reader.GetInt32(20)),
                            PlaceIsPrivate = Room(reader.GetInt32(20)) == RoomKind.PrivateChannel,
                            Purpose = (StorageObjectPurpose)reader.GetInt32(21),
                            SenderIsGroupMember = reader.GetBoolean(22),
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
    public async Task<IReadOnlyList<LibrarySource>> ReadForLinksAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> objectIds,
        DateTimeOffset nowUtc,
        Func<IReadOnlyList<LibrarySource>, IReadOnlyList<AuditLogEntry>> audit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(objectIds);
        ArgumentNullException.ThrowIfNull(audit);

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            List<LibrarySource> rows = [];
            using (NpgsqlCommand command = new(FileLibrarySql.ListForLinks, db.Connection, db.Transaction))
            {
                _ = command.Parameters.AddWithValue(organizationId.Value);
                _ = command.Parameters.AddWithValue(nowUtc.UtcDateTime);
                _ = command.Parameters.AddWithValue(objectIds.ToArray());
                NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        rows.Add(new LibrarySource
                        {
                            ObjectId = new StorageObjectId(reader.GetGuid(0)),
                            Place = (LibraryPlace)reader.GetInt32(1),
                            MessageId = Id(reader, 2),
                            PlaceId = Id(reader, 3),
                            SenderId = Id(reader, 4),
                            SharingBlocked = reader.GetBoolean(5),
                            ObjectKey = reader.GetString(6),
                            ContentType = reader.GetString(7),
                            SizeBytes = reader.GetInt64(8),
                            FileName = reader.GetString(9),
                            RoomKind = Room(reader.GetInt32(10)),
                            Purpose = (StorageObjectPurpose)reader.GetInt32(11),
                            GroupMemberName = reader.GetString(12),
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
    public async Task<LibraryFigures> GetFiguresAsync(
        OrganizationId organizationId,
        DateTimeOffset nowUtc,
        int senders,
        int places,
        CancellationToken ct = default)
    {
        List<LibraryTotal> totals = [];
        List<LibrarySenderSum> senderSums = [];
        List<LibraryPlaceSum> placeSums = [];

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            // Every file is read: the joins and the one-row-per-file sort stay in memory instead of on disk.
            using (NpgsqlCommand memory = new(FileLibrarySql.SetFiguresMemory, db.Connection, db.Transaction))
            {
                _ = await memory.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using NpgsqlCommand command = new(FileLibrarySql.GetFigures, db.Connection, db.Transaction);
            _ = command.Parameters.AddWithValue(organizationId.Value);
            _ = command.Parameters.AddWithValue(nowUtc.UtcDateTime);
            _ = command.Parameters.AddWithValue(senders);
            _ = command.Parameters.AddWithValue(places);
            NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    int row = reader.GetInt32(0);
                    long count = reader.GetInt64(8);
                    long bytes = reader.GetInt64(9);
                    if (row == 1)
                    {
                        totals.Add(new LibraryTotal((LibraryPlace)reader.GetInt32(2), (LibraryFileKind)reader.GetInt32(3), count, bytes));
                    }
                    else if (row == 2)
                    {
                        senderSums.Add(new LibrarySenderSum(
                            reader.GetGuid(1),
                            reader.GetString(4),
                            reader.GetBoolean(6),
                            reader.GetBoolean(7),
                            reader.GetInt32(5) == 1,
                            count,
                            bytes));
                    }
                    else
                    {
                        placeSums.Add(new LibraryPlaceSum(
                            Id(reader, 1),
                            (LibraryPlace)reader.GetInt32(2),
                            reader.GetString(4),
                            Room(reader.GetInt32(5)) == RoomKind.PrivateChannel,
                            reader.GetBoolean(6),
                            reader.GetBoolean(7),
                            count,
                            bytes));
                    }
                }
            }
        }

        return new LibraryFigures(totals, senderSums, placeSums);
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

    // A conversation and a contact are read from their messages. The room and the sender have their own index; after them the place or the kind that only few files have.
    private static string Statement(LibraryListFilter filter)
    {
        bool biggest = filter.Sort == LibrarySort.Biggest;
        if (filter.ConversationId != Guid.Empty)
        {
            return biggest ? FileLibrarySql.ListBiggestOfConversation : FileLibrarySql.ListNewestOfConversation;
        }

        if (filter.SenderContactId != Guid.Empty)
        {
            return biggest ? FileLibrarySql.ListBiggestOfContact : FileLibrarySql.ListNewestOfContact;
        }

        if (filter.RoomId != Guid.Empty)
        {
            return filter.SenderId != Guid.Empty
                ? (biggest ? FileLibrarySql.ListBiggestOfRoomAndSender : FileLibrarySql.ListNewestOfRoomAndSender)
                : (biggest ? FileLibrarySql.ListBiggestOfRoom : FileLibrarySql.ListNewestOfRoom);
        }

        if (filter.SenderId != Guid.Empty)
        {
            return biggest ? FileLibrarySql.ListBiggestOfSender : FileLibrarySql.ListNewestOfSender;
        }

        if (filter.Place == LibraryPlace.Channel)
        {
            return biggest ? FileLibrarySql.ListBiggestOfChannels : FileLibrarySql.ListNewestOfChannels;
        }

        if (filter.Place == LibraryPlace.Customer)
        {
            return biggest ? FileLibrarySql.ListBiggestOutsideRooms : FileLibrarySql.ListNewestOutsideRooms;
        }

        if (filter.Place is LibraryPlace.Profile or LibraryPlace.StaffRecord or LibraryPlace.DataExport)
        {
            return biggest ? FileLibrarySql.ListBiggestNotSent : FileLibrarySql.ListNewestNotSent;
        }

        if (filter.Place == LibraryPlace.Unused)
        {
            return biggest ? FileLibrarySql.ListBiggestUnheld : FileLibrarySql.ListNewestUnheld;
        }

        if (filter.Kind is LibraryFileKind.Video or LibraryFileKind.Audio or LibraryFileKind.Document)
        {
            return biggest ? FileLibrarySql.ListBiggestNotPictures : FileLibrarySql.ListNewestNotPictures;
        }

        return biggest ? FileLibrarySql.ListBiggest : FileLibrarySql.ListNewest;
    }

    private static int[] Places(LibraryPlace place)
        => place != LibraryPlace.Any
            ? [(int)place]
            :
            [
                (int)LibraryPlace.Channel, (int)LibraryPlace.Direct, (int)LibraryPlace.Customer, (int)LibraryPlace.Profile,
                (int)LibraryPlace.StaffRecord, (int)LibraryPlace.DataExport, (int)LibraryPlace.Unused,
            ];

    private static int[] Kinds(LibraryFileKind kind)
        => kind != LibraryFileKind.Any
            ? [(int)kind]
            :
            [
                (int)LibraryFileKind.Picture, (int)LibraryFileKind.Video, (int)LibraryFileKind.Audio,
                (int)LibraryFileKind.Document,
            ];

    private static RoomKind? Room(int kind)
        => Enum.IsDefined((RoomKind)kind) ? (RoomKind)kind : null;

    private static Guid Id(NpgsqlDataReader reader, int column)
        => reader.IsDBNull(column) ? Guid.Empty : reader.GetGuid(column);
}
