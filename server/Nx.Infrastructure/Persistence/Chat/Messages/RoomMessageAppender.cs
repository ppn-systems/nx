// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Board;
using Nx.Infrastructure.Persistence.Storage;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>
/// The locked part of a message append: locked read, rejection checks and write batch, inside a session the caller opened.
/// </summary>
internal static class RoomMessageAppender
{
    /// <summary>
    /// Appends the message in the session's transaction. It never commits: the caller commits when the status is
    /// <see cref="ChatStoreAppendStatus.Appended"/> and otherwise disposes the session.
    /// </summary>
    internal static async Task<ChatStoreAppendResult> AppendAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        CancellationToken ct)
    {
        LockedSnapshot snapshot = await ReadLockedSnapshotAsync(session, organizationId, request, ct).ConfigureAwait(false);
        if (FindRejection(snapshot, request) is { } rejection)
        {
            return new ChatStoreAppendResult { Status = rejection };
        }

        DateTimeOffset? expiresAtUtc = request.ExpiresAtUtc
            ?? (request.Kind == MessageKind.User
                ? ChatDomainPolicy.ComputeExpiresAt(snapshot.DisappearingSeconds, request.NowUtc)
                : null);

        MessageFanOutPlan plan = MessageFanOutPlan.Create(
            snapshot.Members,
            request.SenderId,
            request.MentionIds,
            request.MentionAll,
            snapshot.ReplyTargetSenderId,
            snapshot.Kind,
            request.NowUtc);

        long assignedSeq = snapshot.LastSeq + 1;
        await WriteAsync(session, organizationId, request, plan, assignedSeq, expiresAtUtc, ct).ConfigureAwait(false);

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
                QuotedSenderId = snapshot.ReplyTargetErased ? null : snapshot.ReplyTargetSenderId,
                Body = request.Body,
                MentionIds = plan.AppliedMentions,
                MentionAll = request.MentionAll,
                CreatedAt = request.NowUtc,
                ExpiresAt = expiresAtUtc,
                AttachmentObjectId = request.AttachmentObjectId,
                AttachmentFileName = request.AttachmentFileName,
                AttachmentContentType = request.AttachmentContentType,
                AttachmentSizeBytes = request.AttachmentSizeBytes,
                AttachmentWidth = request.AttachmentWidth,
                AttachmentHeight = request.AttachmentHeight,
                Poll = request.Poll is { } draft ? NewPoll(draft) : null,
            },
        };
    }

    // Nobody has voted on a poll that is being written; a push of it carries no choice.
    private static PollRecord NewPoll(PollDraft draft) => new()
    {
        Options = draft.Options,
        Counts = new int[draft.Options.Count],
        Multiple = draft.Multiple,
        Anonymous = draft.Anonymous,
        ClosesAt = draft.ClosesAt,
        Version = 1,
    };

    private static async Task<LockedSnapshot> ReadLockedSnapshotAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        CancellationToken ct)
    {
        NpgsqlBatch batch = new(session.Connection) { Transaction = session.Transaction };
        await using (batch.ConfigureAwait(false))
        {
            NpgsqlBatchCommand lockCmd = new(RoomMessageAppendSql.LockRoomRowForSend);
            _ = lockCmd.Parameters.AddWithValue(organizationId.Value);
            _ = lockCmd.Parameters.AddWithValue(request.RoomId.Value);
            batch.BatchCommands.Add(lockCmd);

            // Its own statement after the lock, so READ COMMITTED gives it a snapshot taken after any lock wait.
            NpgsqlBatchCommand roleCmd = new(RoomMessageAppendSql.GetSenderRoleForSend);
            _ = roleCmd.Parameters.AddWithValue(organizationId.Value);
            _ = roleCmd.Parameters.AddWithValue(request.RoomId.Value);
            _ = roleCmd.Parameters.AddWithValue(request.SenderId.Value);
            batch.BatchCommands.Add(roleCmd);

            if (request.ReplyToMessageId is { } replyToId)
            {
                NpgsqlBatchCommand replyCmd = new(RoomMessageAppendSql.GetMessageSenderForReply);
                _ = replyCmd.Parameters.AddWithValue(organizationId.Value);
                _ = replyCmd.Parameters.AddWithValue(request.RoomId.Value);
                _ = replyCmd.Parameters.AddWithValue(replyToId.Value);
                batch.BatchCommands.Add(replyCmd);
            }

            NpgsqlBatchCommand membersCmd = new(RoomMessageAppendSql.ListRoomMembersForFanOut);
            _ = membersCmd.Parameters.AddWithValue(organizationId.Value);
            _ = membersCmd.Parameters.AddWithValue(request.RoomId.Value);
            batch.BatchCommands.Add(membersCmd);

            // Last, so the storage row is locked after the room. A message without a file adds nothing to the batch.
            if (request.AttachmentObjectId is { } attachmentId)
            {
                NpgsqlBatchCommand fileCmd = new(StorageSql.LockCommittedObjects);
                _ = fileCmd.Parameters.AddWithValue(organizationId.Value);
                // A forward also holds the object it was made from: a deletion of that one meanwhile refuses it.
                _ = fileCmd.Parameters.AddWithValue(
                    request.ForwardedObjectId is { } source && source != attachmentId
                        ? (Guid[])[attachmentId.Value, source.Value]
                        : [attachmentId.Value]);
                batch.BatchCommands.Add(fileCmd);
            }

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
                bool isClosed = false;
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
                    isClosed = !await reader.IsDBNullAsync(6, ct).ConfigureAwait(false);
                }

                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                RoomMemberRole? senderRole = null;
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    senderRole = (RoomMemberRole)reader.GetInt16(0);
                }

                MemberId? replyTargetSenderId = null;
                bool replyTargetErased = false;
                if (request.ReplyToMessageId is not null)
                {
                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        replyTargetSenderId = new MemberId(reader.GetGuid(0));
                        replyTargetErased = reader.GetBoolean(1);
                    }
                }

                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                List<RoomMemberRecord> members = [];
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    // The other fields keep their defaults: the fan-out plan does not read them.
                    members.Add(new RoomMemberRecord
                    {
                        OrganizationId = organizationId,
                        RoomId = request.RoomId,
                        MemberId = new MemberId(reader.GetGuid(0)),
                        NotifyLevel = (NotifyLevel)reader.GetInt16(1),
                        MutedUntil = await reader.ReadNullableDateTimeOffsetAsync(2, ct).ConfigureAwait(false),
                    });
                }

                bool attachmentGone = false;
                if (request.AttachmentObjectId is not null)
                {
                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    int committed = 0;
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        committed++;
                    }

                    attachmentGone = committed
                        < (request.ForwardedObjectId is { } source && source != request.AttachmentObjectId ? 2 : 1);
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
                    replyTargetErased,
                    members,
                    isClosed,
                    attachmentGone);
            }
        }
    }

    private static ChatStoreAppendStatus? FindRejection(in LockedSnapshot snapshot, ChatStoreAppendRequest request)
    {
        if (!snapshot.RoomFound)
        {
            return ChatStoreAppendStatus.RoomNotFound;
        }

        if (snapshot.ArchivedAt is not null || snapshot.IsClosed)
        {
            return ChatStoreAppendStatus.RoomArchived;
        }

        if (snapshot.SenderRole is not { } role)
        {
            return ChatStoreAppendStatus.NotMember;
        }

        if (request.Kind == MessageKind.User
            && !RoomAuthorizer.CanPostUnderRoomPolicy(snapshot.Kind, snapshot.PostPolicy, snapshot.MemberPermissions, role))
        {
            return ChatStoreAppendStatus.PostForbidden;
        }

        if (request.ReplyToMessageId is not null && snapshot.ReplyTargetSenderId is null)
        {
            return ChatStoreAppendStatus.InvalidReplyTarget;
        }

        if (request.Poll?.ClosesAt is { } closesAt && closesAt <= request.NowUtc)
        {
            return ChatStoreAppendStatus.PollEndInPast;
        }

        return snapshot.AttachmentGone ? ChatStoreAppendStatus.AttachmentUnavailable : null;
    }

    private static async Task WriteAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        MessageFanOutPlan plan,
        long assignedSeq,
        DateTimeOffset? expiresAtUtc,
        CancellationToken ct)
    {
        NpgsqlBatch writeBatch = new(session.Connection) { Transaction = session.Transaction };
        await using (writeBatch.ConfigureAwait(false))
        {
            NpgsqlBatchCommand insertCmd = new(RoomMessageAppendSql.AllocateSeqAndInsertMessage);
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

            if (request.Poll is { } poll)
            {
                NpgsqlBatchCommand pollCmd = new(PollSql.InsertPoll);
                _ = pollCmd.Parameters.AddWithValue(organizationId.Value);
                _ = pollCmd.Parameters.AddWithValue(request.RoomId.Value);
                _ = pollCmd.Parameters.AddWithValue(request.CandidateMessageId.Value);
                _ = pollCmd.Parameters.Add(new NpgsqlParameter { Value = poll.Options.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
                _ = pollCmd.Parameters.AddWithValue(poll.Multiple);
                _ = pollCmd.Parameters.AddWithValue(poll.Anonymous);
                _ = pollCmd.Parameters.AddWithValue((object?)poll.ClosesAt ?? DBNull.Value);
                writeBatch.BatchCommands.Add(pollCmd);
            }

            if (plan.AppliedMentions.Count > 0 || plan.Recipients.Count > 0)
            {
                Guid[] mentionedIds = new Guid[plan.AppliedMentions.Count];
                for (int i = 0; i < mentionedIds.Length; i++)
                {
                    mentionedIds[i] = plan.AppliedMentions[i].Value;
                }

                Guid[] outboxIds = new Guid[plan.Recipients.Count];
                Guid[] outboxMembers = new Guid[outboxIds.Length];
                short[] outboxReasons = new short[outboxIds.Length];
                for (int i = 0; i < outboxIds.Length; i++)
                {
                    (MemberId memberId, NotificationReason reason) = plan.Recipients[i];
                    outboxIds[i] = Guid.CreateVersion7();
                    outboxMembers[i] = memberId.Value;
                    outboxReasons[i] = (short)reason;
                }

                NpgsqlBatchCommand fanOutCmd = new(RoomMessageAppendSql.FanOutMessage);
                _ = fanOutCmd.Parameters.AddWithValue(organizationId.Value);
                _ = fanOutCmd.Parameters.AddWithValue(request.RoomId.Value);
                _ = fanOutCmd.Parameters.AddWithValue(assignedSeq);
                _ = fanOutCmd.Parameters.AddWithValue(request.NowUtc);
                _ = fanOutCmd.Parameters.Add(new NpgsqlParameter { Value = mentionedIds, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
                _ = fanOutCmd.Parameters.Add(new NpgsqlParameter { Value = outboxIds, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
                _ = fanOutCmd.Parameters.Add(new NpgsqlParameter { Value = outboxMembers, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
                _ = fanOutCmd.Parameters.Add(new NpgsqlParameter { Value = outboxReasons, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint });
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
        bool ReplyTargetErased,
        List<RoomMemberRecord> Members,
        bool IsClosed,
        bool AttachmentGone);
}
