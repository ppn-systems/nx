// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Infrastructure.Persistence.OrgUnits;

/// <summary>Hand-written, fully parameterized SQL for organization units. Every statement filters <c>organization_id</c>.</summary>
internal static class OrgUnitSql
{
    internal const string ListUnits = """
        SELECT u.id,
               u.kind,
               u.name,
               u.room_id,
               (SELECT count(*)::integer
                FROM org_unit_member m
                WHERE m.organization_id = u.organization_id AND m.unit_id = u.id) AS member_count
        FROM org_unit u
        WHERE u.organization_id = $1
        ORDER BY u.kind, lower(u.name), u.id;
        """;

    internal const string UnitExists = """
        SELECT 1
        FROM org_unit
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string ListUnitMemberIds = """
        SELECT member_id
        FROM org_unit_member
        WHERE organization_id = $1 AND unit_id = $2
        ORDER BY member_id;
        """;

    internal const string LockUnit = """
        SELECT room_id, name
        FROM org_unit
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string InsertManagedRoom = """
        INSERT INTO room (organization_id, id, kind, name, last_seq, meta_ver, member_count, post_policy, managed_source, legal_hold, created_by, created_at)
        VALUES ($1, $2, $7, $3, 0, 1, 0, $8, $4, false, $5, $6);
        """;

    internal const string InsertUnit = """
        INSERT INTO org_unit (organization_id, id, kind, name, room_id, created_by, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $7);
        """;

    internal const string RenameUnit = """
        UPDATE org_unit
        SET name = $3, updated_at = $4
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string RenameRoom = """
        UPDATE room
        SET name = $3, meta_ver = meta_ver + 1
        WHERE organization_id = $1 AND id = $2
        RETURNING meta_ver;
        """;

    internal const string ListRoomMemberIds = """
        SELECT member_id
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2
        ORDER BY member_id;
        """;

    internal const string CountExistingMembers = """
        SELECT count(*)::integer
        FROM member
        WHERE organization_id = $1 AND id = ANY($2::uuid[]) AND erased_at IS NULL;
        """;

    internal const string DeleteDroppedAssignments = """
        DELETE FROM org_unit_member
        WHERE organization_id = $1 AND unit_id = $2 AND NOT (member_id = ANY($3::uuid[]))
        RETURNING member_id;
        """;

    internal const string InsertAssignments = """
        INSERT INTO org_unit_member (organization_id, unit_id, member_id, assigned_by, assigned_at)
        SELECT $1::uuid, $2::uuid, x, $4::uuid, $5::timestamptz
        FROM unnest($3::uuid[]) AS x
        ON CONFLICT (organization_id, unit_id, member_id) DO NOTHING
        RETURNING member_id;
        """;

    internal const string ReconcileInsertRoomMembers = """
        INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level)
        SELECT $1::uuid, $3::uuid, m.member_id, 1, $4::timestamptz, $5::bigint, 0, 0, 0
        FROM org_unit_member m
        WHERE m.organization_id = $1 AND m.unit_id = $2
        ON CONFLICT (organization_id, room_id, member_id) DO NOTHING
        RETURNING member_id;
        """;

    internal const string ReconcileDeleteRoomMembers = """
        DELETE FROM room_member rm
        WHERE rm.organization_id = $1
          AND rm.room_id = $3
          AND NOT EXISTS (
              SELECT 1
              FROM org_unit_member m
              WHERE m.organization_id = rm.organization_id
                AND m.unit_id = $2
                AND m.member_id = rm.member_id)
        RETURNING rm.member_id;
        """;

    internal const string RecountRoomMembers = """
        UPDATE room
        SET member_count = (SELECT count(*)::integer FROM room_member WHERE organization_id = $1 AND room_id = $2)
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string DeleteUnit = """
        DELETE FROM org_unit
        WHERE organization_id = $1 AND id = $2;
        """;

    /// <summary>Removes up to <c>$3</c> organization unit assignments of an erased member (room memberships are not touched).</summary>
    internal const string DeleteMemberOrganizationUnitAssignmentsBatch = """
        DELETE FROM org_unit_member
        WHERE organization_id = $1
          AND ctid IN (SELECT ctid FROM org_unit_member WHERE organization_id = $1 AND member_id = $2 LIMIT $3);
        """;
}
