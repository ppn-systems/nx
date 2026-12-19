// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat;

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
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long modSeq;
            using (NpgsqlCommand seqCmd = new(ChatSql.AllocateNextRoomSeq, session.Connection, session.Transaction))
            {
                _ = seqCmd.Parameters.AddWithValue(organizationId.Value);
                _ = seqCmd.Parameters.AddWithValue(roomId.Value);
                object? scalar = await seqCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (scalar is not long allocated)
                {
                    return new MessageReactionResult(MessageReactionStatus.NotFound, null);
                }

                modSeq = allocated;
            }

            short kind;
            DateTimeOffset? recalledAt;
            DateTimeOffset? expiresAt;
            long seq;
            long clearedBeforeSeq;
            using (NpgsqlCommand lockCmd = new(ChatSql.LockMessageForReaction, session.Connection, session.Transaction))
            {
                _ = lockCmd.Parameters.AddWithValue(organizationId.Value);
                _ = lockCmd.Parameters.AddWithValue(roomId.Value);
                _ = lockCmd.Parameters.AddWithValue(messageId.Value);
                _ = lockCmd.Parameters.AddWithValue(actorId.Value);
                NpgsqlDataReader reader = await lockCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return new MessageReactionResult(MessageReactionStatus.NotFound, null);
                    }

                    seq = reader.GetInt64(0);
                    kind = reader.GetInt16(1);
                    recalledAt = await reader.ReadNullableDateTimeOffsetAsync(2, ct).ConfigureAwait(false);
                    expiresAt = await reader.ReadNullableDateTimeOffsetAsync(3, ct).ConfigureAwait(false);
                    clearedBeforeSeq = reader.GetInt64(4);
                }
            }

            if (emoji is not null
                && (kind != (short)MessageKind.User
                    || recalledAt is not null
                    || (expiresAt is { } expires && expires <= nowUtc)
                    || clearedBeforeSeq >= seq))
            {
                return new MessageReactionResult(MessageReactionStatus.NotReactable, null);
            }

            string? current;
            using (NpgsqlCommand currentCmd = new(ChatSql.GetOwnReactionEmoji, session.Connection, session.Transaction))
            {
                _ = currentCmd.Parameters.AddWithValue(organizationId.Value);
                _ = currentCmd.Parameters.AddWithValue(roomId.Value);
                _ = currentCmd.Parameters.AddWithValue(messageId.Value);
                _ = currentCmd.Parameters.AddWithValue(actorId.Value);
                current = await currentCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
            }

            if (emoji is null ? current is null : string.Equals(current, emoji, StringComparison.Ordinal))
            {
                return new MessageReactionResult(MessageReactionStatus.NoOp, null);
            }

            if (emoji is not null)
            {
                using NpgsqlCommand upsert = new(ChatSql.UpsertReaction, session.Connection, session.Transaction);
                _ = upsert.Parameters.AddWithValue(organizationId.Value);
                _ = upsert.Parameters.AddWithValue(roomId.Value);
                _ = upsert.Parameters.AddWithValue(messageId.Value);
                _ = upsert.Parameters.AddWithValue(actorId.Value);
                _ = upsert.Parameters.AddWithValue(emoji);
                _ = upsert.Parameters.AddWithValue(nowUtc);
                _ = await upsert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            else
            {
                using NpgsqlCommand delete = new(ChatSql.DeleteOwnReaction, session.Connection, session.Transaction);
                _ = delete.Parameters.AddWithValue(organizationId.Value);
                _ = delete.Parameters.AddWithValue(roomId.Value);
                _ = delete.Parameters.AddWithValue(messageId.Value);
                _ = delete.Parameters.AddWithValue(actorId.Value);
                _ = await delete.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            MessageRecord? updated = null;
            using (NpgsqlCommand bump = new(ChatSql.BumpMessageModSeq, session.Connection, session.Transaction))
            {
                _ = bump.Parameters.AddWithValue(organizationId.Value);
                _ = bump.Parameters.AddWithValue(roomId.Value);
                _ = bump.Parameters.AddWithValue(messageId.Value);
                _ = bump.Parameters.AddWithValue(modSeq);
                NpgsqlDataReader reader = await bump.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        updated = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
                    }
                }
            }

            if (updated is null)
            {
                return new MessageReactionResult(MessageReactionStatus.NotFound, null);
            }

            MessageRecord withChips = await ReactionAggregateReader
                .AttachNeutralAsync(session, organizationId, updated, ct)
                .ConfigureAwait(false);

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new MessageReactionResult(MessageReactionStatus.Updated, withChips);
        }
    }
}
