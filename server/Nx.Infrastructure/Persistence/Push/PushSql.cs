// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Push;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Push;

/// <summary>
/// Hand-written PostgreSQL statements for the push delivery store. Every tenant statement is scoped by
/// <c>organization_id</c>; the single global read is allowlisted in the tenant isolation guard test.
/// Outbox state: 1 pending, 2 sending, 3 sent, 4 failed, 5 no_device.
/// </summary>
internal static class PushSql
{
    private const string DeviceColumns = """
        organization_id, id, member_id, device_session_id, provider, platform, token, app_id, locale,
               created_at, updated_at, invalidated_at
        """;

    // ---- Global (no RLS) registry read: allowlisted in SqlTenantIsolationGuardTests ----

    internal const string ListOrganizationIds = """
        SELECT id
        FROM organization
        ORDER BY id;
        """;

    // ---- Outbox ----

    internal const string ClaimPushJobs = $"""
        WITH due AS (
            SELECT organization_id, id
            FROM notification_outbox p
            WHERE p.organization_id = $1 AND p.state = {PushDeliveryStatePending} AND p.due_at <= $2
              -- A retry or a stale claim can put a row back after its announcement was withdrawn or ended: never sent.
              AND (p.announcement_id IS NULL OR EXISTS (
                    SELECT 1 FROM announcement a
                    WHERE a.organization_id = $1 AND a.id = p.announcement_id AND a.withdrawn_at IS NULL AND a.ends_at > $2))
              -- A room that was deleted, or that the member has left or was removed from, is not one they can open: never sent.
              -- OFFSET 0 keeps both reads by key: without it the planner may hash every room and membership of the organization.
              AND (p.room_id IS NULL OR (
                    EXISTS (
                        SELECT 1 FROM room r
                        WHERE r.organization_id = $1 AND r.id = p.room_id AND r.archived_at IS NULL
                        OFFSET 0)
                    AND EXISTS (
                        SELECT 1 FROM room_member m
                        WHERE m.organization_id = $1 AND m.room_id = p.room_id AND m.member_id = p.member_id
                        OFFSET 0)))
            ORDER BY due_at, id
            LIMIT $3
            FOR UPDATE SKIP LOCKED
        )
        UPDATE notification_outbox o
        SET state = {PushDeliveryStateSending}, claimed_at = $2, attempts = o.attempts + 1
        FROM due
        WHERE o.organization_id = due.organization_id AND o.id = due.id
        RETURNING o.organization_id, o.id, o.member_id, o.room_id, o.seq, o.reason, o.attempts, o.conversation_id;
        """;

    // The session of the device d still signs its member in at $2: the same rule as DeviceSessionRecord.IsExpiredAt. A device
    // without a session, or with one of another member or organization, has no such row.
    private const string LiveSessionOfDevice = """
        SELECT 1
        FROM device_session s
        WHERE s.organization_id = $1 AND s.id = d.device_session_id AND s.member_id = d.member_id
          AND s.revoked_at IS NULL AND s.idle_expires_at > $2 AND s.absolute_expires_at > $2
        """;

    // Decided at delivery time, so a session that ended by itself stops its pushes before any sweep has run.
    internal const string ListActiveDevicesForMembers = $"""
        SELECT {DeviceColumns}
        FROM push_device d
        WHERE d.organization_id = $1 AND d.member_id = ANY($3) AND d.invalidated_at IS NULL
          AND EXISTS (
        {LiveSessionOfDevice})
        ORDER BY member_id, created_at, id;
        """;

    // Run by the retention sweep, after it has purged old sessions. A row registered again while this statement runs is checked
    // anew, but against sessions as they were before it: updated_at < $2 keeps that row, as its new session is not visible here.
    internal const string InvalidateDevicesOfEndedSessions = $"""
        UPDATE push_device d
        SET invalidated_at = $2, updated_at = $2
        WHERE d.organization_id = $1 AND d.invalidated_at IS NULL AND d.updated_at < $2
          AND NOT EXISTS (
        {LiveSessionOfDevice});
        """;

    internal const string MarkPushJobsSent = $"""
        UPDATE notification_outbox
        SET state = {PushDeliveryStateSent}, sent_at = $3, last_error = ''
        WHERE organization_id = $1 AND id = ANY($2::uuid[]) AND state = {PushDeliveryStateSending};
        """;

