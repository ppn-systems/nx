// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat.Rooms;

/// <summary>
/// Channel administration. No statement here selects a message body, a topic, a sender or a read position.
/// </summary>
internal static class RoomAdministrationSql
{
    // The time of the last member message of the room r, or of its creation: one probe of the messages.
    private const string LastActivity = $"""
        coalesce((
            SELECT lm.created_at
            FROM message lm
            WHERE lm.organization_id = r.organization_id AND lm.room_id = r.id AND lm.kind = {MessageKindUser}
            ORDER BY lm.seq DESC
            LIMIT 1), r.created_at)
        """;

    // The active owners of the room r.
    private const string ActiveOwners = $"""
        FROM room_member o
        JOIN member m ON m.organization_id = o.organization_id AND m.id = o.member_id
        WHERE o.organization_id = r.organization_id AND o.room_id = r.id AND o.role = {RoomMemberRoleOwner}
          AND m.status = {MemberStatusActive} AND m.erased_at IS NULL
        """;

    private const string FoldedName = """
        lower(nx_unaccent(coalesce(r.name, '')))
        """;

    // Which channels a list and its total are of, one text for both. $1 organization, $2 kind (null = both channel kinds),
    // $3 name part, $4 without owner, $5 inactive, $6 inactive before, $7 closed.
    private const string Matches = $"""
        r.organization_id = $1
          AND r.kind <> {RoomKindDirect}
          AND r.archived_at IS NULL
          AND ($2::smallint IS NULL OR r.kind = $2)
          AND ($3 = '' OR {FoldedName} LIKE '%' || replace(replace(replace(lower(nx_unaccent($3)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\')
          AND (NOT $4::boolean OR NOT EXISTS (SELECT 1 {ActiveOwners}))
          AND (NOT $5::boolean OR {LastActivity} < $6)
          AND (NOT $7::boolean OR r.closed_at IS NOT NULL)
        """;

    // A row of the list, for the rooms already chosen.
    private const string RoomRows = $"""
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
               r.legal_hold
        FROM chosen c
        JOIN room r ON r.organization_id = $1 AND r.id = c.id
        CROSS JOIN LATERAL (
            SELECT count(*)::integer AS total, (array_agg(m.display_name ORDER BY m.display_name))[1:3] AS names
            {ActiveOwners}
        ) owners
        CROSS JOIN LATERAL (SELECT {LastActivity} AS at) activity
        ORDER BY c.place
        """;

    // By name after a cursor: $8 cursor room (null = first page), $9 limit. Walks ix_room_organization_channel_name.
    internal const string ListRooms = $"""
        WITH chosen AS (
            SELECT r.id, row_number() OVER (ORDER BY {FoldedName}, r.id) AS place
            FROM room r
            WHERE {Matches}
              AND ($8::uuid IS NULL OR ({FoldedName}, r.id) > (
                    SELECT lower(nx_unaccent(coalesce(c.name, ''))), c.id FROM room c WHERE c.organization_id = $1 AND c.id = $8))
            ORDER BY {FoldedName}, r.id
            LIMIT $9
        )
        {RoomRows};
        """;

    // One numbered page: $8 rooms up to the end of the page and one more, $9 rooms before it, $10 by members, $11 by last
    // activity (neither: by name), $12 largest first. The last activity of every room is read only for its order.
    internal const string ListRoomsNumbered = $"""
        WITH chosen AS (
            SELECT r.id,
                   row_number() OVER (ORDER BY
                       CASE WHEN $10::boolean AND NOT $12::boolean THEN r.member_count END,
                       CASE WHEN $10::boolean AND $12::boolean THEN r.member_count END DESC,
                       CASE WHEN $11::boolean AND NOT $12::boolean THEN at.value END,
                       CASE WHEN $11::boolean AND $12::boolean THEN at.value END DESC,
                       CASE WHEN $12::boolean AND NOT ($10::boolean OR $11::boolean) THEN {FoldedName} END DESC,
                       {FoldedName}, r.id) AS place
            FROM room r
            CROSS JOIN LATERAL (SELECT CASE WHEN $11::boolean THEN {LastActivity} END AS value) at
            WHERE {Matches}
            ORDER BY place
            LIMIT ($8 - $9::integer) OFFSET $9
        )
        {RoomRows};
        """;

    // $8 how far to count, one behind the cap.
    internal const string CountRooms = $"""
        SELECT count(*)
        FROM (SELECT 1 FROM room r WHERE {Matches} LIMIT $8) AS counted;
        """;

    // The members of a room whose name matches, one text for the page and the total. $1 organization, $2 room, $3 name part.
    private const string MemberMatches = """
        FROM room_member rm
        INNER JOIN member m
            ON m.organization_id = rm.organization_id AND m.id = rm.member_id
        WHERE rm.organization_id = $1 AND rm.room_id = $2
          AND ($3 = '' OR m.name_search LIKE '%' || replace(replace(replace(lower(nx_unaccent($3)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\')
        """;

    // $4 cursor member (null = first page), $5 cursor role, $6 limit, $7 rows before a numbered page (0 by cursor). Owner is
    // the highest role, so the role is negated to compare the whole key one way. The cursor's name is read from member, which
    // keeps a person who has left the room; the role left with the membership, so the caller says which one it was shown.
    internal const string ListMembers = $"""
        SELECT rm.member_id, m.display_name, rm.role, m.avatar_object_id, rm.joined_at
        {MemberMatches}
          AND ($4::uuid IS NULL OR (-rm.role, m.name_search, rm.member_id) > (
                SELECT -$5::smallint, c.name_search, c.id FROM member c WHERE c.organization_id = $1 AND c.id = $4))
        ORDER BY rm.role DESC, m.name_search, rm.member_id
        LIMIT $6 OFFSET $7;
        """;

    // $4 how far to count, one behind the cap.
    internal const string CountMembers = $"""
        SELECT count(*)
        FROM (SELECT 1 {MemberMatches} LIMIT $4) AS counted;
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
