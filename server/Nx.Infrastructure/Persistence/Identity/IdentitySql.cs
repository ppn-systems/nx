// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>
/// Centralized constant SQL statements for identity, device sessions, and tenant isolation.
/// Every tenant query explicitly filters or inserts <c>organization_id</c>.
/// </summary>
internal static class IdentitySql
{
    private const string MemberColumns =
        """
        organization_id, id, display_name, email_normalized, password_hash, must_change_password, permission_epoch,
               organization_role, capabilities, status, last_seen_at, created_at,
               avatar_object_id, cover_object_id, bio_description, gender, birth_day, birth_month, birth_year, phone_number
        """;

    private const string RoleColumns =
        "organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions, inherits, created_at";

    private const string DeviceSessionColumns =
        """
        organization_id, id, member_id, device_id, device_name, token_hash,
               prev_token_hash, prev_valid_until, retired_hash_1, retired_hash_2, retired_hash_3,
               created_at, last_seen_at, idle_expires_at, absolute_expires_at,
               revoked_at, revoke_reason, revocation_epoch
        """;

    public const string UpsertOrganization =
        """
        INSERT INTO organization (
            id, slug, name, status, permission_epoch, home_websocket_url, created_at, chat_receipts_enabled)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
        ON CONFLICT (id) DO UPDATE SET
            slug = EXCLUDED.slug,
            name = EXCLUDED.name,
            status = EXCLUDED.status,
            permission_epoch = EXCLUDED.permission_epoch,
            home_websocket_url = EXCLUDED.home_websocket_url,
            chat_receipts_enabled = EXCLUDED.chat_receipts_enabled;
        """;

    public const string GetOrganizationById =
        """
        SELECT id, slug, name, status, permission_epoch, home_websocket_url, created_at, chat_receipts_enabled
        FROM organization
        WHERE id = $1;
        """;

    public const string SetOrganizationChatReceipts =
        """
        UPDATE organization
        SET chat_receipts_enabled = $2
        WHERE id = $1 AND chat_receipts_enabled <> $2
        RETURNING id;
        """;

    public const string OrganizationExists =
        """
        SELECT 1 FROM organization WHERE id = $1;
        """;

    public const string GetOrganizationBySlug =
        """
        SELECT id, slug, name, status, permission_epoch, home_websocket_url, created_at, chat_receipts_enabled
        FROM organization
        WHERE lower(slug) = lower($1)
        LIMIT 1;
        """;

    public const string ResolveSessionByTokenHash =
        """
        SELECT organization_id, session_id
        FROM device_session_token_lookup
        WHERE token_hash = $1;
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

    public const string ListActiveMembers =
        $"""
        SELECT {MemberColumns}
        FROM member
        WHERE organization_id = $1 AND status = {MemberStatusActive}
        ORDER BY display_name ASC, id ASC
        LIMIT $2;
        """;

    public const string InsertMember =
        """
        INSERT INTO member (
            organization_id, id, display_name, email_normalized, password_hash, must_change_password, permission_epoch,
            organization_role, capabilities, status, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11);
        """;

    public const string UpdateMemberPassword =
        """
        UPDATE member
        SET password_hash = $3, must_change_password = $4
        WHERE organization_id = $1 AND id = $2;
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

    public const string UpdateMemberLastSeen =
        """
        UPDATE member
        SET last_seen_at = $3
        WHERE organization_id = $1 AND id = $2;
        """;

    public const string UpdateMemberRoleSummaryAndEpoch =
        """
        UPDATE member
        SET organization_role = $3, capabilities = $4, permission_epoch = permission_epoch + 1
        WHERE organization_id = $1 AND id = $2
        RETURNING permission_epoch;
        """;

