// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat.Board;

/// <summary>Polls and their votes. Who may see a poll is who may see its message, and every member-facing statement says so itself.</summary>
internal static class PollSql
{
    internal const string InsertPoll = """
        INSERT INTO poll (organization_id, room_id, message_id, options, multiple, anonymous, closes_at, version)
        VALUES ($1, $2, $3, $4, $5, $6, $7, 1);
        """;

    // Counts, voter count and version come from one statement, so they belong to one state. $3 is the viewer; Guid.Empty reads no choice.
    private const string SelectState = """
        SELECT p.message_id, p.options, p.multiple, p.anonymous, p.closes_at, p.closed_at, p.version,
               tally.voters, tally.counts[1:cardinality(p.options)],
               coalesce((SELECT own.option_mask FROM poll_vote own
                         WHERE own.organization_id = p.organization_id AND own.message_id = p.message_id AND own.member_id = $3), 0)
        FROM poll p
        CROSS JOIN LATERAL (
            SELECT count(*)::int AS voters,
                   ARRAY[
                       (count(*) FILTER (WHERE v.option_mask & 1 <> 0))::int,
                       (count(*) FILTER (WHERE v.option_mask & 2 <> 0))::int,
                       (count(*) FILTER (WHERE v.option_mask & 4 <> 0))::int,
                       (count(*) FILTER (WHERE v.option_mask & 8 <> 0))::int,
                       (count(*) FILTER (WHERE v.option_mask & 16 <> 0))::int,
                       (count(*) FILTER (WHERE v.option_mask & 32 <> 0))::int,
                       (count(*) FILTER (WHERE v.option_mask & 64 <> 0))::int,
                       (count(*) FILTER (WHERE v.option_mask & 128 <> 0))::int,
                       (count(*) FILTER (WHERE v.option_mask & 256 <> 0))::int,
                       (count(*) FILTER (WHERE v.option_mask & 512 <> 0))::int
                   ] AS counts
            FROM poll_vote v
            WHERE v.organization_id = p.organization_id AND v.message_id = p.message_id
        ) tally
        WHERE p.organization_id = $1 AND p.message_id = ANY($2::uuid[])
        """;

    internal const string ListStates = SelectState + ";";

    // A push has no member and so no access guard before it: it leaves a deleted room out itself.
    internal const string ListStatesForPush = SelectState + """

          AND (SELECT r.archived_at FROM room r WHERE r.organization_id = p.organization_id AND r.id = p.room_id) IS NULL;
        """;

    // The member sees the message: joined to their row of the room, neither cleared, hidden, expired nor recalled. $5 is the clock.
    internal const string ListStatesVisibleToMember = SelectState + """

          AND p.room_id = $4
          AND EXISTS (
              SELECT 1
              FROM room_member rm
              JOIN message m ON m.organization_id = rm.organization_id AND m.room_id = rm.room_id AND m.id = p.message_id
              WHERE rm.organization_id = p.organization_id AND rm.room_id = p.room_id AND rm.member_id = $3
                AND m.recalled_at IS NULL
                AND m.seq > rm.cleared_before_seq
                AND (m.expires_at IS NULL OR m.expires_at > $5)
                AND NOT EXISTS (SELECT 1 FROM message_hidden mh
                                WHERE mh.organization_id = m.organization_id AND mh.member_id = rm.member_id AND mh.message_id = m.id));
        """;

    // The only lock of a vote. A recall deletes this row, so a vote that waited for one finds none.
    internal const string LockPoll = """
        SELECT cardinality(options), multiple, anonymous, closes_at, closed_at
        FROM poll
        WHERE organization_id = $1 AND room_id = $2 AND message_id = $3
        FOR UPDATE;
        """;

    // A statement of its own after the lock, so it sees what committed while the lock was awaited. $5 is the clock.
    // The key share of the member row meets the lock of an erasure: the vote sees the erasure, or the erasure waits and
    // then deletes the vote.
    internal const string GetMemberOfPoll = $"""
        SELECT r.kind,
               r.closed_at IS NOT NULL,
               rm.role,
               m.sender_id,
               coalesce((SELECT v.option_mask FROM poll_vote v
                         WHERE v.organization_id = $1 AND v.message_id = $3 AND v.member_id = $4), 0)
        FROM room_member rm
        JOIN member mb ON mb.organization_id = rm.organization_id AND mb.id = rm.member_id
        JOIN room r ON r.organization_id = rm.organization_id AND r.id = rm.room_id
        JOIN message m ON m.organization_id = rm.organization_id AND m.room_id = rm.room_id AND m.id = $3
        WHERE rm.organization_id = $1 AND rm.room_id = $2 AND rm.member_id = $4
          AND r.archived_at IS NULL
          AND mb.status = {MemberStatusActive} AND mb.erased_at IS NULL
          AND m.recalled_at IS NULL
          AND m.seq > rm.cleared_before_seq
          AND (m.expires_at IS NULL OR m.expires_at > $5)
          AND NOT EXISTS (SELECT 1 FROM message_hidden mh
                          WHERE mh.organization_id = m.organization_id AND mh.member_id = rm.member_id AND mh.message_id = m.id)
        FOR KEY SHARE OF mb;
        """;

    internal const string UpsertVote = """
        INSERT INTO poll_vote (organization_id, message_id, member_id, option_mask, voted_at)
        VALUES ($1, $2, $3, $4, $5)
        ON CONFLICT (organization_id, message_id, member_id)
        DO UPDATE SET option_mask = EXCLUDED.option_mask, voted_at = EXCLUDED.voted_at;
        """;

    internal const string DeleteVote = """
        DELETE FROM poll_vote
        WHERE organization_id = $1 AND message_id = $2 AND member_id = $3;
        """;

    internal const string RaiseVersion = """
        UPDATE poll
        SET version = version + 1
        WHERE organization_id = $1 AND message_id = $2;
        """;

    internal const string Close = """
        UPDATE poll
        SET closed_at = $3, closed_by = $4, version = version + 1
        WHERE organization_id = $1 AND message_id = $2;
        """;

    internal const string DeletePollOfRecalledMessage = """
        DELETE FROM poll
        WHERE organization_id = $1 AND room_id = $2 AND message_id = $3;
        """;

    // $4 is the option, $5 the member the page starts after. An anonymous poll yields no row whatever the caller checked.
    internal const string ListVoters = """
        SELECT v.member_id,
               CASE WHEN mb.erased_at IS NULL THEN mb.display_name ELSE '' END,
               mb.erased_at IS NOT NULL
        FROM poll p
        JOIN poll_vote v ON v.organization_id = p.organization_id AND v.message_id = p.message_id
        JOIN member mb ON mb.organization_id = v.organization_id AND mb.id = v.member_id
        WHERE p.organization_id = $1 AND p.room_id = $2 AND p.message_id = $3 AND p.anonymous = false
          AND v.option_mask & (1 << $4) <> 0
          AND v.member_id > $5
        ORDER BY v.member_id
        LIMIT $6;
        """;
}
