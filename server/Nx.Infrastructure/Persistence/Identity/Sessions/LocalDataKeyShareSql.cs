// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Identity.Sessions;

/// <summary>The server's share of the key of the data on a member's devices.</summary>
internal static class LocalDataKeyShareSql
{
    // Who may have the value, as the database has it now: $1 organization, $2 member, $3 device session, $4 now.
    private const string EligibleCaller =
        $"""
        FROM member m
        INNER JOIN organization o ON o.id = m.organization_id
        INNER JOIN device_session s ON s.organization_id = m.organization_id AND s.member_id = m.id AND s.id = $3
        WHERE m.organization_id = $1 AND m.id = $2
          AND o.status = {OrganizationStatusActive} AND m.status = {MemberStatusActive} AND NOT m.must_change_password
          AND s.revoked_at IS NULL AND s.idle_expires_at > $4 AND s.absolute_expires_at > $4
        """;

    // $5 candidate. The member row lock makes this wait for an erasure or a disable in flight and then see it, so no value
    // is made after an erasure deleted it. Of two first requests, one inserts and the other keeps that row.
    public const string InsertKeyShare =
        $"""
        INSERT INTO local_data_key_share (organization_id, member_id, key_share, created_at)
        SELECT m.organization_id, m.id, $5, $4
        {EligibleCaller}
        FOR SHARE OF m
        ON CONFLICT (organization_id, member_id) DO NOTHING;
        """;

    public const string GetKeyShare =
        $"""
        SELECT k.key_share
        FROM local_data_key_share k
        WHERE k.organization_id = $1 AND k.member_id = $2 AND EXISTS (SELECT 1
        {EligibleCaller});
        """;
}