    /// <summary>
    /// Set-based system-role seed. Permissions and inherits travel as one newline-joined text per role
    /// (the store rejects any node containing a newline before encoding).
    /// </summary>
    public const string EnsureSystemRoles =
        """
        INSERT INTO organization_role (
            organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions, inherits, created_at)
        SELECT $1::uuid, r.id, r.slug, r.display_name, r.priority, r.authority_tier, true,
               string_to_array(r.permissions, E'\n'), string_to_array(r.inherits, E'\n'), r.created_at
        FROM unnest($2::uuid[], $3::text[], $4::text[], $5::smallint[], $6::smallint[], $7::text[], $8::text[], $9::timestamptz[])
            AS r(id, slug, display_name, priority, authority_tier, permissions, inherits, created_at)
        ON CONFLICT (organization_id, slug) DO UPDATE
            SET permissions = EXCLUDED.permissions,
                inherits = EXCLUDED.inherits
            WHERE organization_role.is_system
              AND (organization_role.permissions, organization_role.inherits) IS DISTINCT FROM (EXCLUDED.permissions, EXCLUDED.inherits)
        -- xmax <> 0 on the returned row means the conflict branch updated it; rows left alone by the WHERE clause return nothing.
        RETURNING id, (xmax <> 0) AS grants_changed;
        """;

    /// <summary>Bumps <c>permission_epoch</c> of every member assigned any role whose grants were just synced.</summary>
    public const string BumpEpochForRolesHolders =
        """
        UPDATE member
        SET permission_epoch = permission_epoch + 1
        WHERE organization_id = $1
          AND id IN (SELECT member_id FROM member_role WHERE organization_id = $1 AND role_id = ANY($2::uuid[]));
        """;

    public const string ListOrganizationRoles =
        $"""
        SELECT {RoleColumns}
        FROM organization_role
        WHERE organization_id = $1
        ORDER BY priority DESC, slug ASC;
        """;

    public const string ListMemberRoleAssignments =
        """
        SELECT r.organization_id, r.id, r.slug, r.display_name, r.priority, r.authority_tier, r.is_system, r.permissions, r.inherits, r.created_at, mr.expires_at
        FROM member_role mr
        INNER JOIN organization_role r
            ON r.organization_id = mr.organization_id AND r.id = mr.role_id
        WHERE mr.organization_id = $1 AND mr.member_id = $2
        ORDER BY r.priority DESC, r.slug ASC;
        """;

    public const string ListMemberRoleAssignmentsForMembers =
        """
        SELECT r.organization_id, r.id, r.slug, r.display_name, r.priority, r.authority_tier, r.is_system, r.permissions, r.inherits, r.created_at, mr.expires_at, mr.member_id
        FROM member_role mr
        INNER JOIN organization_role r
            ON r.organization_id = mr.organization_id AND r.id = mr.role_id
        WHERE mr.organization_id = $1::uuid AND mr.member_id = ANY($2::uuid[])
        ORDER BY mr.member_id ASC, r.priority DESC, r.slug ASC;
        """;

    public const string UpdateMemberRoleSummariesAndBumpEpoch =
        """
        UPDATE member AS m
        SET organization_role = u.summary_role,
            capabilities = u.summary_capabilities,
            permission_epoch = m.permission_epoch + 1
        FROM unnest($2::uuid[], $3::smallint[], $4::integer[]) AS u(member_id, summary_role, summary_capabilities)
        WHERE m.organization_id = $1::uuid AND m.id = u.member_id
        RETURNING m.id, m.permission_epoch;
        """;

    public const string ListMembersByRoles =
        """
        SELECT DISTINCT member_id
        FROM member_role
        WHERE organization_id = $1
          AND role_id = ANY($2)
          AND (expires_at IS NULL OR expires_at > $3);
        """;

    public const string UpsertCustomOrganizationRole =
        $"""
        INSERT INTO organization_role (
            organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions, inherits, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, false, $7, $8, $9)
        ON CONFLICT (organization_id, slug) DO UPDATE SET
            display_name = EXCLUDED.display_name,
            priority = EXCLUDED.priority,
            authority_tier = EXCLUDED.authority_tier,
            permissions = EXCLUDED.permissions,
            inherits = EXCLUDED.inherits
        WHERE organization_role.is_system = false
        RETURNING {RoleColumns};
        """;

    public const string DeleteCustomOrganizationRole =
        """
        DELETE FROM organization_role
        WHERE organization_id = $1 AND slug = $2 AND is_system = false;
        """;

    public const string DeleteMemberRoles =
        """
        DELETE FROM member_role
        WHERE organization_id = $1 AND member_id = $2;
        """;

