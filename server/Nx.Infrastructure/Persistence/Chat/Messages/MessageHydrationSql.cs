// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>Mentions and reaction aggregates added to a page of messages.</summary>
internal static class MessageHydrationSql
{
    internal const string ListMessageMentionsForSeqs = """
        SELECT seq, member_id
        FROM message_mention
        WHERE organization_id = $1 AND room_id = $2 AND seq = ANY($3)
        ORDER BY seq, member_id;
        """;

    // One round trip for the mentions of many (room, seq) pairs (all-chats search).
    internal const string ListMessageMentionsForRoomSeqs = """
        SELECT mm.room_id, mm.seq, mm.member_id
        FROM message_mention mm
        INNER JOIN unnest($2::uuid[], $3::bigint[]) AS k(room_id, seq)
            ON k.room_id = mm.room_id AND k.seq = mm.seq
        WHERE mm.organization_id = $1
        ORDER BY mm.room_id, mm.seq, mm.member_id;
        """;

    // Keyed by message id so that it fits into the batch of a write, before the row's sequence is known to the caller.
    internal const string ListMentionsOfMessage = """
        SELECT mm.member_id
        FROM message_mention mm
        INNER JOIN message m
            ON m.organization_id = mm.organization_id AND m.room_id = mm.room_id AND m.seq = mm.seq
        WHERE mm.organization_id = $1 AND mm.room_id = $2 AND m.id = $3
        ORDER BY mm.member_id;
        """;

    // The reverse of the filter every read applies: seq > cleared_before_seq and no message_hidden row.
    internal const string ListMembersWhoMayNotSeeMessage = """
        SELECT rm.member_id
        FROM room_member rm
        INNER JOIN message m
            ON m.organization_id = rm.organization_id AND m.room_id = rm.room_id AND m.id = $3
        WHERE rm.organization_id = $1 AND rm.room_id = $2
          AND (rm.cleared_before_seq >= m.seq
               OR EXISTS (SELECT 1 FROM message_hidden mh WHERE mh.organization_id = rm.organization_id AND mh.member_id = rm.member_id AND mh.message_id = m.id))
        ORDER BY rm.member_id;
        """;

    // The reactor cap (100) must equal ReactionEmoji.MaxReactorIds; a unit test pins the literal.
    internal const string ListReactionAggregates = """
        SELECT message_id, emoji, count(*)::int, bool_or(member_id = $4), (array_agg(member_id ORDER BY created_at, member_id))[1:100]
        FROM message_reaction
        WHERE organization_id = $1 AND room_id = $2 AND message_id = ANY($3::uuid[])
        GROUP BY message_id, emoji
        ORDER BY message_id, min(created_at), emoji;
        """;

    // Same cap as ListReactionAggregates; must equal ReactionEmoji.MaxReactorIds, a test pins the literal.
    // $3 is the viewer; Guid.Empty is viewer-neutral because no member has that id.
    internal const string ListReactionAggregatesForMessages = """
        SELECT message_id, emoji, count(*)::int, bool_or(member_id = $3), (array_agg(member_id ORDER BY created_at, member_id))[1:100]
        FROM message_reaction
        WHERE organization_id = $1 AND message_id = ANY($2::uuid[])
        GROUP BY message_id, emoji
        ORDER BY message_id, min(created_at), emoji;
        """;
}
