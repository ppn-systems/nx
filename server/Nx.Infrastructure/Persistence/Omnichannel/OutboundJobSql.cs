// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>Hand-written PostgreSQL statements for claiming, dispatching and settling outbound jobs and the delivery state of their messages.</summary>
internal static class OutboundJobSql
{
    internal const string ClaimOutboundJobs = $"""
        UPDATE omni_outbound_job AS j
        SET state = {OutboundJobStateSending}, attempts = j.attempts + 1, claimed_at = now(), send_started_at = NULL, updated_at = now()
        WHERE j.organization_id = $1
          AND j.id IN (
              SELECT c.id
              FROM omni_outbound_job AS c
              WHERE c.organization_id = $1
                AND c.channel_account_id = $2
                AND c.state = {OutboundJobStatePending}
                AND c.due_at <= now()
                AND (c.part <> 2 OR NOT EXISTS (
                    SELECT 1
                    FROM omni_outbound_job AS p
                    WHERE p.organization_id = c.organization_id AND p.message_id = c.message_id
                      AND p.kind = {OutboundJobKindSend} AND p.part = 1 AND p.state <> {OutboundJobStateSent}))
              ORDER BY c.due_at, c.id
              LIMIT $3
              FOR UPDATE SKIP LOCKED)
        RETURNING j.organization_id, j.id, j.channel_account_id, j.conversation_id, j.message_id, j.state, j.attempts,
                  j.due_at, j.last_error, j.provider_message_id, j.kind, j.reaction;
        """;

    internal const string GetOutboundDispatch = """
        SELECT j.id, j.channel_account_id, j.conversation_id, j.message_id, c.provider_thread_id, m.body, m.attachment_object_id,
               m.quoted_message_id, j.part, c.kind
        FROM omni_outbound_job AS j
        JOIN omni_conversation AS c
          ON c.organization_id = j.organization_id AND c.id = j.conversation_id
        JOIN omni_message AS m
          ON m.organization_id = j.organization_id AND m.id = j.message_id
        WHERE j.organization_id = $1 AND j.id = $2;
        """;

    internal const string GetOutboundMentions = """
        SELECT mn.provider_user_id, mn.offset_chars, mn.length_chars
        FROM omni_outbound_job AS j
        JOIN omni_message AS m
          ON m.organization_id = j.organization_id AND m.id = j.message_id
        JOIN omni_message_mention AS mn
          ON mn.organization_id = j.organization_id AND mn.conversation_id = m.conversation_id AND mn.seq = m.seq
        WHERE j.organization_id = $1 AND j.id = $2
        ORDER BY mn.ordinal;
        """;

    internal const string GetQuoteDispatch = $"""
        SELECT j.id, c.provider_thread_id, q.provider_message_id, q.provider_cli_message_id,
               CASE WHEN q.direction = {MessageDirectionInbound} THEN COALESCE(q.sender_provider_user_id, c.provider_thread_id) ELSE COALESCE(a.external_account_uid, '') END,
               left(q.body, 200),
               (extract(epoch FROM q.created_at) * 1000)::bigint
        FROM omni_outbound_job AS j
        JOIN omni_message AS m
          ON m.organization_id = j.organization_id AND m.id = j.message_id
        JOIN omni_message AS q
          ON q.organization_id = m.organization_id AND q.id = m.quoted_message_id
        JOIN omni_conversation AS c
          ON c.organization_id = j.organization_id AND c.id = j.conversation_id
        JOIN omni_channel_account AS a
          ON a.organization_id = j.organization_id AND a.id = j.channel_account_id
        WHERE j.organization_id = $1 AND j.id = $2 AND j.kind = {OutboundJobKindSend}
          AND q.direction <> {MessageDirectionInternalNote}
          AND q.provider_message_id IS NOT NULL AND q.provider_cli_message_id IS NOT NULL;
        """;