    public const string InsertMemberRoles =
        """
        INSERT INTO member_role (organization_id, member_id, role_id, assigned_at, expires_at)
        SELECT $1::uuid, $2::uuid, a.role_id, $3::timestamptz, a.expires_at
        FROM unnest($4::uuid[], $5::timestamptz[]) AS a(role_id, expires_at)
        ON CONFLICT (organization_id, member_id, role_id) DO UPDATE SET
            expires_at = EXCLUDED.expires_at;
        """;

    public const string ActivateMember =
        """
        UPDATE member
        SET status = $3, last_seen_at = $4
        WHERE organization_id = $1 AND id = $2;
        """;

    public const string RevokeExistingActiveDeviceSession =
        """
        UPDATE device_session
        SET revoked_at = $4, revoke_reason = $5, revocation_epoch = revocation_epoch + 1
        WHERE organization_id = $1 AND member_id = $2 AND device_id = $3 AND revoked_at IS NULL
        RETURNING id;
        """;

    public const string DeleteTokenLookupBySession =
        """
        DELETE FROM device_session_token_lookup
        WHERE organization_id = $1 AND session_id = $2;
        """;

    public const string DeleteTokenLookupBySessions =
        """
        DELETE FROM device_session_token_lookup
        WHERE organization_id = $1 AND session_id = ANY($2::uuid[]);
        """;

    public const string InsertDeviceSession =
        """
        INSERT INTO device_session (
            organization_id, id, member_id, device_id, device_name, token_hash,
            created_at, last_seen_at, idle_expires_at, absolute_expires_at, revocation_epoch)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11);
        """;

    public const string InsertTokenLookup =
        """
        INSERT INTO device_session_token_lookup (token_hash, organization_id, session_id)
        VALUES ($1, $2, $3)
        ON CONFLICT (token_hash) DO NOTHING;
        """;

    public const string GetDeviceSession =
        $"""
        SELECT {DeviceSessionColumns}
        FROM device_session
        WHERE organization_id = $1 AND id = $2;
        """;

    public const string RotateDeviceSessionToken =
        $"""
        UPDATE device_session
        SET retired_hash_3 = retired_hash_2,
            retired_hash_2 = retired_hash_1,
            retired_hash_1 = prev_token_hash,
            prev_token_hash = token_hash,
            prev_valid_until = $4,
            token_hash = $3,
            last_seen_at = $5,
            idle_expires_at = $6
        WHERE organization_id = $1
          AND id = $2
          AND revoked_at IS NULL
          AND token_hash = $7
        RETURNING {DeviceSessionColumns};
        """;

    public const string DeleteTokenLookupByHash =
        """
        DELETE FROM device_session_token_lookup
        WHERE organization_id = $1 AND session_id = $2 AND token_hash = $3;
        """;

    public const string TouchDeviceSession =
        """
        UPDATE device_session
        SET last_seen_at = $3, idle_expires_at = $4
        WHERE organization_id = $1 AND id = $2 AND revoked_at IS NULL;
        """;

    public const string RevokeDeviceSessionAnyOwner =
        """
        UPDATE device_session
        SET revoked_at = $4, revoke_reason = $3, revocation_epoch = revocation_epoch + 1
        WHERE organization_id = $1 AND id = $2 AND revoked_at IS NULL;
        """;

    public const string RevokeDeviceSessionOwned =
        """
        UPDATE device_session
        SET revoked_at = $5, revoke_reason = $4, revocation_epoch = revocation_epoch + 1
        WHERE organization_id = $1 AND id = $2 AND member_id = $3 AND revoked_at IS NULL;
        """;

    public const string RevokeAllMemberSessions =
        """
        UPDATE device_session
        SET revoked_at = $4, revoke_reason = $3, revocation_epoch = revocation_epoch + 1
        WHERE organization_id = $1 AND member_id = $2 AND revoked_at IS NULL
        RETURNING id;
        """;

    public const string RevokeOtherMemberSessions =
        """
        UPDATE device_session
        SET revoked_at = $5, revoke_reason = $4, revocation_epoch = revocation_epoch + 1
        WHERE organization_id = $1 AND member_id = $2 AND id <> $3 AND revoked_at IS NULL
        RETURNING id;
        """;

