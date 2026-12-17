// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// Centralized constant SQL statements for identity, device sessions, and tenant isolation.
/// Every tenant query explicitly filters or inserts <c>organization_id</c>.
/// </summary>
internal static class IdentitySql
{
    public const string SetTenantOrganizationContext =
        "SELECT set_config('nx.organization_id', $1, true);";

    public const string UpsertOrganization =
        """
        INSERT INTO organization (
            id, slug, name, status, permission_epoch,
            allowed_google_domains, allowed_entra_tenants, allow_consumer_google, home_websocket_url, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)
        ON CONFLICT (id) DO UPDATE SET
            slug = EXCLUDED.slug,
            name = EXCLUDED.name,
            status = EXCLUDED.status,
            permission_epoch = EXCLUDED.permission_epoch,
            allowed_google_domains = EXCLUDED.allowed_google_domains,
            allowed_entra_tenants = EXCLUDED.allowed_entra_tenants,
            allow_consumer_google = EXCLUDED.allow_consumer_google,
            home_websocket_url = EXCLUDED.home_websocket_url;
        """;

    public const string GetOrganizationById =
        """
        SELECT id, slug, name, status, permission_epoch,
               allowed_google_domains, allowed_entra_tenants, allow_consumer_google, home_websocket_url, created_at
        FROM organization
        WHERE id = $1;
        """;

    public const string GetOrganizationBySlug =
        """
        SELECT id, slug, name, status, permission_epoch,
               allowed_google_domains, allowed_entra_tenants, allow_consumer_google, home_websocket_url, created_at
        FROM organization
        WHERE lower(slug) = lower($1)
        LIMIT 1;
        """;

    public const string ListOrganizationsBySlugHint =
        """
        SELECT id, slug, name, status, permission_epoch,
               allowed_google_domains, allowed_entra_tenants, allow_consumer_google, home_websocket_url, created_at
        FROM organization
        WHERE lower(slug) = lower($1);
        """;

    public const string ListCandidateOrganizations =
        """
        SELECT id, slug, name, status, permission_epoch,
               allowed_google_domains, allowed_entra_tenants, allow_consumer_google, home_websocket_url, created_at
        FROM organization
        ORDER BY created_at ASC;
        """;

    public const string FindExternalIdentity =
        """
        SELECT provider, issuer_key, subject, organization_id, member_id, bound_at, last_seen_at
        FROM external_identity
        WHERE provider = $1 AND issuer_key = $2 AND subject = $3;
        """;

    public const string ResolveSessionByTokenHash =
        """
        SELECT organization_id, session_id
        FROM device_session_token_lookup
        WHERE token_hash = $1;
        """;

    public const string GetMember =
        """
        SELECT organization_id, id, display_name, email_normalized, password_hash, must_change_password, permission_epoch,
               organization_role, capabilities, status, last_seen_at, created_at
        FROM member
        WHERE organization_id = $1 AND id = $2;
        """;

    public const string FindMemberByEmail =
        """
        SELECT organization_id, id, display_name, email_normalized, password_hash, must_change_password, permission_epoch,
               organization_role, capabilities, status, last_seen_at, created_at
        FROM member
        WHERE organization_id = $1 AND email_normalized = $2
        LIMIT 1;
        """;

    public const string CreateInvitedMember =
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

    public const string EnsureSystemRole =
        """
        INSERT INTO organization_role (
            organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions, inherits, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, true, $7, $8, $9)
        ON CONFLICT (organization_id, slug) DO NOTHING;
        """;

    public const string ListOrganizationRoles =
        """
        SELECT organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions, inherits, created_at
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

    public const string ListMembersByRoles =
        """
        SELECT DISTINCT member_id
        FROM member_role
        WHERE organization_id = $1
          AND role_id = ANY($2)
          AND (expires_at IS NULL OR expires_at > $3);
        """;

    public const string UpsertCustomOrganizationRole =
        """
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
        RETURNING organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions, inherits, created_at;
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

    public const string InsertMemberRole =
        """
        INSERT INTO member_role (organization_id, member_id, role_id, assigned_at, expires_at)
        VALUES ($1, $2, $3, $4, $5)
        ON CONFLICT (organization_id, member_id, role_id) DO UPDATE SET
            expires_at = EXCLUDED.expires_at;
        """;

    public const string CreateAccountInvite =
        """
        INSERT INTO account_invite (organization_id, id, member_id, email_normalized, token_hash, expires_at, created_by, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8);
        """;

    public const string FindPendingInviteByEmail =
        """
        SELECT organization_id, id, member_id, email_normalized, token_hash, expires_at, consumed_at, created_by, created_at
        FROM account_invite
        WHERE organization_id = $1
          AND email_normalized = $2
          AND consumed_at IS NULL
          AND expires_at > $3
        ORDER BY created_at DESC
        LIMIT 1;
        """;

    public const string ConsumeInvite =
        """
        UPDATE account_invite
        SET consumed_at = $3
        WHERE organization_id = $1 AND id = $2 AND consumed_at IS NULL;
        """;

    public const string ActivateMember =
        """
        UPDATE member
        SET status = $3, last_seen_at = $4
        WHERE organization_id = $1 AND id = $2;
        """;

    public const string InsertExternalIdentity =
        """
        INSERT INTO external_identity (provider, issuer_key, subject, organization_id, member_id, bound_at, last_seen_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7);
        """;

    public const string TouchExternalIdentityAndMember =
        """
        UPDATE external_identity
        SET last_seen_at = $5
        WHERE provider = $1 AND issuer_key = $2 AND subject = $3 AND organization_id = $4;
        UPDATE member
        SET last_seen_at = $5
        WHERE organization_id = $4 AND id = $6;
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
        """
        SELECT organization_id, id, member_id, device_id, device_name, token_hash,
               prev_token_hash, prev_valid_until, retired_hash_1, retired_hash_2, retired_hash_3,
               created_at, last_seen_at, idle_expires_at, absolute_expires_at,
               revoked_at, revoke_reason, revocation_epoch
        FROM device_session
        WHERE organization_id = $1 AND id = $2;
        """;

    public const string RotateDeviceSessionToken =
        """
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
        RETURNING organization_id, id, member_id, device_id, device_name, token_hash,
                  prev_token_hash, prev_valid_until, retired_hash_1, retired_hash_2, retired_hash_3,
                  created_at, last_seen_at, idle_expires_at, absolute_expires_at,
                  revoked_at, revoke_reason, revocation_epoch;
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

    public const string RevokeAllOrganizationSessions =
        """
        UPDATE device_session
        SET revoked_at = $3, revoke_reason = $2, revocation_epoch = revocation_epoch + 1
        WHERE organization_id = $1 AND revoked_at IS NULL
        RETURNING member_id, id;
        """;

    public const string InsertAuditLog =
        """
        INSERT INTO audit_log (
            organization_id, id, actor_member_id, target_member_id, target_session_id, action, detail_json, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7::jsonb, $8);
        """;

    public const string ListAuditLogs =
        """
        SELECT organization_id, id, actor_member_id, target_member_id, target_session_id, action, detail_json::text, created_at
        FROM audit_log
        WHERE organization_id = $1
        ORDER BY created_at DESC
        LIMIT $2;
        """;
}
