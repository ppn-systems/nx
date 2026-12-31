// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>
/// Hand-written SQL for channel accounts linked by access token (states active and disabled). Every statement filters by
/// <c>organization_id</c> and by a bound <c>channel_kind</c>; the encrypted token is the only secret column touched.
/// </summary>
internal static class AccessTokenAccountSql
{
    // Enum fragments spelled once so no statement carries a bare enum integer. Nested (and not named *Sql) because the
    // tenant-isolation guard reads every top-level *Sql constant as a statement.
    private static class EnumValues
    {
        internal const string StateActive = SqlEnumValues.ChannelAccountStateActive;
        internal const string StateDisabled = "5";
    }

    // The WHERE on the conflict branch returns no row for an id of another kind, so such an account is never overwritten.
    // external_account_uid is never changed on update: the external account id is immutable per account.
    internal const string UpsertAccessTokenAccount = $"""
        INSERT INTO omni_channel_account (
            organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason,
            session_material_encrypted, created_by_member_id, created_at, updated_at, last_connected_at)
        VALUES ($1::uuid, $2::uuid, $8::smallint, $3::text, $4::text, {EnumValues.StateActive}::smallint, ''::text, $5::bytea, $6::uuid, $7::timestamptz, $7::timestamptz, $7::timestamptz)
        ON CONFLICT (organization_id, id) DO UPDATE
            SET display_name = EXCLUDED.display_name,
                state = EXCLUDED.state,
                state_reason = ''::text,
                session_material_encrypted = EXCLUDED.session_material_encrypted,
                updated_at = EXCLUDED.updated_at,
                last_connected_at = EXCLUDED.updated_at,
                down_since = CASE EXCLUDED.state {ChannelAccountHealthFragments.DownSinceArms} END,
                served_at = CASE EXCLUDED.state {ChannelAccountHealthFragments.ServedAtArms} END
            WHERE omni_channel_account.channel_kind = $8::smallint
        RETURNING id;
        """;

    internal const string DisconnectAccessTokenAccount = $"""
        UPDATE omni_channel_account
        SET state = {EnumValues.StateDisabled}::smallint, state_reason = 'disconnected'::text, session_material_encrypted = NULL, updated_at = $3::timestamptz,
            down_since = CASE {EnumValues.StateDisabled}::smallint {ChannelAccountHealthFragments.DownSinceArms} END
        WHERE organization_id = $1::uuid AND id = $2::uuid AND channel_kind = $4::smallint
          AND (state <> {EnumValues.StateDisabled} OR session_material_encrypted IS NOT NULL)
        RETURNING id;
        """;

    internal const string ExistsAccessTokenAccount = """
        SELECT 1 FROM omni_channel_account
        WHERE organization_id = $1::uuid AND id = $2::uuid AND channel_kind = $3::smallint;
        """;
}
