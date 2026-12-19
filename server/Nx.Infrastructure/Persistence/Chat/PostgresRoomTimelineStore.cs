// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>
/// PostgreSQL implementation of <see cref="IRoomTimelineStore"/>: atomic message append, read cursors, and room sync.
/// </summary>
public sealed class PostgresRoomTimelineStore : IRoomTimelineStore
{
    private const string UniqueViolationSqlState = "23505";
    private const string MessageIdemConstraintName = "ux_message_idem";

    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresRoomTimelineStore"/>.</summary>
    public PostgresRoomTimelineStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Statements: (1) idempotency lookup before the lock; (2) batch 1, one pipelined round trip that takes the room row lock and then,
    /// as separate statements (each with its own READ COMMITTED snapshot, so the sender role read still sees a membership change
    /// committed while the lock was awaited), reads the sender role, the reply target when replying, and the member list;
    /// (3) batch 2, one pipelined round trip with sequence allocation plus message insert and, when there is anything to write,
    /// the single fan-out statement for mentions and notification outbox rows. The sequence is known to be <c>last_seq + 1</c>
    /// because the locked row cannot change until commit. The lock is held across batch 2 and the commit only.
    /// </remarks>
    public async Task<ChatStoreAppendResult> AppendMessageAsync(
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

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

                LockedSnapshot snapshot = await ReadLockedSnapshotAsync(session, organizationId, request, ct).ConfigureAwait(false);
                if (!snapshot.RoomFound)
                {
                    return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.RoomNotFound };
                }

