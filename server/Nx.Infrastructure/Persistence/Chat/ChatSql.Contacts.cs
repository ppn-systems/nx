// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat;

internal static partial class ChatSql
{
    internal const string GetAllowStrangerMessages = """
        SELECT allow_stranger_messages
        FROM member
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string SetAllowStrangerMessages = """
        UPDATE member
        SET allow_stranger_messages = $3
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string CanSendDirectMessage = """
        SELECT EXISTS (
            SELECT 1
            FROM friendship
            WHERE organization_id = $1
              AND member_low_id = LEAST($2, $3)
              AND member_high_id = GREATEST($2, $3)
        ) OR COALESCE((
            SELECT allow_stranger_messages
            FROM member
            WHERE organization_id = $1 AND id = $3
        ), false);
        """;

    internal const string AreFriends = """
        SELECT EXISTS (
            SELECT 1
            FROM friendship
            WHERE organization_id = $1
              AND member_low_id = LEAST($2, $3)
              AND member_high_id = GREATEST($2, $3)
        );
        """;

    internal const string ListFriends = $"""
        SELECT
            CASE WHEN f.member_low_id = $2 THEN f.member_high_id ELSE f.member_low_id END AS peer_id,
            m.display_name,
            COALESCE(m.email_normalized, '') AS email,
            m.avatar_object_id,
            f.created_at
        FROM friendship f
        JOIN member m
          ON m.organization_id = f.organization_id
         AND m.id = CASE WHEN f.member_low_id = $2 THEN f.member_high_id ELSE f.member_low_id END
        WHERE f.organization_id = $1
          AND (f.member_low_id = $2 OR f.member_high_id = $2)
          AND m.status = {MemberStatusActive}
        ORDER BY m.display_name ASC;
        """;

    internal const string ListIncomingFriendRequests = $"""
        SELECT
            r.id, r.sender_id, r.recipient_id,
            m.display_name, COALESCE(m.email_normalized, '') AS email, m.avatar_object_id,
            r.greeting, r.source, r.status, r.created_at
        FROM friend_request r
        JOIN member m
          ON m.organization_id = r.organization_id
         AND m.id = r.sender_id
        WHERE r.organization_id = $1
          AND r.recipient_id = $2
          AND r.status = {FriendRequestStatusPending}
          AND m.status = {MemberStatusActive}
        ORDER BY r.created_at DESC;
        """;

    internal const string ListOutgoingFriendRequests = $"""
        SELECT
            r.id, r.sender_id, r.recipient_id,
            m.display_name, COALESCE(m.email_normalized, '') AS email, m.avatar_object_id,
            r.greeting, r.source, r.status, r.created_at
        FROM friend_request r
        JOIN member m
          ON m.organization_id = r.organization_id
         AND m.id = r.recipient_id
        WHERE r.organization_id = $1
          AND r.sender_id = $2
          AND r.status = {FriendRequestStatusPending}
          AND m.status = {MemberStatusActive}
        ORDER BY r.created_at DESC;
        """;

    internal const string FindPendingFriendRequestBetween = $"""
        SELECT id, sender_id, recipient_id
        FROM friend_request
        WHERE organization_id = $1
          AND status = {FriendRequestStatusPending}
          AND ((sender_id = $2 AND recipient_id = $3) OR (sender_id = $3 AND recipient_id = $2))
        LIMIT 1
        FOR UPDATE;
        """;

    internal const string InsertFriendRequest = $"""
        INSERT INTO friend_request (organization_id, id, sender_id, recipient_id, greeting, source, status, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, {FriendRequestStatusPending}, $7, $7)
        ON CONFLICT DO NOTHING;
        """;

    internal const string AcceptFriendRequestById = $"""
        UPDATE friend_request
        SET status = {FriendRequestStatusAccepted}, updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND recipient_id = $3 AND status = {FriendRequestStatusPending}
          AND EXISTS (SELECT 1 FROM member s WHERE s.organization_id = $1 AND s.id = friend_request.sender_id AND s.status = {MemberStatusActive})
        RETURNING sender_id;
        """;

    internal const string RejectFriendRequestById = $"""
        UPDATE friend_request
        SET status = {FriendRequestStatusRejected}, updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND recipient_id = $3 AND status = {FriendRequestStatusPending}
        RETURNING sender_id;
        """;

    internal const string CancelFriendRequestById = $"""
        UPDATE friend_request
        SET status = {FriendRequestStatusCancelled}, updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND sender_id = $3 AND status = {FriendRequestStatusPending}
        RETURNING recipient_id;
        """;

    internal const string InsertFriendship = """
        INSERT INTO friendship (organization_id, member_low_id, member_high_id, created_at)
        VALUES ($1, LEAST($2, $3), GREATEST($2, $3), $4)
        ON CONFLICT (organization_id, member_low_id, member_high_id) DO NOTHING;
        """;

    internal const string DeleteFriendship = """
        DELETE FROM friendship
        WHERE organization_id = $1
          AND member_low_id = LEAST($2, $3)
          AND member_high_id = GREATEST($2, $3);
        """;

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
