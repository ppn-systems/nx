// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel.Conversations;

/// <summary>Hand-written SQL of the provider marker pull; every statement filters or inserts <c>organization_id</c> as <c>$1</c>.</summary>
internal static class ConversationMarkerPullSql
{
    // One keyset page of the account's conversations by provider_thread_id, which ux_omni_conversation_thread serves, so a page
    // reads only its own rows. $3 page size, $4 the last thread id of the previous page ('' for the first), $5..$7 the Pin, Mute
    // and ManualUnread kind values, bound from the enum. now() is the start of the transaction, so every page of one read returns
    // the same read_at. An empty page still returns that row, with a null id. LATERAL keeps the ORDER BY and LIMIT in the index scan.
    internal const string ReadStates = """
        WITH t AS (SELECT now() AS read_at)
        SELECT t.read_at, s.id, s.provider_thread_id, s.kind, s.pinned, s.muted_until, s.manual_unread, s.updated_at,
               s.pin_pending, s.mute_pending, s.unread_pending
        FROM t
        LEFT JOIN LATERAL (
            SELECT c.id, c.provider_thread_id, c.kind, m.pinned, m.muted_until, m.manual_unread, m.updated_at,
                   EXISTS (SELECT 1 FROM omni_conversation_marker_push p
                           WHERE p.organization_id = $1 AND p.conversation_id = c.id AND p.kind = $5::smallint) AS pin_pending,
                   EXISTS (SELECT 1 FROM omni_conversation_marker_push p
                           WHERE p.organization_id = $1 AND p.conversation_id = c.id AND p.kind = $6::smallint) AS mute_pending,
                   EXISTS (SELECT 1 FROM omni_conversation_marker_push p
                           WHERE p.organization_id = $1 AND p.conversation_id = c.id AND p.kind = $7::smallint) AS unread_pending
            FROM omni_conversation c
            LEFT JOIN omni_conversation_marker m ON m.organization_id = $1 AND m.conversation_id = c.id
            WHERE c.organization_id = $1 AND c.channel_account_id = $2 AND c.provider_thread_id > $4
            ORDER BY c.provider_thread_id
            LIMIT $3) AS s ON true
        ORDER BY s.provider_thread_id;
        """;

    // $4 kind, $5 enabled, $6 mute end, $7 ReadAt (database clock), $8..$10 the Pin, Mute and ManualUnread kind values.
    // The DO UPDATE WHERE is the atomic last-writer-wins guard: a pending push of the same kind, or a marker write after
    // the read, makes the statement a no-op (no row returned, so no notification). Only the column of the changed kind is written.
    internal const string ApplyPulled = $"""
        WITH applied AS (
            INSERT INTO omni_conversation_marker AS m (organization_id, conversation_id, pinned, muted_until, manual_unread)
            SELECT c.organization_id, c.id,
                   ($4::smallint = $8::smallint AND $5::boolean),
                   CASE WHEN $4::smallint = $9::smallint THEN $6::timestamptz ELSE NULL END,
                   ($4::smallint = $10::smallint AND $5::boolean)
            FROM omni_conversation c
            WHERE c.organization_id = $1 AND c.id = $2 AND c.channel_account_id = $3
            ON CONFLICT (organization_id, conversation_id) DO UPDATE SET
                pinned = CASE WHEN $4::smallint = $8::smallint THEN $5::boolean ELSE m.pinned END,
                muted_until = CASE WHEN $4::smallint = $9::smallint THEN $6::timestamptz ELSE m.muted_until END,
                manual_unread = CASE WHEN $4::smallint = $10::smallint THEN $5::boolean ELSE m.manual_unread END,
                updated_at = now()
            WHERE m.updated_at <= $7::timestamptz
              AND NOT EXISTS (
                  SELECT 1 FROM omni_conversation_marker_push p
                  WHERE p.organization_id = $1 AND p.conversation_id = $2 AND p.kind = $4::smallint)
            RETURNING m.organization_id, m.conversation_id)
        SELECT pg_notify('{NotificationChannels.MarkerChanged}', organization_id::text || ':' || conversation_id::text) FROM applied;
        """;
}
