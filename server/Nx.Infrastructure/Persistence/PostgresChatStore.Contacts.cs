// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence;

public sealed partial class PostgresChatStore
{
    /// <inheritdoc />
    public async Task<bool> GetAllowStrangerMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.GetAllowStrangerMessages, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return scalar is bool allowed && allowed;
        }
    }

    /// <inheritdoc />
    public async Task SetAllowStrangerMessagesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool allowStrangerMessages,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.SetAllowStrangerMessages, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            _ = cmd.Parameters.AddWithValue(allowStrangerMessages);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<bool> CanSendDirectMessageAsync(
        OrganizationId organizationId,
        MemberId senderId,
        MemberId recipientId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.CanSendDirectMessage, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(senderId.Value);
            _ = cmd.Parameters.AddWithValue(recipientId.Value);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return scalar is bool allowed && allowed;
        }
    }

    /// <inheritdoc />
    public async Task<bool> AreFriendsAsync(
        OrganizationId organizationId,
        MemberId memberA,
        MemberId memberB,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await AreFriendsCoreAsync(session, organizationId, memberA, memberB, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FriendContactRecord>> ListFriendsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.ListFriends, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);

            List<FriendContactRecord> list = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    StorageObjectId? avatarId = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                        ? null
                        : new StorageObjectId(reader.GetGuid(3));
                    list.Add(new FriendContactRecord
                    {
                        OrganizationId = organizationId,
                        MemberId = new MemberId(reader.GetGuid(0)),
                        DisplayName = reader.GetString(1),
                        Email = reader.GetString(2),
                        AvatarObjectId = avatarId,
                        FriendedAt = await reader.GetFieldValueAsync<DateTimeOffset>(4, ct).ConfigureAwait(false),
                    });
                }
            }

            return list;
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<FriendRequestRecord>> ListIncomingFriendRequestsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
        => this.ListFriendRequestsCoreAsync(organizationId, memberId, isIncoming: true, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<FriendRequestRecord>> ListOutgoingFriendRequestsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
        => this.ListFriendRequestsCoreAsync(organizationId, memberId, isIncoming: false, ct);

    /// <inheritdoc />
    public async Task<(bool Created, bool AutoAccepted, bool AlreadyFriends, FriendRequestId RequestId)> CreateOrAutoAcceptFriendRequestAsync(
        OrganizationId organizationId,
        FriendRequestId candidateRequestId,
        MemberId senderId,
        MemberId recipientId,
        string greeting,
        string source,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            if (await AreFriendsCoreAsync(session, organizationId, senderId, recipientId, ct).ConfigureAwait(false))
            {
                return (false, false, true, FriendRequestId.Empty);
            }

            FriendRequestId existingId = FriendRequestId.Empty;
            MemberId existingSender = MemberId.Empty;
            using (NpgsqlCommand findCmd = new(ChatSql.FindPendingFriendRequestBetween, session.Connection, session.Transaction))
            {
                _ = findCmd.Parameters.AddWithValue(organizationId.Value);
                _ = findCmd.Parameters.AddWithValue(senderId.Value);
                _ = findCmd.Parameters.AddWithValue(recipientId.Value);

                NpgsqlDataReader reader = await findCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        existingId = new FriendRequestId(reader.GetGuid(0));
                        existingSender = new MemberId(reader.GetGuid(1));
                    }
                }
            }

            if (!existingId.IsEmpty)
            {
                if (existingSender == recipientId)
                {
                    using (NpgsqlCommand acceptCmd = new(ChatSql.AcceptFriendRequestById, session.Connection, session.Transaction))
                    {
                        _ = acceptCmd.Parameters.AddWithValue(organizationId.Value);
                        _ = acceptCmd.Parameters.AddWithValue(existingId.Value);
                        _ = acceptCmd.Parameters.AddWithValue(senderId.Value);
                        _ = acceptCmd.Parameters.AddWithValue(nowUtc);
                        _ = await acceptCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                    }

                    using (NpgsqlCommand friendCmd = new(ChatSql.InsertFriendship, session.Connection, session.Transaction))
                    {
                        _ = friendCmd.Parameters.AddWithValue(organizationId.Value);
                        _ = friendCmd.Parameters.AddWithValue(senderId.Value);
                        _ = friendCmd.Parameters.AddWithValue(recipientId.Value);
                        _ = friendCmd.Parameters.AddWithValue(nowUtc);
                        _ = await friendCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    await session.CommitAsync(ct).ConfigureAwait(false);
                    return (false, true, false, existingId);
                }

                return (false, false, false, existingId);
            }

            using NpgsqlCommand insertCmd = new(ChatSql.InsertFriendRequest, session.Connection, session.Transaction);
            _ = insertCmd.Parameters.AddWithValue(organizationId.Value);
            _ = insertCmd.Parameters.AddWithValue(candidateRequestId.Value);
            _ = insertCmd.Parameters.AddWithValue(senderId.Value);
            _ = insertCmd.Parameters.AddWithValue(recipientId.Value);
            _ = insertCmd.Parameters.AddWithValue(greeting);
            _ = insertCmd.Parameters.AddWithValue(source);
            _ = insertCmd.Parameters.AddWithValue(nowUtc);

            int rows = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows > 0
                ? (true, false, false, candidateRequestId)
                : (false, false, false, FriendRequestId.Empty);
        }
    }

    /// <inheritdoc />
    public async Task<(bool Updated, MemberId SenderId)> RespondFriendRequestAsync(
        OrganizationId organizationId,
        FriendRequestId requestId,
        MemberId recipientId,
        bool accept,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            string sql = accept ? ChatSql.AcceptFriendRequestById : ChatSql.RejectFriendRequestById;
            using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(requestId.Value);
            _ = cmd.Parameters.AddWithValue(recipientId.Value);
            _ = cmd.Parameters.AddWithValue(nowUtc);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            if (scalar is not Guid senderGuid)
            {
                return (false, MemberId.Empty);
            }

            MemberId senderId = new(senderGuid);
            if (accept)
            {
                using NpgsqlCommand friendCmd = new(ChatSql.InsertFriendship, session.Connection, session.Transaction);
                _ = friendCmd.Parameters.AddWithValue(organizationId.Value);
                _ = friendCmd.Parameters.AddWithValue(senderId.Value);
                _ = friendCmd.Parameters.AddWithValue(recipientId.Value);
                _ = friendCmd.Parameters.AddWithValue(nowUtc);
                _ = await friendCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return (true, senderId);
        }
    }

    /// <inheritdoc />
    public async Task<(bool Cancelled, MemberId RecipientId)> CancelFriendRequestAsync(
        OrganizationId organizationId,
        FriendRequestId requestId,
        MemberId senderId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.CancelFriendRequestById, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(requestId.Value);
            _ = cmd.Parameters.AddWithValue(senderId.Value);
            _ = cmd.Parameters.AddWithValue(nowUtc);

            object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            if (scalar is not Guid recipientGuid)
            {
                return (false, MemberId.Empty);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return (true, new MemberId(recipientGuid));
        }
    }

    /// <inheritdoc />
    public async Task<bool> RemoveFriendAsync(
        OrganizationId organizationId,
        MemberId memberId,
        MemberId peerMemberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.DeleteFriendship, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            _ = cmd.Parameters.AddWithValue(peerMemberId.Value);

            int rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return rows > 0;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomInvitationRecord>> ListPendingRoomInvitationsAsync(
        OrganizationId organizationId,
        MemberId inviteeId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.ListPendingRoomInvitations, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(inviteeId.Value);

            List<RoomInvitationRecord> list = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.InsertRoomInvitation, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(candidateInvitationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(inviterId.Value);
            _ = cmd.Parameters.AddWithValue(inviteeId.Value);
            _ = cmd.Parameters.AddWithValue(nowUtc);

            int rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            short nextStatus = accept
                ? (short)FriendRequestStatus.Accepted
                : (short)FriendRequestStatus.Rejected;

            using NpgsqlCommand cmd = new(ChatSql.RespondRoomInvitation, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(invitationId.Value);
            _ = cmd.Parameters.AddWithValue(inviteeId.Value);
            _ = cmd.Parameters.AddWithValue(nextStatus);
            _ = cmd.Parameters.AddWithValue(nowUtc);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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

    private async Task<IReadOnlyList<FriendRequestRecord>> ListFriendRequestsCoreAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool isIncoming,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            string sql = isIncoming ? ChatSql.ListIncomingFriendRequests : ChatSql.ListOutgoingFriendRequests;
            using NpgsqlCommand cmd = new(sql, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);

            List<FriendRequestRecord> list = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    MemberId senderId = new(reader.GetGuid(1));
                    MemberId recipientId = new(reader.GetGuid(2));
                    StorageObjectId? avatarId = await reader.IsDBNullAsync(5, ct).ConfigureAwait(false)
                        ? null
                        : new StorageObjectId(reader.GetGuid(5));

                    list.Add(new FriendRequestRecord
                    {
                        OrganizationId = organizationId,
                        Id = new FriendRequestId(reader.GetGuid(0)),
                        SenderId = senderId,
                        RecipientId = recipientId,
                        PeerMemberId = isIncoming ? senderId : recipientId,
                        PeerDisplayName = reader.GetString(3),
                        PeerEmail = reader.GetString(4),
                        PeerAvatarObjectId = avatarId,
                        Greeting = reader.GetString(6),
                        Source = reader.GetString(7),
                        Status = (FriendRequestStatus)reader.GetInt16(8),
                        CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false),
                    });
                }
            }

            return list;
        }
    }

    private static async Task<bool> AreFriendsCoreAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MemberId memberA,
        MemberId memberB,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(ChatSql.AreFriends, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(memberA.Value);
        _ = cmd.Parameters.AddWithValue(memberB.Value);

        object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return scalar is bool areFriends && areFriends;
    }
}
