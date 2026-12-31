// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat.Board;

/// <summary>Reads poll states and attaches them to message records.</summary>
internal static class PollReader
{
    /// <summary>A statement of <see cref="PollSql"/> that reads states, with its three common parameters.</summary>
    internal static NpgsqlBatchCommand CreateStateCommand(string sql, OrganizationId organizationId, Guid[] messageIds, MemberId viewer)
    {
        NpgsqlBatchCommand command = new(sql);
        AddStateParameters(command, organizationId, messageIds, viewer);
        return command;
    }

    /// <summary>Adds the three common parameters of a state statement to <paramref name="command"/>.</summary>
    internal static void AddStateParameters(NpgsqlBatchCommand command, OrganizationId organizationId, Guid[] messageIds, MemberId viewer)
    {
        _ = command.Parameters.AddWithValue(organizationId.Value);
        _ = command.Parameters.AddWithValue(messageIds);
        _ = command.Parameters.AddWithValue(viewer.Value);
    }

    /// <summary>Reads the result of a state statement. An empty <paramref name="viewer"/> yields states without a choice.</summary>
    internal static async Task<Dictionary<MessageId, PollRecord>> ReadAsync(NpgsqlDataReader reader, MemberId viewer, CancellationToken ct)
    {
        Dictionary<MessageId, PollRecord> polls = [];
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            polls[new MessageId(reader.GetGuid(0))] = new PollRecord
            {
                Options = await reader.GetFieldValueAsync<string[]>(1, ct).ConfigureAwait(false),
                Multiple = reader.GetBoolean(2),
                Anonymous = reader.GetBoolean(3),
                ClosesAt = await reader.ReadNullableDateTimeOffsetAsync(4, ct).ConfigureAwait(false),
                ClosedAt = await reader.ReadNullableDateTimeOffsetAsync(5, ct).ConfigureAwait(false),
                Version = reader.GetInt64(6),
                VoterCount = reader.GetInt32(7),
                Counts = await reader.GetFieldValueAsync<int[]>(8, ct).ConfigureAwait(false),
                ViewerMask = reader.GetInt32(9),
                HasViewerMask = !viewer.IsEmpty,
            };
        }

        return polls;
    }

    /// <summary>Sets <see cref="MessageRecord.Poll"/> where one exists.</summary>
    internal static IReadOnlyList<MessageRecord> Apply(IReadOnlyList<MessageRecord> page, Dictionary<MessageId, PollRecord> polls)
    {
        if (polls.Count == 0)
        {
            return page;
        }

        MessageRecord[] result = new MessageRecord[page.Count];
        for (int i = 0; i < result.Length; i++)
        {
            MessageRecord row = page[i];
            result[i] = polls.TryGetValue(row.Id, out PollRecord? poll) ? row with { Poll = poll } : row;
        }

        return result;
    }
}
