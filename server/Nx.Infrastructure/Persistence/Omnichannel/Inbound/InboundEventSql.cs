// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbound;

/// <summary>Hand-written PostgreSQL statements for the inbound event queue and its media re-hosting hold.</summary>
internal static class InboundEventSql
{
    // A row awaits media while an attachment still carries a provider URL; the connector re-hosts it within the hold.
    private const string AwaitsMedia = "jsonb_path_exists(c.payload, '$.attachments[*].sourceUrl')";

    internal const string TryEnqueueInboundEvent = """
        INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload, received_at)
        VALUES ($1, $2, $3, $4, $5::jsonb, $6)
        ON CONFLICT (organization_id, channel_account_id, provider_event_key) DO NOTHING;
        """;

    internal const string InboundEventExists = """
        SELECT EXISTS (
            SELECT 1 FROM omni_inbound_event
            WHERE organization_id = $1 AND channel_account_id = $2 AND provider_event_key = $3);
        """;

    internal const string ClaimInboundEvents = $"""
        WITH claimed AS (
            UPDATE omni_inbound_event AS e
            SET claimed_at = now(), attempts = e.attempts + 1
            WHERE e.organization_id = $1
              AND e.id IN (
                  SELECT c.id
                  FROM omni_inbound_event AS c
                  WHERE c.organization_id = $1
                    AND c.processed_at IS NULL
                    AND c.dead_lettered_at IS NULL
                    AND (c.next_attempt_at IS NULL OR c.next_attempt_at <= now())
                    AND (c.claimed_at IS NULL OR c.claimed_at < now() - interval '5 minutes')
                    AND NOT ({AwaitsMedia}
                             AND c.received_at > now() - interval '10 minutes')
                  ORDER BY c.received_at, c.id
                  LIMIT $2
                  FOR UPDATE SKIP LOCKED)
            RETURNING e.organization_id, e.id, e.channel_account_id, e.provider_event_key, e.payload::text AS payload, e.received_at, e.attempts,
                (SELECT a.channel_kind FROM omni_channel_account AS a WHERE a.organization_id = e.organization_id AND a.id = e.channel_account_id) AS channel_kind,
                (SELECT a.state FROM omni_channel_account AS a WHERE a.organization_id = e.organization_id AND a.id = e.channel_account_id) AS channel_account_state)
        SELECT organization_id, id, channel_account_id, provider_event_key, payload, received_at, attempts, channel_kind, channel_account_state
        FROM claimed
        ORDER BY received_at, id;
        """;

    internal const string ClaimMediaEvents = $"""
        WITH claimed AS (
            UPDATE omni_inbound_event AS e
            SET claimed_at = now(), attempts = e.attempts + 1
            WHERE e.organization_id = $1
              AND e.id IN (
                  SELECT c.id
                  FROM omni_inbound_event AS c
                  WHERE c.organization_id = $1
                    AND c.channel_account_id = $2
                    AND c.processed_at IS NULL
                    AND c.dead_lettered_at IS NULL
                    AND {AwaitsMedia}
                    AND c.received_at > now() - interval '10 minutes'
                    AND (c.next_attempt_at IS NULL OR c.next_attempt_at <= now())
                    AND (c.claimed_at IS NULL OR c.claimed_at < now() - interval '2 minutes')
                  ORDER BY c.received_at, c.id
                  LIMIT $3
                  FOR UPDATE SKIP LOCKED)
            RETURNING e.organization_id, e.id, e.channel_account_id, e.provider_event_key, e.payload::text AS payload, e.received_at, e.attempts,
                (SELECT a.channel_kind FROM omni_channel_account AS a WHERE a.organization_id = e.organization_id AND a.id = e.channel_account_id) AS channel_kind,
                (SELECT a.state FROM omni_channel_account AS a WHERE a.organization_id = e.organization_id AND a.id = e.channel_account_id) AS channel_account_state)
        SELECT organization_id, id, channel_account_id, provider_event_key, payload, received_at, attempts, channel_kind, channel_account_state
        FROM claimed
        ORDER BY received_at, id;
        """;

