// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Conversations;

/// <summary>
/// The projection of a conversation summary that the conversation and inbox statements select, in the column order of
/// <c>OmnichannelDataReaderMapper.ReadSummaryAsync</c>: <see cref="Head"/>, then the two read-state columns (14 = last
/// read sequence, 15 = unread count), then <see cref="Tail"/> (16 = preview, 20 = kind, 21 = group member count,
/// 22 = pinned, 23 = muted until, 24 = manual unread, 25 = channel kind, 26 = change cursor, 27 = step of the open deal,
/// 28 = due time of the contact's open follow-up, 29 = whether the person is not a friend). Every fragment reads a source aliased <c>c</c> that holds <c>omni_conversation</c> rows.
/// </summary>
internal static class ConversationSummarySqlColumns
{
    internal const string Head = """
        c.organization_id, c.id, c.channel_account_id, c.contact_id, c.provider_thread_id, c.state, c.last_seq,
               c.last_message_at, c.last_inbound_at, c.assignee_member_ids, c.created_at, c.updated_at,
               ct.display_name, ct.avatar_object_id,
        """;

    // The read state of the member joined by ReadJoin. The unread count is capped at 100 like SyncRooms: clients show
    // anything above 99 as "99+".
    internal const string MemberReadState = $"""
               COALESCE(r.last_read_seq, 0),
               (SELECT COUNT(*)::int
                FROM (SELECT 1
                      FROM omni_message AS um
                      WHERE um.organization_id = c.organization_id
                        AND um.conversation_id = c.id
                        AND um.direction = {MessageDirectionInbound}
                        AND um.seq > COALESCE(r.last_read_seq, 0)
                      LIMIT 100) AS unread_sub),
        """;

    internal const string Tail = $"""
               COALESCE((SELECT CASE WHEN pm.recalled_at IS NULL THEN left(pm.body, 120) ELSE '' END
                         FROM omni_message AS pm
                         WHERE pm.organization_id = c.organization_id
                           AND pm.conversation_id = c.id
                           AND pm.direction <> {MessageDirectionInternalNote}
                         ORDER BY pm.seq DESC
                         LIMIT 1), ''),
               c.waiting_since, c.previous_assignee_member_ids,
               tg.tag_ids, c.kind, c.group_member_count,
               COALESCE(mk.pinned, false), mk.muted_until, COALESCE(mk.manual_unread, false),
               a.channel_kind,
               (SELECT COALESCE(max(mm.mod_seq), 0) FROM omni_message_change AS mm
                 WHERE mm.organization_id = c.organization_id AND mm.conversation_id = c.id),
               od.stage_id,
               fu.due_at,
               c.is_stranger
        """;

    internal const string Joins = $"""
        CROSS JOIN LATERAL (
            SELECT COALESCE(array_agg(t.tag_id ORDER BY t.tag_id), ARRAY[]::uuid[]) AS tag_ids
            FROM omni_conversation_tag AS t
            WHERE t.organization_id = c.organization_id AND t.conversation_id = c.id
        ) AS tg
        JOIN omni_contact AS ct
          ON ct.organization_id = c.organization_id AND ct.id = c.contact_id
        JOIN omni_channel_account AS a
          ON a.organization_id = c.organization_id AND a.id = c.channel_account_id
        LEFT JOIN omni_conversation_marker AS mk
          ON mk.organization_id = c.organization_id AND mk.conversation_id = c.id
        LEFT JOIN omni_deal AS od
          ON od.organization_id = c.organization_id AND od.contact_id = c.contact_id AND od.outcome = {DealOutcomeOpen}
        LEFT JOIN omni_follow_up AS fu
          ON fu.organization_id = c.organization_id AND fu.contact_id = c.contact_id
         AND fu.done_at IS NULL AND fu.cancelled_at IS NULL
        """;

    // $2 = the member whose read state is selected.
    internal const string ReadJoin = """
        LEFT JOIN omni_conversation_read AS r
          ON r.organization_id = c.organization_id AND r.conversation_id = c.id AND r.member_id = $2
        """;
}
