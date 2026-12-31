// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>Appends a <see cref="MessageKind.System"/> line to a room's timeline.</summary>
internal static class RoomSystemEventAppender
{
    /// <summary>The room row is locked already; the sequence, the row and the change that caused it commit together.</summary>
    internal static async Task<MessageRecord> AppendAsync(
        OrganizationDbSession session,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        string code,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        MessageId messageId = MessageId.NewVersion7();
        using NpgsqlCommand cmd = new(RoomMessageAppendSql.AllocateSeqAndInsertMessage, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(messageId.Value);
        _ = cmd.Parameters.AddWithValue(roomId.Value);
        _ = cmd.Parameters.AddWithValue(actorId.Value);
        _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = DBNull.Value });
        _ = cmd.Parameters.AddWithValue((short)MessageKind.System);
        _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = DBNull.Value });
        _ = cmd.Parameters.AddWithValue(code);
        _ = cmd.Parameters.AddWithValue(false);
        _ = cmd.Parameters.AddWithValue(nowUtc);
        _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = DBNull.Value });
        _ = cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = DBNull.Value });
        _ = cmd.Parameters.AddWithValue(string.Empty);
        _ = cmd.Parameters.AddWithValue(string.Empty);
        _ = cmd.Parameters.AddWithValue(0L);
        _ = cmd.Parameters.AddWithValue(0);
        _ = cmd.Parameters.AddWithValue(0);

        long seq = (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        return new MessageRecord
        {
            OrganizationId = organizationId,
            Id = messageId,
            RoomId = roomId,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = actorId,
            Kind = MessageKind.System,
            Body = code,
            CreatedAt = nowUtc,
        };
    }
}
