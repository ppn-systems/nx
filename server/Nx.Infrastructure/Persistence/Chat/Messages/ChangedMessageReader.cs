// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Board;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>
/// Completes the snapshot of a changed message inside the batch of the write: its reaction chips, its mentions, its poll and the members
/// who may not see it. The row snapshot of a write carries none of the four, and a client replaces its row with what is pushed.
/// </summary>
internal static class ChangedMessageReader
{
    /// <summary>Appends the four statements to <paramref name="batch"/>, after the write that returns the message row.</summary>
    internal static void AddCommands(NpgsqlBatch batch, OrganizationId organizationId, RoomId roomId, MessageId messageId)
    {
        ArgumentNullException.ThrowIfNull(batch);
        _ = ReactionAggregateReader.AddNeutralAggregateCommand(batch, organizationId, roomId, messageId);
        Add(batch, MessageHydrationSql.ListMentionsOfMessage, organizationId, roomId, messageId);
        Add(batch, MessageHydrationSql.ListMembersWhoMayNotSeeMessage, organizationId, roomId, messageId);
        batch.BatchCommands.Add(PollReader.CreateStateCommand(PollSql.ListStates, organizationId, [messageId.Value], MemberId.Empty));
    }

    /// <summary>
    /// Reads the results of <see cref="AddCommands"/>. <paramref name="reader"/> must sit on the result set of the message row,
    /// with that row already read into <paramref name="message"/>.
    /// </summary>
    internal static async Task<(MessageRecord Message, MessageHiddenMembers HiddenFrom)> ReadAsync(
        NpgsqlDataReader reader,
        MessageRecord message,
        CancellationToken ct)
    {
        _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
        Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> chips = await ReactionAggregateReader
            .ReadAggregatesAsync(reader, ct)
            .ConfigureAwait(false);

        _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
        List<MemberId> mentioned = await ReadMemberIdsAsync(reader, ct).ConfigureAwait(false);

        _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
        List<MemberId> hidden = await ReadMemberIdsAsync(reader, ct).ConfigureAwait(false);

        _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
        Dictionary<MessageId, PollRecord> polls = await PollReader.ReadAsync(reader, MemberId.Empty, ct).ConfigureAwait(false);

        MessageRecord snapshot = ReactionAggregateReader.ApplyNeutral(message, chips) with
        {
            MentionIds = mentioned,
            Poll = polls.GetValueOrDefault(message.Id),
        };
        return (snapshot, hidden.Count == 0 ? MessageHiddenMembers.Nobody : new MessageHiddenMembers(hidden));
    }

    private static void Add(NpgsqlBatch batch, string sql, OrganizationId organizationId, RoomId roomId, MessageId messageId)
    {
        NpgsqlBatchCommand command = new(sql);
        _ = command.Parameters.AddWithValue(organizationId.Value);
        _ = command.Parameters.AddWithValue(roomId.Value);
        _ = command.Parameters.AddWithValue(messageId.Value);
        batch.BatchCommands.Add(command);
    }

    private static async Task<List<MemberId>> ReadMemberIdsAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        List<MemberId> ids = [];
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            ids.Add(new MemberId(reader.GetGuid(0)));
        }

        return ids;
    }
}
