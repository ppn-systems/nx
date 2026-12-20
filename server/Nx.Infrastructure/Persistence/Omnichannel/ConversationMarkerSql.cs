// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>Hand-written SQL of the conversation marker stores; every statement filters or inserts <c>organization_id</c> as <c>$1</c>.</summary>
internal static class ConversationMarkerSql
{
    // The ConversationMarkerKind values (Pin, Mute, ManualUnread); SQL text names them through constants, never as bare integers.
    private const string PinKind = "1";
    private const string MuteKind = "2";
    private const string UnreadKind = "3";

    internal const string LoadConversation = """
        SELECT c.channel_account_id, a.external_account_uid
        FROM omni_conversation c
        JOIN omni_channel_account a ON a.organization_id = c.organization_id AND a.id = c.channel_account_id
        WHERE c.organization_id = $1 AND c.id = $2
        FOR SHARE OF c;
        """;

    internal const string EnsureMarker = """
        INSERT INTO omni_conversation_marker (organization_id, conversation_id)
        VALUES ($1, $2)
        ON CONFLICT (organization_id, conversation_id) DO NOTHING;
        """;

    internal const string LockMarker = """
        SELECT pinned, muted_until, manual_unread
        FROM omni_conversation_marker
        WHERE organization_id = $1 AND conversation_id = $2
        FOR UPDATE;
        """;

    // Only the column of the changed kind is written, so intents of different kinds never overwrite each other.
    internal const string ApplyMarker =
        $"""
        UPDATE omni_conversation_marker
        SET pinned = CASE WHEN $3::smallint = {PinKind} THEN $4::boolean ELSE pinned END,
            muted_until = CASE WHEN $3::smallint = {MuteKind} THEN $5::timestamptz ELSE muted_until END,
            manual_unread = CASE WHEN $3::smallint = {UnreadKind} THEN $4::boolean ELSE manual_unread END,
            updated_at = now()
        WHERE organization_id = $1 AND conversation_id = $2;
        """;

    // On conflict the previous_* columns are left alone: they keep the value of the first intent of the streak.
    internal const string UpsertPush = """
        INSERT INTO omni_conversation_marker_push
            (organization_id, conversation_id, kind, channel_account_id, owner_provider_uid, desired_enabled, desired_until,
             previous_enabled, previous_until, requested_by_member_id)
        VALUES ($1, $2, $3::smallint, $4, $5, $6, $7::timestamptz, $8, $9::timestamptz, $10)
        ON CONFLICT (organization_id, conversation_id, kind) DO UPDATE SET
            channel_account_id = EXCLUDED.channel_account_id,
            owner_provider_uid = EXCLUDED.owner_provider_uid,
            desired_enabled = EXCLUDED.desired_enabled,
            desired_until = EXCLUDED.desired_until,
            requested_by_member_id = EXCLUDED.requested_by_member_id,
            intent_version = omni_conversation_marker_push.intent_version + 1,
            attempts = 0,
            next_attempt_at = now(),
            claimed_until = NULL,
            last_error_code = NULL,
            created_at = now(),
            updated_at = now();
        """;

    internal const string GetState = """
        SELECT pinned, muted_until, manual_unread
        FROM omni_conversation_marker
        WHERE organization_id = $1 AND conversation_id = $2;
        """;

    internal const string ClaimDue = """
        WITH due AS (
            SELECT conversation_id, kind
            FROM omni_conversation_marker_push
            WHERE organization_id = $1
              AND channel_account_id = $2
              AND next_attempt_at <= now()
              AND (claimed_until IS NULL OR claimed_until <= now())
            ORDER BY created_at, conversation_id, kind
            LIMIT $3
            FOR UPDATE SKIP LOCKED)
        UPDATE omni_conversation_marker_push AS p
        SET claimed_until = now() + make_interval(secs => $4::double precision)
        FROM due, omni_conversation AS c
        WHERE p.organization_id = $1
          AND p.conversation_id = due.conversation_id
          AND p.kind = due.kind
          AND c.organization_id = $1
          AND c.id = p.conversation_id
        RETURNING p.conversation_id, p.channel_account_id, p.kind, p.owner_provider_uid, c.provider_thread_id, c.kind,
                  p.desired_enabled, p.desired_until, p.intent_version, p.attempts, p.created_at;
        """;

    internal const string Complete = """
        DELETE FROM omni_conversation_marker_push
        WHERE organization_id = $1 AND conversation_id = $2 AND kind = $3::smallint AND intent_version = $4;
        """;

    internal const string Fail = """
        UPDATE omni_conversation_marker_push
        SET attempts = attempts + 1, last_error_code = $5, next_attempt_at = $6::timestamptz, claimed_until = NULL, updated_at = now()
        WHERE organization_id = $1 AND conversation_id = $2 AND kind = $3::smallint AND intent_version = $4;
        """;

    internal const string Release = """
        UPDATE omni_conversation_marker_push
        SET next_attempt_at = $5::timestamptz, claimed_until = NULL, updated_at = now()
        WHERE organization_id = $1 AND conversation_id = $2 AND kind = $3::smallint AND intent_version = $4;
        """;

    internal const string Revert =
        $"""
        WITH reverted AS (
            DELETE FROM omni_conversation_marker_push
            WHERE organization_id = $1 AND conversation_id = $2 AND kind = $3::smallint AND intent_version = $4
            RETURNING conversation_id, kind, previous_enabled, previous_until)
        UPDATE omni_conversation_marker AS m
        SET pinned = CASE WHEN r.kind = {PinKind} THEN r.previous_enabled ELSE m.pinned END,
            muted_until = CASE WHEN r.kind = {MuteKind} THEN r.previous_until ELSE m.muted_until END,
            manual_unread = CASE WHEN r.kind = {UnreadKind} THEN r.previous_enabled ELSE m.manual_unread END,
            updated_at = now()
        FROM reverted AS r
        WHERE m.organization_id = $1 AND m.conversation_id = r.conversation_id;
        """;
}