                if (snapshot.ArchivedAt is not null)
                {
                    return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.RoomArchived };
                }

                if (snapshot.SenderRole is not { } role)
                {
                    return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.NotMember };
                }

                RoomKind roomKind = snapshot.Kind;
                if (request.Kind == MessageKind.User
                    && !RoomAuthorizer.CanPostUnderRoomPolicy(roomKind, snapshot.PostPolicy, snapshot.MemberPermissions, role))
                {
                    return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.PostForbidden };
                }

                DateTimeOffset? expiresAtUtc = request.ExpiresAtUtc
                    ?? (request.Kind == MessageKind.User
                        ? ChatDomainPolicy.ComputeExpiresAt(snapshot.DisappearingSeconds, request.NowUtc)
                        : null);

                MemberId? replyTargetSenderId = null;
                if (request.ReplyToMessageId is not null)
                {
                    if (snapshot.ReplyTargetSenderId is not { } targetSender)
                    {
                        return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.InvalidReplyTarget };
                    }

                    replyTargetSenderId = targetSender;
                }

                List<RoomMemberRecord> members = snapshot.Members;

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
                }

                List<Guid> outboxIds = new(members.Count);
                List<Guid> outboxMembers = new(members.Count);
                List<short> outboxReasons = new(members.Count);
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

                    NotificationReason? reason = NotificationPolicy.EvaluateReason(
                        roomKind,
                        recipient,
                        mentionedSet.Contains(recipient.MemberId),
                        request.MentionAll,
                        replyTargetSenderId == recipient.MemberId);

                    if (reason is null)
                    {
                        continue;
                    }

                    outboxIds.Add(Guid.CreateVersion7());
                    outboxMembers.Add(recipient.MemberId.Value);
                    outboxReasons.Add((short)reason.Value);
                }

                long assignedSeq = snapshot.LastSeq + 1;
                NpgsqlBatch writeBatch = new(session.Connection) { Transaction = session.Transaction };
                await using (writeBatch.ConfigureAwait(false))
                {
                    NpgsqlBatchCommand insertCmd = new(ChatSql.AllocateSeqAndInsertMessage);
                    _ = insertCmd.Parameters.AddWithValue(organizationId.Value);
                    _ = insertCmd.Parameters.AddWithValue(request.CandidateMessageId.Value);
                    _ = insertCmd.Parameters.AddWithValue(request.RoomId.Value);
                    _ = insertCmd.Parameters.AddWithValue(request.SenderId.Value);
                    _ = insertCmd.Parameters.AddWithValue((object?)request.ClientMessageId ?? DBNull.Value);
                    _ = insertCmd.Parameters.AddWithValue((short)request.Kind);
                    _ = insertCmd.Parameters.AddWithValue(
                        request.ReplyToMessageId is { } rId ? rId.Value : DBNull.Value);
                    _ = insertCmd.Parameters.AddWithValue(request.Body);
                    _ = insertCmd.Parameters.AddWithValue(request.MentionAll);
                    _ = insertCmd.Parameters.AddWithValue(request.NowUtc);
                    _ = insertCmd.Parameters.AddWithValue((object?)expiresAtUtc ?? DBNull.Value);
                    _ = insertCmd.Parameters.AddWithValue(
                        request.AttachmentObjectId is { } attId ? attId.Value : DBNull.Value);
                    _ = insertCmd.Parameters.AddWithValue(request.AttachmentFileName);
                    _ = insertCmd.Parameters.AddWithValue(request.AttachmentContentType);
                    _ = insertCmd.Parameters.AddWithValue(request.AttachmentSizeBytes);
                    _ = insertCmd.Parameters.AddWithValue(request.AttachmentWidth);
                    _ = insertCmd.Parameters.AddWithValue(request.AttachmentHeight);
                    writeBatch.BatchCommands.Add(insertCmd);

                    if (appliedMentions.Count > 0 || outboxIds.Count > 0)
                    {
                        Guid[] mentionedIds = new Guid[appliedMentions.Count];
                        for (int i = 0; i < mentionedIds.Length; i++)
                        {
                            mentionedIds[i] = appliedMentions[i].Value;
                        }

                        NpgsqlBatchCommand fanOutCmd = new(ChatSql.FanOutMessage);
                        _ = fanOutCmd.Parameters.AddWithValue(organizationId.Value);
                        _ = fanOutCmd.Parameters.AddWithValue(request.RoomId.Value);
                        _ = fanOutCmd.Parameters.AddWithValue(assignedSeq);
                        _ = fanOutCmd.Parameters.AddWithValue(request.NowUtc);
                        _ = fanOutCmd.Parameters.Add(new NpgsqlParameter { Value = mentionedIds, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
                        _ = fanOutCmd.Parameters.Add(new NpgsqlParameter { Value = outboxIds.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
                        _ = fanOutCmd.Parameters.Add(new NpgsqlParameter { Value = outboxMembers.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
                        _ = fanOutCmd.Parameters.Add(new NpgsqlParameter { Value = outboxReasons.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint });
                        writeBatch.BatchCommands.Add(fanOutCmd);
                    }

                    NpgsqlDataReader writeReader = await writeBatch.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (writeReader.ConfigureAwait(false))
                    {
                        // The row lock makes last_seq + 1 the value the insert statement assigns; anything else is a broken invariant
                        // and the transaction is disposed without commit, so nothing is persisted.
                        long allocatedSeq = await writeReader.ReadAsync(ct).ConfigureAwait(false) && writeReader.GetValue(0) is long seqValue
                            ? seqValue
                            : throw new InvalidOperationException("Failed to allocate room sequence.");
                        if (allocatedSeq != assignedSeq)
                        {
                            throw new InvalidOperationException("Allocated room sequence differs from the locked sequence.");
                        }

                        while (await writeReader.NextResultAsync(ct).ConfigureAwait(false))
                        {
                        }
                    }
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
                        ExpiresAt = expiresAtUtc,
                        AttachmentObjectId = request.AttachmentObjectId,
                        AttachmentFileName = request.AttachmentFileName,
                        AttachmentContentType = request.AttachmentContentType,
                        AttachmentSizeBytes = request.AttachmentSizeBytes,
                        AttachmentWidth = request.AttachmentWidth,
                        AttachmentHeight = request.AttachmentHeight,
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

    private static async Task<LockedSnapshot> ReadLockedSnapshotAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        CancellationToken ct)
    {
        NpgsqlBatch batch = new(session.Connection) { Transaction = session.Transaction };
        await using (batch.ConfigureAwait(false))
        {
            NpgsqlBatchCommand lockCmd = new(ChatSql.LockRoomRowForSend);
            _ = lockCmd.Parameters.AddWithValue(organizationId.Value);
            _ = lockCmd.Parameters.AddWithValue(request.RoomId.Value);
            batch.BatchCommands.Add(lockCmd);

            // Its own statement after the lock, so READ COMMITTED gives it a snapshot taken after any lock wait.
            NpgsqlBatchCommand roleCmd = new(ChatSql.GetSenderRoleForSend);
            _ = roleCmd.Parameters.AddWithValue(organizationId.Value);
            _ = roleCmd.Parameters.AddWithValue(request.RoomId.Value);
            _ = roleCmd.Parameters.AddWithValue(request.SenderId.Value);
            batch.BatchCommands.Add(roleCmd);

            if (request.ReplyToMessageId is { } replyToId)
            {
                NpgsqlBatchCommand replyCmd = new(ChatSql.GetMessageSenderForReply);
                _ = replyCmd.Parameters.AddWithValue(organizationId.Value);
                _ = replyCmd.Parameters.AddWithValue(request.RoomId.Value);
                _ = replyCmd.Parameters.AddWithValue(replyToId.Value);
                batch.BatchCommands.Add(replyCmd);
            }

            NpgsqlBatchCommand membersCmd = new(ChatSql.ListRoomMembers);
            _ = membersCmd.Parameters.AddWithValue(organizationId.Value);
            _ = membersCmd.Parameters.AddWithValue(request.RoomId.Value);
            batch.BatchCommands.Add(membersCmd);

            NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                bool roomFound = false;
                RoomKind kind = default;
                long lastSeq = 0;
                RoomPostPolicy postPolicy = default;
                DateTimeOffset? archivedAt = null;
                RoomMemberPermissions memberPermissions = default;
                int disappearingSeconds = 0;
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    roomFound = true;
                    kind = (RoomKind)reader.GetInt16(0);
                    lastSeq = reader.GetInt64(1);
                    postPolicy = (RoomPostPolicy)reader.GetInt16(2);
                    archivedAt = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false)
                        ? null
                        : await reader.GetFieldValueAsync<DateTimeOffset>(3, ct).ConfigureAwait(false);
                    memberPermissions = (RoomMemberPermissions)reader.GetInt32(4);
                    disappearingSeconds = reader.GetInt32(5);
                }

                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                RoomMemberRole? senderRole = null;
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    senderRole = (RoomMemberRole)reader.GetInt16(0);
                }

                MemberId? replyTargetSenderId = null;
                if (request.ReplyToMessageId is not null)
                {
                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        replyTargetSenderId = new MemberId(reader.GetGuid(0));
                    }
                }

                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                List<RoomMemberRecord> members = [];
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    members.Add(await ChatDataReaderMapper.ReadRoomMemberAsync(reader, ct).ConfigureAwait(false));
                }

                return new LockedSnapshot(
                    roomFound,
                    kind,
                    lastSeq,
                    postPolicy,
                    archivedAt,
                    memberPermissions,
                    disappearingSeconds,
                    senderRole,
                    replyTargetSenderId,
                    members);
            }
        }
    }

    private readonly record struct LockedSnapshot(
        bool RoomFound,
        RoomKind Kind,
        long LastSeq,
        RoomPostPolicy PostPolicy,
        DateTimeOffset? ArchivedAt,
        RoomMemberPermissions MemberPermissions,
        int DisappearingSeconds,
        RoomMemberRole? SenderRole,
        MemberId? ReplyTargetSenderId,
        List<RoomMemberRecord> Members);

    /// <inheritdoc />
    public async Task<(long LastReadSeq, int MentionCount)?> MarkRoomReadAsync(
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
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.MarkRoomRead);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue(upToRoomSeq);

            (long LastReadSeq, int MentionCount)? result = null;
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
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
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.SyncRooms);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(memberId.Value);

            List<RoomSummaryRecord> summaries = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    summaries.Add(await ChatDataReaderMapper.ReadRoomSummaryAsync(reader, ct).ConfigureAwait(false));
                }
            }

            return summaries;
        }
    }

    /// <inheritdoc />
    public async Task<(long HeadSeq, bool Limited, IReadOnlyList<MessageRecord> Messages)> SyncRoomDeltaAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long sinceModSeq,
        int limit,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long headSeq;
            {
                NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.GetRoomHeadSeq);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(roomId.Value);
                object? scalar = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
                headSeq = scalar is long value ? value : 0L;
            }

            List<MessageRecord> delta = [];
            using (NpgsqlCommand deltaCmd = new(ChatSql.SyncRoomDelta, session.Connection, session.Transaction))
            {
                _ = deltaCmd.Parameters.AddWithValue(organizationId.Value);
                _ = deltaCmd.Parameters.AddWithValue(roomId.Value);
                _ = deltaCmd.Parameters.AddWithValue(sinceModSeq);
                _ = deltaCmd.Parameters.AddWithValue(limit + 1);
                _ = deltaCmd.Parameters.AddWithValue(memberId.Value);

                NpgsqlDataReader reader = await deltaCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        delta.Add(await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false));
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
                _ = newestCmd.Parameters.AddWithValue(memberId.Value);

                NpgsqlDataReader reader = await newestCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        page.Add(await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false));
                    }
                }

                page.Reverse();
            }
            else
            {
                page = delta;
            }

            IReadOnlyList<MessageRecord> hydrated = await ChatSessionQueries.AttachMentionsAsync(session, organizationId, roomId, page, ct)
                .ConfigureAwait(false);
            hydrated = await ReactionAggregateReader.AttachAsync(session, organizationId, roomId, hydrated, memberId, ct).ConfigureAwait(false);

            return (headSeq, limited, hydrated);
        }
    }

    /// <inheritdoc />
    public async Task<(bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryBeforeAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            List<MessageRecord> rows = [];
            {
                NpgsqlBatchCommand first = session.CreateFirstCommand(ChatSql.GetRoomHistoryBefore);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(roomId.Value);
                _ = first.Parameters.AddWithValue(beforeRoomSeq);
                _ = first.Parameters.AddWithValue(limit + 1);
                _ = first.Parameters.AddWithValue(memberId.Value);

                NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        rows.Add(await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false));
                    }
                }
            }

            bool hasMore = rows.Count > limit;
            if (hasMore)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            rows.Reverse();

            IReadOnlyList<MessageRecord> hydrated = await ChatSessionQueries.AttachMentionsAsync(session, organizationId, roomId, rows, ct)
                .ConfigureAwait(false);
            hydrated = await ReactionAggregateReader.AttachAsync(session, organizationId, roomId, hydrated, memberId, ct).ConfigureAwait(false);

            return (hasMore, hydrated);
        }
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
                    found = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
                }
            }
        }

        if (found is null)
        {
            return null;
        }

        IReadOnlyList<MessageRecord> hydrated = await ChatSessionQueries.AttachMentionsAsync(
            session,
            organizationId,
            found.RoomId,
            [found],
            ct).ConfigureAwait(false);

        return hydrated[0];
    }
}
