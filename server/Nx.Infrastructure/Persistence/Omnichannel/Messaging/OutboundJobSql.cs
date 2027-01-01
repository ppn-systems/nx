// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Omnichannel.Messaging;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>Hand-written PostgreSQL statements for claiming, dispatching and settling outbound jobs and the delivery state of their messages.</summary>
internal static class OutboundJobSql
{
    // Claim order is the order of sending. The send jobs of one conversation go in the order their messages were written (seq, then
    // part; never due_at, which a retry or a requeue overwrites): while an earlier one is being sent, waits for a retry, or is a
    // text part behind its unsent attachment, the later ones wait. turn_at (the latest due_at up to the job) never decreases along a
    // conversation, so the LIMIT cuts it at the tail. A later row of a conversation is left alone when an earlier one could not be
    // locked. Reactions neither wait nor hold up others, and an account that is not active holds nothing: its jobs are only failed.
    //
    // The planner's row counts for a queue are often wrong (statistics taken while it was empty), so the shape must not depend on
    // them: one branch per state to use that state's partial index, no join back to the job table before the rows are chosen, scalar
    // subqueries for the per-row lookups, one primary-key lock per ready row, and an array for the UPDATE.
    internal const string ClaimOutboundJobs = $"""
        WITH queue AS (
            SELECT o.id, o.conversation_id, o.message_id, o.kind, o.part, o.state, o.due_at
            FROM omni_outbound_job AS o
            WHERE o.organization_id = $1 AND o.channel_account_id = $2 AND o.state = {OutboundJobStatePending}
            UNION ALL
            SELECT s.id, s.conversation_id, s.message_id, s.kind, s.part, s.state, s.due_at
            FROM omni_outbound_job AS s
            WHERE s.organization_id = $1 AND s.channel_account_id = $2 AND s.state = {OutboundJobStateSending}),
        marked AS (
            SELECT q.id, q.conversation_id, q.message_id, q.kind, q.part, q.state, q.due_at,
                   CASE WHEN q.kind = {OutboundJobKindSend} THEN (
                       SELECT m.seq FROM omni_message AS m WHERE m.organization_id = $1 AND m.id = q.message_id) ELSE 0 END AS seq,
                   q.state = {OutboundJobStateSending} OR q.due_at > now()
                       OR (q.part = 2 AND bool_or(q.part = 1) OVER (PARTITION BY q.message_id, q.kind)) AS holds
            FROM queue AS q),
        ranked AS (
            SELECT k.id, k.conversation_id, k.message_id, k.kind, k.part, k.state, k.due_at, k.seq,
                   k.kind = {OutboundJobKindSend} AND bool_or(k.holds) OVER w AS held,
                   CASE WHEN k.kind = {OutboundJobKindSend} THEN max(k.due_at) OVER w ELSE k.due_at END AS turn_at
            FROM marked AS k
            WINDOW w AS (PARTITION BY k.conversation_id, k.kind ORDER BY k.seq, k.part)),
        ready AS MATERIALIZED (
            SELECT r.id, r.conversation_id, r.kind, r.part, r.seq, r.turn_at,
                   row_number() OVER (PARTITION BY r.conversation_id, r.kind ORDER BY r.seq, r.part) AS place
            FROM ranked AS r
            WHERE r.state = {OutboundJobStatePending}
              AND r.due_at <= now()
              AND (r.part <> 2 OR COALESCE((
                  SELECT p.state
                  FROM omni_outbound_job AS p
                  WHERE p.organization_id = $1 AND p.message_id = r.message_id AND p.kind = {OutboundJobKindSend} AND p.part = 1),
                  {OutboundJobStateSent}) = {OutboundJobStateSent})
              AND NOT (r.held AND EXISTS (
                  SELECT 1
                  FROM omni_channel_account AS a
                  WHERE a.organization_id = $1 AND a.id = $2 AND a.state = {ChannelAccountStateActive}))),
        locked AS MATERIALIZED (
            SELECT x.id
            FROM (SELECT d.id FROM ready AS d ORDER BY d.turn_at, d.conversation_id, d.seq, d.part, d.id) AS o
            CROSS JOIN LATERAL (
                SELECT l.id
                FROM omni_outbound_job AS l
                WHERE l.organization_id = $1 AND l.id = o.id AND l.state = {OutboundJobStatePending} AND l.due_at <= now()
                FOR UPDATE SKIP LOCKED) AS x
            LIMIT $3),
        taken AS (
            SELECT d.id, d.conversation_id, d.kind, d.part, d.seq, d.turn_at, d.place,
                   row_number() OVER (PARTITION BY d.conversation_id, d.kind ORDER BY d.seq, d.part) AS taken_place
            FROM locked AS l
            JOIN ready AS d ON d.id = l.id),
        claimed AS (
            UPDATE omni_outbound_job AS j
            SET state = {OutboundJobStateSending}, attempts = j.attempts + 1, claimed_at = now(), send_started_at = NULL, updated_at = now()
            WHERE j.organization_id = $1
              AND j.id = ANY(ARRAY(SELECT t.id FROM taken AS t WHERE t.kind <> {OutboundJobKindSend} OR t.place = t.taken_place))
            RETURNING j.organization_id, j.id, j.channel_account_id, j.conversation_id, j.message_id, j.state, j.attempts,
                      j.due_at, j.provider_message_id, j.kind, j.reaction)
        SELECT u.organization_id, u.id, u.channel_account_id, u.conversation_id, u.message_id, u.state, u.attempts,
               u.due_at, u.provider_message_id, u.kind, u.reaction
        FROM claimed AS u
        JOIN taken AS d ON d.id = u.id
        ORDER BY d.turn_at, d.conversation_id, d.seq, d.part, d.id;
        """;

