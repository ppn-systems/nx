// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Room profile, management settings, member roles and archiving.</summary>
internal static class RoomModerationSql
{
    internal const string ListRoomMemberSummaries = """
        SELECT rm.member_id, m.display_name, rm.role, m.avatar_object_id, rm.joined_at
        FROM room_member rm
        INNER JOIN member m
            ON m.organization_id = rm.organization_id AND m.id = rm.member_id
        WHERE rm.organization_id = $1 AND rm.room_id = $2
        ORDER BY rm.role DESC, m.display_name ASC;
        """;

    internal const string UpdateRoomMemberRole = """
        UPDATE room_member
        SET role = $4
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
        RETURNING member_id;
        """;

    internal const string UpdateRoomProfile = $"""
        UPDATE room
        SET name = $3,
            topic = $4,
            avatar_object_id = $5,
            meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2 AND archived_at IS NULL AND closed_at IS NULL
        RETURNING {RoomColumns};
        """;

    internal const string UpdateRoomManagement = $"""
        UPDATE room
        SET member_permissions = $3,
            highlight_admin_messages = $4,
            allow_new_member_history = $5,
            disappearing_seconds = $6,
            post_policy = $7,
            meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2 AND archived_at IS NULL AND closed_at IS NULL
        RETURNING {RoomColumns};
        """;

    internal const string SetRoomSharingBlocked = $"""
        UPDATE room
        SET sharing_blocked = $3,
            meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2 AND archived_at IS NULL AND closed_at IS NULL
        RETURNING {RoomColumns};
        """;

    internal const string ArchiveRoom = """
        UPDATE room
        SET archived_at = $3, meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2 AND archived_at IS NULL AND closed_at IS NULL
        RETURNING id;
        """;
}
