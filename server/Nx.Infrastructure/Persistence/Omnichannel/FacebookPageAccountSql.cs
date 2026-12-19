// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>
/// Hand-written SQL for Facebook Page channel accounts (channel_kind facebook_page; states active and disabled).
/// Every statement filters by <c>organization_id</c>; the encrypted token is the only secret column touched.
/// </summary>
internal static class FacebookPageAccountSql
{
    // Enum fragments spelled once so no statement carries a bare enum integer. Nested (and not named *Sql) because the
    // tenant-isolation guard reads every top-level *Sql constant as a statement.
    private static class EnumValues
    {
        internal const string KindFacebookPage = "2";
        internal const string StateActive = SqlEnumValues.ChannelAccountStateActive;
        internal const string StateDisabled = "5";
    }

    // The WHERE on the conflict branch returns no row for a non-Facebook id, so a Zalo account is never overwritten.
    // external_account_uid is never changed on update: the Page id is immutable per account.
    internal const string UpsertFacebookPageAccount = $"""
        INSERT INTO omni_channel_account (
            organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason,
            session_material_encrypted, created_by_member_id, created_at, updated_at, last_connected_at)
        VALUES ($1::uuid, $2::uuid, {EnumValues.KindFacebookPage}::smallint, $3::text, $4::text, {EnumValues.StateActive}::smallint, ''::text, $5::bytea, $6::uuid, $7::timestamptz, $7::timestamptz, $7::timestamptz)
        ON CONFLICT (organization_id, id) DO UPDATE
            SET display_name = EXCLUDED.display_name,
                state = EXCLUDED.state,
                state_reason = ''::text,
                session_material_encrypted = EXCLUDED.session_material_encrypted,
                updated_at = EXCLUDED.updated_at,
                last_connected_at = EXCLUDED.updated_at
            WHERE omni_channel_account.channel_kind = {EnumValues.KindFacebookPage}
        RETURNING id;
        """;

    internal const string DisconnectFacebookPageAccount = $"""
        UPDATE omni_channel_account
        SET state = {EnumValues.StateDisabled}::smallint, state_reason = 'disconnected'::text, session_material_encrypted = NULL, updated_at = $3::timestamptz
        WHERE organization_id = $1::uuid AND id = $2::uuid AND channel_kind = {EnumValues.KindFacebookPage}
          AND (state <> {EnumValues.StateDisabled} OR session_material_encrypted IS NOT NULL)
        RETURNING id;
        """;

    internal const string ExistsFacebookPageAccount = $"""
        SELECT 1 FROM omni_channel_account
        WHERE organization_id = $1::uuid AND id = $2::uuid AND channel_kind = {EnumValues.KindFacebookPage};
        """;
}
