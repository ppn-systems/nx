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
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// PostgreSQL implementation of <see cref="IChatStore"/> using hand-written AOT-safe Npgsql commands
/// and transaction-scoped <c>FORCE ROW LEVEL SECURITY</c> via <see cref="OrganizationDbSession"/>.
/// </summary>
public sealed partial class PostgresChatStore : IChatStore
{
    private const string UniqueViolationSqlState = "23505";
    private const string MessageIdemConstraintName = "ux_message_idem";

    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="PostgresChatStore"/>.</summary>
    public PostgresChatStore(NpgsqlDataSource dataSource, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        _timeProvider = timeProvider ?? TimeProvider.System;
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

                return await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false);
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
                        inserted = await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false);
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

                    created = await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false);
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

                RoomKind roomKind;
                RoomPostPolicy postPolicy;
                DateTimeOffset? archivedAt;
                RoomMemberPermissions memberPermissions;
                int disappearingSeconds;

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
                        memberPermissions = (RoomMemberPermissions)reader.GetInt32(4);
                        disappearingSeconds = reader.GetInt32(5);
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

                if (request.Kind == MessageKind.User
                    && ((postPolicy == RoomPostPolicy.ModeratorsOnly && senderMembership.Role == RoomMemberRole.Member)
                        || (roomKind != RoomKind.Direct && senderMembership.Role == RoomMemberRole.Member && !memberPermissions.HasFlag(RoomMemberPermissions.SendMessages))))
                {
                    return new ChatStoreAppendResult { Status = ChatStoreAppendStatus.PostForbidden };
                }

                DateTimeOffset? expiresAtUtc = request.ExpiresAtUtc
                    ?? (request.Kind == MessageKind.User
                        ? ChatDomainPolicy.ComputeExpiresAt(disappearingSeconds, request.NowUtc)
                        : null);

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
                    _ = insertCmd.Parameters.AddWithValue((object?)expiresAtUtc ?? DBNull.Value);
                    _ = insertCmd.Parameters.AddWithValue(
                        request.AttachmentObjectId is { } attId ? attId.Value : DBNull.Value);
                    _ = insertCmd.Parameters.AddWithValue(request.AttachmentFileName);
                    _ = insertCmd.Parameters.AddWithValue(request.AttachmentContentType);
                    _ = insertCmd.Parameters.AddWithValue(request.AttachmentSizeBytes);
                    _ = insertCmd.Parameters.AddWithValue(request.AttachmentWidth);
                    _ = insertCmd.Parameters.AddWithValue(request.AttachmentHeight);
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

                    using NpgsqlCommand outboxCmd = new(ChatSql.InsertNotificationOutbox, session.Connection, session.Transaction);
                    _ = outboxCmd.Parameters.AddWithValue(organizationId.Value);
                    _ = outboxCmd.Parameters.AddWithValue(Guid.CreateVersion7());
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

            return await ChatDataReaderMapper.ReadRoomMemberAsync(reader, ct).ConfigureAwait(false);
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
                members.Add(await ChatDataReaderMapper.ReadRoomMemberAsync(reader, ct).ConfigureAwait(false));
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
                    found = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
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

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationLabelRecord>> ListMemberLabelsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await ReadMemberLabelsAsync(session, organizationId, memberId, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, ConversationLabelRecord? Label)> UpsertMemberLabelAsync(
        ConversationLabelRecord label,
        bool isCreate,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(label);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, label.OrganizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            try
            {
                if (isCreate)
                {
                    using (NpgsqlCommand countCmd = new(ChatSql.CountMemberConversationLabels, session.Connection, session.Transaction))
                    {
                        _ = countCmd.Parameters.AddWithValue(label.OrganizationId.Value);
                        _ = countCmd.Parameters.AddWithValue(label.MemberId.Value);
                        object? scalar = await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                        int existingCount = scalar is int count ? count : 0;
                        if (existingCount >= ChatDomainPolicy.MaxLabelsPerMember)
                        {
                            return (OpStatus.Conflict, null);
                        }
                    }

                    using NpgsqlCommand insertCmd = new(ChatSql.InsertConversationLabel, session.Connection, session.Transaction);
                    _ = insertCmd.Parameters.AddWithValue(label.OrganizationId.Value);
                    _ = insertCmd.Parameters.AddWithValue(label.MemberId.Value);
                    _ = insertCmd.Parameters.AddWithValue(label.Id.Value);
                    _ = insertCmd.Parameters.AddWithValue(label.Name);
                    _ = insertCmd.Parameters.AddWithValue((short)label.ColorIndex);
                    _ = insertCmd.Parameters.AddWithValue(label.SortOrder);
                    _ = insertCmd.Parameters.AddWithValue(label.UpdatedAt);
                    _ = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                else
                {
                    using NpgsqlCommand updateCmd = new(ChatSql.UpdateConversationLabel, session.Connection, session.Transaction);
                    _ = updateCmd.Parameters.AddWithValue(label.OrganizationId.Value);
                    _ = updateCmd.Parameters.AddWithValue(label.MemberId.Value);
                    _ = updateCmd.Parameters.AddWithValue(label.Id.Value);
                    _ = updateCmd.Parameters.AddWithValue(label.Name);
                    _ = updateCmd.Parameters.AddWithValue((short)label.ColorIndex);
                    _ = updateCmd.Parameters.AddWithValue(label.SortOrder);
                    _ = updateCmd.Parameters.AddWithValue(label.UpdatedAt);
                    int affected = await updateCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    if (affected == 0)
                    {
                        return (OpStatus.NotFound, null);
                    }

                    using NpgsqlCommand clearRoomsCmd = new(ChatSql.DeleteConversationLabelRooms, session.Connection, session.Transaction);
                    _ = clearRoomsCmd.Parameters.AddWithValue(label.OrganizationId.Value);
                    _ = clearRoomsCmd.Parameters.AddWithValue(label.MemberId.Value);
                    _ = clearRoomsCmd.Parameters.AddWithValue(label.Id.Value);
                    _ = await clearRoomsCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                if (label.RoomIds.Count > 0)
                {
                    Guid[] rawRoomIds = new Guid[label.RoomIds.Count];
                    for (int i = 0; i < label.RoomIds.Count; i++)
                    {
                        rawRoomIds[i] = label.RoomIds[i].Value;
                    }

                    using NpgsqlCommand insertRoomsCmd = new(ChatSql.InsertConversationLabelRooms, session.Connection, session.Transaction);
                    _ = insertRoomsCmd.Parameters.AddWithValue(label.OrganizationId.Value);
                    _ = insertRoomsCmd.Parameters.AddWithValue(label.MemberId.Value);
                    _ = insertRoomsCmd.Parameters.AddWithValue(label.Id.Value);
                    _ = insertRoomsCmd.Parameters.Add(new NpgsqlParameter
                    {
                        Value = rawRoomIds,
                        NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
                    });
                    _ = insertRoomsCmd.Parameters.AddWithValue(label.UpdatedAt);
                    _ = await insertRoomsCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                IReadOnlyList<ConversationLabelRecord> all = await ReadMemberLabelsAsync(
                    session,
                    label.OrganizationId,
                    label.MemberId,
                    ct).ConfigureAwait(false);
                await session.CommitAsync(ct).ConfigureAwait(false);

                ConversationLabelRecord? saved = null;
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Id == label.Id)
                    {
                        saved = all[i];
                        break;
                    }
                }

                return saved is null ? (OpStatus.NotFound, null) : (OpStatus.Ok, saved);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return (OpStatus.Conflict, null);
            }
        }
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteMemberLabelAsync(
        OrganizationId organizationId,
        MemberId memberId,
        LabelId labelId,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(ChatSql.DeleteConversationLabel, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(memberId.Value);
            _ = cmd.Parameters.AddWithValue(labelId.Value);
            int affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            if (affected == 0)
            {
                return OpStatus.NotFound;
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return OpStatus.Ok;
        }
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetRoomMemberLabelsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        RoomId roomId,
        IReadOnlyList<LabelId> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);

        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using (NpgsqlCommand memberCmd = new(ChatSql.GetRoomMember, session.Connection, session.Transaction))
            {
                _ = memberCmd.Parameters.AddWithValue(organizationId.Value);
                _ = memberCmd.Parameters.AddWithValue(roomId.Value);
                _ = memberCmd.Parameters.AddWithValue(memberId.Value);

                NpgsqlDataReader reader = await memberCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return OpStatus.NotFound;
                    }
                }
            }

            using (NpgsqlCommand deleteCmd = new(ChatSql.DeleteRoomConversationLabels, session.Connection, session.Transaction))
            {
                _ = deleteCmd.Parameters.AddWithValue(organizationId.Value);
                _ = deleteCmd.Parameters.AddWithValue(memberId.Value);
                _ = deleteCmd.Parameters.AddWithValue(roomId.Value);
                _ = await deleteCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (labelIds.Count > 0)
            {
                Guid[] rawLabelIds = new Guid[labelIds.Count];
                for (int i = 0; i < labelIds.Count; i++)
                {
                    rawLabelIds[i] = labelIds[i].Value;
                }

                using NpgsqlCommand insertCmd = new(ChatSql.InsertRoomConversationLabels, session.Connection, session.Transaction);
                _ = insertCmd.Parameters.AddWithValue(organizationId.Value);
                _ = insertCmd.Parameters.AddWithValue(memberId.Value);
                _ = insertCmd.Parameters.AddWithValue(roomId.Value);
                _ = insertCmd.Parameters.Add(new NpgsqlParameter
                {
                    Value = rawLabelIds,
                    NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
                });
                _ = insertCmd.Parameters.AddWithValue(_timeProvider.GetUtcNow());
                _ = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return OpStatus.Ok;
        }
    }

    private static async Task<IReadOnlyList<ConversationLabelRecord>> ReadMemberLabelsAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct)
    {
        Dictionary<Guid, List<RoomId>> roomsByLabel = [];
        using (NpgsqlCommand roomsCmd = new(ChatSql.ListMemberLabelRooms, session.Connection, session.Transaction))
        {
            _ = roomsCmd.Parameters.AddWithValue(organizationId.Value);
            _ = roomsCmd.Parameters.AddWithValue(memberId.Value);

            NpgsqlDataReader reader = await roomsCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    Guid labelGuid = reader.GetGuid(0);
                    RoomId roomId = new(reader.GetGuid(1));
                    if (!roomsByLabel.TryGetValue(labelGuid, out List<RoomId>? list))
                    {
                        list = [];
                        roomsByLabel[labelGuid] = list;
                    }

                    list.Add(roomId);
                }
            }
        }

        List<ConversationLabelRecord> labels = [];
        using (NpgsqlCommand labelsCmd = new(ChatSql.ListMemberConversationLabels, session.Connection, session.Transaction))
        {
            _ = labelsCmd.Parameters.AddWithValue(organizationId.Value);
            _ = labelsCmd.Parameters.AddWithValue(memberId.Value);

            NpgsqlDataReader reader = await labelsCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    Guid id = reader.GetGuid(2);
                    IReadOnlyList<RoomId> roomIds = roomsByLabel.TryGetValue(id, out List<RoomId>? list)
                        ? list
                        : [];

                    labels.Add(new ConversationLabelRecord
                    {
                        OrganizationId = new OrganizationId(reader.GetGuid(0)),
                        MemberId = new MemberId(reader.GetGuid(1)),
                        Id = new LabelId(id),
                        Name = reader.GetString(3),
                        ColorIndex = (byte)Math.Clamp((int)reader.GetInt16(4), 0, ChatDomainPolicy.MaxLabelColorIndex),
                        SortOrder = reader.GetInt32(5),
                        UpdatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
                        RoomIds = roomIds,
                    });
                }
            }
        }

        return labels;
    }
}
