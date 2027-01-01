// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Omnichannel.Commands;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>Hand-written PostgreSQL statements for connector commands.</summary>
internal static class ConnectorCommandSql
{
    private const string CommandColumns = """
        organization_id, id, channel_kind, channel_account_id, kind, state, requested_by_member_id, result::text,
               created_at, updated_at, expires_at
        """;

    internal const string ExpireStaleConnectorCommands = $$"""
        UPDATE omni_connector_command
        SET state = {{ConnectorCommandStateExpired}}, result = '{"status":"{{ConnectorCommandStatuses.Expired}}"}'::jsonb, updated_at = now()
        WHERE organization_id = $1 AND channel_kind = $2 AND state IN ({{ConnectorCommandStatePending}}, {{ConnectorCommandStateRunning}})
          AND expires_at <= now() - make_interval(secs => $3)
        RETURNING id;
        """;

    internal const string InsertConnectorCommand = """
        INSERT INTO omni_connector_command (
            organization_id, id, channel_kind, channel_account_id, kind, state, requested_by_member_id, result,
            created_at, updated_at, expires_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8::jsonb, $9, $9, $10);
        """;

    internal const string ClaimConnectorCommands = $"""
        WITH claimed AS (
            UPDATE omni_connector_command AS k
            SET state = {ConnectorCommandStateRunning}, updated_at = now()
            WHERE k.organization_id = $1
              AND k.id IN (
                  SELECT c.id
                  FROM omni_connector_command AS c
                  WHERE c.organization_id = $1
                    AND c.channel_kind = $2
                    AND c.state = {ConnectorCommandStatePending}
                    AND c.expires_at > now()
                  ORDER BY c.created_at, c.id
                  LIMIT $3
                  FOR UPDATE SKIP LOCKED)
            RETURNING k.organization_id, k.id, k.channel_kind, k.channel_account_id, k.kind, k.state,
                      k.requested_by_member_id, k.result::text AS result, k.created_at, k.updated_at, k.expires_at)
        SELECT organization_id, id, channel_kind, channel_account_id, kind, state, requested_by_member_id, result,
               created_at, updated_at, expires_at
        FROM claimed
        ORDER BY created_at, id;
        """;

    internal const string UpdateConnectorCommand = """
        UPDATE omni_connector_command
        SET state = $3, result = $4::jsonb, updated_at = now()
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string ReleaseConnectorCommand = $"""
        UPDATE omni_connector_command
        SET state = {ConnectorCommandStatePending}, updated_at = now()
        WHERE organization_id = $1 AND id = $2 AND state = {ConnectorCommandStateRunning};
        """;

    internal const string GetConnectorCommand = $"""
        SELECT {CommandColumns}
        FROM omni_connector_command
        WHERE organization_id = $1 AND id = $2;
        """;
}
