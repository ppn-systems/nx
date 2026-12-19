// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat;
using Nx.Contracts.Identity;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Infrastructure.Persistence.Chat;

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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long? allocated = await AllocateSeqAsync(session, organizationId, roomId, ct).ConfigureAwait(false);
            if (allocated is not { } modSeq)
            {
                return new MessageMutationResult(MessageMutationStatus.NotFound, null);
            }

            LockedMessage? locked = await LockMessageAsync(session, organizationId, roomId, messageId, ct).ConfigureAwait(false);
            if (locked is null)
            {
                return new MessageMutationResult(MessageMutationStatus.NotFound, null);
            }

            if (locked.SenderId != actorId.Value)
            {
                return new MessageMutationResult(MessageMutationStatus.NotAuthor, null);
            }

            if (locked.Kind != (short)MessageKind.User
                || locked.RecalledAt is not null
                || locked.AttachmentObjectId is not null
                || (locked.ExpiresAt is { } expires && expires <= nowUtc))
            {
                return new MessageMutationResult(MessageMutationStatus.NotEditable, null);
            }

            if (string.Equals(locked.Body, newBody, StringComparison.Ordinal))
            {
                return new MessageMutationResult(MessageMutationStatus.NoOp, null);
            }

            MessageRecord? updated;
            using (NpgsqlCommand cmd = new(ChatSql.ApplyMessageEdit, session.Connection, session.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(roomId.Value);
                _ = cmd.Parameters.AddWithValue(messageId.Value);
                _ = cmd.Parameters.AddWithValue(newBody);
                _ = cmd.Parameters.AddWithValue(nowUtc);
                _ = cmd.Parameters.AddWithValue(modSeq);
                updated = await ReadMessageAsync(cmd, ct).ConfigureAwait(false);
            }

            if (updated is null)
            {
                return new MessageMutationResult(MessageMutationStatus.NotFound, null);
            }

            updated = await ReactionAggregateReader.AttachNeutralAsync(session, organizationId, updated, ct).ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return new MessageMutationResult(MessageMutationStatus.Updated, updated);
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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long? allocated = await AllocateSeqAsync(session, organizationId, roomId, ct).ConfigureAwait(false);
            if (allocated is not { } modSeq)
            {
                return new MessageMutationResult(MessageMutationStatus.NotFound, null);
            }

            LockedMessage? locked = await LockMessageAsync(session, organizationId, roomId, messageId, ct).ConfigureAwait(false);
            if (locked is null)
            {
                return new MessageMutationResult(MessageMutationStatus.NotFound, null);
            }

            if (locked.Kind != (short)MessageKind.User)
            {
                return new MessageMutationResult(MessageMutationStatus.NotEditable, null);
            }

            if (locked.RecalledAt is not null)
            {
                return new MessageMutationResult(MessageMutationStatus.NoOp, null);
            }

            bool isAuthor = locked.SenderId == actorId.Value;
            bool moderatorRemoval;
            if (isAuthor)
            {
                bool withinWindow = nowUtc - locked.CreatedAt <= authorWindow;
                if (canRecallOwn && withinWindow)
                {
                    moderatorRemoval = false;
                }
                else if (canRemoveOthers)
                {
                    // A moderator or administrator may still recall their own old message; it is not an "others" removal, so no audit row.
                    moderatorRemoval = false;
                }
                else
                {
                    return new MessageMutationResult(
                        canRecallOwn ? MessageMutationStatus.WindowExpired : MessageMutationStatus.NotAuthor,
                        null);
                }
            }
            else if (canRemoveOthers)
            {
                moderatorRemoval = true;
            }
            else
            {
                return new MessageMutationResult(MessageMutationStatus.NotAuthor, null);
            }

            MessageRecord? updated;
            using (NpgsqlCommand cmd = new(ChatSql.ApplyMessageRecall, session.Connection, session.Transaction))
            {
                _ = cmd.Parameters.AddWithValue(organizationId.Value);
                _ = cmd.Parameters.AddWithValue(roomId.Value);
                _ = cmd.Parameters.AddWithValue(messageId.Value);
                _ = cmd.Parameters.AddWithValue(nowUtc);
                _ = cmd.Parameters.AddWithValue(actorId.Value);
                _ = cmd.Parameters.AddWithValue(modSeq);
                updated = await ReadMessageAsync(cmd, ct).ConfigureAwait(false);
            }

            if (updated is null)
            {
                return new MessageMutationResult(MessageMutationStatus.NotFound, null);
            }

            if (locked.AttachmentObjectId is { } attachmentObjectId)
            {
                using NpgsqlCommand retire = new(ChatSql.RetireRecalledAttachmentObject, session.Connection, session.Transaction);
                _ = retire.Parameters.AddWithValue(organizationId.Value);
                _ = retire.Parameters.AddWithValue(roomId.Value);
                _ = retire.Parameters.AddWithValue(attachmentObjectId);
                _ = retire.Parameters.AddWithValue(nowUtc);
                _ = await retire.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (NpgsqlCommand delReactions = new(ChatSql.DeleteReactionsForRecalledMessage, session.Connection, session.Transaction))
            {
                _ = delReactions.Parameters.AddWithValue(organizationId.Value);
                _ = delReactions.Parameters.AddWithValue(roomId.Value);
                _ = delReactions.Parameters.AddWithValue(messageId.Value);
                _ = await delReactions.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            List<Guid> mentioned = [];
            using (NpgsqlCommand delMentions = new(ChatSql.DeleteRecalledMessageMentions, session.Connection, session.Transaction))
            {
                _ = delMentions.Parameters.AddWithValue(organizationId.Value);
                _ = delMentions.Parameters.AddWithValue(roomId.Value);
                _ = delMentions.Parameters.AddWithValue(locked.Seq);
                NpgsqlDataReader reader = await delMentions.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        // Column 0 is the room id, which is always the recalled message's room; column 1 is the mentioned member.
                        mentioned.Add(await reader.GetFieldValueAsync<Guid>(1, ct).ConfigureAwait(false));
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
                using (NpgsqlCommand lockTargets = new(ChatSql.LockMentionTargets, session.Connection, session.Transaction))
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
                    using NpgsqlCommand recompute = new(ChatSql.RecomputeMentionCounts, session.Connection, session.Transaction);
                    _ = recompute.Parameters.AddWithValue(organizationId.Value);
                    _ = recompute.Parameters.AddWithValue(lockedRooms.ToArray());
                    _ = recompute.Parameters.AddWithValue(lockedMembers.ToArray());
                    _ = recompute.Parameters.AddWithValue(nowUtc);
                    _ = await recompute.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            using (NpgsqlCommand delOutbox = new(ChatSql.DeletePendingNotificationsForMessage, session.Connection, session.Transaction))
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
            return new MessageMutationResult(MessageMutationStatus.Updated, updated);
        }
    }

    private static async Task<long?> AllocateSeqAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(ChatSql.AllocateNextRoomSeq, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        object? scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return scalar is long seq ? seq : null;
    }

    private static async Task<LockedMessage?> LockMessageAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(ChatSql.LockMessageForMutation, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = cmd.Parameters.AddWithValue(messageId.Value);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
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
                await reader.ReadNullableGuidAsync(7, ct).ConfigureAwait(false));
        }
    }

    private static async Task<MessageRecord?> ReadMessageAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false)
                : null;
        }
    }

    private sealed record LockedMessage(
        long Seq,
        Guid SenderId,
        short Kind,
        string? Body,
        DateTimeOffset? RecalledAt,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset CreatedAt,
        Guid? AttachmentObjectId);
}