    internal const string GetOutboundDispatch = """
        SELECT j.channel_account_id, j.message_id, c.provider_thread_id, m.body, m.attachment_object_id,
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
        SELECT c.provider_thread_id, q.provider_message_id, COALESCE(q.provider_cli_message_id, ''),
               CASE WHEN q.direction = {MessageDirectionInbound} THEN COALESCE(q.sender_provider_user_id, c.provider_thread_id) ELSE COALESCE(a.external_account_uid, '') END,
               left(q.body, 200),
               (extract(epoch FROM q.created_at) * 1000)::bigint,
               a.channel_kind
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
          AND q.recalled_at IS NULL
          AND q.provider_message_id IS NOT NULL;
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
            failure_reason = CASE WHEN $5 THEN {DeliveryFailureReasonNone} ELSE m.failure_reason END,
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

    // A refusal before delivery: the job waits and the attempt its claim counted is handed back.
    internal const string DeferOutboundJob = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStatePending},
            last_error = $3,
            due_at = $4,
            attempts = GREATEST(attempts - 1, 0),
            claimed_at = NULL,
            send_started_at = NULL,
            updated_at = now()
        WHERE organization_id = $1 AND id = $2 AND state = {OutboundJobStateSending};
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
        RETURNING message_id, kind, part, last_error;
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
        SET state = {OutboundJobStatePending}, claimed_at = NULL, send_started_at = NULL, due_at = now(), last_error = '{OutboundFailureCodes.LeaseExpired}', updated_at = now()
        WHERE organization_id = $1 AND channel_account_id = $2 AND state = {OutboundJobStateSending} AND attempts < $5
          AND ((send_started_at IS NULL AND COALESCE(claimed_at, updated_at) <= now() - make_interval(secs => $3))
            OR (send_started_at IS NOT NULL AND kind = {OutboundJobKindReact} AND send_started_at <= now() - make_interval(secs => $4)))
        RETURNING id;
        """;

    // Runs after RequeueStaleOutboundJobs in the same transaction, so only the remainder is left.
    internal const string FailStaleOutboundJobs = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateFailed},
            last_error = CASE WHEN send_started_at IS NOT NULL THEN '{OutboundFailureCodes.SendOutcomeUnknown}' ELSE '{OutboundFailureCodes.ClaimExpired}' END,
            updated_at = now()
        WHERE organization_id = $1 AND channel_account_id = $2 AND state = {OutboundJobStateSending}
          AND ((send_started_at IS NULL AND COALESCE(claimed_at, updated_at) <= now() - make_interval(secs => $3))
            OR (send_started_at IS NOT NULL AND send_started_at <= now() - make_interval(secs => $4)))
        RETURNING message_id, kind, part, last_error;
        """;

    // For an account that is not active: stale claims are failed, never requeued. $3 claim lease seconds, $4 send lease seconds,
    // $5 the reason of a job whose send never started.
    internal const string FailStaleInactiveOutboundJobs = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateFailed},
            last_error = CASE WHEN send_started_at IS NOT NULL THEN '{OutboundFailureCodes.SendOutcomeUnknown}' ELSE $5 END,
            updated_at = now()
        WHERE organization_id = $1 AND channel_account_id = $2 AND state = {OutboundJobStateSending}
          AND ((send_started_at IS NULL AND COALESCE(claimed_at, updated_at) <= now() - make_interval(secs => $3))
            OR (send_started_at IS NOT NULL AND send_started_at <= now() - make_interval(secs => $4)))
        RETURNING message_id, kind, part, last_error;
        """;

    // The message turns Sent only once no send job of it is left in another state (the text part completes last).
    internal const string MarkMessageDelivered = $"""
        UPDATE omni_message
        SET delivery_state = {DeliveryStateSent}, failure_reason = {DeliveryFailureReasonNone}
        WHERE organization_id = $1 AND id = $2
          AND NOT EXISTS (
              SELECT 1
              FROM omni_outbound_job AS j
              WHERE j.organization_id = $1 AND j.message_id = $2 AND j.kind = {OutboundJobKindSend} AND j.state <> {OutboundJobStateSent});
        """;

    // $2 is an array of message ids whose attachment part failed permanently; the still-pending text part can never follow it.
    internal const string FailDependentTextParts = $"""
        UPDATE omni_outbound_job
        SET state = {OutboundJobStateFailed}, last_error = '{OutboundFailureCodes.PreviousPartFailed}', claimed_at = NULL, send_started_at = NULL, updated_at = now()
        WHERE organization_id = $1 AND message_id = ANY($2) AND kind = {OutboundJobKindSend} AND part = 2
          AND state = {OutboundJobStatePending};
        """;

    // Ids only, the same shape as nx_omni_notify_outbound, so the connector claims the text part now instead of at the next sweep.
    internal const string NotifyPendingTextPart = $"""
        SELECT pg_notify('{NotificationChannels.Outbound}', organization_id::text || ':' || id::text || ':' || channel_account_id::text)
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

    // $2 message ids and $3 the DeliveryFailureReason number of each, so the state and its reason change together.
    internal const string MarkMessagesFailed = $"""
        UPDATE omni_message AS m
        SET delivery_state = {FailedOrPartiallySent}, failure_reason = f.reason
        FROM unnest($2::uuid[], $3::smallint[]) AS f(id, reason)
        WHERE m.organization_id = $1 AND m.id = f.id AND m.delivery_state <> {DeliveryStateSent};
        """;

    internal const string MarkMessageFailed = $"""
        UPDATE omni_message AS m
        SET delivery_state = {FailedOrPartiallySent}, failure_reason = $3
        WHERE m.organization_id = $1 AND m.id = $2;
        """;
}
