// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Chat.Board;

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

    internal const string GetRoomBoardItem = """
        SELECT b.organization_id, b.id, b.room_id, b.author_id, m.display_name, b.kind, b.title, b.content, b.due_at, b.is_pinned, b.created_at, b.updated_at
        FROM room_board_item b
        INNER JOIN member m
            ON m.organization_id = b.organization_id AND m.id = b.author_id
        WHERE b.organization_id = $1 AND b.room_id = $2 AND b.id = $3;
        """;

    /// <summary>
    /// $12 is the limit of a room's board. The count takes no lock on the room, so creations running at the same moment may
    /// pass the limit by the number of writes in flight, which is accepted. No row when nothing was stored.
    /// </summary>
    internal const string CreateRoomBoardItem = """
        INSERT INTO room_board_item (organization_id, id, room_id, author_id, kind, title, content, due_at, is_pinned, created_at, updated_at)
        SELECT $1, $2, $3, $4, $5, $6, $7, $8::timestamptz, $9, $10, $11
        WHERE (SELECT count(*) FROM (SELECT 1 FROM room_board_item WHERE organization_id = $1 AND room_id = $3 LIMIT $12) held) < $12
        ON CONFLICT (organization_id, id) DO NOTHING
        RETURNING organization_id, id, room_id, author_id, kind, title, content, due_at, is_pinned, created_at, updated_at;
        """;

    // $9 keeps the stored due time. A due time that differs from the stored one clears fired_at in the same statement.
    internal const string UpdateRoomBoardItem = """
        WITH saved AS (
            UPDATE room_board_item SET
                kind = $4,
                title = $5,
                content = $6,
                due_at = CASE WHEN $9::boolean THEN COALESCE(due_at, $7::timestamptz) ELSE $7::timestamptz END,
                fired_at = CASE WHEN NOT $9::boolean AND due_at IS DISTINCT FROM $7::timestamptz THEN NULL ELSE fired_at END,
                is_pinned = $8,
                updated_at = $10
            WHERE organization_id = $1 AND room_id = $2 AND id = $3
            RETURNING organization_id, id, room_id, author_id, kind, title, content, due_at, is_pinned, created_at, updated_at
        )
        SELECT b.organization_id, b.id, b.room_id, b.author_id, m.display_name, b.kind, b.title, b.content, b.due_at, b.is_pinned, b.created_at, b.updated_at
        FROM saved b
        INNER JOIN member m
            ON m.organization_id = b.organization_id AND m.id = b.author_id
        WHERE b.organization_id = $1;
        """;

    // $6 is RoomBoardItemKind.Reminder. PostgreSQL keeps planning with the value, so ix_room_board_item_due serves this.
    internal const string ListDueReminders = """
        SELECT id, room_id, due_at
        FROM room_board_item
        WHERE organization_id = $1 AND kind = $6 AND fired_at IS NULL AND due_at <= $2
          AND ($3::timestamptz IS NULL OR (due_at, id) > ($3::timestamptz, $4::uuid))
        ORDER BY due_at, id
        LIMIT $5;
        """;

    // Runs under the room row lock; a change or delete that committed first leaves nothing to claim.
    internal const string ClaimDueReminder = """
        UPDATE room_board_item
        SET fired_at = $4
        WHERE organization_id = $1 AND room_id = $2 AND id = $3 AND kind = $5 AND fired_at IS NULL AND due_at <= $4
        RETURNING author_id, due_at;
        """;

    internal const string DeleteRoomBoardItem = """
        DELETE FROM room_board_item
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
        RETURNING id;
        """;
}