    internal const string MarkPushJobsTerminal = $"""
        UPDATE notification_outbox o
        SET state = t.state, last_error = t.last_error
        FROM unnest($2::uuid[], $3::smallint[], $4::text[]) AS t(id, state, last_error)
        WHERE o.organization_id = $1 AND o.id = t.id AND o.state = {PushDeliveryStateSending};
        """;

    internal const string RetryPushJobs = $"""
        UPDATE notification_outbox o
        SET state = {PushDeliveryStatePending}, claimed_at = NULL, due_at = t.due_at, last_error = t.last_error
        FROM unnest($2::uuid[], $3::timestamptz[], $4::text[]) AS t(id, due_at, last_error)
        WHERE o.organization_id = $1 AND o.id = t.id AND o.state = {PushDeliveryStateSending};
        """;

    // Rows that already used the attempt budget ($3) fail instead of being re-queued forever.
    internal const string ReleaseStaleClaims = $"""
        UPDATE notification_outbox
        SET state = CASE WHEN attempts >= $3::int THEN {PushDeliveryStateFailed} ELSE {PushDeliveryStatePending} END,
            claimed_at = NULL,
            last_error = CASE WHEN attempts >= $3::int THEN '{PushDeliveryFailureCodes.RetriesExhausted}' ELSE '{PushDeliveryFailureCodes.StaleClaim}' END
        WHERE organization_id = $1 AND state = {PushDeliveryStateSending} AND claimed_at < $2;
        """;

    // Pending rows that have been due for longer than the max age are failed instead of sent as a stale notification.
    internal const string ExpireStalePushJobs = $"""
        UPDATE notification_outbox
        SET state = {PushDeliveryStateFailed}, last_error = '{PushDeliveryFailureCodes.Expired}'
        WHERE organization_id = $1 AND state = {PushDeliveryStatePending}
          AND due_at < now() - make_interval(secs => $2::double precision);
        """;

    // ---- Devices ----

    internal const string InvalidateDevices = """
        UPDATE push_device
        SET invalidated_at = $3, updated_at = $3
        WHERE organization_id = $1 AND id = ANY($2::uuid[]) AND invalidated_at IS NULL;
        """;

    internal const string UpsertDevice = $"""
        INSERT INTO push_device (
            organization_id, id, member_id, device_session_id, provider, platform, token, app_id, locale,
            created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $10)
        ON CONFLICT (organization_id, provider, token) DO UPDATE
            SET member_id = EXCLUDED.member_id,
                device_session_id = EXCLUDED.device_session_id,
                platform = EXCLUDED.platform,
                app_id = EXCLUDED.app_id,
                locale = EXCLUDED.locale,
                updated_at = EXCLUDED.updated_at,
                invalidated_at = NULL
        RETURNING {DeviceColumns};
        """;

    internal const string InvalidateDevicesForSession = """
        UPDATE push_device
        SET invalidated_at = $3, updated_at = $3
        WHERE organization_id = $1 AND device_session_id = $2 AND invalidated_at IS NULL;
        """;

    internal const string InvalidateDevicesForSessions = """
        UPDATE push_device
        SET invalidated_at = $3, updated_at = $3
        WHERE organization_id = $1 AND device_session_id = ANY($2::uuid[]) AND invalidated_at IS NULL;
        """;

    internal const string InvalidateDevicesForMember = """
        UPDATE push_device
        SET invalidated_at = $3, updated_at = $3
        WHERE organization_id = $1 AND member_id = $2 AND invalidated_at IS NULL;
        """;

    internal const string InvalidateOwnedDevice = """
        UPDATE push_device
        SET invalidated_at = $4, updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND member_id = $3 AND invalidated_at IS NULL;
        """;

    internal const string TrimActiveDevices = """
        UPDATE push_device
        SET invalidated_at = $3, updated_at = $3
        WHERE organization_id = $1
          AND id IN (
              SELECT id
              FROM push_device
              WHERE organization_id = $1 AND member_id = $2 AND invalidated_at IS NULL
              ORDER BY updated_at DESC, id DESC
              OFFSET $4);
        """;
}
