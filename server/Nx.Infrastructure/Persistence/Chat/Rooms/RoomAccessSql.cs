// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;

namespace Nx.Infrastructure.Persistence.Chat.Rooms;

/// <summary>A room read together with the caller's membership, for access checks.</summary>
internal static class RoomAccessSql
{
    internal const string GetRoomWithMembership = $"""
        SELECT r.*, m.*
        FROM (SELECT {RoomColumns} FROM room WHERE organization_id = $1 AND id = $2) r
        LEFT JOIN (SELECT {RoomMemberColumns} FROM room_member WHERE organization_id = $1 AND room_id = $2 AND member_id = $3) m ON true;
        """;

    // FileClearedSqlColumns.FileCleared alone, for a caller that has read the membership already; no row for a non-member.
    internal const string IsFileClearedForMember = $"""
        SELECT {FileClearedSqlColumns.FileCleared}
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3;
        """;

    // Caller, room, membership and the receipts setting in one statement: no row means the caller does not exist.
    internal const string GetRoomActor = $"""
        SELECT a.status, a.display_name, o.chat_receipts_enabled, r.*, m.*
        FROM (SELECT status, display_name FROM member WHERE organization_id = $1 AND id = $3) a
        LEFT JOIN (SELECT chat_receipts_enabled FROM organization WHERE id = $1) o ON true
        LEFT JOIN (SELECT {RoomColumns} FROM room WHERE organization_id = $1 AND id = $2) r ON true
        LEFT JOIN (SELECT {RoomMemberColumns} FROM room_member WHERE organization_id = $1 AND room_id = $2 AND member_id = $3) m ON true;
        """;
}
