// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Omnichannel.Commands;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Polls;

/// <summary>Hand-written PostgreSQL statements of the ledger of poll acts; every statement filters by <c>organization_id = $1</c>.</summary>
internal static class ChannelPollActionSql
{
    private const string Columns = """
        organization_id, id, channel_account_id, conversation_id, poll_seq, client_request_id, kind, status,
        requested_by_member_id, started_at, created_at
        """;

    // One at a time per channel account: the limits are counted and the row is written behind this lock.
    internal const string AccountLock = """
        SELECT pg_advisory_xact_lock(hashtextextended('poll:' || $1::text || $2::text, 0))
        FROM omni_channel_account
        WHERE organization_id = $1::uuid AND id = $2::uuid;
        """;

    internal const string GetByClientRequest = $"""
        SELECT {Columns}
        FROM omni_poll_action
        WHERE organization_id = $1 AND requested_by_member_id = $2 AND client_request_id = $3;
        """;

    internal const string Get = $"""
        SELECT {Columns}
        FROM omni_poll_action
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string PollVersion = """
        SELECT version
        FROM omni_poll
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3;
        """;

    internal const string PendingForPoll = $"""
        SELECT 1
        FROM omni_poll_action
        WHERE organization_id = $1 AND conversation_id = $2 AND poll_seq = $3 AND status = {ChannelPollActionStatusPending}
        LIMIT 1;
        """;

    internal const string PendingCreate = $"""
        SELECT 1
        FROM omni_poll_action
        WHERE organization_id = $1 AND conversation_id = $2 AND kind = {ChannelPollActionKindCreate} AND status = {ChannelPollActionStatusPending}
        LIMIT 1;
        """;

    internal const string UnknownSince = $"""
        SELECT 1
        FROM omni_poll_action
        WHERE organization_id = $1 AND conversation_id = $2 AND poll_seq = $3 AND status = {ChannelPollActionStatusUnknown}
          AND updated_at >= $4
        LIMIT 1;
        """;

    internal const string Recent = """
        SELECT kind, status, conversation_id, created_at, updated_at
        FROM omni_poll_action
        WHERE organization_id = $1 AND channel_account_id = $2 AND created_at > $3;
        """;

    internal const string Insert = """
        INSERT INTO omni_poll_action
            (organization_id, id, channel_account_id, conversation_id, poll_seq, client_request_id, kind, status,
             requested_by_member_id, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $10);
        """;

    internal const string MarkStarted = $"""
        UPDATE omni_poll_action
        SET started_at = $3, updated_at = $3
        WHERE organization_id = $1 AND id = $2 AND status = {ChannelPollActionStatusPending} AND started_at IS NULL;
        """;

    // The conversation of a create is locked before its row is written, as an arriving message locks it before it looks for
    // the create.
    internal const string LockConversationOfAction = """
        SELECT c.id
        FROM omni_conversation c
        WHERE c.organization_id = $1
          AND c.id = (SELECT a.conversation_id FROM omni_poll_action a WHERE a.organization_id = $1 AND a.id = $2)
        FOR NO KEY UPDATE;
        """;

    // A later clear answer replaces "unknown"; nothing replaces done, refused or blocked.
    internal const string Finish = $"""
        UPDATE omni_poll_action
        SET status = $3, provider_poll_id = COALESCE($4, provider_poll_id), updated_at = $5
        WHERE organization_id = $1 AND id = $2
          AND (status = {ChannelPollActionStatusPending}
               OR (status = {ChannelPollActionStatusUnknown}
                   AND $3 IN ({ChannelPollActionStatusDone}, {ChannelPollActionStatusRefused}, {ChannelPollActionStatusBlocked})))
        RETURNING conversation_id, requested_by_member_id;
        """;

    internal const string NameCreator = """
        UPDATE omni_poll
        SET created_by_member_id = $4
        WHERE organization_id = $1 AND conversation_id = $2 AND provider_poll_id = $3 AND created_by_member_id IS NULL;
        """;

    // $2 = one act, or NULL for all of the organization. The row lock makes the connector's note of the start wait, and it then
    // finds the act ended.
    internal const string Expire = $"""
        WITH due AS (
            SELECT id
            FROM omni_poll_action
            WHERE organization_id = $1::uuid AND status = {ChannelPollActionStatusPending}
              AND ($2::uuid IS NULL OR id = $2::uuid) AND created_at <= $3::timestamptz
            ORDER BY id
            FOR UPDATE)
        UPDATE omni_poll_action AS a
        SET status = CASE WHEN a.started_at IS NULL THEN {ChannelPollActionStatusExpired} ELSE {ChannelPollActionStatusUnknown} END,
            updated_at = $4::timestamptz
        FROM due
        WHERE a.organization_id = $1::uuid AND a.id = due.id
        RETURNING a.id;
        """;

    // Ends what has not ended and overwrites what it held: a create's command holds the question and the options.
    internal const string ExpireCommands = $"""
        UPDATE omni_connector_command
        SET state = {ConnectorCommandStateExpired}, result = jsonb_build_object('status', '{ConnectorCommandStatuses.Expired}'), updated_at = $3
        WHERE organization_id = $1 AND id = ANY($2) AND state IN ({ConnectorCommandStatePending}, {ConnectorCommandStateRunning});
        """;
}
