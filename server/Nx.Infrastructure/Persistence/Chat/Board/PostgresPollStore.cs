// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;

namespace Nx.Infrastructure.Persistence.Chat.Board;

/// <summary>
/// PostgreSQL implementation of <see cref="IPollStore"/>. A vote locks the poll row and nothing else, so it never queues behind the
/// room. Close takes the room, the message and then the poll, the order recall takes them in. This type never logs.
/// </summary>
public sealed class PostgresPollStore : IPollStore
{
    private readonly NpgsqlDataSource _dataSource;

    /// <summary>Initializes a new <see cref="PostgresPollStore"/>.</summary>
    public PostgresPollStore(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
    }

    /// <inheritdoc />
    public async Task<PollVoteResult> VoteAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId memberId,
        int optionMask,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            if (await LockPollAsync(session, organizationId, roomId, messageId, ct).ConfigureAwait(false) is not { } poll)
            {
                return new PollVoteResult(PollStoreStatus.NotFound, null);
            }

            if (await ReadMemberAsync(session, organizationId, roomId, messageId, memberId, nowUtc, ct).ConfigureAwait(false) is not { } member)
            {
                return new PollVoteResult(PollStoreStatus.NotFound, null);
            }

            if (member.RoomClosed || PollPolicy.IsClosed(poll.ClosedAt, poll.ClosesAt, nowUtc))
            {
                return new PollVoteResult(PollStoreStatus.Closed, null);
            }

            if (!PollPolicy.IsValidMask(optionMask, poll.OptionCount, poll.Multiple))
            {
                return new PollVoteResult(PollStoreStatus.Invalid, null);
            }

