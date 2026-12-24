// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>
/// Channel administration. No statement here selects a message body, a topic, a sender or a read position.
/// </summary>
internal static class RoomAdministrationSql
{
    // $1 organization, $2 caller, $3 kind (null = both channel kinds), $4 name part, $5 without owner, $6 inactive, $7 inactive
    // before, $8 closed, $9 cursor room (null = first page), $10 limit. Walks ix_room_organization_channel_name; the owners and the
    // last activity of a room are index probes of their own.
    internal const string ListRooms = $"""
        SELECT r.id,
               r.kind,
               coalesce(r.name, ''),
               r.member_count,
               owners.total,
               owners.names,
               activity.at,
               r.created_at,
               r.closed_at IS NOT NULL,
               r.managed_source IS NOT NULL,
               r.legal_hold,
               EXISTS (SELECT 1 FROM room_member me WHERE me.organization_id = r.organization_id AND me.room_id = r.id AND me.member_id = $2)
        FROM room r
        CROSS JOIN LATERAL (
            SELECT count(*)::integer AS total, (array_agg(m.display_name ORDER BY m.display_name))[1:3] AS names
            FROM room_member o
            JOIN member m ON m.organization_id = o.organization_id AND m.id = o.member_id
            WHERE o.organization_id = r.organization_id AND o.room_id = r.id AND o.role = {RoomMemberRoleOwner}
              AND m.status = {MemberStatusActive} AND m.erased_at IS NULL
        ) owners
        CROSS JOIN LATERAL (
            SELECT coalesce((
                SELECT lm.created_at
                FROM message lm
                WHERE lm.organization_id = r.organization_id AND lm.room_id = r.id AND lm.kind = {MessageKindUser}
                ORDER BY lm.seq DESC
                LIMIT 1), r.created_at) AS at
        ) activity
        WHERE r.organization_id = $1
          AND r.kind <> {RoomKindDirect}
          AND r.archived_at IS NULL
          AND ($3::smallint IS NULL OR r.kind = $3)
          AND ($4 = '' OR lower(nx_unaccent(coalesce(r.name, ''))) LIKE '%' || replace(replace(replace(lower(nx_unaccent($4)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\')
          AND (NOT $5::boolean OR owners.total = 0)
          AND (NOT $6::boolean OR activity.at < $7)
          AND (NOT $8::boolean OR r.closed_at IS NOT NULL)
          AND ($9::uuid IS NULL OR (lower(nx_unaccent(coalesce(r.name, ''))), r.id) > (
                SELECT lower(nx_unaccent(coalesce(c.name, ''))), c.id FROM room c WHERE c.organization_id = $1 AND c.id = $9))
        ORDER BY lower(nx_unaccent(coalesce(r.name, ''))), r.id
        LIMIT $10;
        """;

    // $1 organization, $2 room, $3 name part, $4 cursor member (null = first page), $5 cursor role, $6 limit. Owner is the
    // highest role, so the role is negated to compare the whole key one way. The cursor's name is read from member, which keeps
    // a person who has left the room; the role left with the membership, so the caller says which one it was shown.
    internal const string ListMembers = """
        SELECT rm.member_id, m.display_name, rm.role, m.avatar_object_id, rm.joined_at
        FROM room_member rm
        INNER JOIN member m
            ON m.organization_id = rm.organization_id AND m.id = rm.member_id
        WHERE rm.organization_id = $1 AND rm.room_id = $2
          AND ($3 = '' OR m.name_search LIKE '%' || replace(replace(replace(lower(nx_unaccent($3)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\')
          AND ($4::uuid IS NULL OR (-rm.role, m.name_search, rm.member_id) > (
                SELECT -$5::smallint, c.name_search, c.id FROM member c WHERE c.organization_id = $1 AND c.id = $4))
        ORDER BY rm.role DESC, m.name_search, rm.member_id
        LIMIT $6;
        """;

    internal const string GetRoom = $"""
        SELECT {RoomColumns}
        FROM room
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string LockRoom = $"""
        SELECT {RoomColumns}
        FROM room
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string RaiseHistoryFloor = """
        UPDATE room
        SET history_floor_seq = GREATEST(history_floor_seq, last_seq)
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string SetClosed = """
        UPDATE room
        SET closed_at = $3, meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2;
        """;
}
