// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Identity.Organizations;

/// <summary>Hand-written, fully parameterized SQL for organization units. Every statement filters <c>organization_id</c>.</summary>
internal static class OrganizationUnitSql
{
    internal const string ListUnits = """
        SELECT u.id,
               u.kind,
               u.name,
               u.room_id,
               (SELECT count(*)::integer
                FROM organization_unit_member m
                WHERE m.organization_id = u.organization_id AND m.unit_id = u.id) AS member_count
        FROM organization_unit u
        WHERE u.organization_id = $1
        ORDER BY u.kind, lower(u.name), u.id;
        """;

    internal const string UnitExists = """
        SELECT 1
        FROM organization_unit
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string ListUnitMemberIds = """
        SELECT member_id
        FROM organization_unit_member
        WHERE organization_id = $1 AND unit_id = $2
        ORDER BY member_id;
        """;

    internal const string LockUnit = """
        SELECT room_id, name
        FROM organization_unit
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string InsertManagedRoom = """
        INSERT INTO room (organization_id, id, kind, name, last_seq, meta_ver, member_count, post_policy, managed_source, legal_hold, created_by, created_at)
        VALUES ($1, $2, $7, $3, 0, 1, 0, $8, $4, false, $5, $6);
        """;

    internal const string InsertUnit = """
        INSERT INTO organization_unit (organization_id, id, kind, name, room_id, created_by, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $7);
        """;

    internal const string RenameUnit = """
        UPDATE organization_unit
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

    /// <summary>
    /// Counts and locks (<c>FOR SHARE</c>, ordered by id) the members to add that are acceptable: Invited or Active,
    /// or already assigned to this unit ($3), and never erased. A concurrent status UPDATE conflicts with the share lock.
    /// </summary>
    internal const string CountAcceptableMembers = $"""
        SELECT count(*)::integer
        FROM (
            SELECT m.id
            FROM member m
            WHERE m.organization_id = $1
              AND m.id = ANY($2::uuid[])
              AND m.erased_at IS NULL
              AND (m.status = {SqlEnumValues.MemberStatusInvited}
                   OR m.status = {SqlEnumValues.MemberStatusActive}
                   OR EXISTS (
                       SELECT 1 FROM organization_unit_member a
                       WHERE a.organization_id = m.organization_id
                         AND a.unit_id = $3
                         AND a.member_id = m.id))
            ORDER BY m.id
            FOR SHARE OF m) AS acceptable;
        """;

    internal const string DeleteAssignments = """
        DELETE FROM organization_unit_member
        WHERE organization_id = $1 AND unit_id = $2 AND member_id = ANY($3::uuid[])
        RETURNING member_id;
        """;

    internal const string CountUnitMembers = """
        SELECT count(*)::integer
        FROM organization_unit_member
        WHERE organization_id = $1 AND unit_id = $2;
        """;

    internal const string InsertAssignments = """
        INSERT INTO organization_unit_member (organization_id, unit_id, member_id, assigned_by, assigned_at)
        SELECT $1::uuid, $2::uuid, x, $4::uuid, $5::timestamptz
        FROM unnest($3::uuid[]) AS x
        ON CONFLICT (organization_id, unit_id, member_id) DO NOTHING
        RETURNING member_id;
        """;

    // The reconcile's invitation statements run before its room_member write, under the room row lock (lock order: room,
    // invitation, room_member): each selects exactly the members that write is about to add or remove.
    internal const string ReconcileSettleRoomInvitations = $"""
        UPDATE room_invitation i
        SET status = {SqlEnumValues.RoomInvitationStatusAccepted}, updated_at = $4
        WHERE i.organization_id = $1 AND i.room_id = $3 AND i.status = {SqlEnumValues.RoomInvitationStatusPending}
          AND EXISTS (
              SELECT 1
              FROM organization_unit_member m
              WHERE m.organization_id = i.organization_id AND m.unit_id = $2 AND m.member_id = i.invitee_id)
          AND NOT EXISTS (
              SELECT 1
              FROM room_member rm
              WHERE rm.organization_id = i.organization_id AND rm.room_id = i.room_id AND rm.member_id = i.invitee_id)
        RETURNING i.invitee_id, i.id;
        """;

    internal const string ReconcileCancelRoomInvitations = $"""
        UPDATE room_invitation i
        SET status = {SqlEnumValues.RoomInvitationStatusCancelled}, updated_at = $4
        WHERE i.organization_id = $1 AND i.room_id = $3 AND i.status = {SqlEnumValues.RoomInvitationStatusPending}
          AND EXISTS (
              SELECT 1
              FROM room_member rm
              WHERE rm.organization_id = i.organization_id AND rm.room_id = i.room_id AND rm.member_id = i.invitee_id)
          AND NOT EXISTS (
              SELECT 1
              FROM organization_unit_member m
              WHERE m.organization_id = i.organization_id AND m.unit_id = $2 AND m.member_id = i.invitee_id)
        RETURNING i.invitee_id, i.id;
        """;

    internal const string ReconcileInsertRoomMembers = """
        INSERT INTO room_member (organization_id, room_id, member_id, role, joined_at, joined_seq, last_read_seq, mention_count, notify_level, cleared_before_seq)
        SELECT $1::uuid, $3::uuid, m.member_id, 1, $4::timestamptz, $5::bigint, 0, 0, 0,
               GREATEST(r.history_floor_seq, CASE WHEN r.allow_new_member_history THEN 0 ELSE r.last_seq END)
        FROM organization_unit_member m
        JOIN room r
          ON r.organization_id = $1::uuid
         AND r.id = $3::uuid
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
              FROM organization_unit_member m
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
        DELETE FROM organization_unit
        WHERE organization_id = $1 AND id = $2;
        """;

    /// <summary>Removes up to <c>$3</c> organization unit assignments of an erased member (room memberships are not touched).</summary>
    internal const string DeleteMemberOrganizationUnitAssignmentsBatch = """
        DELETE FROM organization_unit_member
        WHERE organization_id = $1
          AND ctid IN (SELECT ctid FROM organization_unit_member WHERE organization_id = $1 AND member_id = $2 LIMIT $3);
        """;
}
