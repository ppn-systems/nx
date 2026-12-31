// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat.Rooms;

/// <summary>Rooms: lookup, creation and a member's active room ids.</summary>
internal static class RoomSql
{
    internal const string GetRoom = $"""
        SELECT {RoomColumns}
        FROM room
        WHERE organization_id = $1 AND id = $2;
        """;

    // $1 organization, $2 caller, $3 name part, $4 cursor room (null = first page), $5 limit. The cursor is looked up among
    // the public channels only, so no other room's name can be probed; a closed one still resolves. Walks
    // ix_room_organization_channel_name.
    internal const string ListPublicChannels = $"""
        SELECT r.id,
               coalesce(r.name, ''),
               coalesce(r.topic, ''),
               r.member_count,
               EXISTS (SELECT 1 FROM room_member me WHERE me.organization_id = r.organization_id AND me.room_id = r.id AND me.member_id = $2)
        FROM room r
        WHERE r.organization_id = $1
          AND r.kind = {RoomKindPublicChannel}
          AND r.archived_at IS NULL
          AND r.closed_at IS NULL
          AND ($3 = '' OR lower(nx_unaccent(coalesce(r.name, ''))) LIKE '%' || replace(replace(replace(lower(nx_unaccent($3)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\')
          AND ($4::uuid IS NULL OR (lower(nx_unaccent(coalesce(r.name, ''))), r.id) > (
                SELECT lower(nx_unaccent(coalesce(c.name, ''))), c.id
                FROM room c
                WHERE c.organization_id = $1 AND c.id = $4 AND c.kind = {RoomKindPublicChannel}))
        ORDER BY lower(nx_unaccent(coalesce(r.name, ''))), r.id
        LIMIT $5;
        """;

    internal const string TryInsertDirectRoom = $"""
        INSERT INTO room (organization_id, id, kind, dm_low, dm_high, last_seq, meta_ver, member_count, post_policy, legal_hold, created_by, created_at)
        VALUES ($1, $2, {RoomKindDirect}, $3, $4, 0, 1, 2, {RoomPostPolicyAllMembers}, false, $5, $6)
        ON CONFLICT (organization_id, dm_low, dm_high) WHERE kind = {RoomKindDirect} DO NOTHING
        RETURNING {RoomColumns};
        """;

    internal const string GetDirectRoomByPair = $"""
        SELECT {RoomColumns}
        FROM room
        WHERE organization_id = $1 AND kind = {RoomKindDirect} AND dm_low = $2 AND dm_high = $3;
        """;

    internal const string InsertChannel = $"""
        INSERT INTO room (organization_id, id, kind, name, topic, last_seq, meta_ver, member_count, post_policy, managed_source, legal_hold, created_by, created_at)
        VALUES ($1, $2, $3, $4, $5, 0, $6, $7, $8, $9, false, $10, $11)
        RETURNING {RoomColumns};
        """;

    internal const string ListActiveMemberRoomIds = $"""
        SELECT rm.room_id
        FROM room_member rm
        INNER JOIN member m
            ON m.organization_id = rm.organization_id AND m.id = rm.member_id AND m.status = {MemberStatusActive}
        WHERE rm.organization_id = $1 AND rm.member_id = $2
          AND (SELECT r.archived_at FROM room r WHERE r.organization_id = rm.organization_id AND r.id = rm.room_id) IS NULL;
        """;
}
