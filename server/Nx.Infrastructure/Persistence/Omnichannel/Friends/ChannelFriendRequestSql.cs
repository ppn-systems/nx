// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Omnichannel.Commands;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Friends;

/// <summary>Hand-written SQL of the friend request store; every statement filters by <c>organization_id = $1</c>.</summary>
internal static class ChannelFriendRequestSql
{
    internal const string AccountLock = """
        SELECT pg_advisory_xact_lock(hashtextextended($1::text || $2::text, 0))
        FROM omni_channel_account
        WHERE organization_id = $1::uuid AND id = $2::uuid;
        """;

    internal const string AccountExists = """
        SELECT 1
        FROM omni_channel_account
        WHERE organization_id = $1 AND id = $2
        FOR SHARE;
        """;

    internal const string CountInWindow = """
        SELECT count(*)
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND channel_account_id = $2 AND kind = $3 AND created_at > $4;
        """;

    internal const string CooldownActive = """
        SELECT 1
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND channel_account_id = $2 AND kind = $5 AND provider_user_id = $3 AND created_at > $4
        LIMIT 1;
        """;

    internal const string Insert = """
        INSERT INTO omni_channel_friend_request
            (organization_id, id, channel_account_id, kind, status, provider_user_id, related_request_id, requested_by_member_id, error_code, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11);
        """;

    internal const string Get = """
        SELECT organization_id, id, channel_account_id, kind, status, provider_user_id, related_request_id, requested_by_member_id, error_code, created_at, updated_at,
               conversation_id, seq
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string BlockStreak = """
        SELECT count(*), max(updated_at)
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND channel_account_id = $2 AND status = $4 AND created_at > $3;
        """;

    // Same expiry pattern as ConnectorCommandSql.ExpireStaleConnectorCommands (state Expired, result overwritten), run by the Host without a connector.
    // The command result column holds the request payload including the phone digits, so it is overwritten in the same statement.
    internal const string ExpireStale = $$"""
        WITH expired_command AS (
            UPDATE omni_connector_command
            SET state = $5::smallint, result = '{"status":"{{ConnectorCommandStatuses.Expired}}"}'::jsonb, updated_at = $8::timestamptz
            WHERE organization_id = $1::uuid AND ($2::uuid IS NULL OR channel_account_id = $2::uuid)
              AND kind IN ($3::smallint, $4::smallint, $14::smallint, $15::smallint, $16::smallint)
              AND state IN ($6::smallint, $7::smallint)
              AND expires_at <= $9::timestamptz
            RETURNING id),
        expired_row AS (
            UPDATE omni_channel_friend_request
            SET status = $10::smallint, error_code = $11::text, updated_at = $8::timestamptz
            WHERE organization_id = $1::uuid AND ($2::uuid IS NULL OR channel_account_id = $2::uuid)
              AND status = $12::smallint
              AND created_at <= $13::timestamptz
            RETURNING id, conversation_id, seq),
        given_back AS (
            -- The connector never said how the call ended, so a card that still names it may or may not have been answered.
            UPDATE omni_friend_invite AS f
            SET state = {{ChannelFriendInviteStateWaiting}}, note = 1, answer_request_id = NULL, version = f.version + 1
            FROM expired_row AS r
            WHERE f.organization_id = $1::uuid AND f.conversation_id = r.conversation_id AND f.seq = r.seq
              AND f.answer_request_id = r.id)
        SELECT count(*) FROM expired_row;
        """;

    internal const string UndoTarget = """
        SELECT provider_user_id
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND id = $2 AND channel_account_id = $3 AND kind = $4 AND status = $5
        FOR UPDATE;
        """;

    internal const string UndoInFlight = """
        SELECT 1
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND channel_account_id = $2 AND kind = $3 AND related_request_id = $4 AND status = $5
        LIMIT 1;
        """;

    // One statement: the undo row and its send row move to Withdrawn together, so a crash cannot leave one without the other.
    // An undo row the Host sweep already expired (status Failed ($9) AND error_code 'expired'; no other status qualifies) while the provider call was in flight still withdraws
    // the send row, but keeps its own Failed/expired status. The cap and cooldown count send rows, so this never changes them.
    internal const string CompleteUndo = """
        WITH undo AS (
            SELECT id, related_request_id
            FROM omni_channel_friend_request
            WHERE organization_id = $1 AND id = $2 AND kind = $5 AND (status = $6 OR (status = $9 AND error_code = 'expired'))),
        undone AS (
            UPDATE omni_channel_friend_request
            SET status = $3, updated_at = $4
            WHERE organization_id = $1 AND id = $2 AND kind = $5 AND status = $6
            RETURNING id)
        UPDATE omni_channel_friend_request t
        SET status = $3, updated_at = $4
        FROM undo
        WHERE t.organization_id = $1 AND t.id = undo.related_request_id AND t.kind = $7 AND t.status = $8;
        """;

    internal const string SetOutcome = """
        UPDATE omni_channel_friend_request
        SET status = $3,
            provider_user_id = COALESCE($4, provider_user_id),
            error_code = $5,
            updated_at = $6
        WHERE organization_id = $1 AND id = $2 AND status = $7;
        """;
}