    internal const string CompleteMedia = $"""
        UPDATE omni_inbound_event AS c
        SET payload = $3::jsonb, claimed_at = NULL, next_attempt_at = NULL, attempts = 0, last_error = COALESCE($4, '')
        WHERE c.organization_id = $1
          AND c.id = $2
          AND c.processed_at IS NULL
          AND c.dead_lettered_at IS NULL
          AND {AwaitsMedia};
        """;

    internal const string NotifyInboundEvent = $"""
        SELECT pg_notify('{NotificationChannels.Inbound}', e.organization_id::text || ':' || e.id::text)
        FROM omni_inbound_event AS e
        WHERE e.organization_id = $1 AND e.id = $2;
        """;

    internal const string ReleaseMedia = $"""
        UPDATE omni_inbound_event AS c
        SET claimed_at = NULL, last_error = $3, next_attempt_at = now() + make_interval(secs => $4)
        WHERE c.organization_id = $1
          AND c.id = $2
          AND c.processed_at IS NULL
          AND c.dead_lettered_at IS NULL
          AND {AwaitsMedia};
        """;

    internal const string MarkInboundEventProcessed = """
        UPDATE omni_inbound_event
        SET processed_at = now(), last_error = ''
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string RedactProcessedInboundEventPayloads = """
        UPDATE omni_inbound_event AS e
        SET payload = '{}'::jsonb
        WHERE e.organization_id = $1
          AND e.id IN (
              SELECT c.id
              FROM omni_inbound_event AS c
              WHERE c.organization_id = $1
                AND c.processed_at IS NOT NULL
                AND c.processed_at < $2
                AND c.payload <> '{}'::jsonb
              ORDER BY c.processed_at, c.id
              LIMIT $3
              FOR UPDATE SKIP LOCKED);
        """;

    // A dead-lettered event is never processed, and its content exists nowhere else: a legal hold on the organization keeps it.
    // The first two predicates are those of ix_omni_inbound_event_dead. The pick is materialized so that the limit is read once.
    internal const string RedactDeadLetteredInboundEventPayloads = """
        WITH due AS MATERIALIZED (
            SELECT c.id
            FROM omni_inbound_event AS c
            WHERE c.organization_id = $1
              AND c.dead_lettered_at IS NOT NULL
              AND c.processed_at IS NULL
              AND c.dead_lettered_at < $2
              AND c.payload <> '{}'::jsonb
              AND NOT EXISTS (SELECT 1 FROM organization AS o WHERE o.id = c.organization_id AND o.legal_hold)
            ORDER BY c.dead_lettered_at, c.id
            LIMIT $3
            FOR UPDATE OF c SKIP LOCKED)
        UPDATE omni_inbound_event AS e
        SET payload = '{}'::jsonb
        FROM due
        WHERE e.organization_id = $1 AND e.id = due.id;
        """;

    internal const string ReleaseInboundEvent = """
        UPDATE omni_inbound_event
        SET claimed_at = NULL, last_error = $3, next_attempt_at = now() + make_interval(secs => $4)
        WHERE organization_id = $1 AND id = $2 AND processed_at IS NULL AND dead_lettered_at IS NULL;
        """;

    internal const string DeadLetterInboundEvent = """
        UPDATE omni_inbound_event
        SET claimed_at = NULL, next_attempt_at = NULL, dead_lettered_at = now(), last_error = $3
        WHERE organization_id = $1 AND id = $2 AND processed_at IS NULL AND dead_lettered_at IS NULL;
        """;

    internal const string CountDeadLetteredInboundEvents = """
        SELECT count(*) FROM omni_inbound_event
        WHERE organization_id = $1 AND dead_lettered_at IS NOT NULL AND processed_at IS NULL;
        """;
}
