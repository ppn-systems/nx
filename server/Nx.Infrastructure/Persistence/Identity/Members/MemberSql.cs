// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Identity.Members;

/// <summary>Member accounts: directory reads, credentials, profile and administration.</summary>
internal static class MemberSql
{
    private const string MemberColumns =
        """
        organization_id, id, display_name, email_normalized, password_hash, must_change_password, permission_epoch,
               organization_role, capabilities, status, last_seen_at, created_at,
               avatar_object_id, cover_object_id, bio_description, gender, birth_day, birth_month, birth_year, phone_number
        """;

    public const string GetMember =
        $"""
        SELECT {MemberColumns}
        FROM member
        WHERE organization_id = $1 AND id = $2;
        """;

    public const string FindMemberByEmail =
        $"""
        SELECT {MemberColumns}
        FROM member
        WHERE organization_id = $1 AND email_normalized = $2
        LIMIT 1;
        """;

    // $2 is the raw text: folded like name_search, then its LIKE characters are escaped so they match themselves; empty
    // matches every row. $3 and $4 are the cursor (both null on the first page), compared in the order of the ORDER BY.
    public const string SearchActiveMembers =
        $"""
        SELECT {MemberColumns}, name_search
        FROM member
        WHERE organization_id = $1 AND status = {MemberStatusActive}
          AND (name_search LIKE '%' || replace(replace(replace(lower(nx_unaccent($2)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
               OR lower(nx_unaccent(email_normalized)) LIKE '%' || replace(replace(replace(lower(nx_unaccent($2)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\')
          AND ($4::uuid IS NULL OR (name_search, id) > ($3::text, $4::uuid))
        ORDER BY name_search ASC, id ASC
        LIMIT $5;
        """;

    public const string GetMemberStatuses = """
        SELECT id, status
        FROM member
        WHERE organization_id = $1 AND id = ANY($2::uuid[]);
        """;

    public const string GetMemberPictures = """
        SELECT id, avatar_object_id
        FROM member
        WHERE organization_id = $1 AND id = ANY($2::uuid[]) AND avatar_object_id IS NOT NULL AND erased_at IS NULL;
        """;

    // $1 organization, $2 now, $3 limit, $4 only these members (null = all). One statement: the organization's sessions are aggregated once, the roles are a lateral
    // join. Last seen is the later of the last password sign-in and the newest use of any session, ended ones included (only use
    // writes device_session.last_seen_at); an erased account has none, although its sessions stay.
    // Column 9 holds each role's end in Unix milliseconds, 0 for a permanent one, in the order of the slugs.
    public const string ListMembersForAdmin =
        """
        WITH sessions AS MATERIALIZED (
            SELECT s.member_id, max(s.last_seen_at) AS last_seen_at,
                   (count(*) FILTER (WHERE s.revoked_at IS NULL AND s.idle_expires_at > $2 AND s.absolute_expires_at > $2))::int AS active_sessions
            FROM device_session s
            WHERE s.organization_id = $1 AND ($4::uuid[] IS NULL OR s.member_id = ANY($4::uuid[]))
            GROUP BY s.member_id
        )
        SELECT m.id, m.display_name, m.email_normalized, m.status, m.must_change_password,
               CASE WHEN m.erased_at IS NULL THEN GREATEST(m.last_seen_at, d.last_seen_at) END AS last_seen_at,
               m.created_at,
               COALESCE(g.slugs, ARRAY[]::text[]) AS role_slugs,
               COALESCE(d.active_sessions, 0) AS active_sessions,
               COALESCE(g.expiries, ARRAY[]::bigint[]) AS role_expiries
        FROM member m
        LEFT JOIN LATERAL (
            SELECT array_agg(r.slug ORDER BY r.priority DESC, r.slug ASC) AS slugs,
                   array_agg(COALESCE(floor(extract(epoch FROM mr.expires_at) * 1000)::bigint, 0) ORDER BY r.priority DESC, r.slug ASC) AS expiries
            FROM member_role mr
            INNER JOIN organization_role r ON r.organization_id = mr.organization_id AND r.id = mr.role_id
            WHERE mr.organization_id = m.organization_id AND mr.member_id = m.id
              AND (mr.expires_at IS NULL OR mr.expires_at > $2)) g ON true
        LEFT JOIN sessions d ON d.member_id = m.id
        WHERE m.organization_id = $1 AND ($4::uuid[] IS NULL OR m.id = ANY($4::uuid[]))
        ORDER BY m.name_search ASC, m.id ASC
        LIMIT $3;
        """;

    public const string InsertMember =
        """
        INSERT INTO member (
            organization_id, id, display_name, email_normalized, password_hash, must_change_password, permission_epoch,
            organization_role, capabilities, status, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11);
        """;

    // Members are never deleted (erasure clears the row's data), so this also says whether there ever was one.
    public const string HasAnyMember =
        """
        SELECT EXISTS (SELECT 1 FROM member WHERE organization_id = $1);
        """;

    public const string UpdateMemberPassword =
        """
        UPDATE member
        SET password_hash = $3, must_change_password = $4
        WHERE organization_id = $1 AND id = $2;
        """;

    // $5 is the password hash the member's own change verified. A reset, a disable, an erasure or another change that
    // committed first leaves no row to match. The row lock holds until the sessions are revoked and the change is committed.
    public const string ChangeOwnPassword =
        $"""
        UPDATE member
        SET password_hash = $3, must_change_password = $4
        WHERE organization_id = $1 AND id = $2 AND status = {MemberStatusActive} AND password_hash IS NOT DISTINCT FROM $5;
        """;

    // Lock order of every writer of a picture id: the row that holds the id first, then the storage object.
    public const string LockMemberPictures =
        """
        SELECT avatar_object_id, cover_object_id
        FROM member
        WHERE organization_id = $1 AND id = $2
        FOR NO KEY UPDATE;
        """;

    // Holds the chosen object against the unused-picture sweep until the id is stored. $3 purpose.
    public const string LockCommittedMemberPicture =
        $"""
        SELECT 1 FROM storage_object
        WHERE organization_id = $1 AND id = $2 AND purpose = $3 AND status = {StorageObjectStatusCommitted}
        FOR SHARE;
        """;

    public const string UpdateMemberProfile =
        $"""
        UPDATE member
        SET display_name = $3,
            bio_description = $4,
            gender = $5,
            birth_day = $6,
            birth_month = $7,
            birth_year = $8,
            phone_number = $9,
            avatar_object_id = $10,
            cover_object_id = $11
        WHERE organization_id = $1 AND id = $2
        RETURNING {MemberColumns};
        """;

    public const string LockMemberStatus =
        """
        SELECT status
        FROM member
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    public const string SetMemberStatus =
        """
        UPDATE member
        SET status = $3
        WHERE organization_id = $1 AND id = $2;
        """;

    public const string LockMemberIdentity =
        """
        SELECT display_name, email_normalized
        FROM member
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    public const string UpdateMemberDisplayName =
        """
        UPDATE member
        SET display_name = $3
        WHERE organization_id = $1 AND id = $2;
        """;

    public const string UpdateMemberEmail =
        """
        UPDATE member
        SET email_normalized = $3
        WHERE organization_id = $1 AND id = $2;
        """;
}