    internal const string CompleteOutboundJob = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateSent}, provider_message_id = $3, last_error = '', updated_at = now()
        WHERE organization_id = $1 AND id = $2 AND kind = {OutboundJobKindSend}
        RETURNING message_id, part;
        """;

    // $5 false records the provider ids of the attachment part without marking the message delivered (its text part is still to come).
    internal const string MarkMessageSent = $"""
        UPDATE omni_message AS m
        SET delivery_state = CASE WHEN $5 THEN {DeliveryStateSent} ELSE m.delivery_state END,
            provider_cli_message_id = COALESCE(NULLIF($4, ''), m.provider_cli_message_id),
            provider_message_id = CASE
                WHEN EXISTS (
                    SELECT 1
                    FROM omni_message AS o
                    WHERE o.organization_id = $1
                      AND o.conversation_id = m.conversation_id
                      AND o.provider_message_id = $3)
                THEN m.provider_message_id
                ELSE $3
            END
        WHERE m.organization_id = $1 AND m.id = $2;
        """;

    // A failure may only be reported for a job that is still claimed; a Sent, Failed or requeued job is left untouched.
    internal const string FailOutboundJob = $"""
        UPDATE omni_outbound_job
        SET state = CASE WHEN $4::timestamptz IS NULL THEN {OutboundJobStateFailed} ELSE {OutboundJobStatePending} END,
            last_error = $3,
            due_at = COALESCE($4::timestamptz, due_at),
            claimed_at = NULL,
            send_started_at = NULL,
            updated_at = now()
        WHERE organization_id = $1 AND id = $2 AND state = {OutboundJobStateSending}
        RETURNING message_id, state, kind, part;
        """;

    // Batched permanent failure of claimed jobs; same guard as FailOutboundJob, one statement for the whole id list.
    internal const string FailOutboundJobs = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateFailed},
            last_error = $3,
            claimed_at = NULL,
            send_started_at = NULL,
            updated_at = now()
        WHERE organization_id = $1 AND id = ANY($2) AND state = {OutboundJobStateSending}
        RETURNING message_id, kind, part;
        """;

    internal const string MarkOutboundSendStarted = $"""
        UPDATE omni_outbound_job
        SET send_started_at = now(), updated_at = now()
        WHERE organization_id = $1 AND id = $2 AND state = {OutboundJobStateSending} AND send_started_at IS NULL
        RETURNING id;
        """;

    internal const string ReleaseUnstartedOutboundJobs = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStatePending}, claimed_at = NULL, attempts = GREATEST(attempts - 1, 0), updated_at = now()
        WHERE organization_id = $1 AND state = {OutboundJobStateSending} AND send_started_at IS NULL AND id = ANY($2);
        """;

    // $1 organization, $2 channel account, $3 claim lease seconds, $4 send lease seconds, $5 max attempts.
    internal const string RequeueStaleOutboundJobs = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStatePending}, claimed_at = NULL, send_started_at = NULL, due_at = now(), last_error = 'lease_expired', updated_at = now()
        WHERE organization_id = $1 AND channel_account_id = $2 AND state = {OutboundJobStateSending} AND attempts < $5
          AND ((send_started_at IS NULL AND COALESCE(claimed_at, updated_at) <= now() - make_interval(secs => $3))
            OR (send_started_at IS NOT NULL AND kind = {OutboundJobKindReact} AND send_started_at <= now() - make_interval(secs => $4)))
        RETURNING id;
        """;

    // Runs after RequeueStaleOutboundJobs in the same transaction, so only the remainder is left.
    internal const string FailStaleOutboundJobs = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateFailed},
            last_error = CASE WHEN send_started_at IS NOT NULL THEN 'send_outcome_unknown' ELSE 'claim_expired' END,
            updated_at = now()
        WHERE organization_id = $1 AND channel_account_id = $2 AND state = {OutboundJobStateSending}
          AND ((send_started_at IS NULL AND COALESCE(claimed_at, updated_at) <= now() - make_interval(secs => $3))
            OR (send_started_at IS NOT NULL AND send_started_at <= now() - make_interval(secs => $4)))
        RETURNING message_id, kind, part;
        """;

    // The message turns Sent only once no send job of it is left in another state (the text part completes last).
    internal const string MarkMessageDelivered = $"""
        UPDATE omni_message
        SET delivery_state = {DeliveryStateSent}
        WHERE organization_id = $1 AND id = $2
          AND NOT EXISTS (
              SELECT 1
              FROM omni_outbound_job AS j
              WHERE j.organization_id = $1 AND j.message_id = $2 AND j.kind = {OutboundJobKindSend} AND j.state <> {OutboundJobStateSent});
        """;

    // $2 is an array of message ids whose attachment part failed permanently; the still-pending text part can never follow it.
    internal const string FailDependentTextParts = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateFailed}, last_error = 'previous_part_failed', claimed_at = NULL, send_started_at = NULL, updated_at = now()
        WHERE organization_id = $1 AND message_id = ANY($2) AND kind = {OutboundJobKindSend} AND part = 2
          AND state = {OutboundJobStatePending};
        """;

    // Ids only, the same shape as nx_omni_notify_outbound, so the connector claims the text part now instead of at the next sweep.
    internal const string NotifyPendingTextPart = $"""
        SELECT pg_notify('nx_omni_outbound', organization_id::text || ':' || id::text || ':' || channel_account_id::text)
        FROM omni_outbound_job
        WHERE organization_id = $1 AND message_id = $2 AND kind = {OutboundJobKindSend} AND part = 2
          AND state = {OutboundJobStatePending};
        """;

    // One rule for both permanent-failure statements: a message that already has a Sent send part is PartiallySent, otherwise Failed.
    private const string FailedOrPartiallySent = $"""
        CASE WHEN EXISTS (
            SELECT 1 FROM omni_outbound_job AS j
            WHERE j.organization_id = m.organization_id AND j.message_id = m.id
              AND j.kind = {OutboundJobKindSend} AND j.state = {OutboundJobStateSent})
        THEN {DeliveryStatePartiallySent} ELSE {DeliveryStateFailed} END
        """;

    internal const string MarkMessagesFailed = $"""
        UPDATE omni_message AS m
        SET delivery_state = {FailedOrPartiallySent}
        WHERE m.organization_id = $1 AND m.id = ANY($2) AND m.delivery_state <> {DeliveryStateSent};
        """;

    internal const string MarkMessageFailed = $"""
        UPDATE omni_message AS m
        SET delivery_state = {FailedOrPartiallySent}
        WHERE m.organization_id = $1 AND m.id = $2;
        """;
}
