// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Chat.Contacts;

/// <summary>A member's conversation labels.</summary>
internal static class ConversationLabelSql
{
    internal const string ListMemberConversationLabels = """
        SELECT organization_id, member_id, id, name, color_index, sort_order, updated_at
        FROM conversation_label
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY sort_order ASC, name ASC, id ASC;
        """;

    internal const string ListMemberLabelRooms = """
        SELECT label_id, room_id
        FROM conversation_room_label crl
        WHERE crl.organization_id = $1 AND crl.member_id = $2
          AND (SELECT r.archived_at FROM room r WHERE r.organization_id = crl.organization_id AND r.id = crl.room_id) IS NULL
        ORDER BY assigned_at ASC, room_id ASC;
        """;

    // No row for a non-member, and none for a deleted room.
    internal const string FindLabelableRoomMember = """
        SELECT 1
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3
          AND (SELECT archived_at FROM room WHERE organization_id = $1 AND id = $2) IS NULL;
        """;

    internal const string CountMemberConversationLabels = """
        SELECT count(*)::integer
        FROM conversation_label
        WHERE organization_id = $1 AND member_id = $2;
        """;

    internal const string InsertConversationLabel = """
        INSERT INTO conversation_label (organization_id, member_id, id, name, color_index, sort_order, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7);
        """;

    internal const string UpdateConversationLabel = """
        UPDATE conversation_label
        SET name = $4, color_index = $5, sort_order = $6, updated_at = $7
        WHERE organization_id = $1 AND member_id = $2 AND id = $3;
        """;

    internal const string DeleteConversationLabelRooms = """
        DELETE FROM conversation_room_label
        WHERE organization_id = $1 AND member_id = $2 AND label_id = $3;
        """;

    internal const string InsertConversationLabelRooms = """
        INSERT INTO conversation_room_label (organization_id, member_id, label_id, room_id, assigned_at)
        SELECT $1, $2, $3, rm.room_id, $5
        FROM room_member rm
        WHERE rm.organization_id = $1
          AND rm.member_id = $2
          AND rm.room_id = ANY($4)
          AND (SELECT r.archived_at FROM room r WHERE r.organization_id = rm.organization_id AND r.id = rm.room_id) IS NULL
        ON CONFLICT (organization_id, member_id, label_id, room_id) DO NOTHING;
        """;

    internal const string DeleteConversationLabel = """
        DELETE FROM conversation_label
        WHERE organization_id = $1 AND member_id = $2 AND id = $3;
        """;

    internal const string DeleteRoomConversationLabels = """
        DELETE FROM conversation_room_label
        WHERE organization_id = $1 AND member_id = $2 AND room_id = $3;
        """;

    internal const string InsertRoomConversationLabels = """
        INSERT INTO conversation_room_label (organization_id, member_id, label_id, room_id, assigned_at)
        SELECT $1, $2, cl.id, $3, $5
        FROM conversation_label cl
        WHERE cl.organization_id = $1
          AND cl.member_id = $2
          AND cl.id = ANY($4)
        ON CONFLICT (organization_id, member_id, label_id, room_id) DO NOTHING;
        """;
}
