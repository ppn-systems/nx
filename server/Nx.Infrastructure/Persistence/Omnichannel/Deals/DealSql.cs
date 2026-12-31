// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Deals;

/// <summary>Statements of deals and their step rows. Every statement is scoped by <c>organization_id</c>.</summary>
internal static class DealSql
{
    internal const string Get = $"""
        SELECT {DealSqlColumns.Deal}
        FROM omni_deal
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string GetForUpdate = $"""
        SELECT {DealSqlColumns.Deal}
        FROM omni_deal
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string GetOpen = $"""
        SELECT {DealSqlColumns.Deal}
        FROM omni_deal
        WHERE organization_id = $1 AND contact_id = $2 AND outcome = {DealOutcomeOpen};
        """;

    // $2 contact, $3 most closed deals. The open one first.
    internal const string ListForContact = $"""
        (SELECT {DealSqlColumns.Deal}
         FROM omni_deal
         WHERE organization_id = $1 AND contact_id = $2 AND outcome = {DealOutcomeOpen})
        UNION ALL
        (SELECT {DealSqlColumns.Deal}
         FROM omni_deal
         WHERE organization_id = $1 AND contact_id = $2 AND outcome <> {DealOutcomeOpen}
         ORDER BY closed_at DESC, id DESC
         LIMIT $3);
        """;

    // $2 contact. Where a deal that names the contact alone begins: its newest direct conversation. A group only, when the
    // contact has no direct one; no row without a conversation. Run after LockContact.
    internal const string FindContactAccount = $"""
        SELECT channel_account_id, kind = {ChannelConversationKindDirect}
        FROM omni_conversation
        WHERE organization_id = $1 AND contact_id = $2
        ORDER BY (kind = {ChannelConversationKindDirect}) DESC, last_message_at DESC NULLS LAST, id
        LIMIT 1;
        """;

    // Held to the end of the transaction, before any deal row: the lock order of a merge, of erasure and of inbound apply.
    internal const string LockContact = """
        SELECT merged_into_id IS NOT NULL, erased_at IS NOT NULL
        FROM omni_contact
        WHERE organization_id = $1 AND id = $2
        FOR NO KEY UPDATE;
        """;

    internal const string FindDirectConversationAccount = $"""
        SELECT channel_account_id
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2 AND contact_id = $3 AND kind = {ChannelConversationKindDirect};
        """;

    // The step a new or reopened deal stands on: the first one of the pipeline $2, or of the default one. The share locks make
    // an archive of either wait; a statement that waited for one may find nothing, and is run again.
    internal const string LockFirstStage = $"""
        SELECT s.id
        FROM omni_deal_pipeline AS p
        JOIN omni_deal_stage AS s ON s.organization_id = $1 AND {DealSqlColumns.StageOfPipeline}
        WHERE p.organization_id = $1 AND NOT p.archived AND NOT s.archived
          AND CASE WHEN $2::uuid IS NULL THEN p.is_default ELSE p.id = $2::uuid END
        ORDER BY s.sort_order, s.id
        LIMIT 1
        FOR SHARE OF s, p;
        """;

    // $2 id, $3 contact, $4 step, $5 account, $6 member (NULL = the system), $7 now. Inserts nothing while the contact has
    // an open deal.
    internal const string Insert = $"""
        INSERT INTO omni_deal (organization_id, id, contact_id, stage_id, channel_account_id, outcome, opened_by, opened_at, changed_at)
        VALUES ($1, $2, $3, $4, $5, {DealOutcomeOpen}, $6, $7, $7)
        ON CONFLICT (organization_id, contact_id) WHERE outcome = {DealOutcomeOpen} DO NOTHING
        RETURNING {DealSqlColumns.Deal};
        """;

    internal const string InsertStep = """
        INSERT INTO omni_deal_step (organization_id, id, deal_id, stage_id, member_id, changed_at)
        VALUES ($1, $2, $3, $4, $5, $6);
        """;

    internal const string Update = $"""
        UPDATE omni_deal
        SET need = $3, amount = $4, changed_at = $5, version = version + 1
        WHERE organization_id = $1 AND id = $2
        RETURNING {DealSqlColumns.Deal};
        """;

    internal const string Move = $"""
        UPDATE omni_deal
        SET stage_id = $3, changed_at = $4, version = version + 1
        WHERE organization_id = $1 AND id = $2
        RETURNING {DealSqlColumns.Deal};
        """;

    // $3 outcome, $4 amount (NULL keeps), $5 reason, $6 member, $7 now.
    internal const string Close = $"""
        UPDATE omni_deal
        SET outcome = $3, amount = COALESCE($4::bigint, amount), lost_reason = $5, closed_by = $6, closed_at = $7,
            changed_at = $7, version = version + 1
        WHERE organization_id = $1 AND id = $2
        RETURNING {DealSqlColumns.Deal};
        """;

