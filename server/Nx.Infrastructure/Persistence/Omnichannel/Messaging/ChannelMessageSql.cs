// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>Hand-written PostgreSQL statements for message reads.</summary>
internal static class ChannelMessageSql
{
    private const string MessageColumns = """
        organization_id, conversation_id, seq, id, direction, provider_message_id, client_message_id, sender_member_id,
               body, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes,
               delivery_state, created_at, provider_cli_message_id, quoted_message_id, recalled_at, customer_reaction,
               agent_reaction, sender_provider_user_id, sender_display_name,
               COALESCE((SELECT mc.mod_seq FROM omni_message_change AS mc
                         WHERE mc.organization_id = omni_message.organization_id
                           AND mc.conversation_id = omni_message.conversation_id AND mc.seq = omni_message.seq), 0) AS mod_seq,
               failure_reason,
               poll_provider_id, poll_option_texts, poll_option_counts, poll_option_chosen,
               poll_options_cut, poll_is_multiple, poll_is_anonymous, poll_is_result_hidden, poll_is_own, poll_is_closed,
               poll_is_outdated, poll_closes_at, poll_refreshed_at, poll_version,
               poll_option_ids, poll_created_by, poll_last_vote_by, poll_last_vote_at,
               invite_state, invite_note, invite_requested_at, invite_closed_at, invite_answer_request_id,
               attachment_removed_at
        """;

    // Every column of the poll carries a prefix, so MessageColumns stay unambiguous without qualifying them.
    private const string PollJoin = """
        LEFT JOIN LATERAL (
            SELECT p.provider_poll_id AS poll_provider_id, p.option_texts AS poll_option_texts,
                   p.option_counts AS poll_option_counts, p.option_chosen AS poll_option_chosen, p.options_cut AS poll_options_cut,
                   p.is_multiple AS poll_is_multiple, p.is_anonymous AS poll_is_anonymous, p.is_result_hidden AS poll_is_result_hidden,
                   p.is_own AS poll_is_own, p.is_closed AS poll_is_closed, p.is_outdated AS poll_is_outdated,
                   p.closes_at AS poll_closes_at, p.refreshed_at AS poll_refreshed_at,
                   p.version AS poll_version, p.option_ids AS poll_option_ids, p.created_by_member_id AS poll_created_by,
                   p.last_vote_member_id AS poll_last_vote_by, p.last_vote_at AS poll_last_vote_at
            FROM omni_poll AS p
            WHERE p.organization_id = omni_message.organization_id
              AND p.conversation_id = omni_message.conversation_id AND p.seq = omni_message.seq) AS poll ON true
        """;

    // The card of a received friend request; its columns carry a prefix as the poll's do.
    private const string InviteJoin = """
        LEFT JOIN LATERAL (
            SELECT f.state AS invite_state, f.note AS invite_note, f.requested_at AS invite_requested_at,
                   f.closed_at AS invite_closed_at, f.answer_request_id AS invite_answer_request_id
            FROM omni_friend_invite AS f
            WHERE f.organization_id = omni_message.organization_id
              AND f.conversation_id = omni_message.conversation_id AND f.seq = omni_message.seq) AS invite ON true
        """;

    internal const string GetMessage = $"""
        SELECT {MessageColumns}
        FROM omni_message
        {PollJoin}
        {InviteJoin}
        WHERE organization_id = $1 AND id = $2;
        """;

    // The delta sync: rows that are new or changed after the cursor $3, in cursor order (ix_omni_message_change).
    internal const string GetChangedMessages = $"""
        SELECT {MessageColumns}
        FROM (SELECT seq AS changed_seq, mod_seq AS changed_mod_seq
              FROM omni_message_change
              WHERE organization_id = $1 AND conversation_id = $2 AND mod_seq > $3
              ORDER BY mod_seq
              LIMIT $4) AS changed
        JOIN omni_message ON omni_message.organization_id = $1 AND omni_message.conversation_id = $2
            AND omni_message.seq = changed.changed_seq
        {PollJoin}
        {InviteJoin}
        ORDER BY changed.changed_mod_seq;
        """;

    // Newest of the rows below $3 first (the page adjacent to $3); the store returns them ascending.
    internal const string GetOlderMessages = $"""
        SELECT {MessageColumns}
        FROM omni_message
        {PollJoin}
        {InviteJoin}
        WHERE organization_id = $1 AND conversation_id = $2 AND seq < $3
        ORDER BY seq DESC
        LIMIT $4;
        """;

    // The pivot of an older-history fetch: the lowest-seq stored row that carries a provider id.
    internal const string GetOldestProviderMessageAnchor = $"""
        SELECT provider_message_id, created_at
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2
          AND provider_message_id IS NOT NULL AND direction <> {MessageDirectionInternalNote}
        ORDER BY seq
        LIMIT 1;
        """;

    internal const string GetLatestInboundProviderMessageId = $"""
        SELECT provider_message_id
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = $2 AND direction = {MessageDirectionInbound}
          AND provider_message_id IS NOT NULL AND seq > $3 AND seq <= $4
        ORDER BY seq DESC
        LIMIT 1;
        """;

    internal const string GetMessageBySeq = $"""
        SELECT {MessageColumns}
        FROM omni_message
        {PollJoin}
        {InviteJoin}
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3;
        """;
}
