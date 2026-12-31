// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Chat.Messages;
using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat.Rooms;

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

    // Lock order of every writer of a picture id: the row that holds the id first, then the storage object.
    internal const string LockRoomPicture = """
        SELECT avatar_object_id
        FROM room
        WHERE organization_id = $1 AND id = $2 AND archived_at IS NULL AND closed_at IS NULL
        FOR NO KEY UPDATE;
        """;

    // Holds the chosen object against the unused-picture sweep until the id is stored.
    internal const string LockCommittedRoomPicture = $"""
        SELECT 1 FROM storage_object
        WHERE organization_id = $1 AND id = $2
          AND purpose = {StorageObjectPurposeRoomAvatar} AND status = {StorageObjectStatusCommitted}
        FOR SHARE;
        """;

    // A null $5 keeps the current picture.
    internal const string UpdateRoomProfile = $"""
        UPDATE room
        SET name = $3,
            topic = $4,
            avatar_object_id = COALESCE($5, avatar_object_id),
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

    // Clearing a history for everybody, after RoomAdministrationSql.LockRoom. $3 is the position; neither value ever falls.
    internal const string LockEveryMember = """
        SELECT member_id
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2
        ORDER BY member_id
        FOR UPDATE;
        """;

    // cleared_for_all_seq is what the purge may erase. The floor may already be higher, from a member added since.
    internal const string RecordClearForEveryone = """
        UPDATE room
        SET history_floor_seq = GREATEST(history_floor_seq, $3),
            cleared_for_all_seq = $3
        WHERE organization_id = $1 AND id = $2 AND cleared_for_all_seq < $3;
        """;

    // A member who is already at or above the position is not touched: their count is right as it is.
    internal const string ClearEveryMember = $"""
        UPDATE room_member rm
        SET cleared_before_seq = $3,
            mention_count = (
                SELECT count(*)::integer
                {MentionCountSqlColumns.CountedMentions}
                  AND mm.seq > $3
            )
        FROM (SELECT now() AS at) AS clock
        WHERE rm.organization_id = $1 AND rm.room_id = $2 AND rm.cleared_before_seq < $3;
        """;

    internal const string ArchiveRoom = """
        UPDATE room
        SET archived_at = $3, meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2 AND archived_at IS NULL AND closed_at IS NULL
        RETURNING id;
        """;
}
