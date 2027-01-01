// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Persistence.Migrations;

/// <summary>History handling of <see cref="SqlMigrationRunner"/>: legacy histories are refused, the baseline is recorded once.</summary>
[Trait("Category", "Integration")]
public sealed class SqlMigrationRunnerHistoryIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new(empty: true);

    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Migrate_LegacyHistoryWithoutBaseline_ThrowsAndAppliesNothing()
    {
        await this.ExecAsync(
            """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version         text PRIMARY KEY,
                checksum        bytea NOT NULL,
                applied_at      timestamptz NOT NULL DEFAULT now()
            );
            INSERT INTO schema_migrations (version, checksum) VALUES ('0005_pre_baseline_script.sql', '\x00');
            """).ConfigureAwait(true);

        // Twice: the second call proves the advisory lock was released by the first refusal.
        _ = await Assert.ThrowsAsync<LegacyMigrationHistoryException>(() => SqlMigrationRunner.MigrateAsync(_dataSource!)).ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<LegacyMigrationHistoryException>(() => SqlMigrationRunner.MigrateAsync(_dataSource!)).ConfigureAwait(true);

        Assert.Equal(1L, await this.ScalarAsync("SELECT count(*) FROM schema_migrations").ConfigureAwait(true));
        Assert.Equal(
            0L,
            await this.ScalarAsync("SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename <> 'schema_migrations'").ConfigureAwait(true));
    }

    [Fact]
    public async Task Migrate_EmptyDatabase_RecordsEveryKnownMigrationInOrder()
    {
        await SqlMigrationRunner.MigrateAsync(_dataSource!).ConfigureAwait(true);
        await SqlMigrationRunner.MigrateAsync(_dataSource!).ConfigureAwait(true);

        Assert.Equal(["0001_baseline.sql", "0002_registry_external_account_uid.sql", "0003_inbound_event_payload_redaction_index.sql", "0004_member_privacy_ack.sql", "0005_retention_purge.sql", "0006_omni_contact_merge_log.sql", "0007_org_unit_auto_groups.sql", "0008_data_subject_requests.sql", "0009_message_reaction.sql", "0011_organization_chat_receipts.sql", "0012_storage_object_recalled_index.sql", "0016_rename_org_to_organization.sql", "0017_outbound_job_part.sql", "0018_drop_quick_reply_topic.sql",
            "0019_retire_outbound_recall_job_kind.sql",
            "0020_drop_push_device_last_success_at.sql",
            "0021_room_sharing_blocked.sql", "0022_message_hidden.sql", "0023_storage_object_key_index.sql",
            "0024_conversation_kind_and_group_sender.sql",
            "0025_group_sender_data_subject_requests.sql",
            "0026_channel_friend_request.sql",
            "0027_conversation_markers.sql",
            "0028_channel_friend_request_undo.sql", "0029_outbound_message_mention.sql", "0030_push_notify_per_statement.sql",
            "0031_chat_read_indexes.sql", "0032_inbox_list_index.sql", "0033_omni_message_change_cursor.sql", "0034_omni_message_delivery_failure.sql", "0035_organization_role_revision.sql", "0036_egress_proxy.sql", "0037_organization_sign_in_rules.sql", "0038_care_figures.sql", "0039_room_closed.sql", "0040_organization_storage_limit.sql", "0041_organization_logo.sql", "0042_announcement.sql", "0043_unused_profile_pictures.sql", "0044_message_attachment_index.sql", "0045_unsent_chat_files.sql", "0046_unheld_customer_media.sql", "0047_customer_push.sql", "0048_reminder_due.sql", "0049_poll.sql", "0050_channel_account_health.sql", "0051_message_search_text.sql", "0052_local_data_key_share.sql", "0053_room_cleared_for_all.sql", "0054_unused_indexes_media_notice.sql", "0055_deals.sql", "0056_follow_ups.sql", "0057_conversation_contact_index.sql", "0058_contact_export_requests.sql", "0059_customer_book.sql", "0060_care_without_conversation.sql", "0061_deal_pipelines.sql", "0062_staff_records.sql", "0063_staff_record_files.sql", "0064_staff_record_email.sql", "0065_staff_record_reminders.sql", "0066_omni_poll.sql", "0067_omni_poll_action.sql", "0068_omni_friend_invite.sql", "0069_message_file_removal.sql", "0070_file_library_indexes.sql", "0071_customer_file_removal.sql", "0072_device_session_member_index.sql", "0073_personal_data_read_indexes.sql"], await this.VersionsAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task Migrate_BaselineRecordedWithUnknownLaterVersion_Succeeds()
    {
        await SqlMigrationRunner.MigrateAsync(_dataSource!).ConfigureAwait(true);
        await this.ExecAsync("INSERT INTO schema_migrations (version, checksum) VALUES ('9999_future.sql', '\\x00');").ConfigureAwait(true);

        await SqlMigrationRunner.MigrateAsync(_dataSource!).ConfigureAwait(true);

        Assert.Contains("9999_future.sql", await this.VersionsAsync().ConfigureAwait(true));
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand cmd = _dataSource!.CreateCommand(sql);
        _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<long> ScalarAsync(string sql)
    {
        using NpgsqlCommand cmd = _dataSource!.CreateCommand(sql);
        object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return value is long count ? count : -1L;
    }

    private async Task<string[]> VersionsAsync()
    {
        List<string> versions = [];
        NpgsqlConnection conn = await _dataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new("SELECT version FROM schema_migrations ORDER BY version", conn);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    versions.Add(reader.GetString(0));
                }
            }
        }

        return [.. versions];
    }
}
