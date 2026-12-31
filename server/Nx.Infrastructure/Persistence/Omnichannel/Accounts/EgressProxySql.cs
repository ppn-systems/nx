// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>Hand-written PostgreSQL statements for egress proxies and their assignment.</summary>
internal static class EgressProxySql
{
    private const string ProxyColumns = """
        p.organization_id, p.id, p.name, p.kind, p.host, p.port, p.credentials_encrypted, p.revision, p.checked_at, p.check_outcome
        """;

    internal const string ListEgressProxies = $"""
        SELECT {ProxyColumns},
               (SELECT count(*) FROM omni_channel_account a WHERE a.organization_id = $1 AND a.egress_proxy_id = p.id)::integer
        FROM omni_egress_proxy p
        WHERE p.organization_id = $1
        ORDER BY p.created_at, p.id;
        """;

    internal const string GetEgressProxy = $"""
        SELECT {ProxyColumns}
        FROM omni_egress_proxy p
        WHERE p.organization_id = $1 AND p.id = $2;
        """;

    // Serializes creations of one organization, so the limit cannot be passed by two at once.
    internal const string LockEgressProxyCreation = """
        SELECT pg_advisory_xact_lock(hashtextextended('omni-egress-proxy:' || $1::text, 0));
        """;

    internal const string CountEgressProxies = """
        SELECT count(*)::integer FROM omni_egress_proxy WHERE organization_id = $1;
        """;

    internal const string InsertEgressProxy = """
        INSERT INTO omni_egress_proxy (
            organization_id, id, name, kind, host, port, credentials_encrypted, revision, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $9);
        """;

    // A higher revision is another address or credential: the last check says nothing about it.
    internal const string UpdateEgressProxy = $"""
        UPDATE omni_egress_proxy
        SET name = $3,
            kind = $4,
            host = $5,
            port = $6,
            credentials_encrypted = $7,
            revision = $8,
            checked_at = CASE WHEN revision = $8 THEN checked_at END,
            check_outcome = CASE WHEN revision = $8 THEN check_outcome ELSE {EgressProxyCheckOutcomeNone} END,
            updated_at = $9
        WHERE organization_id = $1 AND id = $2 AND revision = $10;
        """;

    internal const string LockEgressProxy = """
        SELECT revision FROM omni_egress_proxy WHERE organization_id = $1 AND id = $2 FOR UPDATE;
        """;

    internal const string IsEgressProxyUsed = """
        SELECT EXISTS (SELECT 1 FROM omni_channel_account WHERE organization_id = $1 AND egress_proxy_id = $2);
        """;

    internal const string DeleteEgressProxy = """
        DELETE FROM omni_egress_proxy WHERE organization_id = $1 AND id = $2;
        """;

    internal const string LockChannelAccountProxy = """
        SELECT egress_proxy_id
        FROM omni_channel_account
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string SetChannelAccountProxy = """
        UPDATE omni_channel_account
        SET egress_proxy_id = $3,
            updated_at = now()
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string ListProxyBindings = """
        SELECT a.id, a.egress_proxy_id, COALESCE(p.revision, 0)
        FROM omni_channel_account a
        LEFT JOIN omni_egress_proxy p ON p.organization_id = a.organization_id AND p.id = a.egress_proxy_id
        WHERE a.organization_id = $1;
        """;

    internal const string IsProxyCheckLive = $"""
        SELECT EXISTS (
            SELECT 1 FROM omni_connector_command
            WHERE organization_id = $1
              AND kind = {ConnectorCommandKindCheckProxy}
              AND state IN ({ConnectorCommandStatePending}, {ConnectorCommandStateRunning})
              AND expires_at > now()
              AND result ->> 'proxyId' = $2::text);
        """;

    internal const string SaveProxyCheck = """
        UPDATE omni_egress_proxy
        SET checked_at = $4, check_outcome = $5
        WHERE organization_id = $1 AND id = $2 AND revision = $3;
        """;
}
