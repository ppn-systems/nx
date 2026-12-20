// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Hydrates mentions and reaction chips of one room message page in a single batched round trip.</summary>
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

        NpgsqlBatchCommand mentions = new(ChatSql.ListMessageMentionsForSeqs);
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
            NpgsqlBatchCommand reactions = new(ChatSql.ListReactionAggregates);
            _ = reactions.Parameters.AddWithValue(organizationId.Value);
            _ = reactions.Parameters.AddWithValue(roomId.Value);
            _ = reactions.Parameters.AddWithValue(live.ToArray());
            _ = reactions.Parameters.AddWithValue(viewer.Value);
            batch.BatchCommands.Add(reactions);
        }

        Dictionary<long, List<MemberId>> mentionsBySeq;
        Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> aggregates = [];
        NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            mentionsBySeq = await ChatSessionQueries.ReadMentionsBySeqAsync(reader, ct).ConfigureAwait(false);
            if (withReactions)
            {
                _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                aggregates = await ReactionAggregateReader.ReadAggregatesAsync(reader, ct).ConfigureAwait(false);
            }
        }

        IReadOnlyList<MessageRecord> hydrated = ChatSessionQueries.ApplyMentions(page, mentionsBySeq);
        return ReactionAggregateReader.ApplyAggregates(hydrated, aggregates);
    }
}
