// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Identity.Organizations;

/// <summary>Organizations.</summary>
internal static class OrganizationSql
{
    public const string ListOrganizationIds = """
        SELECT id FROM organization ORDER BY id;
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
        SELECT id, slug, name, status, permission_epoch, home_websocket_url, created_at, chat_receipts_enabled, logo_object_id,
               min_password_length, session_idle_days, session_max_days, max_devices, sign_in_rules_version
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

    // Takes the organization row lock that sign-ins hold shared, so a sign-in and a change of rules happen one after
    // the other. Writes nothing when the caller's view is not the current one.
    public const string UpdateSignInRules =
        """
        UPDATE organization
        SET min_password_length = $2, session_idle_days = $3, session_max_days = $4, max_devices = $5,
            sign_in_rules_version = sign_in_rules_version + 1
        WHERE id = $1 AND sign_in_rules_version = $6
        RETURNING id;
        """;

    public const string LockSignInRules =
        """
        SELECT min_password_length, session_idle_days, session_max_days, max_devices, sign_in_rules_version
        FROM organization
        WHERE id = $1
        FOR NO KEY UPDATE;
        """;

    public const string SetOrganizationName =
        """
        UPDATE organization
        SET name = $2
        WHERE id = $1 AND name <> $2
        RETURNING name, logo_object_id;
        """;

    // Serializes the logo changes of one organization, so that every replaced object is queued exactly once.
    public const string LockOrganizationProfile =
        """
        SELECT name, logo_object_id
        FROM organization
        WHERE id = $1
        FOR NO KEY UPDATE;
        """;

    public const string SetOrganizationLogo =
        """
        UPDATE organization
        SET logo_object_id = $2
        WHERE id = $1;
        """;

    public const string LockCommittedLogoObject =
        $"""
        SELECT 1 FROM storage_object
        WHERE organization_id = $1 AND id = $2
          AND purpose = {StorageObjectPurposeOrganizationLogo} AND status = {StorageObjectStatusCommitted}
        FOR UPDATE;
        """;

    // The replaced or removed logo goes to the physical deletion queue. $3 now.
    public const string QueueLogoObjectDeletion =
        $"""
        UPDATE storage_object
        SET status = {StorageObjectStatusPendingDelete},
            purge_requested_at = $3,
            purge_attempts = 0,
            purge_next_attempt_at = $3
        WHERE organization_id = $1 AND id = $2
          AND purpose = {StorageObjectPurposeOrganizationLogo} AND status = {StorageObjectStatusCommitted};
        """;

    public const string OrganizationExists =
        """
        SELECT 1 FROM organization WHERE id = $1;
        """;

    public const string GetOrganizationBySlug =
        """
        SELECT id, slug, name, status, permission_epoch, home_websocket_url, created_at, chat_receipts_enabled, logo_object_id,
               min_password_length, session_idle_days, session_max_days, max_devices, sign_in_rules_version
        FROM organization
        WHERE lower(slug) = lower($1)
        LIMIT 1;
        """;
}
