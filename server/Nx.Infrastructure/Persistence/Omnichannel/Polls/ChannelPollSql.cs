// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Polls;

/// <summary>Hand-written PostgreSQL statements for channel polls.</summary>
internal static class ChannelPollSql
{
    // Run under the conversation lock of an inbound apply.
    internal const string FindByProviderPollId = """
        SELECT m.seq, m.id, m.provider_message_id
        FROM omni_poll p
        JOIN omni_message m ON m.organization_id = p.organization_id AND m.conversation_id = p.conversation_id AND m.seq = p.seq
        WHERE p.organization_id = $1 AND p.conversation_id = $2 AND p.provider_poll_id = $3;
        """;

    // A poll that a create of Nx made names its member. Run under the conversation lock, which the create's result takes too,
    // so whichever of the two comes second finds the other.
    internal const string Insert = $"""
        INSERT INTO omni_poll (organization_id, conversation_id, seq, provider_poll_id, last_event_at, created_by_member_id)
        VALUES ($1, $2, $3, $4, $5, (
            SELECT requested_by_member_id FROM omni_poll_action
            WHERE organization_id = $1 AND conversation_id = $2 AND provider_poll_id = $4 AND kind = {ChannelPollActionKindCreate}
            LIMIT 1));
        """;

    // A later event of a known poll. Only the first one after a read changes more than last_event_at, so only that one is a
    // change of the message.
    internal const string MarkOutdated = """
        UPDATE omni_poll
        SET last_event_at = $4, is_outdated = true
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3 AND last_event_at < $4;
        """;

    // The message is locked first, which a recall and an erasure wait for or are waited for, so a read can never write the
    // option texts back after they were removed. $16 = when the read started.
    internal const string ApplySnapshot = """
        WITH live AS (
            SELECT organization_id, conversation_id, seq
            FROM omni_message
            WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3 AND recalled_at IS NULL AND body <> ''
            FOR SHARE)
        UPDATE omni_poll AS p
        SET option_ids = $5, option_texts = $6, option_counts = $7, option_chosen = $8,
            options_cut = $9, is_multiple = $10, is_anonymous = $11, is_result_hidden = $12, is_own = $13, is_closed = $14,
            closes_at = $15, refreshed_at = $16, is_outdated = p.last_event_at > $16, version = p.version + 1,
            last_vote_member_id = COALESCE($17, p.last_vote_member_id),
            last_vote_at = CASE WHEN $17::uuid IS NULL THEN p.last_vote_at ELSE $16 END
        FROM live
        WHERE p.organization_id = $1 AND p.conversation_id = live.conversation_id AND p.seq = live.seq
          AND p.provider_poll_id = $4 AND (p.refreshed_at IS NULL OR p.refreshed_at < $16);
        """;
}
