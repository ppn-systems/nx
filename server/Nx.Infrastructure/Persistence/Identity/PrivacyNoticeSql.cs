// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>Privacy notice acknowledgements.</summary>
internal static class PrivacyNoticeSql
{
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
}
