// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>Announcements and their receipts. $1 is always the organization.</summary>
internal static class AnnouncementSql
{
    // Serializes the announcement writes of one organization, so that the active limit cannot be passed by two at once.
    internal const string LockOrganization = """
        SELECT 1 FROM organization WHERE id = $1 FOR NO KEY UPDATE;
        """;

    // $2 member, $3 now.
    internal const string ListActive = """
        SELECT a.id, a.title, a.body, a.level, a.starts_at, a.ends_at,
               EXISTS (SELECT 1 FROM announcement_receipt r
                       WHERE r.organization_id = $1 AND r.announcement_id = a.id AND r.member_id = $2)
        FROM announcement a
        WHERE a.organization_id = $1 AND a.withdrawn_at IS NULL AND a.starts_at <= $3 AND a.ends_at > $3
        ORDER BY a.level DESC, a.starts_at DESC, a.id DESC;
        """;

    // $2/$3 the last row of the previous page (NULL for the first), $4 limit.
    internal const string List = """
        SELECT a.id, a.title, a.body, a.level, a.starts_at, a.ends_at, a.withdrawn_at, a.author_member_id,
               m.display_name, m.erased_at IS NOT NULL,
               (SELECT count(*)::integer FROM announcement_receipt r
                WHERE r.organization_id = $1 AND r.announcement_id = a.id),
               a.updated_at
        FROM announcement a
        JOIN member m ON m.organization_id = a.organization_id AND m.id = a.author_member_id
        WHERE a.organization_id = $1 AND ($2::timestamptz IS NULL OR (a.ends_at, a.id) < ($2::timestamptz, $3::uuid))
        ORDER BY a.ends_at DESC, a.id DESC
        LIMIT $4;
        """;

    // The announcements that could be active inside [$2, $3), apart from $4.
    internal const string ListOverlapping = """
        SELECT starts_at, ends_at
        FROM announcement
        WHERE organization_id = $1 AND withdrawn_at IS NULL AND ends_at > $2 AND starts_at < $3 AND id <> $4;
        """;

    internal const string Insert = """
        INSERT INTO announcement (organization_id, id, author_member_id, title, body, level, starts_at, ends_at, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $9);
        """;

    // $2 id. Read under the organization lock.
    internal const string GetTimes = """
        SELECT starts_at, ends_at, withdrawn_at, started_at IS NOT NULL, updated_at
        FROM announcement
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string UpdatePlanned = """
        UPDATE announcement
        SET title = $3, body = $4, level = $5, starts_at = $6, ends_at = $7,
            updated_at = GREATEST($8, updated_at + interval '1 millisecond')
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string End = """
        UPDATE announcement
        SET ends_at = $3, finished_at = $3, updated_at = $3
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string Withdraw = """
        UPDATE announcement
        SET withdrawn_at = $3, finished_at = $3, updated_at = $3
        WHERE organization_id = $1 AND id = $2;
        """;

    // Push rows not yet claimed for an announcement nobody should be called to any more.
    internal const string DeletePendingPush = $"""
        DELETE FROM notification_outbox
        WHERE organization_id = $1 AND announcement_id = $2 AND state = {PushDeliveryStatePending};
        """;

    internal const string IsActive = """
        SELECT 1 FROM announcement
        WHERE organization_id = $1 AND id = $2 AND withdrawn_at IS NULL AND starts_at <= $3 AND ends_at > $3
        FOR KEY SHARE;
        """;

    internal const string InsertReceipt = """
        INSERT INTO announcement_receipt (organization_id, announcement_id, member_id, created_at)
        VALUES ($1, $2, $3, $4)
        ON CONFLICT (organization_id, announcement_id, member_id) DO NOTHING;
        """;

    // The row lock of the update makes a start handled once, however many processes sweep. $2 now.
    internal const string MarkStarted = """
        UPDATE announcement
        SET started_at = $2
        WHERE organization_id = $1 AND started_at IS NULL AND withdrawn_at IS NULL AND starts_at <= $2 AND ends_at > $2
        RETURNING id, level;
        """;

    internal const string MarkFinished = """
        UPDATE announcement
        SET finished_at = $2
        WHERE organization_id = $1 AND finished_at IS NULL AND ends_at <= $2
        RETURNING id;
        """;

    // Only members a push can reach, so that a start writes no row for the others.
    internal const string ListPushRecipients = $"""
        SELECT m.id
        FROM member m
        WHERE m.organization_id = $1 AND m.status = {MemberStatusActive} AND m.erased_at IS NULL
          AND EXISTS (SELECT 1 FROM push_device d
                      WHERE d.organization_id = $1 AND d.member_id = m.id AND d.invalidated_at IS NULL);
        """;

    // $2 announcement, $3 now, $4 row ids, $5 members, $6 reason.
    internal const string InsertPush = """
        INSERT INTO notification_outbox (organization_id, id, member_id, announcement_id, reason, attempts, due_at)
        SELECT $1, u.id, u.member_id, $2, $6, 0, $3
        FROM unnest($4::uuid[], $5::uuid[]) AS u(id, member_id);
        """;
}
