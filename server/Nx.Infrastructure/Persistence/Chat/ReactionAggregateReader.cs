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
        return await ReadAggregatesAsync(cmd, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the chips per message id for messages of any room of the organization (search across rooms); messages without reactions are absent.
    /// A <see langword="null"/> <paramref name="viewer"/> yields viewer-neutral flags.
    /// </summary>
    internal static async Task<Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>>> LoadForMessagesAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        IReadOnlyList<MessageId> messageIds,
        MemberId? viewer,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(messageIds);

        if (messageIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = new Guid[messageIds.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = messageIds[i].Value;
        }

        using NpgsqlCommand cmd = new(ChatSql.ListReactionAggregatesForMessages, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(ids);
        _ = cmd.Parameters.AddWithValue(viewer?.Value ?? Guid.Empty);
        return await ReadAggregatesAsync(cmd, ct).ConfigureAwait(false);
    }

    private static async Task<Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>>> ReadAggregatesAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        Dictionary<MessageId, List<MessageReactionSummary>> grouped = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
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

    /// <summary>Attaches viewer-aware aggregates to every non-recalled row of a page; recalled rows keep none.</summary>
    internal static async Task<IReadOnlyList<MessageRecord>> AttachAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<MessageRecord> page,
        MemberId viewer,
        CancellationToken ct)
    {
        List<MessageId> live = [];
        foreach (MessageRecord row in page)
        {
            if (row.RecalledAt is null)
            {
                live.Add(row.Id);
            }
        }

        if (live.Count == 0)
        {
            return page;
        }

        Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> map = await LoadAsync(
            session,
            organizationId,
            roomId,
            live,
            viewer,
            ct).ConfigureAwait(false);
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

    /// <summary>
    /// Attaches aggregates to every non-recalled row of a page that may span rooms (search, oversee). Returns the same list when nothing has reactions.
    /// A <see langword="null"/> <paramref name="viewer"/> is viewer-neutral.
    /// </summary>
    internal static async Task<IReadOnlyList<MessageRecord>> AttachPageAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        IReadOnlyList<MessageRecord> page,
        MemberId? viewer,
        CancellationToken ct)
    {
        List<MessageId> live = [];
        foreach (MessageRecord row in page)
        {
            if (row.RecalledAt is null)
            {
                live.Add(row.Id);
            }
        }

        if (live.Count == 0)
        {
            return page;
        }

        Dictionary<MessageId, IReadOnlyList<MessageReactionSummary>> map = await LoadForMessagesAsync(
            session,
            organizationId,
            live,
            viewer,
            ct).ConfigureAwait(false);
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
