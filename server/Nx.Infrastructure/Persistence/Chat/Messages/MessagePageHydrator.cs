// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Board;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>Hydrates mentions, reaction chips and polls of one room message page in a single batched round trip.</summary>
internal static class MessagePageHydrator
{
    /// <summary>
    /// Sends the mention and reaction statements as one batch on the session transaction and applies both to <paramref name="page"/>.
    /// The result equals mention hydration followed by reaction hydration. The session must already be pinned (first command executed).
    /// </summary>
    internal static async Task<IReadOnlyList<MessageRecord>> AttachRoomPageAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        List<MessageRecord> page,
        MemberId viewer,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(page);

        if (page.Count == 0)
        {
            return page;
        }

        long[] seqs = new long[page.Count];
        List<Guid> live = [];
        for (int i = 0; i < page.Count; i++)
        {
            seqs[i] = page[i].RoomSeq;
            if (page[i].RecalledAt is null)
            {
                live.Add(page[i].Id.Value);
            }
        }

        using NpgsqlBatch batch = new(session.Connection, session.Transaction);

        NpgsqlBatchCommand mentions = new(MessageHydrationSql.ListMessageMentionsForSeqs);
        _ = mentions.Parameters.AddWithValue(organizationId.Value);
        _ = mentions.Parameters.AddWithValue(roomId.Value);
        NpgsqlParameter seqsParam = new()
        {
            Value = seqs,
            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint,
        };
        _ = mentions.Parameters.Add(seqsParam);
        batch.BatchCommands.Add(mentions);

        bool withReactions = live.Count > 0;
        if (withReactions)
        {
            NpgsqlBatchCommand reactions = new(MessageHydrationSql.ListReactionAggregates);
            _ = reactions.Parameters.AddWithValue(organizationId.Value);
            _ = reactions.Parameters.AddWithValue(roomId.Value);
            _ = reactions.Parameters.AddWithValue(live.ToArray());
            _ = reactions.Parameters.AddWithValue(viewer.Value);
            batch.BatchCommands.Add(reactions);
            batch.BatchCommands.Add(PollReader.CreateStateCommand(PollSql.ListStates, organizationId, [.. live], viewer));
        }

        Dictionary<long, List<MemberId>> mentionsBySeq;
        Dictionary<MessageId, PollRecord> polls = [];
        Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> aggregates = [];
        NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            mentionsBySeq = await ChatSessionQueries.ReadMentionsBySeqAsync(reader, ct).ConfigureAwait(false);
            if (withReactions)
            {
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                aggregates = await ReactionAggregateReader.ReadAggregatesAsync(reader, ct).ConfigureAwait(false);
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                polls = await PollReader.ReadAsync(reader, viewer, ct).ConfigureAwait(false);
            }
        }

        IReadOnlyList<MessageRecord> hydrated = ChatSessionQueries.ApplyMentions(page, mentionsBySeq);
        return PollReader.Apply(ReactionAggregateReader.ApplyAggregates(hydrated, aggregates), polls);
    }

    /// <summary>
    /// Hydrates mentions and reaction chips of a page that may span rooms (search, oversee history) with one batched round trip.
    /// Mentions are keyed by <c>(room_id, seq)</c> because rooms share sequence numbers; mentions and chips attach only to non-recalled rows.
    /// A <see langword="null"/> <paramref name="viewer"/> is viewer-neutral. The session must already be pinned (first command executed).
    /// </summary>
    internal static async Task<IReadOnlyList<MessageRecord>> AttachCrossRoomPageAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        List<MessageRecord> page,
        MemberId? viewer,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(page);

        if (page.Count == 0)
        {
            return page;
        }

        Guid[] roomIds = new Guid[page.Count];
        long[] seqs = new long[page.Count];
        List<Guid> live = [];
        for (int i = 0; i < page.Count; i++)
        {
            roomIds[i] = page[i].RoomId.Value;
            seqs[i] = page[i].RoomSeq;
            if (page[i].RecalledAt is null)
            {
                live.Add(page[i].Id.Value);
            }
        }

        using NpgsqlBatch batch = new(session.Connection, session.Transaction);

        NpgsqlBatchCommand mentions = new(MessageHydrationSql.ListMessageMentionsForRoomSeqs);
        _ = mentions.Parameters.AddWithValue(organizationId.Value);
        _ = mentions.Parameters.Add(new NpgsqlParameter { Value = roomIds, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
        _ = mentions.Parameters.Add(new NpgsqlParameter { Value = seqs, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
        batch.BatchCommands.Add(mentions);

        bool withReactions = live.Count > 0;
        if (withReactions)
        {
            NpgsqlBatchCommand reactions = new(MessageHydrationSql.ListReactionAggregatesForMessages);
            _ = reactions.Parameters.AddWithValue(organizationId.Value);
            _ = reactions.Parameters.AddWithValue(live.ToArray());
            _ = reactions.Parameters.AddWithValue(viewer?.Value ?? Guid.Empty);
            batch.BatchCommands.Add(reactions);
            batch.BatchCommands.Add(PollReader.CreateStateCommand(PollSql.ListStates, organizationId, [.. live], viewer ?? MemberId.Empty));
        }

        Dictionary<(Guid RoomId, long Seq), List<MemberId>> mentionsByKey = [];
        Dictionary<MessageId, PollRecord> polls = [];
        Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> aggregates = [];
        NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                (Guid RoomId, long Seq) key = (reader.GetGuid(0), reader.GetInt64(1));
                if (!mentionsByKey.TryGetValue(key, out List<MemberId>? list))
                {
                    list = [];
                    mentionsByKey[key] = list;
                }

                list.Add(new MemberId(reader.GetGuid(2)));
            }

            if (withReactions)
            {
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                aggregates = await ReactionAggregateReader.ReadAggregatesAsync(reader, ct).ConfigureAwait(false);
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                polls = await PollReader.ReadAsync(reader, viewer ?? MemberId.Empty, ct).ConfigureAwait(false);
            }
        }

        for (int i = 0; i < page.Count; i++)
        {
            MessageRecord m = page[i];
            if (m.RecalledAt is null && mentionsByKey.TryGetValue((m.RoomId.Value, m.RoomSeq), out List<MemberId>? mentioned))
            {
                page[i] = m with { MentionIds = mentioned };
            }
        }

        return PollReader.Apply(ReactionAggregateReader.ApplyAggregates(page, aggregates), polls);
    }
}