    internal const string Reopen = $"""
        UPDATE omni_deal
        SET outcome = {DealOutcomeOpen}, lost_reason = {DealLostReasonNone}, closed_by = NULL, closed_at = NULL,
            stage_id = $3, changed_at = $4, version = version + 1,
            channel_account_id = COALESCE(channel_account_id, (
                SELECT c.channel_account_id
                FROM omni_conversation AS c
                WHERE c.organization_id = $1 AND c.contact_id = omni_deal.contact_id AND c.kind = {ChannelConversationKindDirect}
                ORDER BY c.last_message_at DESC NULLS LAST, c.id
                LIMIT 1))
        WHERE organization_id = $1 AND id = $2
        RETURNING {DealSqlColumns.Deal};
        """;

    // $2 the archived step, $3 the step its open deals move to, $4 now. The ids are returned for their step rows.
    internal const string MoveOpenDealsOfStage = $"""
        UPDATE omni_deal
        SET stage_id = $3, changed_at = $4, version = version + 1
        WHERE organization_id = $1 AND stage_id = $2 AND outcome = {DealOutcomeOpen}
        RETURNING id;
        """;

    internal const string CountOpenDealsOfStage = $"""
        SELECT count(*)
        FROM omni_deal
        WHERE organization_id = $1 AND stage_id = $2 AND outcome = {DealOutcomeOpen};
        """;

    // $2 member, $3 step. Whether an open deal there is of a customer the member does not see. The rule is NULL rather than
    // false for a contact with conversations they see none of.
    internal const string HasUnseenOpenDealsOfStage = $"""
        SELECT EXISTS (
            SELECT 1
            FROM omni_deal AS d
            JOIN omni_contact AS ct ON ct.organization_id = $1 AND ct.id = d.contact_id
            WHERE d.organization_id = $1 AND d.stage_id = $3 AND d.outcome = {DealOutcomeOpen}
              AND NOT COALESCE({ContactVisibilitySqlColumns.VisibleContact}, false));
        """;

    // $2 step row ids, $3 deal ids (parallel), $4 step, $5 member, $6 now.
    internal const string InsertSteps = """
        INSERT INTO omni_deal_step (organization_id, id, deal_id, stage_id, member_id, changed_at)
        SELECT $1, s.id, s.deal_id, $4, $5, $6
        FROM unnest($2::uuid[], $3::uuid[]) AS s(id, deal_id);
        """;

    // Contact merge, after the contact locks: $2 survivor and sources. Open deals in the order the merge decides them: the
    // survivor's ($3) first, then the newest.
    internal const string LockDealsForMerge = $"""
        SELECT {DealSqlColumns.Deal}
        FROM omni_deal
        WHERE organization_id = $1 AND contact_id = ANY($2::uuid[]) AND outcome = {DealOutcomeOpen}
        ORDER BY (contact_id = $3) DESC, changed_at DESC, id
        FOR UPDATE;
        """;

    // $2 the open deals that lose, $3 need of the winner (NULL keeps), $4 winner, $5 member, $6 now.
    internal const string CloseMerged = $"""
        UPDATE omni_deal
        SET outcome = {DealOutcomeLost}, lost_reason = {DealLostReasonMerged}, closed_by = $3, closed_at = $4, changed_at = $4,
            version = version + 1
        WHERE organization_id = $1 AND id = ANY($2::uuid[])
        RETURNING {DealSqlColumns.Deal};
        """;

    // Every deal of the sources, closed ones too, onto the survivor. $2 sources, $3 survivor, $4 now.
    internal const string MoveDealsToSurvivor = $"""
        UPDATE omni_deal
        SET contact_id = $3, changed_at = $4, version = version + 1
        WHERE organization_id = $1 AND contact_id = ANY($2::uuid[])
        RETURNING {DealSqlColumns.Deal};
        """;

    // $2 survivor, $3 now. An open deal of a customer who had no conversation begins on the one the merge brought.
    internal const string SetAccountForMerge = $"""
        UPDATE omni_deal
        SET channel_account_id = v.account_id, changed_at = $3, version = version + 1
        FROM (SELECT channel_account_id AS account_id
              FROM omni_conversation
              WHERE organization_id = $1 AND contact_id = $2 AND kind = {ChannelConversationKindDirect}
              ORDER BY last_message_at DESC NULLS LAST, id
              LIMIT 1) AS v
        WHERE omni_deal.organization_id = $1 AND omni_deal.contact_id = $2 AND omni_deal.outcome = {DealOutcomeOpen}
          AND omni_deal.channel_account_id IS NULL
        RETURNING {DealSqlColumns.Deal};
        """;

    internal const string SetNeedForMerge = $"""
        UPDATE omni_deal
        SET need = $3, changed_at = $4, version = version + 1
        WHERE organization_id = $1 AND id = $2
        RETURNING {DealSqlColumns.Deal};
        """;
}
