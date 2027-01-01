// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Audit;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Infrastructure.Persistence.Chat.Board;
using Nx.Infrastructure.Persistence.Identity.Audit;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>
/// PostgreSQL implementation of <see cref="IMessageMutationStore"/>. Lock order matches send and pin: room row (sequence allocation), then message row.
/// Every non-<see cref="MessageMutationStatus.Updated"/> exit returns without commit so the allocated sequence rolls back. This type never logs message text.
/// </summary>
public sealed class PostgresMessageMutationStore : IMessageMutationStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMessageMutationStore"/>.</summary>
    public PostgresMessageMutationStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<MessageMutationResult> EditMessageAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        string newBody,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(newBody);
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long? allocated = await ChatSessionQueries
                .AllocateNextRoomSeqFirstAsync(session, organizationId, roomId, ct)
                .ConfigureAwait(false);
            if (allocated is not { } modSeq)
            {
                return new MessageMutationResult(MessageMutationStatus.NotFound, null, MessageHiddenMembers.Nobody);
            }

            (LockedMessage? locked, bool mayPost) = await LockMessageForEditAsync(session, organizationId, roomId, messageId, actorId, ct)
                .ConfigureAwait(false);
            if (locked is null)
            {
                return new MessageMutationResult(MessageMutationStatus.NotFound, null, MessageHiddenMembers.Nobody);
            }

            if (!mayPost)
            {
                return new MessageMutationResult(MessageMutationStatus.PostForbidden, null, MessageHiddenMembers.Nobody);
            }

            MessageMutationDecision decision = MessageMutationPolicy.DecideEdit(ToSubject(locked), actorId, newBody, nowUtc);
            if (decision.Status != MessageMutationStatus.Updated)
            {
                return new MessageMutationResult(decision.Status, null, MessageHiddenMembers.Nobody);
            }

            MessageRecord? updated;
            MessageHiddenMembers hiddenFrom;
            using (NpgsqlBatch batch = new(session.Connection, session.Transaction))
            {
                NpgsqlBatchCommand edit = new(MessageMutationSql.ApplyMessageEdit);
                _ = edit.Parameters.AddWithValue(organizationId.Value);
                _ = edit.Parameters.AddWithValue(roomId.Value);
                _ = edit.Parameters.AddWithValue(messageId.Value);
                _ = edit.Parameters.AddWithValue(newBody);
                _ = edit.Parameters.AddWithValue(nowUtc);
                _ = edit.Parameters.AddWithValue(modSeq);
                batch.BatchCommands.Add(edit);
                ChangedMessageReader.AddCommands(batch, organizationId, roomId, messageId);

                NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return new MessageMutationResult(MessageMutationStatus.NotFound, null, MessageHiddenMembers.Nobody);
                    }

                    MessageRecord row = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
                    (updated, hiddenFrom) = await ChangedMessageReader.ReadAsync(reader, row, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new MessageMutationResult(MessageMutationStatus.Updated, updated, hiddenFrom);
        }
    }

    /// <inheritdoc />
    public async Task<MessageMutationResult> RecallMessageAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        bool canRecallOwn,
        bool canRemoveOthers,
        TimeSpan authorWindow,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long? allocated = await ChatSessionQueries
                .AllocateNextRoomSeqFirstAsync(session, organizationId, roomId, ct)
                .ConfigureAwait(false);
            if (allocated is not { } modSeq)
            {
                return new MessageMutationResult(MessageMutationStatus.NotFound, null, MessageHiddenMembers.Nobody);
            }

            LockedMessage? locked = await LockMessageAsync(session, organizationId, roomId, messageId, ct).ConfigureAwait(false);
            if (locked is null)
            {
                return new MessageMutationResult(MessageMutationStatus.NotFound, null, MessageHiddenMembers.Nobody);
            }

            MessageMutationDecision decision = MessageMutationPolicy.DecideRecall(ToSubject(locked), actorId, canRecallOwn, canRemoveOthers, authorWindow, nowUtc);
            if (decision.Status != MessageMutationStatus.Updated)
            {
                return new MessageMutationResult(decision.Status, null, MessageHiddenMembers.Nobody);
            }

            bool moderatorRemoval = decision.ModeratorRemoval;

            MessageRecord? updated;
            List<Guid> mentioned = [];
            using (NpgsqlBatch batch = new(session.Connection, session.Transaction))
            {
                // Row-returning statements first (recalled row, then deleted mentions); the no-row statements follow and are drained.
                NpgsqlBatchCommand recall = new(MessageMutationSql.ApplyMessageRecall);
                _ = recall.Parameters.AddWithValue(organizationId.Value);
                _ = recall.Parameters.AddWithValue(roomId.Value);
                _ = recall.Parameters.AddWithValue(messageId.Value);
                _ = recall.Parameters.AddWithValue(nowUtc);
                _ = recall.Parameters.AddWithValue(actorId.Value);
                _ = recall.Parameters.AddWithValue(modSeq);
                batch.BatchCommands.Add(recall);

                NpgsqlBatchCommand delMentions = new(MessageMutationSql.DeleteRecalledMessageMentions);
                _ = delMentions.Parameters.AddWithValue(organizationId.Value);
                _ = delMentions.Parameters.AddWithValue(roomId.Value);
                _ = delMentions.Parameters.AddWithValue(locked.Seq);
                batch.BatchCommands.Add(delMentions);

                if (locked.AttachmentObjectId is { } attachmentObjectId)
                {
                    NpgsqlBatchCommand retire = new(MessageMutationSql.RetireRecalledAttachmentObject);
                    _ = retire.Parameters.AddWithValue(organizationId.Value);
                    _ = retire.Parameters.AddWithValue(roomId.Value);
                    _ = retire.Parameters.AddWithValue(attachmentObjectId);
                    _ = retire.Parameters.AddWithValue(nowUtc);
                    batch.BatchCommands.Add(retire);
                }

                NpgsqlBatchCommand delReactions = new(MessageMutationSql.DeleteReactionsForRecalledMessage);
                _ = delReactions.Parameters.AddWithValue(organizationId.Value);
                _ = delReactions.Parameters.AddWithValue(roomId.Value);
                _ = delReactions.Parameters.AddWithValue(messageId.Value);
                batch.BatchCommands.Add(delReactions);

                // Deleting the row takes the votes with it, and a vote that waits for the row then finds none.
                NpgsqlBatchCommand delPoll = new(PollSql.DeletePollOfRecalledMessage);
                _ = delPoll.Parameters.AddWithValue(organizationId.Value);
                _ = delPoll.Parameters.AddWithValue(roomId.Value);
                _ = delPoll.Parameters.AddWithValue(messageId.Value);
                batch.BatchCommands.Add(delPoll);

                NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return new MessageMutationResult(MessageMutationStatus.NotFound, null, MessageHiddenMembers.Nobody);
                    }

                    updated = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        // Column 0 is the room id, which is always the recalled message's room; column 1 is the mentioned member.
                        mentioned.Add(await reader.GetFieldValueAsync<Guid>(1, ct).ConfigureAwait(false));
                    }

                    while (await reader.NextResultAsync(ct).ConfigureAwait(false))
                    {
                    }
                }
            }

            if (mentioned.Count > 0)
            {
                // Recompute (not decrement) so a message already excluded by an earlier MarkRoomRead recompute is never subtracted twice.
                Guid[] roomIds = new Guid[mentioned.Count];
                Array.Fill(roomIds, roomId.Value);
                Guid[] memberIds = [.. mentioned];

                List<Guid> lockedRooms = [];
                List<Guid> lockedMembers = [];
                using (NpgsqlCommand lockTargets = new(MessageMutationSql.LockMentionTargets, session.Connection, session.Transaction))
                {
                    _ = lockTargets.Parameters.AddWithValue(organizationId.Value);
                    _ = lockTargets.Parameters.AddWithValue(roomIds);
                    _ = lockTargets.Parameters.AddWithValue(memberIds);
                    NpgsqlDataReader lockReader = await lockTargets.ExecuteReaderAsync(ct).ConfigureAwait(false);
                    await using (lockReader.ConfigureAwait(false))
                    {
                        while (await lockReader.ReadAsync(ct).ConfigureAwait(false))
                        {
                            lockedRooms.Add(await lockReader.GetFieldValueAsync<Guid>(0, ct).ConfigureAwait(false));
                            lockedMembers.Add(await lockReader.GetFieldValueAsync<Guid>(1, ct).ConfigureAwait(false));
                        }
                    }
                }

                if (lockedMembers.Count > 0)
                {
                    using NpgsqlCommand recompute = new(MessageMutationSql.RecomputeMentionCounts, session.Connection, session.Transaction);
                    _ = recompute.Parameters.AddWithValue(organizationId.Value);
                    _ = recompute.Parameters.AddWithValue(lockedRooms.ToArray());
                    _ = recompute.Parameters.AddWithValue(lockedMembers.ToArray());
                    _ = recompute.Parameters.AddWithValue(nowUtc);
                    _ = await recompute.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            using (NpgsqlCommand delOutbox = new(MessageMutationSql.DeletePendingNotificationsForMessage, session.Connection, session.Transaction))
            {
                _ = delOutbox.Parameters.AddWithValue(organizationId.Value);
                _ = delOutbox.Parameters.AddWithValue(roomId.Value);
                _ = delOutbox.Parameters.AddWithValue(locked.Seq);
                _ = await delOutbox.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (moderatorRemoval)
            {
                // Ids and a reason code only; the message body is never written to the audit log.
                string detail = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{{\"reason\":\"moderator_remove\",\"roomId\":\"{roomId.Value}\",\"messageId\":\"{messageId.Value}\"}}");
                AuditLogEntry audit = AuditLogEntry.Create(
                    organizationId,
                    actorId,
                    AuditAction.ChatMessageRemovedByModerator,
                    nowUtc,
                    targetMemberId: new MemberId(locked.SenderId),
                    detailJson: detail,
                    targetKind: AuditTargetKind.Message,
                    targetId: messageId.Value);
                await AuditLogWriter.InsertAuditLogAsync(session, organizationId, audit, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            // A recall carries no content and reaches every member: a device that still shows the text, or a quote of it, has to blank it.
            return new MessageMutationResult(MessageMutationStatus.Updated, updated, MessageHiddenMembers.Nobody);
        }
    }

    private static MessageMutationSubject ToSubject(LockedMessage locked)
        => new(
            new MemberId(locked.SenderId),
            (MessageKind)locked.Kind,
            locked.CreatedAt,
            locked.RecalledAt,
            locked.ExpiresAt,
            locked.AttachmentObjectId is not null,
            locked.Body,
            locked.HasPoll,
            locked.IsFileRemoved);

    private static async Task<LockedMessage?> LockMessageAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(MessageMutationSql.LockMessageForMutation, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = cmd.Parameters.AddWithValue(messageId.Value);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await ReadLockedMessageAsync(reader, ct).ConfigureAwait(false);
        }
    }

    // The posting rules travel with the message lock, so an edit costs no extra round trip. The room row is already locked by the
    // sequence allocation, and each statement takes its snapshot after that lock, as in RoomMessageAppender.
    private static async Task<(LockedMessage? Message, bool MayPost)> LockMessageForEditAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        CancellationToken ct)
    {
        using NpgsqlBatch batch = new(session.Connection, session.Transaction);

        NpgsqlBatchCommand message = new(MessageMutationSql.LockMessageForMutation);
        _ = message.Parameters.AddWithValue(organizationId.Value);
        _ = message.Parameters.AddWithValue(roomId.Value);
        _ = message.Parameters.AddWithValue(messageId.Value);
        batch.BatchCommands.Add(message);

        NpgsqlBatchCommand room = new(RoomMessageAppendSql.LockRoomRowForSend);
        _ = room.Parameters.AddWithValue(organizationId.Value);
        _ = room.Parameters.AddWithValue(roomId.Value);
        batch.BatchCommands.Add(room);

        NpgsqlBatchCommand role = new(RoomMessageAppendSql.GetSenderRoleForSend);
        _ = role.Parameters.AddWithValue(organizationId.Value);
        _ = role.Parameters.AddWithValue(roomId.Value);
        _ = role.Parameters.AddWithValue(actorId.Value);
        batch.BatchCommands.Add(role);

        // Returns a row for a direct room only.
        NpgsqlBatchCommand direct = new(RoomSendPrecheckSql.GetDirectMessageAllowedForRoom);
        _ = direct.Parameters.AddWithValue(organizationId.Value);
        _ = direct.Parameters.AddWithValue(roomId.Value);
        _ = direct.Parameters.AddWithValue(actorId.Value);
        batch.BatchCommands.Add(direct);

        NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            LockedMessage? locked = await ReadLockedMessageAsync(reader, ct).ConfigureAwait(false);

            _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return (locked, false);
            }

            RoomKind kind = (RoomKind)reader.GetInt16(0);
            RoomPostPolicy postPolicy = (RoomPostPolicy)reader.GetInt16(2);
            bool archived = !await reader.IsDBNullAsync(3, ct).ConfigureAwait(false);
            RoomMemberPermissions memberPermissions = (RoomMemberPermissions)reader.GetInt32(4);
            bool closed = !await reader.IsDBNullAsync(6, ct).ConfigureAwait(false);

            _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
            bool roomAllows = await reader.ReadAsync(ct).ConfigureAwait(false)
                && !archived
                && !closed
                && RoomAuthorizer.CanPostUnderRoomPolicy(kind, postPolicy, memberPermissions, (RoomMemberRole)reader.GetInt16(0));

            _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
            bool directRefused = await reader.ReadAsync(ct).ConfigureAwait(false) && !reader.GetBoolean(0);

            return (locked, roomAllows && !directRefused);
        }
    }

    private static async Task<LockedMessage?> ReadLockedMessageAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        return new LockedMessage(
            await reader.GetFieldValueAsync<long>(0, ct).ConfigureAwait(false),
            await reader.GetFieldValueAsync<Guid>(1, ct).ConfigureAwait(false),
            await reader.GetFieldValueAsync<short>(2, ct).ConfigureAwait(false),
            await reader.ReadNullableStringAsync(3, ct).ConfigureAwait(false),
            await reader.ReadNullableDateTimeOffsetAsync(4, ct).ConfigureAwait(false),
            await reader.ReadNullableDateTimeOffsetAsync(5, ct).ConfigureAwait(false),
            await reader.GetFieldValueAsync<DateTimeOffset>(6, ct).ConfigureAwait(false),
            await reader.ReadNullableGuidAsync(7, ct).ConfigureAwait(false),
            reader.GetBoolean(8),
            reader.GetBoolean(9));
    }

    private sealed record LockedMessage(
        long Seq,
        Guid SenderId,
        short Kind,
        string? Body,
        DateTimeOffset? RecalledAt,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset CreatedAt,
        Guid? AttachmentObjectId,
        bool HasPoll,
        bool IsFileRemoved);
}
