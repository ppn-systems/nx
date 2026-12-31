// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>Setting and removing a member's reaction.</summary>
internal static class MessageReactionSql
{
    // Joining room_member proves the actor belongs to the room; FOR UPDATE OF m serializes concurrent reactions on one message.
    internal const string LockMessageForReaction = """
        SELECT m.seq, m.kind, m.recalled_at, m.expires_at, rm.cleared_before_seq, r.closed_at IS NOT NULL
        FROM message m
        JOIN room r ON r.organization_id = m.organization_id AND r.id = m.room_id
        JOIN room_member rm ON rm.organization_id = m.organization_id AND rm.room_id = m.room_id AND rm.member_id = $4
        WHERE m.organization_id = $1 AND m.room_id = $2 AND m.id = $3
        FOR UPDATE OF m;
        """;

    internal const string GetOwnReactionEmoji = """
        SELECT emoji
        FROM message_reaction
        WHERE organization_id = $1 AND room_id = $2 AND message_id = $3 AND member_id = $4;
        """;

    internal const string UpsertReaction = """
        INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at)
        VALUES ($1, $2, $3, $4, $5, $6)
        ON CONFLICT (organization_id, message_id, member_id)
        DO UPDATE SET emoji = EXCLUDED.emoji, created_at = EXCLUDED.created_at;
        """;

    internal const string DeleteOwnReaction = """
        DELETE FROM message_reaction
        WHERE organization_id = $1 AND room_id = $2 AND message_id = $3 AND member_id = $4;
        """;

    internal const string BumpMessageModSeq = $"""
        UPDATE message
        SET mod_seq = $4
        WHERE organization_id = $1 AND room_id = $2 AND id = $3
        RETURNING {MessageColumns};
        """;
}
