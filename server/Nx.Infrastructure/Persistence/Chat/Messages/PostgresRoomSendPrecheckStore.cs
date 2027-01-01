// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Identity.Members;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>
/// PostgreSQL implementation of <see cref="IRoomSendPrecheckStore"/>: one batch, no lock.
/// </summary>
public sealed class PostgresRoomSendPrecheckStore : IRoomSendPrecheckStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRoomSendPrecheckStore"/>.</summary>
    public PostgresRoomSendPrecheckStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<RoomSendPrecheck> GetSendPrecheckAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId callerId,
        IReadOnlyList<MemberId> mentionCandidates,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mentionCandidates);

        HashSet<Guid> distinct = new(mentionCandidates.Count + 1) { callerId.Value };
        for (int i = 0; i < mentionCandidates.Count; i++)
        {
            _ = distinct.Add(mentionCandidates[i].Value);
        }

        Guid[] statusIds = new Guid[distinct.Count];
        distinct.CopyTo(statusIds);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand roomCmd = session.CreateFirstCommand(RoomAccessSql.GetRoomWithMembership);
            _ = roomCmd.Parameters.AddWithValue(organizationId.Value);
            _ = roomCmd.Parameters.AddWithValue(roomId.Value);
            _ = roomCmd.Parameters.AddWithValue(callerId.Value);

            NpgsqlBatchCommand statusCmd = session.AddToFirstBatch(MemberSql.GetMemberStatuses);
            _ = statusCmd.Parameters.AddWithValue(organizationId.Value);
            _ = statusCmd.Parameters.Add(new NpgsqlParameter
            {
                Value = statusIds,
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
            });

            // The statement has a row for direct rooms only.
            NpgsqlBatchCommand directCmd = session.AddToFirstBatch(RoomSendPrecheckSql.GetDirectMessageAllowedForRoom);
            _ = directCmd.Parameters.AddWithValue(organizationId.Value);
            _ = directCmd.Parameters.AddWithValue(roomId.Value);
            _ = directCmd.Parameters.AddWithValue(callerId.Value);

            RoomRecord? room = null;
            RoomMemberRecord? membership = null;
            Dictionary<MemberId, MemberStatus> statuses = new(statusIds.Length);
            bool? directAllowed = null;
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    RoomWithMembership found = await ChatDataReaderMapper.ReadRoomWithMembershipAsync(reader, ct).ConfigureAwait(false);
                    room = found.Room;
                    membership = found.Membership;
                }

                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    statuses[new MemberId(reader.GetGuid(0))] = (MemberStatus)reader.GetInt16(1);
                }

                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    directAllowed = reader.GetBoolean(0);
                }
            }

            return new RoomSendPrecheck
            {
                Room = room,
                Membership = membership,
                DirectMessageAllowed = directAllowed,
                MemberStatuses = statuses,
            };
        }
    }
}
