// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>
/// PostgreSQL implementation of <see cref="IMessageReactionStore"/>. Lock order matches edit, recall and pin: room row (sequence allocation), then message row.
/// Every non-<see cref="MessageReactionStatus.Updated"/> exit returns without commit so the allocated sequence rolls back. This type never logs emoji or message text.
/// </summary>
public sealed class PostgresMessageReactionStore : IMessageReactionStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresMessageReactionStore"/>.</summary>
    public PostgresMessageReactionStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public Task<MessageReactionResult> SetReactionAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        string canonicalEmoji,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(canonicalEmoji);
        return this.ApplyAsync(organizationId, roomId, messageId, actorId, canonicalEmoji, nowUtc, ct);
    }

    /// <inheritdoc />
    public Task<MessageReactionResult> RemoveReactionAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
        => this.ApplyAsync(organizationId, roomId, messageId, actorId, null, nowUtc, ct);

    private async Task<MessageReactionResult> ApplyAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        string? emoji,
        DateTimeOffset nowUtc,
        CancellationToken ct)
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
                return new MessageReactionResult(MessageReactionStatus.NotFound, null, MessageHiddenMembers.Nobody);
            }

            short kind;
            DateTimeOffset? recalledAt;
            DateTimeOffset? expiresAt;
            long seq;
            long clearedBeforeSeq;
            bool isRoomClosed;
            string? current;

            // Batch A: lock the message, then read the caller's own emoji. Each statement takes its own READ COMMITTED snapshot,
            // so the own-emoji read sees a reaction the same member committed from another device while the lock was awaited.
            using (NpgsqlBatch lockBatch = new(session.Connection, session.Transaction))
            {
                NpgsqlBatchCommand lockCmd = lockBatch.CreateBatchCommand();
                lockCmd.CommandText = MessageReactionSql.LockMessageForReaction;
                _ = lockCmd.Parameters.AddWithValue(organizationId.Value);
                _ = lockCmd.Parameters.AddWithValue(roomId.Value);
                _ = lockCmd.Parameters.AddWithValue(messageId.Value);
                _ = lockCmd.Parameters.AddWithValue(actorId.Value);
                lockBatch.BatchCommands.Add(lockCmd);

                NpgsqlBatchCommand currentCmd = lockBatch.CreateBatchCommand();
                currentCmd.CommandText = MessageReactionSql.GetOwnReactionEmoji;
                _ = currentCmd.Parameters.AddWithValue(organizationId.Value);
                _ = currentCmd.Parameters.AddWithValue(roomId.Value);
                _ = currentCmd.Parameters.AddWithValue(messageId.Value);
                _ = currentCmd.Parameters.AddWithValue(actorId.Value);
                lockBatch.BatchCommands.Add(currentCmd);

                NpgsqlDataReader reader = await lockBatch.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return new MessageReactionResult(MessageReactionStatus.NotFound, null, MessageHiddenMembers.Nobody);
                    }

                    seq = reader.GetInt64(0);
                    kind = reader.GetInt16(1);
                    recalledAt = await reader.ReadNullableDateTimeOffsetAsync(2, ct).ConfigureAwait(false);
                    expiresAt = await reader.ReadNullableDateTimeOffsetAsync(3, ct).ConfigureAwait(false);
                    clearedBeforeSeq = reader.GetInt64(4);
                    isRoomClosed = reader.GetBoolean(5);

                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    current = await reader.ReadAsync(ct).ConfigureAwait(false) ? reader.GetString(0) : null;
                }
            }

            if (emoji is not null
                && (isRoomClosed
                    || kind != (short)MessageKind.User
                    || recalledAt is not null
                    || (expiresAt is { } expires && expires <= nowUtc)
                    || clearedBeforeSeq >= seq))
            {
                return new MessageReactionResult(MessageReactionStatus.NotReactable, null, MessageHiddenMembers.Nobody);
            }

            if (emoji is null ? current is null : string.Equals(current, emoji, StringComparison.Ordinal))
            {
                return new MessageReactionResult(MessageReactionStatus.NoOp, null, MessageHiddenMembers.Nobody);
            }

            // Batch B: write the reaction, bump mod_seq (RETURNING the message row) and read the viewer-neutral chips.
            MessageRecord? updated;
            MessageHiddenMembers hiddenFrom;
            using (NpgsqlBatch writeBatch = new(session.Connection, session.Transaction))
            {
                if (emoji is not null)
                {
                    NpgsqlBatchCommand upsert = writeBatch.CreateBatchCommand();
                    upsert.CommandText = MessageReactionSql.UpsertReaction;
                    _ = upsert.Parameters.AddWithValue(organizationId.Value);
                    _ = upsert.Parameters.AddWithValue(roomId.Value);
                    _ = upsert.Parameters.AddWithValue(messageId.Value);
                    _ = upsert.Parameters.AddWithValue(actorId.Value);
                    _ = upsert.Parameters.AddWithValue(emoji);
                    _ = upsert.Parameters.AddWithValue(nowUtc);
                    writeBatch.BatchCommands.Add(upsert);
                }
                else
                {
                    NpgsqlBatchCommand delete = writeBatch.CreateBatchCommand();
                    delete.CommandText = MessageReactionSql.DeleteOwnReaction;
                    _ = delete.Parameters.AddWithValue(organizationId.Value);
                    _ = delete.Parameters.AddWithValue(roomId.Value);
                    _ = delete.Parameters.AddWithValue(messageId.Value);
                    _ = delete.Parameters.AddWithValue(actorId.Value);
                    writeBatch.BatchCommands.Add(delete);
                }

                NpgsqlBatchCommand bump = writeBatch.CreateBatchCommand();
                bump.CommandText = MessageReactionSql.BumpMessageModSeq;
                _ = bump.Parameters.AddWithValue(organizationId.Value);
                _ = bump.Parameters.AddWithValue(roomId.Value);
                _ = bump.Parameters.AddWithValue(messageId.Value);
                _ = bump.Parameters.AddWithValue(modSeq);
                writeBatch.BatchCommands.Add(bump);

                ChangedMessageReader.AddCommands(writeBatch, organizationId, roomId, messageId);

                NpgsqlDataReader reader = await writeBatch.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await ChatSessionQueries.AdvanceToRowSetAsync(reader, ct).ConfigureAwait(false)
                        || !await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return new MessageReactionResult(MessageReactionStatus.NotFound, null, MessageHiddenMembers.Nobody);
                    }

                    MessageRecord row = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
                    (updated, hiddenFrom) = await ChangedMessageReader.ReadAsync(reader, row, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new MessageReactionResult(MessageReactionStatus.Updated, updated, hiddenFrom);
        }
    }
}
