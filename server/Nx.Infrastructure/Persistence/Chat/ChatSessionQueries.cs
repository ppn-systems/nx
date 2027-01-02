// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Shared transaction-scoped chat queries used by more than one chat persistence store.</summary>
internal static class ChatSessionQueries
{
    /// <summary>
    /// Allocates the next room sequence as the deferred first command of <paramref name="session"/> (tenant pin and allocation share one round trip).
    /// Returns <see langword="null"/> when the room does not exist in the organization. The session must have been opened with
    /// <see cref="OrganizationDbSession.OpenDeferredAsync"/>.
    /// </summary>
    internal static async Task<long?> AllocateNextRoomSeqFirstAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        NpgsqlBatchCommand first = session.CreateFirstCommand(RoomSeqSql.AllocateNextRoomSeq);
        _ = first.Parameters.AddWithValue(organizationId.Value);
        _ = first.Parameters.AddWithValue(roomId.Value);
        object? scalar = await session.ExecuteFirstScalarAsync(ct).ConfigureAwait(false);
        return scalar is long seq ? seq : null;
    }

    /// <summary>
    /// Advances <paramref name="reader"/> past leading result sets that carry no columns (a write without <c>RETURNING</c>) and returns
    /// whether it now sits on a row-returning result set.
    /// </summary>
    internal static async Task<bool> AdvanceToRowSetAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reader);
        while (reader.FieldCount == 0 && await reader.NextResultAsync(ct).ConfigureAwait(false))
        {
        }

        return reader.FieldCount > 0;
    }

    internal static async Task<(long LastSeq, bool TakesNoNewcomer)?> LockRoomForMembershipChangeAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoomMembershipSql.LockRoomForMembershipChange, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);

        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            return (reader.GetInt64(0), reader.GetBoolean(1));
        }
    }

    /// <summary>The room, read with <paramref name="sql"/> ($1 organization, $2 room), which says whether its row is locked.</summary>
    internal static async Task<RoomRecord?> ReadRoomAsync(
        OrganizationDbSession session,
        string sql,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = session.CreateCommand(sql, organizationId.Value, roomId.Value);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? await ChatDataReaderMapper.ReadRoomAsync(reader, ct).ConfigureAwait(false)
                : null;
        }
    }

    internal static async Task<RoomMemberRecord?> ReadRoomMemberAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = session.CreateCommand(RoomMembershipSql.GetRoomMember, organizationId.Value, roomId.Value, memberId.Value);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false)
                ? await ChatDataReaderMapper.ReadRoomMemberAsync(reader, ct).ConfigureAwait(false)
                : null;
        }
    }

    internal static async Task<bool> InsertRoomMemberCoreAsync(
        OrganizationDbSession session,
        RoomMemberRecord member,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoomMembershipSql.InsertRoomMemberOnConflictDoNothing, session.Connection, session.Transaction);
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

    /// <summary>
    /// Inserts every record of <paramref name="members"/> in one statement (already-members are skipped) and returns
    /// the records that were actually inserted, in input order.
    /// </summary>
    internal static async Task<List<MemberId>> InsertRoomMembersCoreAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<RoomMemberRecord> members,
        CancellationToken ct,
        List<ClosedRoomInvitation>? settledInvitations = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(members);

        if (members.Count == 0)
        {
            return [];
        }

        Guid[] memberIds = new Guid[members.Count];
        short[] roles = new short[members.Count];
        DateTimeOffset[] joinedAt = new DateTimeOffset[members.Count];
        long[] joinedSeq = new long[members.Count];
        long[] lastReadSeq = new long[members.Count];
        short[] notifyLevels = new short[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            RoomMemberRecord member = members[i];
            if (member.OrganizationId != organizationId || member.RoomId != roomId)
            {
                throw new ArgumentException("Every member record must belong to the target organization and room.", nameof(members));
            }

            memberIds[i] = member.MemberId.Value;
            roles[i] = (short)member.Role;
            joinedAt[i] = member.JoinedAt;
            joinedSeq[i] = member.JoinedSeq;
            lastReadSeq[i] = member.LastReadSeq;
            notifyLevels[i] = (short)member.NotifyLevel;
        }

        HashSet<Guid> inserted = [];
        using (NpgsqlBatch batch = new(session.Connection, session.Transaction))
        {
            if (settledInvitations is not null)
            {
                NpgsqlBatchCommand settle = new(RoomInvitationSql.SettleRoomInvitationsOfJoiningMembers);
                _ = settle.Parameters.AddWithValue(organizationId.Value);
                _ = settle.Parameters.AddWithValue(roomId.Value);
                _ = settle.Parameters.Add(new NpgsqlParameter { Value = memberIds, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
                _ = settle.Parameters.AddWithValue(joinedAt[0]);
                batch.BatchCommands.Add(settle);
            }

            NpgsqlBatchCommand insert = new(RoomMembershipSql.InsertRoomMembersOnConflictDoNothing);
            _ = insert.Parameters.AddWithValue(organizationId.Value);
            _ = insert.Parameters.AddWithValue(roomId.Value);
            _ = insert.Parameters.Add(new NpgsqlParameter { Value = memberIds, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
            _ = insert.Parameters.Add(new NpgsqlParameter { Value = roles, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint });
            _ = insert.Parameters.Add(new NpgsqlParameter { Value = joinedAt, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz });
            _ = insert.Parameters.Add(new NpgsqlParameter { Value = joinedSeq, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
            _ = insert.Parameters.Add(new NpgsqlParameter { Value = lastReadSeq, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
            _ = insert.Parameters.Add(new NpgsqlParameter { Value = notifyLevels, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint });
            batch.BatchCommands.Add(insert);

            NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (settledInvitations is not null)
                {
                    await ReadClosedInvitationsAsync(reader, settledInvitations, ct).ConfigureAwait(false);
                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                }

                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    _ = inserted.Add(reader.GetGuid(0));
                }
            }
        }

        // RETURNING order is not guaranteed: restore the caller's input order.
        List<MemberId> result = new(inserted.Count);
        for (int i = 0; i < members.Count; i++)
        {
            if (inserted.Remove(members[i].MemberId.Value))
            {
                result.Add(members[i].MemberId);
            }
        }

        return result;
    }

    internal static async Task<IReadOnlyList<RoomMemberRecord>> ListRoomMembersCoreAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(RoomMembershipSql.ListRoomMembers, session.Connection, session.Transaction);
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

    internal static async Task<IReadOnlyList<MessageRecord>> AttachMentionsAsync(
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

        Dictionary<long, List<MemberId>> mentionsBySeq;
        using (NpgsqlCommand cmd = new(MessageHydrationSql.ListMessageMentionsForSeqs, session.Connection, session.Transaction))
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
                mentionsBySeq = await ReadMentionsBySeqAsync(reader, ct).ConfigureAwait(false);
            }
        }

        return ApplyMentions(messages, mentionsBySeq);
    }

    /// <summary>Reads a <c>seq, member_id</c> result into mention lists keyed by room sequence.</summary>
    internal static async Task<Dictionary<long, List<MemberId>>> ReadMentionsBySeqAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        Dictionary<long, List<MemberId>> mentionsBySeq = [];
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

        return mentionsBySeq;
    }

    /// <summary>Sets <see cref="MessageRecord.MentionIds"/> on non-recalled rows; recalled rows keep none.</summary>
    internal static IReadOnlyList<MessageRecord> ApplyMentions(List<MessageRecord> messages, Dictionary<long, List<MemberId>> mentionsBySeq)
    {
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

    /// <summary>Reads the current <c>invitee_id, id</c> result set of a statement that closed pending invitations.</summary>
    internal static async Task ReadClosedInvitationsAsync(NpgsqlDataReader reader, List<ClosedRoomInvitation> closed, CancellationToken ct)
    {
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            closed.Add(new ClosedRoomInvitation(new MemberId(reader.GetGuid(0)), new RoomInvitationId(reader.GetGuid(1))));
        }
    }

    /// <summary>
    /// Deletes the membership, cancels the member's pending invitation to the room and decrements the member count, inside
    /// a transaction that already holds the room row lock.
    /// </summary>
    internal static async Task<(bool Removed, RoomInvitationId CancelledInvitationId)> RemoveRoomMemberCoreAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct)
    {
        bool deleted;
        List<ClosedRoomInvitation> cancelled = [];
        using (NpgsqlBatch batch = new(session.Connection, session.Transaction))
        {
            NpgsqlBatchCommand cancel = new(RoomInvitationSql.CancelRoomInvitationOfLeavingMember);
            NpgsqlBatchCommand delete = new(RoomMembershipSql.DeleteRoomMember);
            foreach (NpgsqlBatchCommand command in (ReadOnlySpan<NpgsqlBatchCommand>)[cancel, delete])
            {
                _ = command.Parameters.AddWithValue(organizationId.Value);
                _ = command.Parameters.AddWithValue(roomId.Value);
                _ = command.Parameters.AddWithValue(memberId.Value);
                batch.BatchCommands.Add(command);
            }

            NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                await ReadClosedInvitationsAsync(reader, cancelled, ct).ConfigureAwait(false);
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                deleted = await reader.ReadAsync(ct).ConfigureAwait(false);
            }
        }

        if (deleted)
        {
            using NpgsqlCommand decCmd = new(RoomMembershipSql.DecrementRoomMemberCount, session.Connection, session.Transaction);
            _ = decCmd.Parameters.AddWithValue(organizationId.Value);
            _ = decCmd.Parameters.AddWithValue(roomId.Value);
            _ = await decCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return (deleted, cancelled.Count > 0 ? cancelled[0].InvitationId : RoomInvitationId.Empty);
    }

    /// <summary>
    /// Removes <paramref name="memberId"/> from <paramref name="roomId"/>, cancels their pending invitation to it and decrements the
    /// member count in one transaction.
    /// </summary>
    internal static async Task<(bool Removed, RoomInvitationId CancelledInvitationId)> RemoveRoomMemberAsync(
        NpgsqlDataSource dataSource,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct)
    {
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(dataSource, organizationId, ct)
            .ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            _ = await LockRoomForMembershipChangeAsync(session, organizationId, roomId, ct).ConfigureAwait(false);

            (bool Removed, RoomInvitationId CancelledInvitationId) result = await RemoveRoomMemberCoreAsync(session, organizationId, roomId, memberId, ct)
                .ConfigureAwait(false);
            await session.CommitAsync(ct).ConfigureAwait(false);
            return result;
        }
    }
}
