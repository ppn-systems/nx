// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Rooms: lookup, creation and a member's active room ids.</summary>
internal static class RoomSql
{
    internal const string GetRoom = $"""
        SELECT {RoomColumns}
        FROM room
        WHERE organization_id = $1 AND id = $2;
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
        WHERE rm.organization_id = $1 AND rm.member_id = $2;
        """;
}
