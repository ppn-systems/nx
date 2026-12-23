// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>Device sessions, their token lookup and the member fields a sign-in writes.</summary>
internal static class DeviceSessionSql
{
    private const string DeviceSessionColumns =
        """
        organization_id, id, member_id, device_id, device_name, token_hash,
               prev_token_hash, prev_valid_until, retired_hash_1, retired_hash_2, retired_hash_3,
               created_at, last_seen_at, idle_expires_at, absolute_expires_at,
               revoked_at, revoke_reason, revocation_epoch
        """;

    public const string ResolveSessionByTokenHash =
        """
        SELECT organization_id, session_id
        FROM device_session_token_lookup
        WHERE token_hash = $1;
        """;

    // The member row lock this takes holds until the session is committed, so a later change to the member waits and then sees it.
    // A change committed first leaves no row to match: $5 and $6 are the status and password hash the sign-in verified.
    public const string RecordPasswordSignIn =
        """
        UPDATE member
        SET status = $3, last_seen_at = $4
        FROM (SELECT id FROM organization WHERE id = $1 FOR SHARE) AS rules
        WHERE member.organization_id = rules.id AND member.organization_id = $1 AND member.id = $2
          AND member.status = $5 AND member.password_hash IS NOT DISTINCT FROM $6;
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
        SELECT $1, $2, $3, $4, $5, $6, $7, $8,
               LEAST($9::timestamptz, $7::timestamptz + make_interval(days => session_idle_days::int)),
               LEAST($10::timestamptz, $7::timestamptz + make_interval(days => session_max_days::int)),
               $11
        FROM organization
        WHERE id = $1;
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

    public const string TouchDeviceSessionForReissue =
        """
        UPDATE device_session
        SET last_seen_at = $3, idle_expires_at = $4
        WHERE organization_id = $1 AND id = $2 AND revoked_at IS NULL AND token_hash = $5;
        """;

    // Every statement that changes several device_session rows first locks them in id order, so two of them cannot deadlock.
    // The lock re-checks each row after waiting for it, so a revocation or resume that commits first wins.
    // $4 - $5 is the time between two writes; it also paces last_seen_at once the idle expiry can move no further.
    public const string RenewOpenSessions =
        """
        WITH due AS MATERIALIZED (
            SELECT id
            FROM device_session
            WHERE organization_id = $1 AND id = ANY($2::uuid[])
              AND revoked_at IS NULL AND idle_expires_at > $3 AND absolute_expires_at > $3
              AND (idle_expires_at < LEAST($5::timestamptz, absolute_expires_at)
                   OR (idle_expires_at >= absolute_expires_at AND last_seen_at < $3::timestamptz - ($4::timestamptz - $5::timestamptz)))
            ORDER BY id
            FOR NO KEY UPDATE
        ),
        renewed AS (
            UPDATE device_session
            SET last_seen_at = $3, idle_expires_at = LEAST($4::timestamptz, absolute_expires_at)
            WHERE organization_id = $1 AND id IN (SELECT id FROM due)
        )
        SELECT id
        FROM device_session
        WHERE organization_id = $1 AND id = ANY($2::uuid[])
          AND revoked_at IS NULL AND idle_expires_at > $3 AND absolute_expires_at > $3;
        """;

    // The end times only move towards now, so a longer rule never revives a session.
    public const string ShortenOrganizationSessions =
        """
        WITH locked AS MATERIALIZED (
            SELECT id
            FROM device_session
            WHERE organization_id = $1 AND revoked_at IS NULL
              AND (idle_expires_at > last_seen_at + make_interval(days => $2)
                   OR absolute_expires_at > created_at + make_interval(days => $3))
            ORDER BY id
            FOR NO KEY UPDATE
        )
        UPDATE device_session
        SET idle_expires_at = LEAST(idle_expires_at, last_seen_at + make_interval(days => $2)),
            absolute_expires_at = LEAST(absolute_expires_at, created_at + make_interval(days => $3))
        WHERE organization_id = $1 AND id IN (SELECT id FROM locked);
        """;

    // Ends the live sessions of a member that do not fit the organization's device limit: the new session $3 always stays,
    // then the ones with an open connection ($5), then the ones used most recently. The member row the sign-in updated
    // is still locked, so two sign-ins of one member count one after the other.
    public const string EndSessionsOverDeviceLimit =
        """
        WITH device_limit AS (
            SELECT max_devices FROM organization WHERE id = $1 AND max_devices > 0
        ),
        live AS MATERIALIZED (
            SELECT id, last_seen_at
            FROM device_session
            WHERE organization_id = $1 AND member_id = $2 AND id <> $3 AND revoked_at IS NULL
              AND idle_expires_at > $4 AND absolute_expires_at > $4
              AND EXISTS (SELECT 1 FROM device_limit)
            ORDER BY id
            FOR NO KEY UPDATE
        ),
        ranked AS (
            SELECT id, row_number() OVER (ORDER BY (id = ANY($5::uuid[])) DESC, last_seen_at DESC, id DESC) AS place
            FROM live
        )
        UPDATE device_session
        SET revoked_at = $4, revoke_reason = $6, revocation_epoch = revocation_epoch + 1
        WHERE organization_id = $1
          AND id IN (SELECT ranked.id FROM ranked, device_limit WHERE ranked.place >= device_limit.max_devices)
        RETURNING id;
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
        WITH locked AS MATERIALIZED (
            SELECT id
            FROM device_session
            WHERE organization_id = $1 AND member_id = $2 AND revoked_at IS NULL
            ORDER BY id
            FOR NO KEY UPDATE
        )
        UPDATE device_session
        SET revoked_at = $4, revoke_reason = $3, revocation_epoch = revocation_epoch + 1
        WHERE organization_id = $1 AND id IN (SELECT id FROM locked)
        RETURNING id;
        """;

    public const string RevokeOtherMemberSessions =
        """
        WITH locked AS MATERIALIZED (
            SELECT id
            FROM device_session
            WHERE organization_id = $1 AND member_id = $2 AND id <> $3 AND revoked_at IS NULL
            ORDER BY id
            FOR NO KEY UPDATE
        )
        UPDATE device_session
        SET revoked_at = $5, revoke_reason = $4, revocation_epoch = revocation_epoch + 1
        WHERE organization_id = $1 AND id IN (SELECT id FROM locked)
        RETURNING id;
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
}
