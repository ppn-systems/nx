// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>
/// PostgreSQL implementation of <see cref="IRoomSendPrecheckStore"/>: one read transaction, one batch, no lock.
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatch batch = new(session.Connection) { Transaction = session.Transaction };
            await using (batch.ConfigureAwait(false))
            {
                NpgsqlBatchCommand roomCmd = new(RoomAccessSql.GetRoomWithMembership);
                _ = roomCmd.Parameters.AddWithValue(organizationId.Value);
                _ = roomCmd.Parameters.AddWithValue(roomId.Value);
                _ = roomCmd.Parameters.AddWithValue(callerId.Value);
                batch.BatchCommands.Add(roomCmd);

                NpgsqlBatchCommand statusCmd = new(MemberSql.GetMemberStatuses);
                _ = statusCmd.Parameters.AddWithValue(organizationId.Value);
                _ = statusCmd.Parameters.Add(new NpgsqlParameter
                {
                    Value = statusIds,
                    NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
                });
                batch.BatchCommands.Add(statusCmd);

                RoomRecord? room = null;
                RoomMemberRecord? membership = null;
                Dictionary<MemberId, MemberStatus> statuses = new(statusIds.Length);
                NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
                }

                // The direct-message policy is read only for direct rooms, in the same transaction.
                bool? directAllowed = null;
                if (room is { Kind: RoomKind.Direct })
                {
                    NpgsqlCommand directCmd = new(RoomSendPrecheckSql.GetDirectMessageAllowedForRoom, session.Connection, session.Transaction);
                    await using (directCmd.ConfigureAwait(false))
                    {
                        _ = directCmd.Parameters.AddWithValue(organizationId.Value);
                        _ = directCmd.Parameters.AddWithValue(roomId.Value);
                        _ = directCmd.Parameters.AddWithValue(callerId.Value);
                        object? scalar = await directCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                        directAllowed = scalar is bool allowed ? allowed : null;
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
}
