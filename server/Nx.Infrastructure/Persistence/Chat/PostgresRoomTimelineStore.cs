// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Messages.S2C;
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
    /// Statements: (1) idempotency lookup before the lock, sharing its round trip with the tenant pin; then <see cref="RoomMessageAppender"/> runs (2) batch 1, one pipelined
    /// round trip that takes the room row lock and then, as separate statements (each with its own READ COMMITTED snapshot, so the
    /// sender role read still sees a membership change committed while the lock was awaited), reads the sender role, the reply
    /// target when replying, and the member list; (3) batch 2, one pipelined round trip with sequence allocation plus message insert
    /// and, when there is anything to write, the single fan-out statement for mentions and notification outbox rows. The sequence is
    /// known to be <c>last_seq + 1</c> because the locked row cannot change until commit. The lock is held across batch 2 and the
    /// commit only.
    /// </remarks>
    public async Task<ChatStoreAppendResult> AppendMessageAsync(
        OrganizationId organizationId,
        ChatStoreAppendRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            // The pin travels with the idempotency lookup. Without a client id there is no lookup to carry it.
            OrganizationDbSession session = request.ClientMessageId is null
                ? await OrganizationDbSession.OpenAsync(_dataSource, organizationId, ct).ConfigureAwait(false)
                : await OrganizationDbSession.OpenDeferredAsync(_dataSource, organizationId, ct).ConfigureAwait(false);
            await using (session.ConfigureAwait(false))
            {
                if (request.ClientMessageId is { } clientMsgId)
                {
                    MessageRecord? existing = await FindMessageByIdempotencyCoreAsync(
                        session,
                        organizationId,
                        request.SenderId,
                        clientMsgId,
                        withPoll: request.Poll is not null,
                        first: true,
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

                ChatStoreAppendResult result = await RoomMessageAppender
                    .AppendAsync(session, organizationId, request, ct)
                    .ConfigureAwait(false);
                if (result.Status == ChatStoreAppendStatus.Appended)
                {
                    await session.CommitAsync(ct).ConfigureAwait(false);
                }
                else if (result.Status == ChatStoreAppendStatus.AttachmentUnavailable && request.ClientMessageId is { } repeatedId)
                {
                    // The same send may have been stored while this one waited for the room; it keeps answering as stored.
                    MessageRecord? stored = await FindMessageByIdempotencyCoreAsync(
                        session,
                        organizationId,
                        request.SenderId,
                        repeatedId,
                        withPoll: request.Poll is not null,
                        first: false,
                        ct).ConfigureAwait(false);
                    if (stored is not null)
                    {
                        return new ChatStoreAppendResult
                        {
                            Status = ChatStoreAppendStatus.Duplicate,
                            Message = stored,
                        };
                    }
                }

                // The room is still locked and nothing was written for the message, so this commits the retirement alone.
                if (result.Status == ChatStoreAppendStatus.AttachmentUnavailable
                    && request.AttachmentObjectId is { } copy
                    && request.ForwardedObjectId is { } source
                    && source != copy)
                {
                    using NpgsqlCommand retire = new(StorageSql.RetireRefusedForwardCopy, session.Connection, session.Transaction);
                    _ = retire.Parameters.AddWithValue(organizationId.Value);
                    _ = retire.Parameters.AddWithValue(copy.Value);
                    _ = retire.Parameters.AddWithValue(request.NowUtc.UtcDateTime);
                    _ = await retire.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    await session.CommitAsync(ct).ConfigureAwait(false);
                }

                return result;
            }
        }
        catch (PostgresException ex)
            when (ex.SqlState == UniqueViolationSqlState
                && string.Equals(ex.ConstraintName, MessageIdemConstraintName, StringComparison.Ordinal)
                && request.ClientMessageId is { } clientMsgId)
        {
            OrganizationDbSession retrySession = await OrganizationDbSession
                .OpenDeferredAsync(_dataSource, organizationId, ct)
                .ConfigureAwait(false);
            await using (retrySession.ConfigureAwait(false))
            {
                MessageRecord? existing = await FindMessageByIdempotencyCoreAsync(
                    retrySession,
                    organizationId,
                    request.SenderId,
                    clientMsgId,
                    withPoll: request.Poll is not null,
                    first: true,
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
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // The lock and the update are two statements in one round trip: the update's snapshot is taken after the lock wait.
            NpgsqlBatchCommand lockMember = session.CreateFirstCommand(RoomPreferenceSql.LockRoomMember);
            _ = lockMember.Parameters.AddWithValue(organizationId.Value);
            _ = lockMember.Parameters.AddWithValue(roomId.Value);
            _ = lockMember.Parameters.AddWithValue(memberId.Value);
            NpgsqlBatchCommand update = session.AddToFirstBatch(RoomTimelineSql.MarkRoomRead);
            _ = update.Parameters.AddWithValue(organizationId.Value);
            _ = update.Parameters.AddWithValue(roomId.Value);
            _ = update.Parameters.AddWithValue(memberId.Value);
            _ = update.Parameters.AddWithValue(upToRoomSeq);

            (long LastReadSeq, int MentionCount)? result = null;
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                // The update's result follows the lock's; a non-member gets no row from either.
                if (await reader.NextResultAsync(ct).ConfigureAwait(false) && await reader.ReadAsync(ct).ConfigureAwait(false))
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
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomTimelineSql.SyncRooms);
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
    public async Task<RoomDelta> SyncRoomDeltaAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        long sinceModSeq,
        int limit,
        long lowestHeldSeq = 0,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            List<MessageRecord> delta = [];
            NpgsqlBatchCommand first = session.CreateFirstCommand(RoomTimelineSql.SyncRoomDelta);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(roomId.Value);
            _ = first.Parameters.AddWithValue(sinceModSeq);
            _ = first.Parameters.AddWithValue(limit + 1);
            _ = first.Parameters.AddWithValue(memberId.Value);
            _ = first.Parameters.AddWithValue(lowestHeldSeq);
            _ = first.Parameters.AddWithValue(SyncRoomReply.MaxHiddenMessageIds + 1);

            long clearedUpTo = 0;
            Guid[] hidden = [];
            NpgsqlDataReader deltaReader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (deltaReader.ConfigureAwait(false))
            {
                // The member's two columns follow the message columns; without a changed message those are all null.
                int clearedOrdinal = deltaReader.FieldCount - 2;
                while (await deltaReader.ReadAsync(ct).ConfigureAwait(false))
                {
                    clearedUpTo = deltaReader.GetInt64(clearedOrdinal);
                    hidden = await deltaReader.GetFieldValueAsync<Guid[]>(clearedOrdinal + 1, ct).ConfigureAwait(false);
                    if (!await deltaReader.IsDBNullAsync(0, ct).ConfigureAwait(false))
                    {
                        delta.Add(await ChatDataReaderMapper.ReadMessageRowAsync(deltaReader, ct).ConfigureAwait(false));
                    }
                }
            }

            // Too many changes, or more hidden ids than one reply names: the newest page replaces the client's copy.
            // The hidden ids are still named when they fit.
            bool limited = delta.Count > limit || hidden.Length > SyncRoomReply.MaxHiddenMessageIds;
            List<MessageRecord> page;
            if (limited)
            {
                page = [];
                using NpgsqlCommand newestCmd = new(RoomTimelineSql.GetNewestRoomMessages, session.Connection, session.Transaction);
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

            IReadOnlyList<MessageRecord> hydrated = await MessagePageHydrator.AttachRoomPageAsync(session, organizationId, roomId, page, memberId, ct).ConfigureAwait(false);

            return new RoomDelta(limited, hydrated, clearedUpTo, hidden.Length > SyncRoomReply.MaxHiddenMessageIds ? [] : hidden);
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
        (long _, bool hasMore, IReadOnlyList<MessageRecord> messages) = await this
            .ReadHistoryPageAsync(organizationId, roomId, memberId, RoomTimelineSql.GetRoomHistoryBefore, beforeRoomSeq, lead: null, limit, ct)
            .ConfigureAwait(false);
        return (hasMore, messages);
    }

    /// <inheritdoc />
    public Task<(long BeforeRoomSeq, bool HasMore, IReadOnlyList<MessageRecord> Messages)> GetRoomHistoryAroundAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        MessageId messageId,
        int lead,
        int limit,
        CancellationToken ct = default)
        => this.ReadHistoryPageAsync(organizationId, roomId, memberId, RoomTimelineSql.GetRoomHistoryAround, messageId.Value, lead, limit, ct);

    // The statement's $3 is the bound, or with a lead the message the bound is taken from; then the bound is read back.
    private async Task<(long BeforeRoomSeq, bool HasMore, IReadOnlyList<MessageRecord> Messages)> ReadHistoryPageAsync<TFrom>(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        string sql,
        TFrom from,
        int? lead,
        int limit,
        CancellationToken ct)
        where TFrom : struct
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            long bound = 0;
            List<MessageRecord> rows = [];
            {
                NpgsqlBatchCommand first = session.CreateFirstCommand(sql);
                _ = first.Parameters.AddWithValue(organizationId.Value);
                _ = first.Parameters.AddWithValue(roomId.Value);
                _ = first.Parameters.AddWithValue(from);
                _ = first.Parameters.AddWithValue(limit + 1);
                _ = first.Parameters.AddWithValue(memberId.Value);
                if (lead is { } above)
                {
                    _ = first.Parameters.AddWithValue(above);
                }

                NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        if (lead is not null)
                        {
                            bound = reader.GetInt64(reader.FieldCount - 1);
                        }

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

            IReadOnlyList<MessageRecord> hydrated = await MessagePageHydrator.AttachRoomPageAsync(session, organizationId, roomId, rows, memberId, ct).ConfigureAwait(false);

            return (bound, hasMore, hydrated);
        }
    }

    private static async Task<MessageRecord?> FindMessageByIdempotencyCoreAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MemberId senderId,
        Guid clientMessageId,
        bool withPoll,
        bool first,
        CancellationToken ct)
    {
        MessageRecord? found = null;
        NpgsqlCommand? cmd = null;
        NpgsqlParameterCollection parameters;
        if (first)
        {
            parameters = session.CreateFirstCommand(RoomTimelineSql.FindMessageByIdempotency).Parameters;
        }
        else
        {
            cmd = new(RoomTimelineSql.FindMessageByIdempotency, session.Connection, session.Transaction);
            parameters = cmd.Parameters;
        }

        using (cmd)
        {
            _ = parameters.AddWithValue(organizationId.Value);
            _ = parameters.AddWithValue(senderId.Value);
            _ = parameters.AddWithValue(clientMessageId);

            NpgsqlDataReader reader = cmd is null
                ? await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false)
                : await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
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

        if (!withPoll)
        {
            return hydrated[0];
        }

        // A repeated create answers with the first message and its poll, with the sender's own choice.
        using NpgsqlBatch polls = new(session.Connection, session.Transaction);
        polls.BatchCommands.Add(PollReader.CreateStateCommand(PollSql.ListStates, organizationId, [found.Id.Value], senderId));
        NpgsqlDataReader pollReader = await polls.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (pollReader.ConfigureAwait(false))
        {
            return PollReader.Apply(hydrated, await PollReader.ReadAsync(pollReader, senderId, ct).ConfigureAwait(false))[0];
        }
    }
}
