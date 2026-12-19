// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Hand-written SQL for the read-only audited oversee path; every statement filters <c>organization_id</c>.</summary>
internal static partial class ChatSql
{
    // Numeric values of Nx.Contracts.Chat.RoomKind (PublicChannel = 2, PrivateChannel = 3); Direct rooms are never overseeable.
    private const string RoomKindPublicChannel = "2";
    private const string RoomKindPrivateChannel = "3";

    internal const string ListOverseeRooms = $"""
        SELECT r.id,
               r.kind,
               coalesce(r.name, '') AS room_name,
               coalesce(r.topic, '') AS room_topic,
               r.last_seq,
               r.member_count,
               r.archived_at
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