            bool changed = member.Mask != optionMask;
            if (changed)
            {
                using NpgsqlBatch write = new(session.Connection, session.Transaction);
                NpgsqlBatchCommand vote = new(optionMask == 0 ? PollSql.DeleteVote : PollSql.UpsertVote);
                _ = vote.Parameters.AddWithValue(organizationId.Value);
                _ = vote.Parameters.AddWithValue(messageId.Value);
                _ = vote.Parameters.AddWithValue(memberId.Value);
                if (optionMask != 0)
                {
                    _ = vote.Parameters.AddWithValue(optionMask);
                    _ = vote.Parameters.AddWithValue(nowUtc);
                }

                write.BatchCommands.Add(vote);

                NpgsqlBatchCommand raise = new(PollSql.RaiseVersion);
                _ = raise.Parameters.AddWithValue(organizationId.Value);
                _ = raise.Parameters.AddWithValue(messageId.Value);
                write.BatchCommands.Add(raise);
                _ = await write.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            PollRecord? state = await ReadStateAsync(session, organizationId, messageId, memberId, ct).ConfigureAwait(false);
            if (changed)
            {
                await session.CommitAsync(ct).ConfigureAwait(false);
            }

            return new PollVoteResult(changed ? PollStoreStatus.Updated : PollStoreStatus.NoOp, state);
        }
    }

    /// <inheritdoc />
    public async Task<PollCloseResult> CloseAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        OrganizationRole actorRole,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenDeferredAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            // Every exit before the commit rolls the sequence back, so the stream has no hole.
            long? allocated = await ChatSessionQueries
                .AllocateNextRoomSeqFirstAsync(session, organizationId, roomId, ct)
                .ConfigureAwait(false);
            if (allocated is not { } modSeq)
            {
                return Closed(PollStoreStatus.NotFound);
            }

            using (NpgsqlCommand lockMessage = new(MessageMutationSql.LockMessageForMutation, session.Connection, session.Transaction))
            {
                AddMessageKey(lockMessage, organizationId, roomId, messageId);
                if (await lockMessage.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
                {
                    return Closed(PollStoreStatus.NotFound);
                }
            }

            if (await LockPollAsync(session, organizationId, roomId, messageId, ct).ConfigureAwait(false) is not { } poll
                || await ReadMemberAsync(session, organizationId, roomId, messageId, actorId, nowUtc, ct).ConfigureAwait(false) is not { } member)
            {
                return Closed(PollStoreStatus.NotFound);
            }

            if (member.RoomClosed)
            {
                return Closed(PollStoreStatus.Closed);
            }

            if (!RoomAuthorizer.CanClosePoll(member.RoomKind, member.Role, actorRole, member.AuthorId == actorId))
            {
                return Closed(PollStoreStatus.Forbidden);
            }

            if (PollPolicy.IsClosed(poll.ClosedAt, poll.ClosesAt, nowUtc))
            {
                return Closed(PollStoreStatus.NoOp);
            }

            MessageRecord updated;
            MessageHiddenMembers hiddenFrom;
            using (NpgsqlBatch batch = new(session.Connection, session.Transaction))
            {
                NpgsqlBatchCommand close = new(PollSql.Close);
                _ = close.Parameters.AddWithValue(organizationId.Value);
                _ = close.Parameters.AddWithValue(messageId.Value);
                _ = close.Parameters.AddWithValue(nowUtc);
                _ = close.Parameters.AddWithValue(actorId.Value);
                batch.BatchCommands.Add(close);

                NpgsqlBatchCommand bump = new(MessageReactionSql.BumpMessageModSeq);
                _ = bump.Parameters.AddWithValue(organizationId.Value);
                _ = bump.Parameters.AddWithValue(roomId.Value);
                _ = bump.Parameters.AddWithValue(messageId.Value);
                _ = bump.Parameters.AddWithValue(modSeq);
                batch.BatchCommands.Add(bump);
                ChangedMessageReader.AddCommands(batch, organizationId, roomId, messageId);

                NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (!await ChatSessionQueries.AdvanceToRowSetAsync(reader, ct).ConfigureAwait(false)
                        || !await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        return Closed(PollStoreStatus.NotFound);
                    }

                    MessageRecord row = await ChatDataReaderMapper.ReadMessageRowAsync(reader, ct).ConfigureAwait(false);
                    (updated, hiddenFrom) = await ChangedMessageReader.ReadAsync(reader, row, ct).ConfigureAwait(false);
                }
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
            return new PollCloseResult(PollStoreStatus.Updated, updated, hiddenFrom);
        }
    }

    /// <inheritdoc />
    public async Task<PollSnapshot?> ReadForPushAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, CancellationToken ct = default)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand states = session.CreateFirstCommand(PollSql.ListStatesForPush);
            PollReader.AddStateParameters(states, organizationId, [messageId.Value], MemberId.Empty);
            NpgsqlBatchCommand hidden = session.AddToFirstBatch(MessageHydrationSql.ListMembersWhoMayNotSeeMessage);
            _ = hidden.Parameters.AddWithValue(organizationId.Value);
            _ = hidden.Parameters.AddWithValue(roomId.Value);
            _ = hidden.Parameters.AddWithValue(messageId.Value);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Dictionary<MessageId, PollRecord> polls = await PollReader.ReadAsync(reader, MemberId.Empty, ct).ConfigureAwait(false);
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                List<MemberId> hiddenFrom = [];
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    hiddenFrom.Add(new MemberId(reader.GetGuid(0)));
                }

                return polls.TryGetValue(messageId, out PollRecord? poll)
                    ? new PollSnapshot(poll, new MessageHiddenMembers(hiddenFrom))
                    : null;
            }
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<(MessageId MessageId, PollRecord Poll)>> GetPollsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId viewer,
        IReadOnlyList<MessageId> messageIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        Guid[] ids = new Guid[messageIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = messageIds[i].Value;
        }

        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand states = session.CreateFirstCommand(PollSql.ListStatesVisibleToMember);
            PollReader.AddStateParameters(states, organizationId, ids, viewer);
            _ = states.Parameters.AddWithValue(roomId.Value);
            _ = states.Parameters.AddWithValue(nowUtc);

            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Dictionary<MessageId, PollRecord> polls = await PollReader.ReadAsync(reader, viewer, ct).ConfigureAwait(false);
                List<(MessageId, PollRecord)> result = new(polls.Count);
                for (int i = 0; i < messageIds.Count; i++)
                {
                    if (polls.Remove(messageIds[i], out PollRecord? poll))
                    {
                        result.Add((messageIds[i], poll));
                    }
                }

                return result;
            }
        }
    }

    /// <inheritdoc />
    public async Task<PollVoterPage> ListVotersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId viewer,
        MessageId messageId,
        int optionIndex,
        Guid afterMemberId,
        int limit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        IReadOnlyList<(MessageId MessageId, PollRecord Poll)> visible = await this
            .GetPollsAsync(organizationId, roomId, viewer, [messageId], nowUtc, ct)
            .ConfigureAwait(false);
        if (visible.Count == 0)
        {
            return new PollVoterPage(PollStoreStatus.NotFound, [], false);
        }

        PollRecord poll = visible[0].Poll;
        if (poll.Anonymous)
        {
            return new PollVoterPage(PollStoreStatus.Forbidden, [], false);
        }

        if (optionIndex < 0 || optionIndex >= poll.Options.Count)
        {
            return new PollVoterPage(PollStoreStatus.Invalid, [], false);
        }

        OrganizationDbSession session = await OrganizationDbSession
            .OpenReadAsync(_dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            NpgsqlBatchCommand cmd = session.CreateFirstCommand(PollSql.ListVoters);
            _ = cmd.Parameters.AddWithValue(organizationId.Value);
            _ = cmd.Parameters.AddWithValue(roomId.Value);
            _ = cmd.Parameters.AddWithValue(messageId.Value);
            _ = cmd.Parameters.AddWithValue(optionIndex);
            _ = cmd.Parameters.AddWithValue(afterMemberId);
            _ = cmd.Parameters.AddWithValue(limit + 1);

            List<PollVoterRecord> voters = [];
            NpgsqlDataReader reader = await session.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    voters.Add(new PollVoterRecord(new MemberId(reader.GetGuid(0)), reader.GetString(1), reader.GetBoolean(2)));
                }
            }

            bool hasMore = voters.Count > limit;
            if (hasMore)
            {
                voters.RemoveAt(voters.Count - 1);
            }

            return new PollVoterPage(PollStoreStatus.Updated, voters, hasMore);
        }
    }

    private static PollCloseResult Closed(PollStoreStatus status) => new(status, null, MessageHiddenMembers.Nobody);

    private static void AddMessageKey(NpgsqlCommand command, OrganizationId organizationId, RoomId roomId, MessageId messageId)
    {
        _ = command.Parameters.AddWithValue(organizationId.Value);
        _ = command.Parameters.AddWithValue(roomId.Value);
        _ = command.Parameters.AddWithValue(messageId.Value);
    }

    private static async Task<LockedPoll?> LockPollAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(PollSql.LockPoll, session.Connection, session.Transaction);
        AddMessageKey(cmd, organizationId, roomId, messageId);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? new LockedPoll(
                    reader.GetInt32(0),
                    reader.GetBoolean(1),
                    await reader.ReadNullableDateTimeOffsetAsync(3, ct).ConfigureAwait(false),
                    await reader.ReadNullableDateTimeOffsetAsync(4, ct).ConfigureAwait(false))
                : null;
        }
    }

    // Its own statement after the lock, so its snapshot sees what committed during the wait.
    private static async Task<PollMember?> ReadMemberAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(PollSql.GetMemberOfPoll, session.Connection, session.Transaction);
        AddMessageKey(cmd, organizationId, roomId, messageId);
        _ = cmd.Parameters.AddWithValue(memberId.Value);
        _ = cmd.Parameters.AddWithValue(nowUtc);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? new PollMember(
                    (RoomKind)reader.GetInt16(0),
                    reader.GetBoolean(1),
                    (RoomMemberRole)reader.GetInt16(2),
                    new MemberId(reader.GetGuid(3)),
                    reader.GetInt32(4))
                : null;
        }
    }

    private static async Task<PollRecord?> ReadStateAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MessageId messageId,
        MemberId viewer,
        CancellationToken ct)
    {
        using NpgsqlBatch batch = new(session.Connection, session.Transaction);
        batch.BatchCommands.Add(PollReader.CreateStateCommand(PollSql.ListStates, organizationId, [messageId.Value], viewer));
        NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return (await PollReader.ReadAsync(reader, viewer, ct).ConfigureAwait(false)).GetValueOrDefault(messageId);
        }
    }

    private sealed record LockedPoll(int OptionCount, bool Multiple, DateTimeOffset? ClosesAt, DateTimeOffset? ClosedAt);

    private sealed record PollMember(RoomKind RoomKind, bool RoomClosed, RoomMemberRole Role, MemberId AuthorId, int Mask);
}
