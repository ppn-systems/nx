// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Rooms;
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
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomInvitationSql.ListPendingRoomInvitations);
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
                        Status = (RoomInvitationStatus)reader.GetInt16(8),
                        CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
                    });
                }
            }

            return list;
        }
    }

    /// <inheritdoc />
    public async Task<(RoomInvitationCreateStatus Status, RoomInvitationId InvitationId)> CreateRoomInvitationAsync(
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
            // Lock order: room row FOR UPDATE -> invitation insert, reading room_member (same as the membership writers).
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomInvitationSql.LockRoomForInvitation);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);

            NpgsqlDataReader roomReader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (roomReader.ConfigureAwait(false))
            {
                if (!await roomReader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return (RoomInvitationCreateStatus.RoomNotFound, RoomInvitationId.Empty);
                }

                if (roomReader.GetBoolean(2))
                {
                    return (RoomInvitationCreateStatus.RoomArchived, RoomInvitationId.Empty);
                }
            }

            using (NpgsqlCommand memberCmd = new(RoomInvitationSql.FindRoomMemberForInvitation, session.Connection, session.Transaction))
            {
                _ = memberCmd.Parameters.AddWithValue(organizationId.Value);
                _ = memberCmd.Parameters.AddWithValue(roomId.Value);
                _ = memberCmd.Parameters.AddWithValue(inviteeId.Value);
                if (await memberCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null)
                {
                    return (RoomInvitationCreateStatus.AlreadyMember, RoomInvitationId.Empty);
                }
            }

            int rows;
            using (NpgsqlCommand insertCmd = new(RoomInvitationSql.InsertRoomInvitation, session.Connection, session.Transaction))
            {
                _ = insertCmd.Parameters.AddWithValue(organizationId.Value);
                _ = insertCmd.Parameters.AddWithValue(candidateInvitationId.Value);
                _ = insertCmd.Parameters.AddWithValue(roomId.Value);
                _ = insertCmd.Parameters.AddWithValue(inviterId.Value);
                _ = insertCmd.Parameters.AddWithValue(inviteeId.Value);
                _ = insertCmd.Parameters.AddWithValue(nowUtc);
                rows = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows > 0
                ? (RoomInvitationCreateStatus.Created, candidateInvitationId)
                : (RoomInvitationCreateStatus.AlreadyInvited, RoomInvitationId.Empty);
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
            short nextStatus = (short)RoomInvitationTransitions.TargetStatus(RoomInvitationTransitions.ActionFor(accept));

            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomInvitationSql.RespondRoomInvitation);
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

    /// <inheritdoc />
    public async Task<RoomInvitationAcceptResult> AcceptRoomInvitationAsync(
        OrganizationId organizationId,
        RoomInvitationId invitationId,
        MemberId inviteeId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // Lock order: room row FOR UPDATE -> invitation UPDATE -> room_member insert -> room.member_count (same as other membership writers).
            RoomId roomId = RoomId.Empty;
            using (NpgsqlCommand findCmd = new(RoomInvitationSql.FindPendingRoomInvitationRoom, session.Connection, session.Transaction))
            {
                _ = findCmd.Parameters.AddWithValue(organizationId.Value);
                _ = findCmd.Parameters.AddWithValue(invitationId.Value);
                _ = findCmd.Parameters.AddWithValue(inviteeId.Value);
                object? roomScalar = await findCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (roomScalar is not Guid roomGuid)
                {
                    return RoomInvitationAcceptResult.NotFound;
                }

                roomId = new RoomId(roomGuid);
            }

            long lastSeq;
            int metaVer;
            using (NpgsqlCommand lockCmd = new(RoomInvitationSql.LockRoomForInvitation, session.Connection, session.Transaction))
            {
                _ = lockCmd.Parameters.AddWithValue(organizationId.Value);
                _ = lockCmd.Parameters.AddWithValue(roomId.Value);
                NpgsqlDataReader roomReader = await lockCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (roomReader.ConfigureAwait(false))
                {
                    if (!await roomReader.ReadAsync(ct).ConfigureAwait(false) || roomReader.GetBoolean(2))
                    {
                        return RoomInvitationAcceptResult.RoomUnavailable;
                    }

                    lastSeq = roomReader.GetInt64(0);
                    metaVer = roomReader.GetInt32(1);
                }
            }

            MemberId inviterId;
            using (NpgsqlCommand respondCmd = new(RoomInvitationSql.RespondRoomInvitation, session.Connection, session.Transaction))
            {
                _ = respondCmd.Parameters.AddWithValue(organizationId.Value);
                _ = respondCmd.Parameters.AddWithValue(invitationId.Value);
                _ = respondCmd.Parameters.AddWithValue(inviteeId.Value);
                _ = respondCmd.Parameters.AddWithValue((short)RoomInvitationTransitions.TargetStatus(RoomInvitationAction.Accept));
                _ = respondCmd.Parameters.AddWithValue(nowUtc);
                NpgsqlDataReader reader = await respondCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return RoomInvitationAcceptResult.NotFound;
                    }

                    inviterId = new MemberId(reader.GetGuid(1));
                }
            }

            bool inserted = await ChatSessionQueries.InsertRoomMemberCoreAsync(
                session,
                new RoomMemberRecord
                {
                    OrganizationId = organizationId,
                    RoomId = roomId,
                    MemberId = inviteeId,
                    Role = RoomMemberRole.Member,
                    JoinedAt = nowUtc,
                    JoinedSeq = lastSeq,
                    LastReadSeq = 0,
                    NotifyLevel = NotifyLevel.Default,
                },
                ct).ConfigureAwait(false);

            if (inserted)
            {
                using NpgsqlCommand incCmd = new(RoomMembershipSql.IncrementRoomMemberCount, session.Connection, session.Transaction);
                _ = incCmd.Parameters.AddWithValue(organizationId.Value);
                _ = incCmd.Parameters.AddWithValue(roomId.Value);
                _ = incCmd.Parameters.AddWithValue(1);
                _ = await incCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new RoomInvitationAcceptResult
            {
                Status = RoomInvitationAcceptStatus.Accepted,
                RoomId = roomId,
                InviterId = inviterId,
                RoomMetadataVersion = metaVer,
            };
        }
    }
}