    // $1 organization, $2 now, $3 limit. One statement: roles and live-session count are correlated subqueries, not per-member queries.
    public const string ListMembersForAdmin =
        """
        SELECT m.id, m.display_name, m.email_normalized, m.status, m.must_change_password, m.last_seen_at, m.created_at,
               COALESCE((
                   SELECT array_agg(r.slug ORDER BY r.priority DESC, r.slug ASC)
                   FROM member_role mr
                   INNER JOIN organization_role r ON r.organization_id = mr.organization_id AND r.id = mr.role_id
                   WHERE mr.organization_id = m.organization_id AND mr.member_id = m.id
                     AND (mr.expires_at IS NULL OR mr.expires_at > $2)), ARRAY[]::text[]) AS role_slugs,
               (SELECT count(*)::int
                FROM device_session s
                WHERE s.organization_id = m.organization_id AND s.member_id = m.id
                  AND s.revoked_at IS NULL AND s.idle_expires_at > $2 AND s.absolute_expires_at > $2) AS active_sessions
        FROM member m
        WHERE m.organization_id = $1
        ORDER BY m.name_search ASC, m.id ASC
        LIMIT $3;
        """;

    // $1 organization, $2 owner role slug, $3 now. Locks every active owner row (id order) so concurrent disables serialize.
    public const string LockActiveOwners =
        $"""
        SELECT m.id
        FROM member m
        WHERE m.organization_id = $1 AND m.status = {MemberStatusActive}
          AND EXISTS (
              SELECT 1
              FROM member_role mr
              INNER JOIN organization_role r ON r.organization_id = mr.organization_id AND r.id = mr.role_id
              WHERE mr.organization_id = m.organization_id AND mr.member_id = m.id
                AND r.slug = $2 AND (mr.expires_at IS NULL OR mr.expires_at > $3))
        ORDER BY m.id
        FOR UPDATE OF m;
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

    public const string UpdateMemberIdentity =
        """
        UPDATE member
        SET display_name = $3, email_normalized = $4
        WHERE organization_id = $1 AND id = $2;
        """;

    public const string ListActiveDeviceSessions =
        $"""
        SELECT {DeviceSessionColumns}
        FROM device_session
        WHERE organization_id = $1 AND member_id = $2
          AND revoked_at IS NULL AND idle_expires_at > $3 AND absolute_expires_at > $3
        ORDER BY last_seen_at DESC, id DESC
        LIMIT $4;
        """;

    public const string InsertAuditLog =
        """
        INSERT INTO audit_log (
            organization_id, id, actor_member_id, target_member_id, target_session_id, action, detail_json, created_at,
            target_kind, target_id)
        VALUES ($1, $2, $3, $4, $5, $6, $7::jsonb, $8, $9, $10);
        """;

    public const string GetLatestPrivacyAck =
        """
        SELECT notice_version, acknowledged_at
        FROM member_privacy_ack
        WHERE organization_id = $1 AND member_id = $2
        ORDER BY notice_version DESC
        LIMIT 1;
        """;

    public const string InsertPrivacyAck =
        """
        INSERT INTO member_privacy_ack (organization_id, member_id, notice_version, acknowledged_at)
        VALUES ($1, $2, $3, $4)
        ON CONFLICT (organization_id, member_id, notice_version) DO NOTHING;
        """;

    // $1 organization, $2 actor, $3 action (0 = any), $4 target member, $5 from, $6 to, $7 before id, $8 limit.
    public const string ListAuditLog =
        """
        SELECT a.organization_id, a.id, a.actor_member_id, a.target_member_id, a.target_session_id, a.action,
               a.detail_json::text, a.created_at, a.target_kind, a.target_id,
               COALESCE(actor.display_name, ''), COALESCE(tm.display_name, '')
        FROM audit_log a
        LEFT JOIN member actor ON actor.organization_id = a.organization_id AND actor.id = a.actor_member_id
        LEFT JOIN member tm ON tm.organization_id = a.organization_id AND tm.id = a.target_member_id
        WHERE a.organization_id = $1
          AND ($2::uuid IS NULL OR a.actor_member_id = $2)
          AND ($3::smallint = 0 OR a.action = $3)
          AND ($4::uuid IS NULL OR a.target_member_id = $4)
          AND ($5::timestamptz IS NULL OR a.created_at >= $5)
          AND ($6::timestamptz IS NULL OR a.created_at < $6)
          AND ($7::uuid IS NULL OR a.id < $7)
        ORDER BY a.id DESC
        LIMIT $8;
        """;
}
