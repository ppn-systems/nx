// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Nx.Infrastructure.Migrations;
using Xunit;

namespace Nx.Application.Tests;

public sealed class BaselineSchemaMigrationTests
{
    private const string NewBaselineResourceName = "Nx.Infrastructure.Migrations.Scripts.0001_baseline.sql";
    private const string BaselineResourceName = "Nx.Infrastructure.Migrations.Scripts.0001_initial_schema.sql";
    private const string OmnichannelResourceName = "Nx.Infrastructure.Migrations.Scripts.0002_omnichannel.sql";
    private const string PushResourceName = "Nx.Infrastructure.Migrations.Scripts.0003_push_delivery.sql";
    private const string OmnichannelRealtimeResourceName = "Nx.Infrastructure.Migrations.Scripts.0004_omnichannel_realtime.sql";
    private const string OmnichannelRoutingResourceName = "Nx.Infrastructure.Migrations.Scripts.0005_omnichannel_routing.sql";
    private const string OmnichannelTagsQuickRepliesResourceName = "Nx.Infrastructure.Migrations.Scripts.0006_omnichannel_tags_quick_replies.sql";
    private const string OmnichannelInboxQueryResourceName = "Nx.Infrastructure.Migrations.Scripts.0007_omnichannel_inbox_query.sql";
    private const string OmnichannelMediaResourceName = "Nx.Infrastructure.Migrations.Scripts.0008_omnichannel_media.sql";
    private const string OmnichannelMessageActionsResourceName = "Nx.Infrastructure.Migrations.Scripts.0009_omnichannel_message_actions.sql";
    private const string AuditLogTargetsResourceName = "Nx.Infrastructure.Migrations.Scripts.0010_audit_log_targets.sql";
    private const string OmnichannelClaimLeaseResourceName = "Nx.Infrastructure.Migrations.Scripts.0011_omni_outbound_claim_lease.sql";
    private const string OmnichannelAccountManagerResourceName = "Nx.Infrastructure.Migrations.Scripts.0012_omni_channel_account_manager.sql";
    private const string OmnichannelInboundBackoffResourceName = "Nx.Infrastructure.Migrations.Scripts.0013_omni_inbound_event_backoff.sql";

    private static readonly string[] s_omnichannelTenantTables =
    [
        "omni_channel_account",
        "omni_contact",
        "omni_channel_identity",
        "omni_conversation",
        "omni_message",
        "omni_inbound_event",
        "omni_outbound_job",
        "omni_connector_command",
    ];

    private static readonly string[] s_allTables =
    [
        "organization",
        "member",
        "organization_role",
        "member_role",
        "device_session",
        "device_session_token_lookup",
        "audit_log",
        "room",
        "room_member",
        "message",
        "message_mention",
        "notification_outbox",
        "conversation_label",
        "conversation_room_label",
        "storage_object",
        "room_board_item",
        "friendship",
        "friend_request",
        "room_invitation",
    ];

    private static readonly string[] s_tenantTables =
    [
        "member",
        "organization_role",
        "member_role",
        "device_session",
        "audit_log",
        "room",
        "room_member",
        "message",
        "message_mention",
        "notification_outbox",
        "conversation_label",
        "conversation_room_label",
        "storage_object",
        "room_board_item",
        "friendship",
        "friend_request",
        "room_invitation",
    ];

