// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence;

public sealed partial class PostgresChatStore
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomMemberSummaryRecord>> ListRoomMemberSummariesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.ListRoomMemberSummaries, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);

            List<RoomMemberSummaryRecord> result = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
    public Task<bool> RemoveRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId targetMemberId,
        CancellationToken ct = default)
        => this.LeaveRoomAsync(organizationId, roomId, targetMemberId, ct);

    /// <inheritdoc />
    public async Task<bool> SetRoomMemberRoleAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId targetMemberId,
        RoomMemberRole role,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.UpdateRoomMemberRole, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(targetMemberId.Value);
            _ = cmd.Parameters.AddWithValue((short)role);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }

    /// <inheritdoc />
    public async Task<RoomRecord?> UpdateRoomProfileAsync(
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
            using NpgsqlCommand cmd = new(ChatSql.UpdateRoomProfile, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(name);
            _ = cmd.Parameters.AddWithValue((object?)topic ?? DBNull.Value);
            _ = cmd.Parameters.AddWithValue(avatarObjectId is { } av ? av.Value : DBNull.Value);

            RoomRecord? updated = null;
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.UpdateRoomManagement, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue((int)memberPermissions);
            _ = cmd.Parameters.AddWithValue(highlightAdminMessages);
            _ = cmd.Parameters.AddWithValue(allowNewMemberHistory);
            _ = cmd.Parameters.AddWithValue(disappearingSeconds);
            _ = cmd.Parameters.AddWithValue((short)ChatDomainPolicy.DerivePostPolicy(memberPermissions));

            RoomRecord? updated = null;
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
        DateTimeOffset archivedAtUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            IReadOnlyList<RoomMemberRecord> members = await ListRoomMembersCoreAsync(session, organizationId, roomId, ct)
                .ConfigureAwait(false);

            using NpgsqlCommand cmd = new(ChatSql.ArchiveRoom, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(archivedAtUtc);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            if (scalar is null)
            {
                return [];
            }

            List<MemberId> memberIds = new(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                memberIds.Add(members[i].MemberId);
            }

            return memberIds;
        }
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.UpdateRoomPreference, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            _ = cmd.Parameters.AddWithValue(isPinned);
            _ = cmd.Parameters.AddWithValue((object?)pinnedAtUtc ?? DBNull.Value);
            _ = cmd.Parameters.AddWithValue((object?)mutedUntilUtc ?? DBNull.Value);
            _ = cmd.Parameters.AddWithValue(isHidden);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }

    /// <inheritdoc />
    public async Task<bool> ClearRoomHistoryAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.ClearRoomHistory, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            _ = cmd.Parameters.AddWithValue(upToRoomSeq);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }

    /// <inheritdoc />
    public async Task<MessageRecord?> SetMessagePinnedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        bool isPinned,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long allocatedModSeq;
            using (NpgsqlCommand seqCmd = new(ChatSql.AllocateNextRoomSeq, session.Connection, session.Transaction))
            {
                _ = seqCmd.Parameters.AddWithValue(organizationId.Value);
                _ = seqCmd.Parameters.AddWithValue(roomId.Value);
                object? scalar = await seqCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (scalar is not long seqVal)
                {
                    return null;
                }

                allocatedModSeq = seqVal;
            }

            using NpgsqlCommand cmd = new(ChatSql.SetMessagePinned, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(messageId.Value);
            _ = cmd.Parameters.AddWithValue(isPinned ? nowUtc : DBNull.Value);
            _ = cmd.Parameters.AddWithValue(isPinned ? actorId.Value : DBNull.Value);
            _ = cmd.Parameters.AddWithValue(allocatedModSeq);

            MessageRecord? updated = null;
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    updated = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return updated;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MessageRecord>> SearchRoomMessagesAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        string? query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.SearchRoomMessages, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            _ = cmd.Parameters.AddWithValue((query ?? string.Empty).Trim());
            _ = cmd.Parameters.Add(new NpgsqlParameter<Guid?> { NpgsqlDbType = NpgsqlDbType.Uuid, Value = senderMemberId is { } s ? s.Value : null });
            _ = cmd.Parameters.Add(new NpgsqlParameter<DateTimeOffset?> { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = fromUtc });
            _ = cmd.Parameters.Add(new NpgsqlParameter<DateTimeOffset?> { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = toUtc });
            _ = cmd.Parameters.AddWithValue(Math.Clamp(limit, 1, ChatDomainPolicy.MaxSearchLimit));

            List<MessageRecord> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    rows.Add(await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return await AttachMentionsAsync(session, organizationId, roomId, rows, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomSummaryRecord>> ListMutualGroupsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        MemberId peerId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.ListMutualGroups, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(callerId.Value);
            _ = cmd.Parameters.AddWithValue(peerId.Value);

            List<RoomSummaryRecord> rooms = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomBoardItemRecord>> ListRoomBoardItemsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.ListRoomBoardItems, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);

            List<RoomBoardItemRecord> items = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
    public async Task<RoomBoardItemRecord?> UpsertRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomBoardItemRecord item,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.UpsertRoomBoardItem, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(item.Id.Value);
            _ = cmd.Parameters.AddWithValue(item.RoomId.Value);
            _ = cmd.Parameters.AddWithValue(item.AuthorId.Value);
            _ = cmd.Parameters.AddWithValue((short)item.Kind);
            _ = cmd.Parameters.AddWithValue(item.Title);
            _ = cmd.Parameters.AddWithValue(item.Content);
            _ = cmd.Parameters.AddWithValue((object?)item.DueAt ?? DBNull.Value);
            _ = cmd.Parameters.AddWithValue(item.IsPinned);
            _ = cmd.Parameters.AddWithValue(item.CreatedAt);
            _ = cmd.Parameters.AddWithValue(item.UpdatedAt);

            RoomBoardItemRecord? saved = null;
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    saved = await ChatDataReaderMapper.ReadBoardItemAsync(reader, item.AuthorName, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return saved;
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteRoomBoardItemAsync(
        OrganizationId organizationId,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.DeleteRoomBoardItem, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(itemId.Value);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return scalar is not null;
        }
    }
}
