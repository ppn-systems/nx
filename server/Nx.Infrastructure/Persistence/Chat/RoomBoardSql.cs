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

    /// <summary>
    /// $12 is the limit of a room's board; it stops only an id that is new. The count takes no lock on the room, so
    /// creations running at the same moment may pass the limit by the number of writes in flight, which is accepted.
    /// Always returns one row: the stored item or nulls, then whether the id was already in use.
    /// </summary>
    internal const string UpsertRoomBoardItem = """
        WITH existing AS (
            SELECT 1
            FROM room_board_item
            WHERE organization_id = $1 AND id = $2
        ), saved AS (
            INSERT INTO room_board_item (organization_id, id, room_id, author_id, kind, title, content, due_at, is_pinned, created_at, updated_at)
            SELECT $1, $2, $3, $4, $5, $6, $7, $8::timestamptz, $9, $10, $11
            WHERE EXISTS (SELECT 1 FROM existing)
                OR (SELECT count(*) FROM (SELECT 1 FROM room_board_item WHERE organization_id = $1 AND room_id = $3 LIMIT $12) held) < $12
            ON CONFLICT (organization_id, id) DO UPDATE SET
                kind = EXCLUDED.kind,
                title = EXCLUDED.title,
                content = EXCLUDED.content,
                due_at = EXCLUDED.due_at,
                is_pinned = EXCLUDED.is_pinned,
                updated_at = EXCLUDED.updated_at
            WHERE room_board_item.room_id = EXCLUDED.room_id
            RETURNING organization_id, id, room_id, author_id, kind, title, content, due_at, is_pinned, created_at, updated_at
        )
        SELECT saved.*, EXISTS (SELECT 1 FROM existing) AS id_in_use
        FROM (SELECT 1) one
        LEFT JOIN saved ON true;
        """;

    internal const string DeleteRoomBoardItem = """
        DELETE FROM room_board_item
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
        RETURNING id;
        """;
}
