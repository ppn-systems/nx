// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>Organizations.</summary>
internal static class OrganizationSql
{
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
}
