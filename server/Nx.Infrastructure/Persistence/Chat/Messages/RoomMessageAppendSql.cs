// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Push;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>Appending a message under the room lock, with its fan-out.</summary>
internal static class RoomMessageAppendSql
{
    internal const string LockRoomRowForSend = """
        SELECT kind, last_seq, post_policy, archived_at, member_permissions, disappearing_seconds, closed_at
        FROM room
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    // Runs as its own batch command after the room lock command, so READ COMMITTED gives it a fresh snapshot
    // that sees any membership change committed while the lock was awaited.
    internal const string GetSenderRoleForSend = """
        SELECT role
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2 AND member_id = $3;
        """;

    // Only what MessageFanOutPlan reads: it runs under the room lock, once per member of the room.
    internal const string ListRoomMembersForFanOut = """
        SELECT member_id, notify_level, muted_until
        FROM room_member
        WHERE organization_id = $1 AND room_id = $2;
        """;

    internal const string GetMessageSenderForReply = $"""
        SELECT sender_id,
               EXISTS (SELECT 1 FROM member sm WHERE sm.organization_id = message.organization_id AND sm.id = message.sender_id AND sm.erased_at IS NOT NULL)
        FROM message
        WHERE organization_id = $1 AND room_id = $2 AND id = $3 AND kind = {MessageKindUser};
        """;

    internal const string AllocateSeqAndInsertMessage = """
        WITH next AS (
            UPDATE room
            SET last_seq = last_seq + 1
            WHERE organization_id = $1 AND id = $3
            RETURNING last_seq
        )
        INSERT INTO message (
            organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, reply_to_message_id,
            body, mention_all, created_at, expires_at, attachment_object_id, attachment_file_name,
            attachment_content_type, attachment_size_bytes, attachment_width, attachment_height)
        SELECT $1, $2, $3, next.last_seq, next.last_seq, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17
        FROM next
        RETURNING seq;
        """;

    // A push row only for a recipient with a device; mentions and their counts do not ask. OFFSET 0 keeps it one index
    // probe for each recipient: flattened into a join, the plan reads every device of the organization under the room lock.
    internal const string FanOutMessage = $"""
        WITH mention_rows AS (
            INSERT INTO message_mention (organization_id, room_id, seq, member_id, created_at)
            SELECT $1, $2, $3, m, $4
            FROM unnest($5::uuid[]) AS m
            ON CONFLICT (organization_id, room_id, seq, member_id) DO NOTHING
            RETURNING 1
        ),
        bump AS (
            UPDATE room_member
            SET mention_count = mention_count + 1
            WHERE organization_id = $1 AND room_id = $2 AND member_id = ANY($5::uuid[])
            RETURNING 1
        )
        INSERT INTO notification_outbox (organization_id, id, member_id, room_id, seq, reason, attempts, due_at)
        SELECT $1, u.id, u.member_id, $2, $3, u.reason, 0, $4
        FROM unnest($6::uuid[], $7::uuid[], $8::smallint[]) AS u(id, member_id, reason)
        WHERE EXISTS ({PushDeviceSqlFragments.ActiveDeviceOfMember} u.member_id OFFSET 0);
        """;
}
