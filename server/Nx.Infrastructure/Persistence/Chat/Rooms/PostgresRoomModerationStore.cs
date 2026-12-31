// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Chat.Rooms;

/// <summary>
/// PostgreSQL implementation of <see cref="IRoomModerationStore"/>.
/// </summary>
public sealed class PostgresRoomModerationStore : IRoomModerationStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRoomModerationStore"/>.</summary>
    public PostgresRoomModerationStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomMemberSummaryRecord>> ListRoomMemberSummariesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomModerationSql.ListRoomMemberSummaries);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);

            List<RoomMemberSummaryRecord> result = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    Guid? avatarGuid = await reader.ReadNullableGuidAsync(3, ct).ConfigureAwait(false);
                    DateTimeOffset joinedAt = await reader.GetFieldValueAsync<DateTimeOffset>(4, ct).ConfigureAwait(false);

                    result.Add(new RoomMemberSummaryRecord
                    {
                        MemberId = new MemberId(reader.GetGuid(0)),
                        DisplayName = reader.GetString(1),
                        Role = (RoomMemberRole)reader.GetInt16(2),
                        AvatarObjectId = avatarGuid is { } av ? new StorageObjectId(av) : null,
                        JoinedAt = joinedAt,
                    });
                }
            }

            return result;
        }
    }

    /// <inheritdoc />
    public Task<(bool Removed, RoomInvitationId CancelledInvitationId)> RemoveRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId targetMemberId,
        CancellationToken ct = default)
        => ChatSessionQueries.RemoveRoomMemberAsync(_dataSource, organizationId, roomId, targetMemberId, ct);

    /// <inheritdoc />
    public async Task<bool> SetRoomMemberRoleAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomModerationSql.UpdateRoomMemberRole);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(targetMemberId.Value);
            _ = first.Parameters.AddWithValue((short)role);

            object? scalar = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, RoomRecord? Room)> UpdateRoomProfileAsync(
        OrganizationId organizationId,
        RoomId roomId,
        string name,
        string? topic,
        StorageObjectId? avatarObjectId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            if (avatarObjectId is { } chosen)
            {
                Guid? current;
                using (NpgsqlCommand read = new(RoomModerationSql.LockRoomPicture, session.Connection, session.Transaction))
                {
                    _ = read.Parameters.AddWithValue(organizationId.Value);
                    _ = read.Parameters.AddWithValue(roomId.Value);
                    NpgsqlDataReader row = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (row.ConfigureAwait(false))
                    {
                        if (!await row.ReadAsync(ct).ConfigureAwait(false))
                        {
                            return (OpStatus.NotFound, null);
                        }

                        current = await row.ReadNullableGuidAsync(0, ct).ConfigureAwait(false);
                    }
                }

                if (chosen.Value != current)
                {
                    using NpgsqlCommand check = new(RoomModerationSql.LockCommittedRoomPicture, session.Connection, session.Transaction);
                    _ = check.Parameters.AddWithValue(organizationId.Value);
                    _ = check.Parameters.AddWithValue(chosen.Value);
                    if (await check.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                    {
                        return (OpStatus.Invalid, null);
                    }
                }
            }

            using NpgsqlCommand update = new(RoomModerationSql.UpdateRoomProfile, session.Connection, session.Transaction);
            _ = update.Parameters.AddWithValue(organizationId.Value);
            _ = update.Parameters.AddWithValue(roomId.Value);
            _ = update.Parameters.AddWithValue(name);
            _ = update.Parameters.AddWithValue((object?)topic ?? DBNull.Value);
            _ = update.Parameters.AddWithValue(avatarObjectId is { } av ? av.Value : DBNull.Value);

            RoomRecord? updated = null;
            NpgsqlDataReader reader = await update.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    updated = await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return updated is null ? (OpStatus.NotFound, null) : (OpStatus.Ok, updated);
        }
    }

    /// <inheritdoc />
    public async Task<RoomRecord?> UpdateRoomManagementAsync(
        OrganizationId organizationId,
        RoomId roomId,
        RoomMemberPermissions memberPermissions,
        bool highlightAdminMessages,
        bool allowNewMemberHistory,
        int disappearingSeconds,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomModerationSql.UpdateRoomManagement);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue((int)memberPermissions);
            _ = first.Parameters.AddWithValue(highlightAdminMessages);
            _ = first.Parameters.AddWithValue(allowNewMemberHistory);
            _ = first.Parameters.AddWithValue(disappearingSeconds);
            _ = first.Parameters.AddWithValue((short)ChatDomainPolicy.DerivePostPolicy(memberPermissions));

            RoomRecord? updated = null;
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    updated = await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return updated;
        }
    }

    /// <inheritdoc />
    public async Task<RoomRecord?> SetRoomSharingBlockedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        bool isBlocked,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomModerationSql.SetRoomSharingBlocked);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(isBlocked);

            RoomRecord? updated = null;
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    updated = await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return updated;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemberId>> DeleteRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        DateTimeOffset archivedAtUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            IReadOnlyList<RoomMemberRecord> members = await ChatSessionQueries.ListRoomMembersCoreAsync(session, organizationId, roomId, ct)
                .ConfigureAwait(false);

            using NpgsqlCommand cmd = new(RoomModerationSql.ArchiveRoom, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(archivedAtUtc);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            if (scalar is null)
            {
                return [];
            }

            await AuditAsync(session, organizationId, actorId, AuditAction.RoomDeleted, roomId, archivedAtUtc, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            List<MemberId> memberIds = new(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                memberIds.Add(members[i].MemberId);
            }

            return memberIds;
        }
    }

    /// <inheritdoc />
    public async Task<ClearedForEveryone> ClearHistoryForEveryoneAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        OrganizationRole actorRole,
        long upToRoomSeq,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // The room row first: a send, an add, a role change and another clear wait here, so what is read below stays true.
            RoomRecord? room = await ReadRoomForUpdateAsync(session, organizationId, roomId, ct).ConfigureAwait(false);
            if (room is null || room.ArchivedAt is not null)
            {
                return new ClearedForEveryone(OpStatus.NotFound, [], null);
            }

            RoomMemberRecord? actor = await ReadMemberAsync(session, organizationId, roomId, actorId, ct).ConfigureAwait(false);
            OpStatus allowed = RoomAuthorizer.ResolveClearHistoryForEveryone(actorRole, room, actor, upToRoomSeq);
            if (allowed != OpStatus.Ok)
            {
                return new ClearedForEveryone(allowed, [], null);
            }

            // Then the members, in id order, as every writer of several member rows does. The update is its own statement, so it
            // counts a mention whose send committed while this one waited.
            List<MemberId> members = await LockMembersAsync(session, organizationId, roomId, ct).ConfigureAwait(false);
            int recorded = await ExecuteAsync(session, RoomModerationSql.RecordClearForEveryone, organizationId, roomId, upToRoomSeq, ct)
                .ConfigureAwait(false);
            int membersRaised = await ExecuteAsync(session, RoomModerationSql.ClearEveryMember, organizationId, roomId, upToRoomSeq, ct)
                .ConfigureAwait(false);
            if (recorded == 0 && membersRaised == 0)
            {
                return new ClearedForEveryone(OpStatus.Ok, [], null);
            }

            MessageRecord message = await RoomSystemEventAppender.AppendAsync(
                session, organizationId, roomId, actorId, RoomSystemEventCodes.HistoryCleared, nowUtc, ct).ConfigureAwait(false);
            await AuditAsync(session, organizationId, actorId, AuditAction.RoomHistoryClearedForEveryone, roomId, nowUtc, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new ClearedForEveryone(OpStatus.Ok, members, message);
        }
    }

    private static async Task<RoomRecord?> ReadRoomForUpdateAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoomAdministrationSql.LockRoom, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false)
                : null;
        }
    }

    private static async Task<RoomMemberRecord?> ReadMemberAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoomMembershipSql.GetRoomMember, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = cmd.Parameters.AddWithValue(memberId.Value);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? await ChatDataReaderMapper.ReadRoomMemberAsync(reader, ct).ConfigureAwait(false)
                : null;
        }
    }

    private static async Task<List<MemberId>> LockMembersAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoomModerationSql.LockEveryMember, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);

        List<MemberId> members = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                members.Add(new MemberId(reader.GetGuid(0)));
            }
        }

        return members;
    }

    private static async Task<int> ExecuteAsync(
        OrganizationDbSession session,
        string sql,
        OrganizationId organizationId,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = cmd.Parameters.AddWithValue(upToRoomSeq);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static Task AuditAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MemberId actorId,
        AuditAction action,
        RoomId roomId,
        DateTimeOffset nowUtc,
        CancellationToken ct)
        => AuditLogWriter.InsertAuditLogAsync(
            session,
            organizationId,
            AuditLogEntry.Create(organizationId, actorId, action, nowUtc, targetKind: AuditTargetKind.Room, targetId: roomId.Value),
            ct);
}
