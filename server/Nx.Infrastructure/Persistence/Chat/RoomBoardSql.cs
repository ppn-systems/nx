// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Room board items.</summary>
internal static class RoomBoardSql
{
    internal const string ListRoomBoardItems = """
        SELECT b.organization_id, b.id, b.room_id, b.author_id, m.display_name, b.kind, b.title, b.content, b.due_at, b.is_pinned, b.created_at, b.updated_at
        FROM room_board_item b
        INNER JOIN member m
            ON m.organization_id = b.organization_id AND m.id = b.author_id
        WHERE b.organization_id = $1 AND b.room_id = $2
        ORDER BY b.is_pinned DESC, b.updated_at DESC, b.id DESC;
        """;

    internal const string UpsertRoomBoardItem = """
        INSERT INTO room_board_item (organization_id, id, room_id, author_id, kind, title, content, due_at, is_pinned, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
        ON CONFLICT (organization_id, id) DO UPDATE SET
            kind = EXCLUDED.kind,
            title = EXCLUDED.title,
            content = EXCLUDED.content,
            due_at = EXCLUDED.due_at,
            is_pinned = EXCLUDED.is_pinned,
            updated_at = EXCLUDED.updated_at
        WHERE room_board_item.room_id = EXCLUDED.room_id
        RETURNING organization_id, id, room_id, author_id, kind, title, content, due_at, is_pinned, created_at, updated_at;
        """;

    internal const string DeleteRoomBoardItem = """
        DELETE FROM room_board_item
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
        RETURNING id;
        """;
}
