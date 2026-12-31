// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat.Rooms;

/// <summary>
/// PostgreSQL implementation of <see cref="IRoomPreferenceStore"/>.
/// </summary>
public sealed class PostgresRoomPreferenceStore : IRoomPreferenceStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRoomPreferenceStore"/>.</summary>
    public PostgresRoomPreferenceStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<bool> SetRoomPreferenceAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        bool isPinned,
        DateTimeOffset? pinnedAtUtc,
        DateTimeOffset? mutedUntilUtc,
        bool isHidden,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomPreferenceSql.UpdateRoomPreference);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue(isPinned);
            _ = first.Parameters.AddWithValue((object?)pinnedAtUtc ?? DBNull.Value);
            _ = first.Parameters.AddWithValue((object?)mutedUntilUtc ?? DBNull.Value);
            _ = first.Parameters.AddWithValue(isHidden);

            object? scalar = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }

    /// <inheritdoc />
    public async Task<bool> SetRoomNotifyLevelAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        NotifyLevel level,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomPreferenceSql.UpdateRoomNotifyLevel);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue((short)level);

            object? scalar = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }

    /// <inheritdoc />
    public async Task<HistoryHideOutcome> ClearRoomHistoryAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand lockMember = session.CreateFirstCommand(RoomPreferenceSql.LockMemberOfLiveRoom);
            _ = lockMember.Parameters.AddWithValue(organizationId.Value);
            _ = lockMember.Parameters.AddWithValue(roomId.Value);
            _ = lockMember.Parameters.AddWithValue(memberId.Value);
            NpgsqlBatchCommand clear = session.AddToFirstBatch(RoomPreferenceSql.ClearRoomHistory);
            _ = clear.Parameters.AddWithValue(organizationId.Value);
            _ = clear.Parameters.AddWithValue(roomId.Value);
            _ = clear.Parameters.AddWithValue(memberId.Value);
            _ = clear.Parameters.AddWithValue(upToRoomSeq);

            long before;
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return HistoryHideOutcome.NotFound;
                }

                before = reader.GetInt64(0);
                while (await reader.NextResultAsync(ct).ConfigureAwait(false))
                {
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return upToRoomSeq > before ? HistoryHideOutcome.Changed : HistoryHideOutcome.Unchanged;
        }
    }

    /// <inheritdoc />
    public async Task<HistoryHideOutcome> HideMessageForMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        MessageId messageId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // The message before the member's row, the order of a recall; both locks share the first round trip.
            NpgsqlBatchCommand lockMessage = session.CreateFirstCommand(RoomPreferenceSql.LockMessageForHide);
            _ = lockMessage.Parameters.AddWithValue(organizationId.Value);
            _ = lockMessage.Parameters.AddWithValue(roomId.Value);
            _ = lockMessage.Parameters.AddWithValue(messageId.Value);
            NpgsqlBatchCommand lockMember = session.AddToFirstBatch(RoomPreferenceSql.LockMemberOfLiveRoom);
            _ = lockMember.Parameters.AddWithValue(organizationId.Value);
            _ = lockMember.Parameters.AddWithValue(roomId.Value);
            _ = lockMember.Parameters.AddWithValue(memberId.Value);

            NpgsqlDataReader locks = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (locks.ConfigureAwait(false))
            {
                // The member's row is the second result; without it the caller is not in the room.
                if (!await locks.NextResultAsync(ct).ConfigureAwait(false) || !await locks.ReadAsync(ct).ConfigureAwait(false))
                {
                    return HistoryHideOutcome.NotFound;
                }
            }

            using NpgsqlCommand hide = new(RoomPreferenceSql.HideMessageForMember, session.Connection, session.Transaction);
            _ = hide.Parameters.AddWithValue(organizationId.Value);
            _ = hide.Parameters.AddWithValue(roomId.Value);
            _ = hide.Parameters.AddWithValue(memberId.Value);
            _ = hide.Parameters.AddWithValue(messageId.Value);
            _ = hide.Parameters.AddWithValue(nowUtc);

            object? scalar = await hide.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return OutcomeOf(scalar);
        }
    }

    // No row: no such message in the room. Otherwise the row says whether this call changed something.
    private static HistoryHideOutcome OutcomeOf(object? changed)
        => changed is bool hid
            ? hid ? HistoryHideOutcome.Changed : HistoryHideOutcome.Unchanged
            : HistoryHideOutcome.NotFound;

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomSummaryRecord>> ListMutualGroupsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        MemberId peerId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomPreferenceSql.ListMutualGroups);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(callerId.Value);
            _ = first.Parameters.AddWithValue(peerId.Value);

            List<RoomSummaryRecord> rooms = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rooms.Add(await ChatDataReaderMapper.ReadMutualGroupSummaryAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return rooms;
        }
    }
}
