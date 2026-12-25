// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>The column that says whether a member cleared a file, for a select from <c>room_member</c>.</summary>
internal static class FileClearedSqlColumns
{
    // Parameters $1 organization, $2 room, $4 file. True only when messages of the room hold the file and every one of them lies
    // at or below what the member cleared. The messages are found by the index on (organization_id, attachment_object_id).
    internal const string FileCleared = """
        COALESCE((
            SELECT bool_and(m.seq <= room_member.cleared_before_seq)
            FROM message m
            WHERE m.organization_id = $1 AND m.room_id = $2 AND m.attachment_object_id = $4), false)
        """;
}
