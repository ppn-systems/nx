// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>
/// PostgreSQL implementation of <see cref="IRoomOverseeStore"/>. Each call runs in one organization-scoped transaction,
/// writes its <c>audit_log</c> row before commit and returns data only after the commit succeeded.
/// </summary>
public sealed class PostgresRoomOverseeStore : IRoomOverseeStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRoomOverseeStore"/>.</summary>
    public PostgresRoomOverseeStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        this._dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<(bool HasMore, IReadOnlyList<OverseeRoomRecord> Rooms)> ListOverseeRoomsAsync(
        OrganizationId organizationId,
        MemberId overseerId,
        RoomId afterRoomId,
        int limit,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(this._dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            List<OverseeRoomRecord> rooms = [];
            using (NpgsqlCommand cmd = new(ChatSql.ListOverseeRooms, session.Connection, session.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(overseerId.Value);
                _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = afterRoomId.IsEmpty ? DBNull.Value : afterRoomId.Value });
                _ = cmd.Parameters.AddWithValue((long)limit + 1);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        DateTimeOffset? archivedAt = await reader.ReadNullableDateTimeOffsetAsync(6, ct).ConfigureAwait(false);
                        rooms.Add(new OverseeRoomRecord
                        {
                            RoomId = new RoomId(reader.GetGuid(0)),
                            Kind = (RoomKind)reader.GetInt16(1),
                            Name = reader.GetString(2),
                            Topic = reader.GetString(3),
                            LastSeq = reader.GetInt64(4),
                            MemberCount = reader.GetInt32(5),
                            ArchivedAt = archivedAt,
                        });
                    }
                }
            }

            bool hasMore = rooms.Count > limit;
            if (hasMore)
            {
                rooms.RemoveAt(rooms.Count - 1);
            }

            string detail = string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"count\":{rooms.Count},\"afterRoomId\":{(afterRoomId.IsEmpty ? "null" : $"\"{afterRoomId.Value:D}\"")}}}");
            await AuditLogWriter.InsertAuditLogAsync(
                session,
                organizationId,
                AuditLogEntry.Create(
                    organizationId,
                    overseerId,
                    AuditAction.ChatOverseeRoomsListed,
                    now,
                    detailJson: detail,
                    targetKind: AuditTargetKind.None),
                ct).ConfigureAwait(false);

            await session.CommitAsync(ct).ConfigureAwait(false);
            return (hasMore, rooms);
        }
    }

    /// <inheritdoc />
    public async Task<OverseeReadOutcome> ReadOverseeHistoryAsync(
        OrganizationId organizationId,
        MemberId overseerId,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(this._dataSource, organizationId, ct).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            OpStatus gate = await ReadGateAsync(session, organizationId, roomId, overseerId, ct).ConfigureAwait(false);
            if (gate != OpStatus.Ok)
            {
                // A denied probe is not a read: no audit row, transaction rolls back on dispose.
                return new OverseeReadOutcome(gate, false, []);
            }

            List<MessageRecord> rows = [];
            using (NpgsqlCommand cmd = new(ChatSql.OverseeHistoryBefore, session.Connection, session.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(roomId.Value);
                _ = cmd.Parameters.AddWithValue(beforeRoomSeq);
                _ = cmd.Parameters.AddWithValue((long)limit + 1);
                _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now });

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        rows.Add(await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false));
                    }
                }
            }

            bool hasMore = rows.Count > limit;
            if (hasMore)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            rows.Reverse();
            IReadOnlyList<MessageRecord> mentioned = await ChatSessionQueries
                .AttachMentionsAsync(session, organizationId, roomId, rows, ct)
                .ConfigureAwait(false);
            IReadOnlyList<MessageRecord> hydrated = await ReactionAggregateReader
                .AttachPageAsync(session, organizationId, mentioned, viewer: null, ct)
                .ConfigureAwait(false);

            long fromSeq = hydrated.Count > 0 ? hydrated[0].RoomSeq : 0;
            long toSeq = hydrated.Count > 0 ? hydrated[^1].RoomSeq : 0;
            string detail = string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"beforeSeq\":{beforeRoomSeq},\"limit\":{limit},\"fromSeq\":{fromSeq},\"toSeq\":{toSeq},\"count\":{hydrated.Count}}}");
            await AuditLogWriter.InsertAuditLogAsync(
                session,
                organizationId,
                AuditLogEntry.Create(
                    organizationId,
                    overseerId,
                    AuditAction.ChatOverseeRoomRead,
                    now,
                    detailJson: detail,
                    targetKind: AuditTargetKind.Room,
                    targetId: roomId.Value),
                ct).ConfigureAwait(false);

            // No commit, no data: the messages are handed back only after the audit row committed.
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new OverseeReadOutcome(OpStatus.Ok, hasMore, hydrated);
        }
    }

    private static async Task<OpStatus> ReadGateAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId overseerId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(ChatSql.GetOverseeRoomGate, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = cmd.Parameters.AddWithValue(overseerId.Value);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return OpStatus.NotFound;
            }

            RoomKind kind = (RoomKind)reader.GetInt16(0);
            bool callerIsMember = reader.GetBoolean(1);
            if (kind is not (RoomKind.PublicChannel or RoomKind.PrivateChannel))
            {
                return OpStatus.NotFound;
            }

            return callerIsMember ? OpStatus.Conflict : OpStatus.Ok;
        }
    }
}
