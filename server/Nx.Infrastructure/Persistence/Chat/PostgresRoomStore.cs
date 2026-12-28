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
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>
/// PostgreSQL implementation of <see cref="IRoomStore"/> using hand-written AOT-safe Npgsql commands and transaction-scoped row-level security via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresRoomStore : IRoomStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRoomStore"/>.</summary>
    public PostgresRoomStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<RoomRecord?> GetRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomSql.GetRoom);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public Task<RoomMemberRecord?> GetRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
        => this.ReadRoomMemberAsync(RoomMembershipSql.GetRoomMember, organizationId, roomId, memberId, ct);

    /// <inheritdoc />
    public Task<RoomMemberRecord?> GetLiveRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
        => this.ReadRoomMemberAsync(RoomMembershipSql.GetLiveRoomMember, organizationId, roomId, memberId, ct);

    /// <inheritdoc />
    public async Task<(RoomMemberRecord? Member, bool FileCleared)> GetLiveRoomMemberForFileAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        StorageObjectId objectId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomMembershipSql.GetLiveRoomMemberForFile);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue(objectId.Value);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return (null, false);
                }

                RoomMemberRecord member = await ChatDataReaderMapper.ReadRoomMemberAsync(reader, ct).ConfigureAwait(false);
                return (member, reader.GetBoolean(reader.FieldCount - 1));
            }
        }
    }

    private async Task<RoomMemberRecord?> ReadRoomMemberAsync(
        string sql,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(sql);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return await ChatDataReaderMapper.ReadRoomMemberAsync(reader, ct).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomReadCursor>> ListRoomReadCursorsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomMembershipSql.ListRoomReadCursors);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);

            List<RoomReadCursor> cursors = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    cursors.Add(new RoomReadCursor(new MemberId(reader.GetGuid(0)), reader.GetInt64(1)));
                }
            }

            return cursors;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomMemberRecord>> ListRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomMembershipSql.ListRoomMembers);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);

            List<RoomMemberRecord> members = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    members.Add(await ChatDataReaderMapper.ReadRoomMemberAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return members;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomId>> ListActiveMemberRoomIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomSql.ListActiveMemberRoomIds);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);

            List<RoomId> roomIds = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    roomIds.Add(new RoomId(reader.GetGuid(0)));
                }
            }

            return roomIds;
        }
    }

    /// <inheritdoc />
    public async Task<(RoomRecord Room, bool Created)> OpenOrCreateDirectRoomAsync(
        OrganizationId organizationId,
        RoomId candidateRoomId,
        MemberId callerId,
        MemberId directLow,
        MemberId directHigh,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            RoomRecord? inserted = null;
            {
                NpgsqlBatchCommand first = session.CreateFirstCommand(RoomSql.TryInsertDirectRoom);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(candidateRoomId.Value);
                _ = first.Parameters.AddWithValue(directLow.Value);
                _ = first.Parameters.AddWithValue(directHigh.Value);
                _ = first.Parameters.AddWithValue(callerId.Value);
                _ = first.Parameters.AddWithValue(nowUtc);

                NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        inserted = await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false);
                    }
                }
            }

            if (inserted is not null)
            {
                _ = await ChatSessionQueries.InsertRoomMemberCoreAsync(
                    session,
                    new RoomMemberRecord
                    {
                        OrganizationId = organizationId,
                        RoomId = inserted.Id,
                        MemberId = directLow,
                        Role = RoomMemberRole.Member,
                        JoinedAt = nowUtc,
                        JoinedSeq = 0,
                        NotifyLevel = NotifyLevel.Default,
                    },
                    ct).ConfigureAwait(false);

                _ = await ChatSessionQueries.InsertRoomMemberCoreAsync(
                    session,
                    new RoomMemberRecord
                    {
                        OrganizationId = organizationId,
                        RoomId = inserted.Id,
                        MemberId = directHigh,
                        Role = RoomMemberRole.Member,
                        JoinedAt = nowUtc,
                        JoinedSeq = 0,
                        NotifyLevel = NotifyLevel.Default,
                    },
                    ct).ConfigureAwait(false);

                await session.CommitAsync(ct).ConfigureAwait(false);
                return (inserted, true);
            }

            using NpgsqlCommand selectCmd = new(RoomSql.GetDirectRoomByPair, session.Connection, session.Transaction);
            _ = selectCmd.Parameters.AddWithValue(organizationId.Value);
            _ = selectCmd.Parameters.AddWithValue(directLow.Value);
            _ = selectCmd.Parameters.AddWithValue(directHigh.Value);

            NpgsqlDataReader selectReader = await selectCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (selectReader.ConfigureAwait(false))
            {
                if (!await selectReader.ReadAsync(ct).ConfigureAwait(false))
                {
                    throw new InvalidOperationException("Direct room conflict occurred, but existing room could not be selected.");
                }

                RoomRecord existing = await ChatDataReaderMapper.ReadRoomAsync(selectReader, ct).ConfigureAwait(false);
                return (existing, false);
            }
        }
    }

    /// <inheritdoc />
    public async Task<RoomRecord> CreateChannelAsync(
        OrganizationId organizationId,
        RoomRecord room,
        IReadOnlyList<RoomMemberRecord> initialMembers,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(initialMembers);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            RoomRecord created;
            {
                NpgsqlBatchCommand first = session.CreateFirstCommand(RoomSql.InsertChannel);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(room.Id.Value);
                _ = first.Parameters.AddWithValue((short)room.Kind);
                _ = first.Parameters.AddWithValue((object?)room.Name ?? DBNull.Value);
                _ = first.Parameters.AddWithValue((object?)room.Topic ?? DBNull.Value);
                _ = first.Parameters.AddWithValue(room.MetadataVersion);
                _ = first.Parameters.AddWithValue(initialMembers.Count);
                _ = first.Parameters.AddWithValue((short)room.PostPolicy);
                _ = first.Parameters.AddWithValue((object?)room.ManagedSource ?? DBNull.Value);
                _ = first.Parameters.AddWithValue(room.CreatedBy.Value);
                _ = first.Parameters.AddWithValue(room.CreatedAt);

                NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        throw new InvalidOperationException("Failed to insert channel row.");
                    }

                    created = await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false);
                }
            }

            _ = await ChatSessionQueries
                .InsertRoomMembersCoreAsync(session, organizationId, created.Id, initialMembers, ct)
                .ConfigureAwait(false);

            await session.CommitAsync(ct).ConfigureAwait(false);
            return created;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PublicChannelRecord>> ListPublicChannelsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        string nameQuery,
        RoomId afterRoomId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nameQuery);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomSql.ListPublicChannels);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(callerId.Value);
            _ = first.Parameters.AddWithValue(nameQuery);
            _ = first.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Uuid,
                Value = afterRoomId.IsEmpty ? DBNull.Value : afterRoomId.Value,
            });
            _ = first.Parameters.AddWithValue((long)limit);

            List<PublicChannelRecord> channels = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    channels.Add(ChatDataReaderMapper.ReadPublicChannel(reader));
                }
            }

            return channels;
        }
    }

    /// <inheritdoc />
    public async Task<(bool Joined, int MetadataVersion, RoomInvitationId SettledInvitationId)> JoinPublicChannelAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            (long lastSeq, int metaVer, bool takesNoNewcomer)? locked = await ChatSessionQueries.LockRoomForMembershipChangeAsync(session, organizationId, roomId, ct)
                .ConfigureAwait(false);
            if (locked is null)
            {
                return (false, 0, RoomInvitationId.Empty);
            }

            // Read under the lock: a close or deletion that committed after the service looked still keeps the newcomer out.
            if (locked.Value.takesNoNewcomer)
            {
                return (false, locked.Value.metaVer, RoomInvitationId.Empty);
            }

            List<ClosedRoomInvitation> settled = [];
            List<MemberId> joined = await ChatSessionQueries.InsertRoomMembersCoreAsync(
                session,
                organizationId,
                roomId,
                [new RoomMemberRecord
                {
                    OrganizationId = organizationId,
                    RoomId = roomId,
                    MemberId = memberId,
                    Role = RoomMemberRole.Member,
                    JoinedAt = nowUtc,
                    JoinedSeq = locked.Value.lastSeq,
                    LastReadSeq = 0,
                    NotifyLevel = NotifyLevel.Default,
                }],
                ct,
                settled).ConfigureAwait(false);
            bool inserted = joined.Count > 0;

            if (inserted)
            {
                using NpgsqlCommand incCmd = new(RoomMembershipSql.IncrementRoomMemberCount, session.Connection, session.Transaction);
                _ = incCmd.Parameters.AddWithValue(organizationId.Value);
                _ = incCmd.Parameters.AddWithValue(roomId.Value);
                _ = incCmd.Parameters.AddWithValue(1);
                _ = await incCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return (inserted, locked.Value.metaVer, settled.Count > 0 ? settled[0].InvitationId : RoomInvitationId.Empty);
        }
    }

    /// <inheritdoc />
    public async Task<(IReadOnlyList<MemberId> Added, IReadOnlyList<ClosedRoomInvitation> Settled)> AddRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            (long lastSeq, int _, bool takesNoNewcomer)? locked = await ChatSessionQueries.LockRoomForMembershipChangeAsync(session, organizationId, roomId, ct)
                .ConfigureAwait(false);
            if (locked is null)
            {
                return ([], []);
            }

            if (locked.Value.takesNoNewcomer)
            {
                return ([], []);
            }

            List<RoomMemberRecord> records = new(memberIds.Count);
            for (int i = 0; i < memberIds.Count; i++)
            {
                records.Add(new RoomMemberRecord
                {
                    OrganizationId = organizationId,
                    RoomId = roomId,
                    MemberId = memberIds[i],
                    Role = RoomMemberRole.Member,
                    JoinedAt = nowUtc,
                    JoinedSeq = locked.Value.lastSeq,
                    LastReadSeq = 0,
                    NotifyLevel = NotifyLevel.Default,
                });
            }

            List<ClosedRoomInvitation> settled = [];
            List<MemberId> added = await ChatSessionQueries
                .InsertRoomMembersCoreAsync(session, organizationId, roomId, records, ct, settled)
                .ConfigureAwait(false);

            if (added.Count > 0)
            {
                using NpgsqlCommand incCmd = new(RoomMembershipSql.IncrementRoomMemberCount, session.Connection, session.Transaction);
                _ = incCmd.Parameters.AddWithValue(organizationId.Value);
                _ = incCmd.Parameters.AddWithValue(roomId.Value);
                _ = incCmd.Parameters.AddWithValue(added.Count);
                _ = await incCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return (added, settled);
        }
    }

    /// <inheritdoc />
    public Task<(bool Removed, RoomInvitationId CancelledInvitationId)> LeaveRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
        => ChatSessionQueries.RemoveRoomMemberAsync(_dataSource, organizationId, roomId, memberId, ct);
}
