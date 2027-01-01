// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Nx.Infrastructure.Migrations;
using Xunit;

namespace Nx.Application.Tests.Persistence.Migrations;

public sealed class BaselineSchemaMigrationTests
{
    private const string BaselineResourceName = "Nx.Infrastructure.Migrations.Scripts.0001_baseline.sql";

    // Tables that are protected by forced row-level security keyed on nx.organization_id.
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
        "push_device",
        "omni_channel_account",
        "omni_contact",
        "omni_channel_identity",
        "omni_conversation",
        "omni_message",
        "omni_inbound_event",
        "omni_outbound_job",
        "omni_connector_command",
        "omni_conversation_read",
        "omni_routing_settings",
        "omni_routing_agent",
        "omni_routing_cycle",
        "omni_agent_status",
        "omni_tag",
        "omni_conversation_tag",
        "omni_quick_reply",
    ];

    // Global pre-auth / registry tables created without forced RLS.
    private static readonly string[] s_globalTables =
    [
        "organization",
        "device_session_token_lookup",
        "omni_channel_account_registry",
    ];

    [Fact]
    public void EmbeddedMigrations_ExactlyTheKnownSet_ArePresent()
    {
        string[] sqlResources =
        [
            .. typeof(SqlMigrationRunner).Assembly.GetManifestResourceNames()
                .Where(static name => name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .OrderBy(static name => name, StringComparer.Ordinal),
        ];

        Assert.Equal([BaselineResourceName, "Nx.Infrastructure.Migrations.Scripts.0002_registry_external_account_uid.sql", "Nx.Infrastructure.Migrations.Scripts.0003_inbound_event_payload_redaction_index.sql", "Nx.Infrastructure.Migrations.Scripts.0004_member_privacy_ack.sql", "Nx.Infrastructure.Migrations.Scripts.0005_retention_purge.sql", "Nx.Infrastructure.Migrations.Scripts.0006_omni_contact_merge_log.sql", "Nx.Infrastructure.Migrations.Scripts.0007_org_unit_auto_groups.sql", "Nx.Infrastructure.Migrations.Scripts.0008_data_subject_requests.sql", "Nx.Infrastructure.Migrations.Scripts.0009_message_reaction.sql", "Nx.Infrastructure.Migrations.Scripts.0011_organization_chat_receipts.sql", "Nx.Infrastructure.Migrations.Scripts.0012_storage_object_recalled_index.sql", "Nx.Infrastructure.Migrations.Scripts.0016_rename_org_to_organization.sql", "Nx.Infrastructure.Migrations.Scripts.0017_outbound_job_part.sql", "Nx.Infrastructure.Migrations.Scripts.0018_drop_quick_reply_topic.sql",
            "Nx.Infrastructure.Migrations.Scripts.0019_retire_outbound_recall_job_kind.sql",
            "Nx.Infrastructure.Migrations.Scripts.0020_drop_push_device_last_success_at.sql",
            "Nx.Infrastructure.Migrations.Scripts.0021_room_sharing_blocked.sql", "Nx.Infrastructure.Migrations.Scripts.0022_message_hidden.sql", "Nx.Infrastructure.Migrations.Scripts.0023_storage_object_key_index.sql",
            "Nx.Infrastructure.Migrations.Scripts.0024_conversation_kind_and_group_sender.sql",
            "Nx.Infrastructure.Migrations.Scripts.0025_group_sender_data_subject_requests.sql",
            "Nx.Infrastructure.Migrations.Scripts.0026_channel_friend_request.sql",
            "Nx.Infrastructure.Migrations.Scripts.0027_conversation_markers.sql",
            "Nx.Infrastructure.Migrations.Scripts.0028_channel_friend_request_undo.sql", "Nx.Infrastructure.Migrations.Scripts.0029_outbound_message_mention.sql",
            "Nx.Infrastructure.Migrations.Scripts.0030_push_notify_per_statement.sql",
            "Nx.Infrastructure.Migrations.Scripts.0031_chat_read_indexes.sql",
            "Nx.Infrastructure.Migrations.Scripts.0032_inbox_list_index.sql",
            "Nx.Infrastructure.Migrations.Scripts.0033_omni_message_change_cursor.sql",
            "Nx.Infrastructure.Migrations.Scripts.0034_omni_message_delivery_failure.sql",
            "Nx.Infrastructure.Migrations.Scripts.0035_organization_role_revision.sql",
            "Nx.Infrastructure.Migrations.Scripts.0036_egress_proxy.sql", "Nx.Infrastructure.Migrations.Scripts.0037_organization_sign_in_rules.sql",
            "Nx.Infrastructure.Migrations.Scripts.0038_care_figures.sql",
            "Nx.Infrastructure.Migrations.Scripts.0039_room_closed.sql",
            "Nx.Infrastructure.Migrations.Scripts.0040_organization_storage_limit.sql",
            "Nx.Infrastructure.Migrations.Scripts.0041_organization_logo.sql",
            "Nx.Infrastructure.Migrations.Scripts.0042_announcement.sql",
            "Nx.Infrastructure.Migrations.Scripts.0043_unused_profile_pictures.sql",
            "Nx.Infrastructure.Migrations.Scripts.0044_message_attachment_index.sql",
            "Nx.Infrastructure.Migrations.Scripts.0045_unsent_chat_files.sql",
            "Nx.Infrastructure.Migrations.Scripts.0046_unheld_customer_media.sql",
            "Nx.Infrastructure.Migrations.Scripts.0047_customer_push.sql",
            "Nx.Infrastructure.Migrations.Scripts.0048_reminder_due.sql",
            "Nx.Infrastructure.Migrations.Scripts.0049_poll.sql", "Nx.Infrastructure.Migrations.Scripts.0050_channel_account_health.sql",
            "Nx.Infrastructure.Migrations.Scripts.0051_message_search_text.sql", "Nx.Infrastructure.Migrations.Scripts.0052_local_data_key_share.sql", "Nx.Infrastructure.Migrations.Scripts.0053_room_cleared_for_all.sql", "Nx.Infrastructure.Migrations.Scripts.0054_unused_indexes_media_notice.sql", "Nx.Infrastructure.Migrations.Scripts.0055_deals.sql", "Nx.Infrastructure.Migrations.Scripts.0056_follow_ups.sql", "Nx.Infrastructure.Migrations.Scripts.0057_conversation_contact_index.sql", "Nx.Infrastructure.Migrations.Scripts.0058_contact_export_requests.sql", "Nx.Infrastructure.Migrations.Scripts.0059_customer_book.sql", "Nx.Infrastructure.Migrations.Scripts.0060_care_without_conversation.sql", "Nx.Infrastructure.Migrations.Scripts.0061_deal_pipelines.sql", "Nx.Infrastructure.Migrations.Scripts.0062_staff_records.sql", "Nx.Infrastructure.Migrations.Scripts.0063_staff_record_files.sql", "Nx.Infrastructure.Migrations.Scripts.0064_staff_record_email.sql", "Nx.Infrastructure.Migrations.Scripts.0065_staff_record_reminders.sql", "Nx.Infrastructure.Migrations.Scripts.0066_omni_poll.sql", "Nx.Infrastructure.Migrations.Scripts.0067_omni_poll_action.sql", "Nx.Infrastructure.Migrations.Scripts.0068_omni_friend_invite.sql", "Nx.Infrastructure.Migrations.Scripts.0069_message_file_removal.sql", "Nx.Infrastructure.Migrations.Scripts.0070_file_library_indexes.sql", "Nx.Infrastructure.Migrations.Scripts.0071_customer_file_removal.sql", "Nx.Infrastructure.Migrations.Scripts.0072_device_session_member_index.sql", "Nx.Infrastructure.Migrations.Scripts.0073_personal_data_read_indexes.sql"], sqlResources);
    }

    // The runner applies scripts in name order, so two scripts of one number would have an order nobody chose.
    [Fact]
    public void EmbeddedMigrations_HaveUniqueNumbersAndLowerCaseNames()
    {
        const string ScriptResourcePrefix = "Nx.Infrastructure.Migrations.Scripts.";
        string[] names =
        [
            .. typeof(SqlMigrationRunner).Assembly.GetManifestResourceNames()
                .Where(static name => name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .Select(static name => name[ScriptResourcePrefix.Length..]),
        ];

        Assert.NotEmpty(names);
        Assert.All(names, static name => Assert.Matches("^[0-9]{4}_[a-z0-9]+(_[a-z0-9]+)*\\.sql$", name));
        Assert.Empty(names.GroupBy(static name => name[..4], StringComparer.Ordinal).Where(static g => g.Count() > 1).Select(static g => string.Join(" and ", g)));
    }

    [Fact]
    public void Baseline_EveryTable_IsCreatedIdempotentlyWithForcedRls()
    {
        string sql = ReadBaseline();

        foreach (string table in s_tenantTables)
        {
            Assert.Contains($"CREATE TABLE IF NOT EXISTS {table} (", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
            Assert.Contains($"ALTER TABLE {table} FORCE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
            Assert.Contains($"DROP POLICY IF EXISTS nx_{table}_org_isolation ON {table};", sql, StringComparison.Ordinal);
        }

        foreach (string table in s_globalTables)
        {
            Assert.Contains($"CREATE TABLE IF NOT EXISTS {table} (", sql, StringComparison.Ordinal);
            Assert.DoesNotContain($"ALTER TABLE {table} FORCE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Baseline_Text_IsSchemaOnly()
    {
        string sql = StripComments(ReadBaseline());

        foreach (string forbidden in new[] { "ADD COLUMN", "DROP TABLE", "DROP COLUMN", "DROP INDEX", "DISABLE ROW LEVEL SECURITY", "SECURITY DEFINER" })
        {
            Assert.DoesNotContain(forbidden, sql, StringComparison.OrdinalIgnoreCase);
        }

        // No statement-level DML: dollar-quoted bodies (trigger functions, DO blocks) are runtime code, not migration DML.
        foreach (string line in StripDollarBodies(sql).Split('\n'))
        {
            string trimmed = line.TrimStart();
            Assert.False(trimmed.StartsWith("INSERT INTO ", StringComparison.OrdinalIgnoreCase), line);
            Assert.False(trimmed.StartsWith("UPDATE ", StringComparison.OrdinalIgnoreCase), line);
            Assert.False(trimmed.StartsWith("DELETE FROM ", StringComparison.OrdinalIgnoreCase), line);
        }

        int addConstraintCount = 0;
        int index = 0;
        while ((index = sql.IndexOf("ADD CONSTRAINT", index, StringComparison.Ordinal)) >= 0)
        {
            addConstraintCount++;
            index += "ADD CONSTRAINT".Length;
        }

        Assert.Equal(1, addConstraintCount);
        Assert.Contains("ADD CONSTRAINT fk_omni_message_quoted", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Baseline_Notifications_CarryIdsOnly()
    {
        string sql = ReadBaseline();

        Assert.Contains("pg_notify('nx_push', NEW.organization_id::text || ':' || NEW.id::text)", sql, StringComparison.Ordinal);
        Assert.Contains("pg_notify('nx_omni_account', NEW.organization_id::text || ':' || NEW.id::text)", sql, StringComparison.Ordinal);
        Assert.Contains("pg_notify('nx_omni_inbound', NEW.organization_id::text || ':' || NEW.id::text)", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("NEW.body", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("display_name ||", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Baseline_FinalShapes_AreFolded()
    {
        string sql = ReadBaseline();

        Assert.Contains("only outbound messages can be recalled", sql, StringComparison.Ordinal);
        Assert.Contains("only inbound or outbound messages can be reacted to", sql, StringComparison.Ordinal);
        Assert.Contains("internal notes cannot be queued for outbound delivery", sql, StringComparison.Ordinal);
        Assert.Contains("AFTER UPDATE OF state, state_reason, display_name, manager_member_id ON omni_channel_account", sql, StringComparison.Ordinal);
        Assert.Contains("AFTER UPDATE OF delivery_state, recalled_at, customer_reaction, agent_reaction ON omni_message", sql, StringComparison.Ordinal);
        Assert.Contains("trg_member_disabled_clear_account_manager", sql, StringComparison.Ordinal);
        Assert.Contains("ix_omni_inbound_event_claimable", sql, StringComparison.Ordinal);
        Assert.Contains("uploader_id IS NOT NULL OR purpose = 5", sql, StringComparison.Ordinal);
        Assert.Contains("lower(nx_unaccent(name))", sql, StringComparison.Ordinal);
        Assert.Contains("(scope = 1 AND owner_member_id IS NULL) OR (scope = 2 AND owner_member_id IS NOT NULL)", sql, StringComparison.Ordinal);
        Assert.Contains("USING GIN (assignee_member_ids)", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("ix_omni_inbound_event_pending", sql, StringComparison.Ordinal);
    }

    private static string ReadBaseline()
    {
        Assembly infrastructureAssembly = typeof(SqlMigrationRunner).Assembly;
        using Stream? stream = infrastructureAssembly.GetManifestResourceStream(BaselineResourceName);
        Assert.NotNull(stream);

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string StripComments(string sql) =>
        string.Join(
            '\n',
            sql.Split('\n').Where(static line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)));

    private static string StripDollarBodies(string sql)
    {
        StringBuilder builder = new();
        int position = 0;
        while (position < sql.Length)
        {
            int open = sql.IndexOf("$$", position, StringComparison.Ordinal);
            if (open < 0)
            {
                _ = builder.Append(sql, position, sql.Length - position);
                break;
            }

            _ = builder.Append(sql, position, open - position);
            int close = sql.IndexOf("$$", open + 2, StringComparison.Ordinal);
            if (close < 0)
            {
                break;
            }

            position = close + 2;
        }

        return builder.ToString();
    }
}