    [Fact]
    public void EmbeddedMigrations_ContainConsolidatedBaselineSchemaWithForcedRls()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        string[] sqlResources =
        [
            .. infrastructureAssembly.GetManifestResourceNames()
                .Where(static name => name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .OrderBy(static name => name, StringComparer.Ordinal),
        ];

        Assert.Equal([NewBaselineResourceName, BaselineResourceName, OmnichannelResourceName, PushResourceName, OmnichannelRealtimeResourceName, OmnichannelRoutingResourceName, OmnichannelTagsQuickRepliesResourceName, OmnichannelInboxQueryResourceName, OmnichannelMediaResourceName, OmnichannelMessageActionsResourceName, AuditLogTargetsResourceName, OmnichannelClaimLeaseResourceName, OmnichannelAccountManagerResourceName, OmnichannelInboundBackoffResourceName], sqlResources);

        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(BaselineResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        Assert.DoesNotContain("ADD COLUMN", sql, StringComparison.OrdinalIgnoreCase);

        foreach (string table in s_allTables)
        {
            Assert.Contains($"CREATE TABLE IF NOT EXISTS {table} (", sql, StringComparison.Ordinal);
        }

        foreach (string tenantTable in s_tenantTables)
        {
            Assert.Contains($"ALTER TABLE {tenantTable} FORCE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OmnichannelMigration_ForcesRlsOnEveryTenantTable_AndLeavesRegistryGlobal()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(OmnichannelResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        Assert.DoesNotContain("ADD COLUMN", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CREATE TABLE IF NOT EXISTS omni_channel_account_registry (", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("omni_channel_account_registry FORCE ROW LEVEL SECURITY", sql, StringComparison.Ordinal);

        foreach (string table in s_omnichannelTenantTables)
        {
            Assert.Contains($"CREATE TABLE IF NOT EXISTS {table} (", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE {table} FORCE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PushMigration_ForcesRlsOnDeviceTable_AndNotifiesIdsOnly()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(PushResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        Assert.Contains("CREATE TABLE IF NOT EXISTS push_device (", sql, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE push_device FORCE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
        Assert.Contains("ux_push_device_token", sql, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE notification_outbox ADD COLUMN IF NOT EXISTS state", sql, StringComparison.Ordinal);
        Assert.Contains("AFTER INSERT ON notification_outbox", sql, StringComparison.Ordinal);
        Assert.Contains("pg_notify('nx_push', NEW.organization_id::text || ':' || NEW.id::text)", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void OmnichannelRealtimeMigration_ForcesRlsOnReadTable_AndNotifiesIdsOnly()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(OmnichannelRealtimeResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        Assert.DoesNotContain("ADD COLUMN", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CREATE TABLE IF NOT EXISTS omni_conversation_read (", sql, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE omni_conversation_read FORCE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
        Assert.Contains("PRIMARY KEY (organization_id, conversation_id, member_id)", sql, StringComparison.Ordinal);
        Assert.Contains("pg_notify('nx_omni_account', NEW.organization_id::text || ':' || NEW.id::text)", sql, StringComparison.Ordinal);
        Assert.Contains("AFTER UPDATE OF state, state_reason, display_name ON omni_channel_account", sql, StringComparison.Ordinal);
        Assert.Contains("AFTER UPDATE OF delivery_state ON omni_message", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("NEW.body", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("display_name ||", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void OmnichannelRoutingMigration_AddsForcedRlsTablesWithOrganizationFirstKeysAndStaysIdempotent()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(OmnichannelRoutingResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        foreach (string table in new[] { "omni_routing_settings", "omni_routing_agent", "omni_routing_cycle", "omni_agent_status" })
        {
            Assert.Contains($"CREATE TABLE IF NOT EXISTS {table} (", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE {table} FORCE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
            Assert.Contains($"DROP POLICY IF EXISTS nx_{table}_org_isolation ON {table};", sql, StringComparison.Ordinal);
        }

        Assert.Contains("PRIMARY KEY (organization_id, channel_account_id)", sql, StringComparison.Ordinal);
        Assert.Contains("PRIMARY KEY (organization_id, channel_account_id, member_id)", sql, StringComparison.Ordinal);
        Assert.Contains("PRIMARY KEY (organization_id, member_id)", sql, StringComparison.Ordinal);
        Assert.Contains("ADD COLUMN IF NOT EXISTS waiting_since", sql, StringComparison.Ordinal);
        Assert.Contains("ADD COLUMN IF NOT EXISTS previous_assignee_member_ids", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE INDEX IF NOT EXISTS ix_omni_conversation_waiting", sql, StringComparison.Ordinal);
        Assert.Contains("USING GIN (assignee_member_ids)", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("body", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OmnichannelTagsQuickRepliesMigration_AddsForcedRlsTablesWithOrganizationFirstKeysAndStaysIdempotent()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(OmnichannelTagsQuickRepliesResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        foreach (string table in new[] { "omni_tag", "omni_conversation_tag", "omni_quick_reply_topic", "omni_quick_reply" })
        {
            Assert.Contains($"CREATE TABLE IF NOT EXISTS {table} (", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE {table} FORCE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
            Assert.Contains($"DROP POLICY IF EXISTS nx_{table}_org_isolation ON {table};", sql, StringComparison.Ordinal);
        }

        // Tags are a catalog plus a join table, never an array on the conversation row.
        Assert.Contains("PRIMARY KEY (organization_id, id)", sql, StringComparison.Ordinal);
        Assert.Contains("PRIMARY KEY (organization_id, conversation_id, tag_id)", sql, StringComparison.Ordinal);
        Assert.Contains("lower(nx_unaccent(name))", sql, StringComparison.Ordinal);
        Assert.Contains("ON omni_tag (organization_id, name_folded) WHERE NOT archived", sql, StringComparison.Ordinal);
        Assert.Contains("ON omni_conversation_tag (organization_id, tag_id)", sql, StringComparison.Ordinal);
        Assert.Contains("ON omni_quick_reply (organization_id, shortcut_folded) WHERE scope = 1", sql, StringComparison.Ordinal);
        Assert.Contains("ON omni_quick_reply (organization_id, owner_member_id, shortcut_folded) WHERE scope = 2", sql, StringComparison.Ordinal);
        Assert.Contains("(scope = 1 AND owner_member_id IS NULL) OR (scope = 2 AND owner_member_id IS NOT NULL)", sql, StringComparison.Ordinal);
        Assert.Contains("USING GIN (title_folded gin_trgm_ops)", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("ALTER TABLE omni_conversation ", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OmnichannelInboxQueryMigration_AddsContactProfileAndSearchColumnsIdempotentlyWithoutNewTables()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(OmnichannelInboxQueryResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        Assert.Contains("ADD COLUMN IF NOT EXISTS display_name_override text NULL", sql, StringComparison.Ordinal);
        Assert.Contains("ADD COLUMN IF NOT EXISTS provider_display_name text NOT NULL DEFAULT ''", sql, StringComparison.Ordinal);
        Assert.Contains("ADD COLUMN IF NOT EXISTS phone_source smallint NOT NULL DEFAULT 0", sql, StringComparison.Ordinal);
        Assert.Contains("regexp_replace(coalesce(phone, ''), '\\D', '', 'g')", sql, StringComparison.Ordinal);
        Assert.Contains("GENERATED ALWAYS AS (lower(nx_unaccent(body))) STORED", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE INDEX IF NOT EXISTS ix_omni_message_body_trgm", sql, StringComparison.Ordinal);
        Assert.Contains("USING gin (body_folded gin_trgm_ops)", sql, StringComparison.Ordinal);
        Assert.Contains("ON omni_contact (organization_id, phone_digits)", sql, StringComparison.Ordinal);
        Assert.Contains("ON omni_conversation (organization_id, last_message_at DESC, id DESC)", sql, StringComparison.Ordinal);

        // No new table, so forced RLS from 0002 is untouched; nothing destructive.
        Assert.DoesNotContain("CREATE TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DISABLE ROW LEVEL SECURITY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP COLUMN", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("pg_notify", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OmnichannelMediaMigration_RelaxesUploaderOnlyForOmniMedia_AddsAvatarHash_AndIsIdempotent()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(OmnichannelMediaResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        Assert.Contains("ALTER COLUMN uploader_id DROP NOT NULL", sql, StringComparison.Ordinal);
        Assert.Contains("CHECK (uploader_id IS NOT NULL OR purpose = 5)", sql, StringComparison.Ordinal);
        Assert.Contains("ADD COLUMN IF NOT EXISTS avatar_source_hash text NULL", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE INDEX IF NOT EXISTS ix_omni_message_attachment_object", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DISABLE ROW LEVEL SECURITY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP COLUMN", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("pg_notify", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OmnichannelMessageActionsMigration_AddsActionColumns_GuardsTargets_RelaysChanges_AndIsIdempotent()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(OmnichannelMessageActionsResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        Assert.Contains("ADD COLUMN IF NOT EXISTS provider_cli_message_id text NULL", sql, StringComparison.Ordinal);
        Assert.Contains("ADD COLUMN IF NOT EXISTS quoted_message_id       uuid NULL", sql, StringComparison.Ordinal);
        Assert.Contains("ADD COLUMN IF NOT EXISTS recalled_at             timestamptz NULL", sql, StringComparison.Ordinal);
        Assert.Contains("ADD COLUMN IF NOT EXISTS kind     smallint NOT NULL DEFAULT 1", sql, StringComparison.Ordinal);
        Assert.Contains("only outbound messages can be recalled", sql, StringComparison.Ordinal);
        Assert.Contains("internal notes cannot be queued for outbound delivery", sql, StringComparison.Ordinal);
        Assert.Contains("AFTER UPDATE OF delivery_state, recalled_at, customer_reaction, agent_reaction ON omni_message", sql, StringComparison.Ordinal);

        // No new table, so forced RLS from 0002 is untouched; nothing destructive; the relay payload stays ids-only (in 0004).
        Assert.DoesNotContain("CREATE TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DISABLE ROW LEVEL SECURITY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP COLUMN", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("pg_notify", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OmnichannelAccountManagerMigration_AddsNullableColumnForeignKeyIndexAndTriggers()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(OmnichannelAccountManagerResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = reader.ReadToEnd();

        Assert.Contains("manager_member_id uuid NULL", sql, StringComparison.Ordinal);
        Assert.Contains("fk_omni_channel_account_manager", sql, StringComparison.Ordinal);
        Assert.Contains("trg_omni_channel_account_notify", sql, StringComparison.Ordinal);
        Assert.Contains("manager_member_id ON omni_channel_account", sql, StringComparison.Ordinal);
        Assert.Contains("trg_member_disabled_clear_account_manager", sql, StringComparison.Ordinal);
        Assert.Contains("NEW.organization_id", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("SECURITY DEFINER", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DISABLE ROW LEVEL SECURITY", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OmnichannelInboundBackoffMigration_AddsNullableColumnsAndIndexesOnly()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(OmnichannelInboundBackoffResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string sql = string.Join(
            '\n',
            reader.ReadToEnd().Split('\n').Where(static line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)));

        Assert.Contains("next_attempt_at   timestamptz NULL", sql, StringComparison.Ordinal);
        Assert.Contains("dead_lettered_at timestamptz NULL", sql, StringComparison.Ordinal);
        Assert.Contains("ix_omni_inbound_event_claimable", sql, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "CREATE TABLE", "DISABLE ROW LEVEL SECURITY", "DROP TABLE", "DROP COLUMN", "pg_notify", "INSERT", "UPDATE omni_inbound_event" })
        {
            Assert.DoesNotContain(forbidden, sql, StringComparison.OrdinalIgnoreCase);
        }
    }
}
