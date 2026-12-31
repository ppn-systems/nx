// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>The next room sequence, taken by the stores that edit, recall, react to and pin messages.</summary>
internal static class RoomSeqSql
{
    internal const string AllocateNextRoomSeq = """
        UPDATE room
        SET last_seq = last_seq + 1
        WHERE organization_id = $1 AND id = $2
        RETURNING last_seq;
        """;
}
