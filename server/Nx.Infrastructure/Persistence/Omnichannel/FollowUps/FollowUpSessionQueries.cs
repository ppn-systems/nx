// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.FollowUps;

namespace Nx.Infrastructure.Persistence.Omnichannel.FollowUps;

/// <summary>Follow-up reads and merge writes that run inside a transaction of their caller.</summary>
internal static class FollowUpSessionQueries
{
    internal static async Task<FollowUpRecord?> ReadOneAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            return await reader.ReadAsync(ct).ConfigureAwait(false) ? await ReadAsync(reader, ct).ConfigureAwait(false) : null;
        }
    }

    internal static async Task<FollowUpRecord> ReadAsync(NpgsqlDataReader reader, CancellationToken ct, int at = 0)
        => new()
        {
            Id = reader.GetGuid(at + 0),
            ContactId = reader.GetGuid(at + 1),
            ConversationId = await reader.ReadNullableGuidAsync(at + 2, ct).ConfigureAwait(false) ?? Guid.Empty,
            Kind = (Nx.Contracts.Omnichannel.FollowUps.FollowUpKind)(byte)reader.GetInt16(at + 3),
            Note = reader.GetString(at + 4),
            DueAt = await reader.GetFieldValueAsync<DateTimeOffset>(at + 5, ct).ConfigureAwait(false),
            MemberId = reader.GetGuid(at + 6),
            CreatedByMemberId = reader.GetGuid(at + 7),
            CreatedAt = await reader.GetFieldValueAsync<DateTimeOffset>(at + 8, ct).ConfigureAwait(false),
            Version = reader.GetInt32(at + 9),
            DoneAt = await reader.ReadNullableDateTimeOffsetAsync(at + 10, ct).ConfigureAwait(false),
            DoneByMemberId = await reader.ReadNullableGuidAsync(at + 11, ct).ConfigureAwait(false),
        };

    /// <summary>
    /// Moves the follow-ups of the merged contacts to the survivor. Returns whether an open one moved or was cancelled,
    /// with the survivor's open one afterwards. The caller holds the conversation and contact locks of the merge.
    /// </summary>
    internal static async Task<(bool Changed, FollowUpRecord? Open)> MergeAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid survivorId,
        Guid[] sourceIds,
        DateTimeOffset now,
        CancellationToken ct)
    {
        int cancelled;
        using (NpgsqlCommand cancel = new(FollowUpSql.CancelLaterOpenOnMerge, session.Connection, session.Transaction))
        {
            _ = cancel.Parameters.AddWithValue(organizationId.Value);
            _ = cancel.Parameters.AddWithValue((Guid[])[survivorId, .. sourceIds]);
            _ = cancel.Parameters.AddWithValue(now);
            cancelled = await cancel.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        int moved;
        using (NpgsqlCommand move = new(FollowUpSql.MoveOnMerge, session.Connection, session.Transaction))
        {
            _ = move.Parameters.AddWithValue(organizationId.Value);
            _ = move.Parameters.AddWithValue(sourceIds);
            _ = move.Parameters.AddWithValue(survivorId);
            moved = await move.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        FollowUpRecord? open = await ReadOpenAsync(session, organizationId, survivorId, ct).ConfigureAwait(false);
        int placed = 0;
        if (open is { } && open.ConversationId == Guid.Empty)
        {
            using NpgsqlCommand place = new(FollowUpSql.SetConversationForMerge, session.Connection, session.Transaction);
            _ = place.Parameters.AddWithValue(organizationId.Value);
            _ = place.Parameters.AddWithValue(open.MemberId);
            _ = place.Parameters.AddWithValue(survivorId);
            placed = await place.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            if (placed > 0)
            {
                open = await ReadOpenAsync(session, organizationId, survivorId, ct).ConfigureAwait(false);
            }
        }

        return cancelled == 0 && moved == 0 && placed == 0 ? (false, null) : (true, open);
    }

    private static async Task<FollowUpRecord?> ReadOpenAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        Guid contactId,
        CancellationToken ct)
    {
        using NpgsqlCommand cmd = new(FollowUpSql.GetOpen, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(contactId);
        return await ReadOneAsync(cmd, ct).ConfigureAwait(false);
    }
}
