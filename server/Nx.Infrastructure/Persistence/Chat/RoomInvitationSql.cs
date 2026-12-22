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

    internal const string LockRoomForInvitationAccept = """
        SELECT last_seq, meta_ver, archived_at IS NOT NULL, allow_new_member_history
        FROM room
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;
}
