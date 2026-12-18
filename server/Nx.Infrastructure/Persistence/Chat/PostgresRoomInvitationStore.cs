// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
/// PostgreSQL implementation of <see cref="IRoomInvitationStore"/>.
/// </summary>
public sealed class PostgresRoomInvitationStore : IRoomInvitationStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRoomInvitationStore"/>.</summary>
    public PostgresRoomInvitationStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomInvitationRecord>> ListPendingRoomInvitationsAsync(
        OrganizationId organizationId,
        MemberId inviteeId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.ListPendingRoomInvitations);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(inviteeId.Value);

            List<RoomInvitationRecord> list = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    StorageObjectId? roomAvatarId = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                        ? null
                        : new StorageObjectId(reader.GetGuid(3));
                    list.Add(new RoomInvitationRecord
                    {
                        OrganizationId = organizationId,
                        Id = new RoomInvitationId(reader.GetGuid(0)),
                        RoomId = new RoomId(reader.GetGuid(1)),
                        RoomName = reader.GetString(2),
                        RoomAvatarObjectId = roomAvatarId,
                        MemberCount = reader.GetInt32(4),
                        InviterId = new MemberId(reader.GetGuid(5)),
                        InviterDisplayName = reader.GetString(6),
                        InviteeId = new MemberId(reader.GetGuid(7)),
                        Status = (FriendRequestStatus)reader.GetInt16(8),
                        CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
                    });
                }
            }

            return list;
        }
    }

    /// <inheritdoc />
    public async Task<(bool Created, RoomInvitationId InvitationId)> CreateRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId candidateInvitationId,
        RoomId roomId,
        MemberId inviterId,
        MemberId inviteeId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.InsertRoomInvitation);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(candidateInvitationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(inviterId.Value);
            _ = first.Parameters.AddWithValue(inviteeId.Value);
            _ = first.Parameters.AddWithValue(nowUtc);

            int rows = await session.ExecuteFirstNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows > 0
                ? (true, candidateInvitationId)
                : (false, RoomInvitationId.Empty);
        }
    }

    /// <inheritdoc />
    public async Task<(bool Updated, RoomId RoomId, MemberId InviterId)> RespondRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId invitationId,
        MemberId inviteeId,
        bool accept,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            short nextStatus = accept
                ? (short)FriendRequestStatus.Accepted
                : (short)FriendRequestStatus.Rejected;

            NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.RespondRoomInvitation);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(invitationId.Value);
            _ = first.Parameters.AddWithValue(inviteeId.Value);
            _ = first.Parameters.AddWithValue(nextStatus);
            _ = first.Parameters.AddWithValue(nowUtc);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return (false, RoomId.Empty, MemberId.Empty);
                }

                RoomId roomId = new(reader.GetGuid(0));
                MemberId inviterId = new(reader.GetGuid(1));
                await reader.DisposeAsync().ConfigureAwait(false);
                await session.CommitAsync(ct).ConfigureAwait(false);
                return (true, roomId, inviterId);
            }
        }
    }
}
