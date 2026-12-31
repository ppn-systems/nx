// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat.Rooms;

/// <summary>The read-only audited oversee path; every statement filters <c>organization_id</c>.</summary>
internal static class RoomOverseeSql
{
    // Only public and private channels are overseeable; Direct rooms never are.
    internal const string ListOverseeRooms = $"""
        SELECT r.id,
               r.kind,
               coalesce(r.name, '') AS room_name,
               coalesce(r.topic, '') AS room_topic,
               r.last_seq,
               r.member_count,
               r.archived_at IS NOT NULL AS is_deleted
        FROM room r
        WHERE r.organization_id = $1
          AND r.kind IN ({RoomKindPublicChannel}, {RoomKindPrivateChannel})
          AND ($3::uuid IS NULL OR r.id > $3::uuid)
          AND NOT EXISTS (
              SELECT 1
              FROM room_member rm
              WHERE rm.organization_id = r.organization_id
                AND rm.room_id = r.id
                AND rm.member_id = $2::uuid)
        ORDER BY r.id ASC
        LIMIT $4::bigint;
        """;

    internal const string GetOverseeRoomGate = """
        SELECT r.kind,
               EXISTS (
                   SELECT 1
                   FROM room_member rm
                   WHERE rm.organization_id = r.organization_id
                     AND rm.room_id = r.id
                     AND rm.member_id = $3::uuid) AS caller_is_member
        FROM room r
        WHERE r.organization_id = $1 AND r.id = $2;
        """;

    internal const string OverseeHistoryBefore = $"""
        SELECT {MessageDeltaColumns}
        FROM message
        WHERE organization_id = $1
          AND room_id = $2
          AND seq < $3::bigint
          AND (expires_at IS NULL OR expires_at > $5::timestamptz)
        ORDER BY seq DESC
        LIMIT $4::bigint;
        """;
}
