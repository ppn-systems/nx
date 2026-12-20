// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Loads aggregated reaction chips for a page of messages with one query inside an existing organization session.</summary>
internal static class ReactionAggregateReader
{
    /// <summary>
    /// Returns the chips per message id; messages without reactions are absent. A <see langword="null"/> <paramref name="viewer"/> yields viewer-neutral flags.
    /// </summary>
    internal static async Task<Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>>> LoadAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<MessageId> messageIds,
        MemberId? viewer,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(messageIds);

        Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> result = [];
        if (messageIds.Count == 0)
        {
            return result;
        }

        Guid[] ids = new Guid[messageIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = messageIds[i].Value;
        }

        using NpgsqlCommand cmd = new(ChatSql.ListReactionAggregates, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = cmd.Parameters.AddWithValue(ids);
        _ = cmd.Parameters.AddWithValue(viewer?.Value ?? Guid.Empty);
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await ReadAggregatesAsync(reader, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Reads an aggregate result (<c>message_id, emoji, count, viewer flag, reactors</c>) from an already open reader.</summary>
    internal static async Task<Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>>> ReadAggregatesAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        Dictionary<MessageId, List<MessageReactionSummary>> grouped = [];
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                MessageId messageId = new(reader.GetGuid(0));
                Guid[] reactors = await reader.GetFieldValueAsync<Guid[]>(4, ct).ConfigureAwait(false);
                MemberId[] reactorIds = new MemberId[reactors.Length];
                for (int i = 0; i < reactors.Length; i++)
                {
                    reactorIds[i] = new MemberId(reactors[i]);
                }

                if (!grouped.TryGetValue(messageId, out List<MessageReactionSummary>? list))
                {
                    list = [];
                    grouped[messageId] = list;
                }

                list.Add(new MessageReactionSummary(reader.GetString(1), reader.GetInt32(2), reader.GetBoolean(3), reactorIds));
            }
        }

        Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> result = [];
        foreach (KeyValuePair<MessageId, List<MessageReactionSummary>> pair in grouped)
        {
            result[pair.Key] = pair.Value;
        }

        return result;
    }

    /// <summary>Attaches viewer-neutral aggregates read in the current transaction to one message.</summary>
    internal static async Task<MessageRecord> AttachNeutralAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        MessageRecord message,
        CancellationToken ct)
    {
        Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> map = await LoadAsync(
            session,
            organizationId,
            message.RoomId,
            [message.Id],
            viewer: null,
            ct).ConfigureAwait(false);
        return map.TryGetValue(message.Id, out IReadOnlyList<MessageReactionSummary>? chips) ? message with { Reactions = chips } : message;
    }

    /// <summary>Adds the viewer-neutral aggregate statement for one message to <paramref name="batch"/> (the batch form of <see cref="AttachNeutralAsync"/>).</summary>
    internal static NpgsqlBatchCommand AddNeutralAggregateCommand(NpgsqlBatch batch, OrganizationId organizationId, RoomId roomId, MessageId messageId)
    {
        ArgumentNullException.ThrowIfNull(batch);
        NpgsqlBatchCommand command = new(ChatSql.ListReactionAggregates);
        _ = command.Parameters.AddWithValue(organizationId.Value);
        _ = command.Parameters.AddWithValue(roomId.Value);
        _ = command.Parameters.AddWithValue(new Guid[] { messageId.Value });
        _ = command.Parameters.AddWithValue(Guid.Empty);
        batch.BatchCommands.Add(command);
        return command;
    }

    /// <summary>Sets the chips of <paramref name="message"/> from <paramref name="map"/>; returns it untouched when it has none.</summary>
    internal static MessageRecord ApplyNeutral(MessageRecord message, Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return map.TryGetValue(message.Id, out IReadOnlyList<MessageReactionSummary>? chips) ? message with { Reactions = chips } : message;
    }

    /// <summary>Rebuilds <paramref name="page"/> with <see cref="MessageRecord.Reactions"/> set where a chip list exists; returns it untouched when <paramref name="map"/> is empty.</summary>
    internal static IReadOnlyList<MessageRecord> ApplyAggregates(
        IReadOnlyList<MessageRecord> page,
        Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> map)
    {
        if (map.Count == 0)
        {
            return page;
        }

        MessageRecord[] result = new MessageRecord[page.Count];
        for (int i = 0; i < result.Length; i++)
        {
            MessageRecord row = page[i];
            result[i] = map.TryGetValue(row.Id, out IReadOnlyList<MessageReactionSummary>? chips) ? row with { Reactions = chips } : row;
        }

        return result;
    }
}
