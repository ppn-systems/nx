// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;

namespace Nx.Infrastructure.Persistence.Chat.Board;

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
            .OpenReadAsync(_dataSource, organizationId, ct)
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
    public async Task<RoomBoardItemRecord?> GetRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomBoardSql.GetRoomBoardItem);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(itemId.Value);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                return await reader.ReadAsync(ct).ConfigureAwait(false)
                    ? await ChatDataReaderMapper.ReadBoardItemAsync(reader, overrideAuthorName: null, ct).ConfigureAwait(false)
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<(RoomBoardItemRecord? Item, bool BoardFull)> CreateRoomBoardItemAsync(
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
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomBoardSql.CreateRoomBoardItem);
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
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    saved = await ChatDataReaderMapper.ReadBoardItemAsync(reader, item.AuthorName, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            // A new id is never in use, so nothing stored means a full board.
            return (saved, saved is null);
        }
    }

    /// <inheritdoc />
    public async Task<RoomBoardItemRecord?> UpdateRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        bool keepDueAt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomBoardSql.UpdateRoomBoardItem);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(item.RoomId.Value);
            _ = first.Parameters.AddWithValue(item.Id.Value);
            _ = first.Parameters.AddWithValue((short)item.Kind);
            _ = first.Parameters.AddWithValue(item.Title);
            _ = first.Parameters.AddWithValue(item.Content);
            _ = first.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)item.DueAt ?? DBNull.Value });
            _ = first.Parameters.AddWithValue(item.IsPinned);
            _ = first.Parameters.AddWithValue(keepDueAt);
            _ = first.Parameters.AddWithValue(item.UpdatedAt);

            RoomBoardItemRecord? saved = null;
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    saved = await ChatDataReaderMapper.ReadBoardItemAsync(reader, overrideAuthorName: null, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return saved;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DueReminder>> ListDueRemindersAsync(
        OrganizationId organizationId,
        DateTimeOffset now,
        DueReminder? after,
        int limit,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomBoardSql.ListDueReminders);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(now);
            _ = first.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)after?.DueAt ?? DBNull.Value });
            _ = first.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = (object?)after?.ItemId.Value ?? DBNull.Value });
            _ = first.Parameters.AddWithValue(limit);
            _ = first.Parameters.AddWithValue((short)RoomBoardItemKind.Reminder);

            List<DueReminder> due = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    due.Add(new DueReminder(
                        new BoardItemId(reader.GetGuid(0)),
                        new RoomId(reader.GetGuid(1)),
                        await reader.GetFieldValueAsync<DateTimeOffset>(2, ct).ConfigureAwait(false)));
                }
            }

            return due;
        }
    }

    /// <inheritdoc />
    public async Task<MessageRecord?> FireReminderAsync(
        OrganizationId organizationId,
        DueReminder reminder,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // Room first, then item.
            RoomKind kind;
            bool isShut;
            using (NpgsqlCommand lockRoom = Command(session, RoomMessageAppendSql.LockRoomRowForSend, organizationId.Value, reminder.RoomId.Value))
            {
                NpgsqlDataReader room = await lockRoom.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (room.ConfigureAwait(false))
                {
                    if (!await room.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return null;
                    }

                    kind = (RoomKind)room.GetInt16(0);
                    isShut = !await room.IsDBNullAsync(3, ct).ConfigureAwait(false)
                        || !await room.IsDBNullAsync(6, ct).ConfigureAwait(false);
                }
            }

            MemberId creatorId;
            DateTimeOffset dueAt;
            using (NpgsqlCommand claim = Command(session, RoomBoardSql.ClaimDueReminder, organizationId.Value, reminder.RoomId.Value, reminder.ItemId.Value, now, (short)RoomBoardItemKind.Reminder))
            {
                NpgsqlDataReader claimed = await claim.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (claimed.ConfigureAwait(false))
                {
                    if (!await claimed.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return null;
                    }

                    creatorId = new MemberId(claimed.GetGuid(0));
                    dueAt = await claimed.GetFieldValueAsync<DateTimeOffset>(1, ct).ConfigureAwait(false);
                }
            }

            // A direct room that no longer lets the creator write alerts nobody, as a shut room does.
            bool isSilent = isShut || ReminderPolicy.IsTooLate(dueAt, now);
            if (!isSilent && kind == RoomKind.Direct)
            {
                using NpgsqlCommand allowed = Command(session, RoomSendPrecheckSql.GetDirectMessageAllowedForRoom, organizationId.Value, reminder.RoomId.Value, creatorId.Value);
                isSilent = await allowed.ExecuteScalarAsync(ct).ConfigureAwait(false) is false;
            }

            if (isSilent)
            {
                await session.CommitAsync(ct).ConfigureAwait(false);
                return null;
            }

            List<RoomMemberRecord> members = await ReadMembersAsync(session, organizationId, reminder.RoomId, ct).ConfigureAwait(false);
            IReadOnlyList<MemberId> recipients = ReminderPolicy.Recipients(members, creatorId, now);
            MessageRecord line = await RoomSystemEventAppender
                .AppendAsync(session, organizationId, reminder.RoomId, creatorId, RoomSystemEventCodes.ReminderDue, now, ct)
                .ConfigureAwait(false);
            await QueuePushAsync(session, organizationId, reminder.RoomId, line.RoomSeq, recipients, now, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return line;
        }
    }

    private static NpgsqlCommand Command(OrganizationDbSession session, string sql, params object[] values)
    {
        NpgsqlCommand command = new(sql, session.Connection, session.Transaction);
        foreach (object value in values)
        {
            _ = command.Parameters.AddWithValue(value);
        }

        return command;
    }

    private static async Task<List<RoomMemberRecord>> ReadMembersAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand command = Command(session, RoomMessageAppendSql.ListRoomMembersForFanOut, organizationId.Value, roomId.Value);
        List<RoomMemberRecord> members = [];
        NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                members.Add(new RoomMemberRecord
                {
                    OrganizationId = organizationId,
                    RoomId = roomId,
                    MemberId = new MemberId(reader.GetGuid(0)),
                    NotifyLevel = (NotifyLevel)reader.GetInt16(1),
                    MutedUntil = await reader.ReadNullableDateTimeOffsetAsync(2, ct).ConfigureAwait(false),
                });
            }
        }

        return members;
    }

    // The statement of a message's fan-out, with no mention to store.
    private static async Task QueuePushAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        long seq,
        IReadOnlyList<MemberId> recipients,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (recipients.Count == 0)
        {
            return;
        }

        Guid[] ids = new Guid[recipients.Count];
        Guid[] members = new Guid[recipients.Count];
        short[] reasons = new short[recipients.Count];
        for (int i = 0; i < recipients.Count; i++)
        {
            ids[i] = Guid.CreateVersion7();
            members[i] = recipients[i].Value;
            reasons[i] = (short)NotificationReason.ReminderDue;
        }

        using NpgsqlCommand command = Command(
            session,
            RoomMessageAppendSql.FanOutMessage,
            organizationId.Value,
            roomId.Value,
            seq,
            now,
            Array.Empty<Guid>(),
            ids,
            members,
            reasons);
        _ = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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
