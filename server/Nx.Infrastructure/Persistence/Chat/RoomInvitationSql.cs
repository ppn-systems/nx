// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Room invitations.</summary>
internal static class RoomInvitationSql
{
    internal const string ListPendingRoomInvitations = $"""
        SELECT
            i.id, i.room_id, COALESCE(r.name, ''), r.avatar_object_id, r.member_count,
            i.inviter_id, m.display_name, i.invitee_id, i.status, i.created_at
        FROM room_invitation i
        JOIN room r
          ON r.organization_id = i.organization_id
         AND r.id = i.room_id
        JOIN member m
          ON m.organization_id = i.organization_id
         AND m.id = i.inviter_id
        WHERE i.organization_id = $1
          AND i.invitee_id = $2
          AND i.status = {RoomInvitationStatusPending}
          AND r.archived_at IS NULL
        ORDER BY i.created_at DESC;
        """;

    internal const string InsertRoomInvitation = $"""
        INSERT INTO room_invitation (organization_id, id, room_id, inviter_id, invitee_id, status, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, {RoomInvitationStatusPending}, $6, $6)
        ON CONFLICT DO NOTHING;
        """;

    internal const string RespondRoomInvitation = $"""
        UPDATE room_invitation
        SET status = $4, updated_at = $5
        WHERE organization_id = $1 AND id = $2 AND invitee_id = $3 AND status = {RoomInvitationStatusPending}
        RETURNING room_id, inviter_id;
        """;

    internal const string FindPendingRoomInvitationRoom = $"""
        SELECT room_id
        FROM room_invitation
        WHERE organization_id = $1 AND id = $2 AND invitee_id = $3 AND status = {RoomInvitationStatusPending};
        """;

    // Both statements run under the room row lock, before the room_member write of the same batch (lock order: room, invitation,
    // room_member), so "is a member" cannot change between them and that write.
    internal const string SettleRoomInvitationsOfJoiningMembers = $"""
        UPDATE room_invitation i
        SET status = {RoomInvitationStatusAccepted}, updated_at = $4
        WHERE i.organization_id = $1 AND i.room_id = $2 AND i.invitee_id = ANY($3::uuid[]) AND i.status = {RoomInvitationStatusPending}
          AND NOT EXISTS (
              SELECT 1
              FROM room_member m
              WHERE m.organization_id = i.organization_id AND m.room_id = i.room_id AND m.member_id = i.invitee_id)
        RETURNING i.invitee_id, i.id;
        """;

    internal const string CancelRoomInvitationOfLeavingMember = $"""
        UPDATE room_invitation i
        SET status = {RoomInvitationStatusCancelled}, updated_at = now()
        WHERE i.organization_id = $1 AND i.room_id = $2 AND i.invitee_id = $3 AND i.status = {RoomInvitationStatusPending}
          AND EXISTS (
              SELECT 1
              FROM room_member m
              WHERE m.organization_id = i.organization_id AND m.room_id = i.room_id AND m.member_id = i.invitee_id)
        RETURNING i.invitee_id, i.id;
        """;

    internal const string LockRoomForInvitation = """
        SELECT last_seq, meta_ver, archived_at IS NOT NULL OR closed_at IS NOT NULL
        FROM room
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    // A statement of its own after the lock, so that it sees a join that committed while the lock was awaited.
    internal const string FindRoomMemberForInvitation = """
        SELECT 1
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3;
        """;
}
