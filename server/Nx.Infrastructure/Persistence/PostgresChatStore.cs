// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// PostgreSQL implementation of <see cref="IChatStore"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed class PostgresChatStore : IChatStore
{
    private const string UniqueViolationSqlState = "23505";
    private const string MessageIdemConstraintName = "ux_message_idem";

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresChatStore"/>.</summary>
    public PostgresChatStore(NpgsqlDataSource dataSource)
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.GetRoom, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return await ReadRoomAsync(reader, ct).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task<RoomMemberRecord?> GetRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await GetRoomMemberCoreAsync(session, organizationId, roomId, memberId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomMemberRecord>> ListRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await ListRoomMembersCoreAsync(session, organizationId, roomId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomId>> ListMemberRoomIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.ListMemberRoomIds, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);

            List<RoomId> roomIds = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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
        MemberId peerId,
        MemberId directLow,
        MemberId directHigh,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            RoomRecord? inserted = null;
            using (NpgsqlCommand insertCmd = new(ChatSql.TryInsertDirectRoom, session.Connection, session.Transaction))
            {
                _ = insertCmd.Parameters.AddWithValue(organizationId.Value);
                _ = insertCmd.Parameters.AddWithValue(candidateRoomId.Value);
                _ = insertCmd.Parameters.AddWithValue(directLow.Value);
                _ = insertCmd.Parameters.AddWithValue(directHigh.Value);
                _ = insertCmd.Parameters.AddWithValue(callerId.Value);
                _ = insertCmd.Parameters.AddWithValue(nowUtc);

                NpgsqlDataReader reader = await insertCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        inserted = await ReadRoomAsync(reader, ct).ConfigureAwait(false);
                    }
                }
            }

            if (inserted is not null)
            {
                _ = await InsertRoomMemberCoreAsync(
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

                _ = await InsertRoomMemberCoreAsync(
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

            using NpgsqlCommand selectCmd = new(ChatSql.GetDirectRoomByPair, session.Connection, session.Transaction);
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

                RoomRecord existing = await ReadRoomAsync(selectReader, ct).ConfigureAwait(false);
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            RoomRecord created;
            using (NpgsqlCommand cmd = new(ChatSql.InsertChannel, session.Connection, session.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(room.Id.Value);
                _ = cmd.Parameters.AddWithValue((short)room.Kind);
                _ = cmd.Parameters.AddWithValue((object?)room.Name ?? DBNull.Value);
                _ = cmd.Parameters.AddWithValue((object?)room.Topic ?? DBNull.Value);
                _ = cmd.Parameters.AddWithValue(room.MetadataVersion);
                _ = cmd.Parameters.AddWithValue(initialMembers.Count);
                _ = cmd.Parameters.AddWithValue((short)room.PostPolicy);
                _ = cmd.Parameters.AddWithValue((object?)room.ManagedSource ?? DBNull.Value);
                _ = cmd.Parameters.AddWithValue(room.CreatedBy.Value);
                _ = cmd.Parameters.AddWithValue(room.CreatedAt);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        throw new InvalidOperationException("Failed to insert channel row.");
                    }

                    created = await ReadRoomAsync(reader, ct).ConfigureAwait(false);
                }
            }

            for (int i = 0; i < initialMembers.Count; i++)
            {
                _ = await InsertRoomMemberCoreAsync(session, initialMembers[i], ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return created;
        }
    }

    /// <inheritdoc />
    public async Task<(bool Joined, int MetadataVersion)> JoinPublicChannelAsync(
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
            (long lastSeq, int metaVer)? locked = await LockRoomForMembershipChangeAsync(session, organizationId, roomId, ct)
                .ConfigureAwait(false);
            if (locked is null)
            {
                return (false, 0);
            }

            bool inserted = await InsertRoomMemberCoreAsync(
                session,
                new RoomMemberRecord
                {
                    OrganizationId = organizationId,
                    RoomId = roomId,
                    MemberId = memberId,
                    Role = RoomMemberRole.Member,
                    JoinedAt = nowUtc,
                    JoinedSeq = locked.Value.lastSeq,
                    LastReadSeq = 0,
                    NotifyLevel = NotifyLevel.Default,
                },
                ct).ConfigureAwait(false);

            if (inserted)
            {
                using NpgsqlCommand incCmd = new(ChatSql.IncrementRoomMemberCount, session.Connection, session.Transaction);
                _ = incCmd.Parameters.AddWithValue(organizationId.Value);
                _ = incCmd.Parameters.AddWithValue(roomId.Value);
                _ = incCmd.Parameters.AddWithValue(1);
                _ = await incCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return (inserted, locked.Value.metaVer);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MemberId>> AddRoomMembersAsync(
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
            (long lastSeq, int _)? locked = await LockRoomForMembershipChangeAsync(session, organizationId, roomId, ct)
                .ConfigureAwait(false);
            if (locked is null)
            {
                return [];
            }

            List<MemberId> added = [];
            for (int i = 0; i < memberIds.Count; i++)
            {
                MemberId memberId = memberIds[i];
                bool inserted = await InsertRoomMemberCoreAsync(
                    session,
                    new RoomMemberRecord
                    {
                        OrganizationId = organizationId,
                        RoomId = roomId,
                        MemberId = memberId,
                        Role = RoomMemberRole.Member,
                        JoinedAt = nowUtc,
                        JoinedSeq = locked.Value.lastSeq,
                        LastReadSeq = 0,
                        NotifyLevel = NotifyLevel.Default,
                    },
                    ct).ConfigureAwait(false);

                if (inserted)
                {
                    added.Add(memberId);
                }
            }

            if (added.Count > 0)
            {
                using NpgsqlCommand incCmd = new(ChatSql.IncrementRoomMemberCount, session.Connection, session.Transaction);
                _ = incCmd.Parameters.AddWithValue(organizationId.Value);
                _ = incCmd.Parameters.AddWithValue(roomId.Value);
                _ = incCmd.Parameters.AddWithValue(added.Count);
                _ = await incCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return added;
        }
    }

    /// <inheritdoc />
    public async Task<bool> LeaveRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            _ = await LockRoomForMembershipChangeAsync(session, organizationId, roomId, ct).ConfigureAwait(false);

            bool deleted;
            using (NpgsqlCommand delCmd = new(ChatSql.DeleteRoomMember, session.Connection, session.Transaction))
            {
                _ = delCmd.Parameters.AddWithValue(organizationId.Value);
                _ = delCmd.Parameters.AddWithValue(roomId.Value);
                _ = delCmd.Parameters.AddWithValue(memberId.Value);

                object? result = await delCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                deleted = result is not null;
            }

            if (deleted)
            {
                using NpgsqlCommand decCmd = new(ChatSql.DecrementRoomMemberCount, session.Connection, session.Transaction);
                _ = decCmd.Parameters.AddWithValue(organizationId.Value);
                _ = decCmd.Parameters.AddWithValue(roomId.Value);
                _ = await decCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return deleted;
        }
    }

    /// <inheritdoc />
    public async Task<ChatStoreAppendResult> AppendMessageAsync(
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        Func<Guid> outboxIdFactory,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(outboxIdFactory);

        try
        {
            OrganizationDbSession session = await OrganizationDbSession
                .OpenAsync(_dataSource, organizationId, ct)
                .ConfigureAwait(false);
            await using (session.ConfigureAwait(false))
            {
                if (request.ClientMessageId is { } clientMsgId)
                {
                    MessageRecord? existing = await FindMessageByIdempotencyCoreAsync(
                        session,
                        organizationId,
                        request.SenderId,
                        clientMsgId,
                        ct).ConfigureAwait(false);
                    if (existing is not null)
                    {
                        return new ChatStoreAppendResult
                        {
                            Status = ChatStoreAppendStatus.Duplicate,
                            Message = existing,
                        };
                    }
                }

                RoomKind roomKind;
                RoomPostPolicy postPolicy;
                DateTimeOffset? archivedAt;

                using (NpgsqlCommand lockCmd = new(ChatSql.LockRoomForSend, session.Connection, session.Transaction))
                {
                    _ = lockCmd.Parameters.AddWithValue(organizationId.Value);
                    _ = lockCmd.Parameters.AddWithValue(request.RoomId.Value);

                    NpgsqlDataReader reader = await lockCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                        {
                            return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.RoomNotFound };
                        }

                        roomKind = (RoomKind)reader.GetInt16(0);
                        postPolicy = (RoomPostPolicy)reader.GetInt16(2);
                        archivedAt = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                            ? null
                            : await reader.GetFieldValueAsync<DateTimeOffset>(3, ct).ConfigureAwait(false);
                    }
                }

                if (archivedAt is not null)
                {
                    return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.RoomArchived };
                }

                RoomMemberRecord? senderMembership = await GetRoomMemberCoreAsync(
                    session,
                    organizationId,
                    request.RoomId,
                    request.SenderId,
                    ct).ConfigureAwait(false);

                if (senderMembership is null)
                {
                    return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.NotMember };
                }

                if (postPolicy == RoomPostPolicy.ModeratorsOnly
                    && senderMembership.Role == RoomMemberRole.Member)
                {
                    return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.PostForbidden };
                }

                MemberId? replyTargetSenderId = null;
                if (request.ReplyToMessageId is { } replyToId)
                {
                    using NpgsqlCommand replyCmd = new(ChatSql.GetMessageSenderForReply, session.Connection, session.Transaction);
                    _ = replyCmd.Parameters.AddWithValue(organizationId.Value);
                    _ = replyCmd.Parameters.AddWithValue(request.RoomId.Value);
                    _ = replyCmd.Parameters.AddWithValue(replyToId.Value);

                    object? scalar = await replyCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                    if (scalar is not Guid targetSenderGuid)
                    {
                        return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.InvalidReplyTarget };
                    }

                    replyTargetSenderId = new MemberId(targetSenderGuid);
                }

                long assignedSeq;
                using (NpgsqlCommand seqCmd = new(ChatSql.AllocateNextRoomSeq, session.Connection, session.Transaction))
                {
                    _ = seqCmd.Parameters.AddWithValue(organizationId.Value);
                    _ = seqCmd.Parameters.AddWithValue(request.RoomId.Value);

                    object? scalar = await seqCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                    assignedSeq = scalar is long seqValue
                        ? seqValue
                        : throw new InvalidOperationException("Failed to allocate room sequence.");
                }

                using (NpgsqlCommand insertCmd = new(ChatSql.InsertMessage, session.Connection, session.Transaction))
                {
                    _ = insertCmd.Parameters.AddWithValue(organizationId.Value);
                    _ = insertCmd.Parameters.AddWithValue(request.CandidateMessageId.Value);
                    _ = insertCmd.Parameters.AddWithValue(request.RoomId.Value);
                    _ = insertCmd.Parameters.AddWithValue(assignedSeq);
                    _ = insertCmd.Parameters.AddWithValue(request.SenderId.Value);
                    _ = insertCmd.Parameters.AddWithValue((object?)request.ClientMessageId ?? DBNull.Value);
                    _ = insertCmd.Parameters.AddWithValue((short)request.Kind);
                    _ = insertCmd.Parameters.AddWithValue(
                        request.ReplyToMessageId is { } rId ? rId.Value : DBNull.Value);
                    _ = insertCmd.Parameters.AddWithValue(request.Body);
                    _ = insertCmd.Parameters.AddWithValue(request.MentionAll);
                    _ = insertCmd.Parameters.AddWithValue(request.NowUtc);
                    _ = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                IReadOnlyList<RoomMemberRecord> members = await ListRoomMembersCoreAsync(
                    session,
                    organizationId,
                    request.RoomId,
                    ct).ConfigureAwait(false);

                Dictionary<MemberId, RoomMemberRecord> memberMap = new(members.Count);
                for (int i = 0; i < members.Count; i++)
                {
                    memberMap[members[i].MemberId] = members[i];
                }

                List<MemberId> appliedMentions = [];
                HashSet<MemberId> mentionedSet = [];
                for (int i = 0; i < request.MentionIds.Count; i++)
                {
                    MemberId mentionedId = request.MentionIds[i];
                    if (mentionedId == request.SenderId || !memberMap.ContainsKey(mentionedId))
                    {
                        continue;
                    }

                    if (!mentionedSet.Add(mentionedId))
                    {
                        continue;
                    }

                    appliedMentions.Add(mentionedId);

                    using (NpgsqlCommand mentionCmd = new(ChatSql.InsertMessageMention, session.Connection, session.Transaction))
                    {
                        _ = mentionCmd.Parameters.AddWithValue(organizationId.Value);
                        _ = mentionCmd.Parameters.AddWithValue(request.RoomId.Value);
                        _ = mentionCmd.Parameters.AddWithValue(assignedSeq);
                        _ = mentionCmd.Parameters.AddWithValue(mentionedId.Value);
                        _ = mentionCmd.Parameters.AddWithValue(request.NowUtc);
                        _ = await mentionCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    using NpgsqlCommand incMentionCmd = new(ChatSql.IncrementMemberMentionCount, session.Connection, session.Transaction);
                    _ = incMentionCmd.Parameters.AddWithValue(organizationId.Value);
                    _ = incMentionCmd.Parameters.AddWithValue(request.RoomId.Value);
                    _ = incMentionCmd.Parameters.AddWithValue(mentionedId.Value);
                    _ = await incMentionCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                for (int i = 0; i < members.Count; i++)
                {
                    RoomMemberRecord recipient = members[i];
                    if (recipient.MemberId == request.SenderId)
                    {
                        continue;
                    }

                    if (recipient.MutedUntil is { } mutedUntil && mutedUntil > request.NowUtc)
                    {
                        continue;
                    }

                    NotificationReason? reason = EvaluateNotificationReason(
                        roomKind,
                        recipient,
                        mentionedSet.Contains(recipient.MemberId),
                        request.MentionAll,
                        replyTargetSenderId == recipient.MemberId);

                    if (reason is null)
                    {
                        continue;
                    }

                    using NpgsqlCommand outboxCmd = new(ChatSql.InsertNotificationOutbox, session.Connection, session.Transaction);
                    _ = outboxCmd.Parameters.AddWithValue(organizationId.Value);
                    _ = outboxCmd.Parameters.AddWithValue(outboxIdFactory());
                    _ = outboxCmd.Parameters.AddWithValue(recipient.MemberId.Value);
                    _ = outboxCmd.Parameters.AddWithValue(request.RoomId.Value);
                    _ = outboxCmd.Parameters.AddWithValue(assignedSeq);
                    _ = outboxCmd.Parameters.AddWithValue((short)reason.Value);
                    _ = outboxCmd.Parameters.AddWithValue(request.NowUtc);
                    _ = await outboxCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await session.CommitAsync(ct).ConfigureAwait(false);

                return new ChatStoreAppendResult
                {
                    Status = ChatStoreAppendStatus.Appended,
                    Message = new MessageRecord
                    {
                        OrganizationId = organizationId,
                        Id = request.CandidateMessageId,
                        RoomId = request.RoomId,
                        RoomSeq = assignedSeq,
                        ModSeq = assignedSeq,
                        SenderId = request.SenderId,
                        ClientMessageId = request.ClientMessageId,
                        Kind = request.Kind,
                        ReplyToMessageId = request.ReplyToMessageId,
                        Body = request.Body,
                        MentionIds = appliedMentions,
                        MentionAll = request.MentionAll,
                        CreatedAt = request.NowUtc,
                    },
                };
            }
        }
        catch (PostgresException ex)
            when (ex.SqlState == UniqueViolationSqlState
                && string.Equals(ex.ConstraintName, MessageIdemConstraintName, StringComparison.Ordinal)
                && request.ClientMessageId is { } clientMsgId)
        {
            OrganizationDbSession retrySession = await OrganizationDbSession
                .OpenAsync(_dataSource, organizationId, ct)
                .ConfigureAwait(false);
            await using (retrySession.ConfigureAwait(false))
            {
                MessageRecord? existing = await FindMessageByIdempotencyCoreAsync(
                    retrySession,
                    organizationId,
                    request.SenderId,
                    clientMsgId,
                    ct).ConfigureAwait(false);
                if (existing is not null)
                {
                    return new ChatStoreAppendResult
                    {
                        Status = ChatStoreAppendStatus.Duplicate,
                        Message = existing,
                    };
                }
            }

            throw;
        }
    }

    /// <inheritdoc />
    public async Task<(long LastReadSeq, int MentionCount)?> MarkRoomReadAsync(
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
            using NpgsqlCommand cmd = new(ChatSql.MarkRoomRead, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            _ = cmd.Parameters.AddWithValue(upToRoomSeq);

            (long LastReadSeq, int MentionCount)? result = null;
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    result = (reader.GetInt64(0), reader.GetInt32(1));
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return result;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoomSummaryRecord>> SyncRoomsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.SyncRooms, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);

            List<RoomSummaryRecord> summaries = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    MemberId? peerId = await reader.IsDBNullAsync(4, ct).ConfigureAwait(false)
                        ? null
                        : new MemberId(reader.GetGuid(4));

                    summaries.Add(new RoomSummaryRecord
                    {
                        RoomId = new RoomId(reader.GetGuid(0)),
                        Kind = (RoomKind)reader.GetInt16(1),
                        Name = reader.GetString(2),
                        Topic = reader.GetString(3),
                        PeerMemberId = peerId,
                        LastSeq = reader.GetInt64(5),
                        MetadataVersion = reader.GetInt32(6),
                        MemberCount = reader.GetInt32(7),
                        MyRole = (RoomMemberRole)reader.GetInt16(8),
                        LastReadSeq = reader.GetInt64(9),
                        MentionCount = reader.GetInt32(10),
                        UnreadCountCapped = reader.GetInt32(11),
                        AllMentionCountCapped = reader.GetInt32(12),
                    });
                }
            }

            return summaries;
        }
    }

    /// <inheritdoc />
    public async Task<(long HeadSeq, bool Limited, IReadOnlyList<MessageRecord> Messages)> SyncRoomDeltaAsync(
        OrganizationId organizationId,
        RoomId roomId,
        long sinceModSeq,
        int limit,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long headSeq;
            using (NpgsqlCommand headCmd = new(ChatSql.GetRoomHeadSeq, session.Connection, session.Transaction))
            {
                _ = headCmd.Parameters.AddWithValue(organizationId.Value);
                _ = headCmd.Parameters.AddWithValue(roomId.Value);
                object? scalar = await headCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                headSeq = scalar is long value ? value : 0L;
            }

            List<MessageRecord> delta = [];
            using (NpgsqlCommand deltaCmd = new(ChatSql.SyncRoomDelta, session.Connection, session.Transaction))
            {
                _ = deltaCmd.Parameters.AddWithValue(organizationId.Value);
                _ = deltaCmd.Parameters.AddWithValue(roomId.Value);
                _ = deltaCmd.Parameters.AddWithValue(sinceModSeq);
                _ = deltaCmd.Parameters.AddWithValue(limit + 1);

                NpgsqlDataReader reader = await deltaCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        delta.Add(await ReadMessageRowAsync(reader, ct).ConfigureAwait(false));
                    }
                }
            }

            bool limited = delta.Count > limit;
            List<MessageRecord> page;
            if (limited)
            {
                page = [];
                using NpgsqlCommand newestCmd = new(ChatSql.GetNewestRoomMessages, session.Connection, session.Transaction);
                _ = newestCmd.Parameters.AddWithValue(organizationId.Value);
                _ = newestCmd.Parameters.AddWithValue(roomId.Value);
                _ = newestCmd.Parameters.AddWithValue(limit);

                NpgsqlDataReader reader = await newestCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        page.Add(await ReadMessageRowAsync(reader, ct).ConfigureAwait(false));
                    }
                }

                page.Reverse();
            }
            else
            {
                page = delta;
            }

            IReadOnlyList<MessageRecord> hydrated = await AttachMentionsAsync(session, organizationId, roomId, page, ct)
                .ConfigureAwait(false);

            return (headSeq, limited, hydrated);
        }
    }

    /// <inheritdoc />
    public async Task<(bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryBeforeAsync(
        OrganizationId organizationId,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            List<MessageRecord> rows = [];
            using (NpgsqlCommand cmd = new(ChatSql.GetRoomHistoryBefore, session.Connection, session.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(roomId.Value);
                _ = cmd.Parameters.AddWithValue(beforeRoomSeq);
                _ = cmd.Parameters.AddWithValue(limit + 1);

                NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        rows.Add(await ReadMessageRowAsync(reader, ct).ConfigureAwait(false));
                    }
                }
            }

            bool hasMore = rows.Count > limit;
            if (hasMore)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            rows.Reverse();

            IReadOnlyList<MessageRecord> hydrated = await AttachMentionsAsync(session, organizationId, roomId, rows, ct)
                .ConfigureAwait(false);

            return (hasMore, hydrated);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<NotificationOutboxEntry>> ListNotificationOutboxAsync(
        OrganizationId organizationId,
        int limit,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.ListNotificationOutbox, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(Math.Clamp(limit, 1, 500));

            List<NotificationOutboxEntry> entries = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    entries.Add(new NotificationOutboxEntry
                    {
                        OrganizationId = new OrganizationId(reader.GetGuid(0)),
                        Id = reader.GetGuid(1),
                        MemberId = new MemberId(reader.GetGuid(2)),
                        RoomId = new RoomId(reader.GetGuid(3)),
                        RoomSeq = reader.GetInt64(4),
                        Reason = (NotificationReason)reader.GetInt16(5),
                        Attempts = reader.GetInt16(6),
                        DueAt = await reader.GetFieldValueAsync<DateTimeOffset>(7, ct).ConfigureAwait(false),
                    });
                }
            }

            return entries;
        }
    }

    private static NotificationReason? EvaluateNotificationReason(
        RoomKind roomKind,
        RoomMemberRecord recipient,
        bool isDirectMention,
        bool isMentionAll,
        bool isQuoteReply)
    {
        NotifyLevel effectiveLevel = recipient.NotifyLevel == NotifyLevel.Default
            ? (roomKind is RoomKind.Direct or RoomKind.PrivateChannel ? NotifyLevel.All : NotifyLevel.Mentions)
            : recipient.NotifyLevel;

        if (effectiveLevel == NotifyLevel.None)
        {
            return isDirectMention ? NotificationReason.DirectMention : null;
        }

        if (isDirectMention)
        {
            return NotificationReason.DirectMention;
        }

        if (isQuoteReply)
        {
            return NotificationReason.QuoteReply;
        }

        if (isMentionAll)
        {
            return NotificationReason.MentionAll;
        }

        if (roomKind == RoomKind.Direct)
        {
            return NotificationReason.DirectMessage;
        }

        return effectiveLevel == NotifyLevel.All ? NotificationReason.ChannelMessage : null;
    }

    private static async Task<(long LastSeq, int MetadataVersion)?> LockRoomForMembershipChangeAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(ChatSql.LockRoomForMembershipChange, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            return (reader.GetInt64(0), reader.GetInt32(1));
        }
    }

    private static async Task<bool> InsertRoomMemberCoreAsync(
        OrganizationDbSession session,
        RoomMemberRecord member,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(ChatSql.InsertRoomMemberOnConflictDoNothing, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(member.OrganizationId.Value);
        _ = cmd.Parameters.AddWithValue(member.RoomId.Value);
        _ = cmd.Parameters.AddWithValue(member.MemberId.Value);
        _ = cmd.Parameters.AddWithValue((short)member.Role);
        _ = cmd.Parameters.AddWithValue(member.JoinedAt);
        _ = cmd.Parameters.AddWithValue(member.JoinedSeq);
        _ = cmd.Parameters.AddWithValue(member.LastReadSeq);
        _ = cmd.Parameters.AddWithValue((short)member.NotifyLevel);

        object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return scalar is not null;
    }

    private static async Task<RoomMemberRecord?> GetRoomMemberCoreAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(ChatSql.GetRoomMember, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = cmd.Parameters.AddWithValue(memberId.Value);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            return await ReadRoomMemberAsync(reader, ct).ConfigureAwait(false);
        }
    }

    private static async Task<IReadOnlyList<RoomMemberRecord>> ListRoomMembersCoreAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(ChatSql.ListRoomMembers, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);

        List<RoomMemberRecord> members = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                members.Add(await ReadRoomMemberAsync(reader, ct).ConfigureAwait(false));
            }
        }

        return members;
    }

    private static async Task<MessageRecord?> FindMessageByIdempotencyCoreAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MemberId senderId,
        Guid clientMessageId,
        CancellationToken ct)
    {
        MessageRecord? found = null;
        using (NpgsqlCommand cmd = new(ChatSql.FindMessageByIdempotency, session.Connection, session.Transaction))
        {
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(senderId.Value);
            _ = cmd.Parameters.AddWithValue(clientMessageId);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    found = await ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
                }
            }
        }

        if (found is null)
        {
            return null;
        }

        IReadOnlyList<MessageRecord> hydrated = await AttachMentionsAsync(
            session,
            organizationId,
            found.RoomId,
            [found],
            ct).ConfigureAwait(false);

        return hydrated[0];
    }

    private static async Task<IReadOnlyList<MessageRecord>> AttachMentionsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        List<MessageRecord> messages,
        CancellationToken ct)
    {
        if (messages.Count == 0)
        {
            return messages;
        }

        long[] seqs = new long[messages.Count];
        for (int i = 0; i < messages.Count; i++)
        {
            seqs[i] = messages[i].RoomSeq;
        }

        Dictionary<long, List<MemberId>> mentionsBySeq = [];
        using (NpgsqlCommand cmd = new(ChatSql.ListMessageMentionsForSeqs, session.Connection, session.Transaction))
        {
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            NpgsqlParameter seqsParam = new()
            {
                Value = seqs,
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint,
            };
            _ = cmd.Parameters.Add(seqsParam);

            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    long seq = reader.GetInt64(0);
                    MemberId memberId = new(reader.GetGuid(1));
                    if (!mentionsBySeq.TryGetValue(seq, out List<MemberId>? list))
                    {
                        list = [];
                        mentionsBySeq[seq] = list;
                    }

                    list.Add(memberId);
                }
            }
        }

        if (mentionsBySeq.Count == 0)
        {
            return messages;
        }

        for (int i = 0; i < messages.Count; i++)
        {
            MessageRecord m = messages[i];
            if (m.RecalledAt is null && mentionsBySeq.TryGetValue(m.RoomSeq, out List<MemberId>? list))
            {
                messages[i] = m with { MentionIds = list };
            }
        }

        return messages;
    }

    private static async Task<RoomRecord> ReadRoomAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        string? name = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false) ? null : reader.GetString(3);
        string? topic = await reader.IsDBNullAsync(4, ct).ConfigureAwait(false) ? null : reader.GetString(4);
        MemberId? dmLow = await reader.IsDBNullAsync(5, ct).ConfigureAwait(false) ? null : new MemberId(reader.GetGuid(5));
        MemberId? dmHigh = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false) ? null : new MemberId(reader.GetGuid(6));
        string? managedSource = await reader.IsDBNullAsync(11, ct).ConfigureAwait(false) ? null : reader.GetString(11);
        DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(14, ct).ConfigureAwait(false);
        DateTimeOffset? archivedAt = await reader.IsDBNullAsync(15, ct).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(15, ct).ConfigureAwait(false);

        return new RoomRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new RoomId(reader.GetGuid(1)),
            Kind = (RoomKind)reader.GetInt16(2),
            Name = name,
            Topic = topic,
            DirectLowMemberId = dmLow,
            DirectHighMemberId = dmHigh,
            LastSeq = reader.GetInt64(7),
            MetadataVersion = reader.GetInt32(8),
            MemberCount = reader.GetInt32(9),
            PostPolicy = (RoomPostPolicy)reader.GetInt16(10),
            ManagedSource = managedSource,
            LegalHold = reader.GetBoolean(12),
            CreatedBy = new MemberId(reader.GetGuid(13)),
            CreatedAt = createdAt,
            ArchivedAt = archivedAt,
        };
    }

    private static async Task<RoomMemberRecord> ReadRoomMemberAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        DateTimeOffset joinedAt = await reader.GetFieldValueAsync<DateTimeOffset>(4, ct).ConfigureAwait(false);
        DateTimeOffset? mutedUntil = await reader.IsDBNullAsync(9, ct).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(9, ct).ConfigureAwait(false);

        return new RoomMemberRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            RoomId = new RoomId(reader.GetGuid(1)),
            MemberId = new MemberId(reader.GetGuid(2)),
            Role = (RoomMemberRole)reader.GetInt16(3),
            JoinedAt = joinedAt,
            JoinedSeq = reader.GetInt64(5),
            LastReadSeq = reader.GetInt64(6),
            MentionCount = reader.GetInt32(7),
            NotifyLevel = (NotifyLevel)reader.GetInt16(8),
            MutedUntil = mutedUntil,
        };
    }

    private static async Task<MessageRecord> ReadMessageRowAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        Guid? clientMsgId = await reader.IsDBNullAsync(6, ct).ConfigureAwait(false) ? null : reader.GetGuid(6);
        MessageId? replyTo = await reader.IsDBNullAsync(8, ct).ConfigureAwait(false) ? null : new MessageId(reader.GetGuid(8));
        string? body = await reader.IsDBNullAsync(9, ct).ConfigureAwait(false) ? null : reader.GetString(9);
        DateTimeOffset createdAt = await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false);
        DateTimeOffset? editedAt = await reader.IsDBNullAsync(12, ct).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(12, ct).ConfigureAwait(false);
        DateTimeOffset? recalledAt = await reader.IsDBNullAsync(13, ct).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(13, ct).ConfigureAwait(false);

        return new MessageRecord
        {
            OrganizationId = new OrganizationId(reader.GetGuid(0)),
            Id = new MessageId(reader.GetGuid(1)),
            RoomId = new RoomId(reader.GetGuid(2)),
            RoomSeq = reader.GetInt64(3),
            ModSeq = reader.GetInt64(4),
            SenderId = new MemberId(reader.GetGuid(5)),
            ClientMessageId = clientMsgId,
            Kind = (MessageKind)reader.GetInt16(7),
            ReplyToMessageId = replyTo,
            Body = recalledAt is not null ? null : body,
            MentionAll = reader.GetBoolean(10),
            CreatedAt = createdAt,
            EditedAt = editedAt,
            RecalledAt = recalledAt,
        };
    }
}
