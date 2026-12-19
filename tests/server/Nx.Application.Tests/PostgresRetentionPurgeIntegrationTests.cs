// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Persistence.Retention;
using Nx.Application.Retention;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Retention purge against PostgreSQL under the RLS-bound runtime role (organization isolation, tombstones, audit append-only).</summary>
[Trait("Category", "Integration")]
public sealed class PostgresRetentionPurgeIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly FakeTimeProvider _time = new(s_now);
    private readonly FakeStoredObjectInspector _inspector = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);

        await this.ExecAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (_admin is not null)
        {
            await _admin.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task Migration_AppliedTwice_NoError()
    {
        await SqlMigrationRunner.MigrateAsync(_admin!).ConfigureAwait(true);
        await SqlMigrationRunner.MigrateAsync(_admin!).ConfigureAwait(true);
    }

    [Fact]
    public async Task ExpiredMessage_IsTombstoned_BodyAndAttachmentColumnsCleared_RowAndSeqKept()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("tomb").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
        Guid obj = await this.SeedObjectAsync(org, member).ConfigureAwait(true);
        Guid expired = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2), obj).ConfigureAwait(true);
        Guid fresh = await this.SeedMessageAsync(org, room, member, 2, s_now.AddMinutes(-30)).ConfigureAwait(true);
        Guid forever = await this.SeedMessageAsync(org, room, member, 3, null).ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO message_mention (organization_id, room_id, seq, member_id, created_at) VALUES ('{org.Value}', '{room}', 1, '{member}', now());").ConfigureAwait(true);
        await this.ExecAsync($"INSERT INTO message_mention (organization_id, room_id, seq, member_id, created_at) VALUES ('{org.Value}', '{room}', 2, '{member}', now());").ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(1, result.MessagesTombstoned);
        Assert.Equal(1, result.ObjectsQueued);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND id = '{expired}' AND seq = 1 AND mod_seq = 1 AND body IS NULL AND attachment_object_id IS NULL AND attachment_count = 0 AND attachment_file_name = '' AND attachment_content_type = '' AND attachment_size_bytes = 0 AND attachment_width = 0 AND attachment_height = 0;").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND id IN ('{fresh}', '{forever}') AND body IS NOT NULL;").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM message_mention WHERE organization_id = '{org.Value}' AND seq = 1;").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM message_mention WHERE organization_id = '{org.Value}' AND seq = 2;").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND id = '{expired}' AND search_tsv <> ''::tsvector;").ConfigureAwait(true));
    }

    [Fact]
    public async Task RetentionPurge_TombstonedMessages_LoseTheirReactions()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("rxn").ConfigureAwait(true);
        Guid second = await this.SeedMemberAsync(org, "Second").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member, allowNewMemberHistory: false, cleared: 2).ConfigureAwait(true);
        await this.AddRoomMemberAsync(org, room, second, cleared: 2).ConfigureAwait(true);
        Guid expired = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2)).ConfigureAwait(true);
        Guid cleared = await this.SeedMessageAsync(org, room, member, 2, null).ConfigureAwait(true);
        Guid kept = await this.SeedMessageAsync(org, room, member, 3, null).ConfigureAwait(true);
        foreach (Guid message in new[] { expired, cleared, kept })
        {
            await this.ExecAsync($"INSERT INTO message_reaction (organization_id, room_id, message_id, member_id, emoji, created_at) VALUES ('{org.Value}', '{room}', '{message}', '{second}', 'x', now());").ConfigureAwait(true);
        }

        _ = await this.Service(clearedHistory: true).PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM message_reaction WHERE organization_id = '{org.Value}' AND message_id IN ('{expired}', '{cleared}');").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM message_reaction WHERE organization_id = '{org.Value}' AND message_id = '{kept}';").ConfigureAwait(true));
        Assert.Equal(3L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ExpiredMessage_NotYetPastGrace_IsUntouched()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("grace").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddMinutes(-59)).ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(0, result.MessagesTombstoned);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND body IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task Pass_QueuesAndDeletesChatAttachment_RowRemovedOnlyAfterConfirmedDelete()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("queue").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
        Guid obj = await this.SeedObjectAsync(org, member).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2), obj).ConfigureAwait(true);

        _ = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        _ = Assert.Single(_inspector.DeletedKeys);
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{org.Value}' AND id = '{obj}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Tombstone_PhaseAOnly_ObjectIsPendingDelete_WithQueueColumns()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("phasea").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
        Guid obj = await this.SeedObjectAsync(org, member).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2), obj).ConfigureAwait(true);

        TombstoneBatchResult batch = await new PostgresRetentionStore(_runtime!)
            .TombstoneExpiredMessagesAsync(org, s_now.AddHours(-1), s_now, 100, default).ConfigureAwait(true);

        Assert.Equal(new TombstoneBatchResult(1, 1), batch);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{org.Value}' AND id = '{obj}' AND status = 3 AND purge_attempts = 0 AND purge_requested_at = '{Iso(s_now)}' AND purge_next_attempt_at = '{Iso(s_now)}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Tombstone_DoesNotQueueAttachmentStillReferencedByAnotherMessage()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("shared").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
        Guid obj = await this.SeedObjectAsync(org, member).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2), obj).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 2, null, obj).ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(1, result.MessagesTombstoned);
        Assert.Equal(0, result.ObjectsQueued);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{org.Value}' AND id = '{obj}' AND status = 2;").ConfigureAwait(true));
        Assert.Empty(_inspector.DeletedKeys);
    }

    [Fact]
    public async Task Tombstone_DoesNotQueueOmniMediaObject()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("omni").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
        Guid media = await this.SeedObjectAsync(org, member, purpose: 5).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2), media).ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(1, result.MessagesTombstoned);
        Assert.Equal(0, result.ObjectsQueued);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{org.Value}' AND id = '{media}' AND status = 2;").ConfigureAwait(true));
    }

    [Fact]
    public async Task ObjectDeletion_InspectorFails_KeepsRowQueued_WithBackoff()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("backoff").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
        Guid obj = await this.SeedObjectAsync(org, member).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2), obj).ConfigureAwait(true);
        _inspector.DeleteResult = false;

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsDeferred);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{org.Value}' AND id = '{obj}' AND status = 3 AND purge_attempts = 1 AND purge_next_attempt_at = '{Iso(s_now.AddMinutes(2))}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task SecondRun_IsNoOp_SameRowCounts()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("idem").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
        Guid obj = await this.SeedObjectAsync(org, member).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2), obj).ConfigureAwait(true);
        _ = await this.SeedAuditAsync(org, member, 1, s_now.AddDays(-800)).ConfigureAwait(true);
        RetentionPurgeService service = this.Service();

        RetentionPassResult first = await service.PurgeOrganizationAsync(org, default).ConfigureAwait(true);
        RetentionPassResult second = await service.PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(new RetentionPassResult(1, 1, 1, 0, 1, 0), first);
        Assert.Equal(default, second);
    }

    [Fact]
    public async Task LegalHoldRoom_MessagesAreNotTombstoned()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("roomhold").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member, legalHold: true).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2)).ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(0, result.MessagesTombstoned);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND body IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task LegalHoldOrganization_NothingIsPurged_AuditSignInAndObjectsIncluded()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("orghold").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
        Guid obj = await this.SeedObjectAsync(org, member).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2), obj).ConfigureAwait(true);
        _ = await this.SeedAuditAsync(org, member, 6, s_now.AddDays(-400)).ConfigureAwait(true);
        _ = await this.SeedAuditAsync(org, member, 1, s_now.AddDays(-800)).ConfigureAwait(true);
        _ = await this.SeedSessionAsync(org, member, s_now.AddDays(-400), revoked: true).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{org.Value}';").ConfigureAwait(true);

        // Even a direct call (bypassing the PurgeAll skip) loses nothing: every statement enforces the hold itself.
        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(default, result);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND body IS NOT NULL;").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM device_session WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{org.Value}' AND status = 2;").ConfigureAwait(true));

        await this.Service().PurgeAllAsync(default).ConfigureAwait(true);
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClearedHistory_AllMembersCleared_NoNewMemberHistory_IsPurged_WatermarkAdvanced()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("cleared").ConfigureAwait(true);
        Guid second = await this.SeedMemberAsync(org, "Second").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member, allowNewMemberHistory: false, cleared: 5).ConfigureAwait(true);
        await this.AddRoomMemberAsync(org, room, second, cleared: 5).ConfigureAwait(true);
        for (int seq = 1; seq <= 7; seq++)
        {
            _ = await this.SeedMessageAsync(org, room, member, seq, null).ConfigureAwait(true);
        }

        RetentionPassResult result = await this.Service(clearedHistory: true).PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(5, result.MessagesTombstoned);
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND body IS NOT NULL AND seq > 5;").ConfigureAwait(true));
        Assert.Equal(7L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
        Assert.Equal(5L, await this.ScalarAsync<long>($"SELECT purged_below_seq FROM room WHERE organization_id = '{org.Value}' AND id = '{room}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClearedHistory_OneMemberNotCleared_IsKept_AndOnlyMinimumIsPurged()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("min").ConfigureAwait(true);
        Guid second = await this.SeedMemberAsync(org, "Second").ConfigureAwait(true);
        Guid third = await this.SeedMemberAsync(org, "Third").ConfigureAwait(true);
        Guid keepRoom = await this.SeedRoomAsync(org, member, allowNewMemberHistory: false, cleared: 5).ConfigureAwait(true);
        await this.AddRoomMemberAsync(org, keepRoom, second, cleared: 0).ConfigureAwait(true);
        Guid partialRoom = await this.SeedRoomAsync(org, member, allowNewMemberHistory: false, cleared: 5).ConfigureAwait(true);
        await this.AddRoomMemberAsync(org, partialRoom, third, cleared: 3).ConfigureAwait(true);
        for (int seq = 1; seq <= 5; seq++)
        {
            _ = await this.SeedMessageAsync(org, keepRoom, member, seq, null).ConfigureAwait(true);
            _ = await this.SeedMessageAsync(org, partialRoom, member, seq, null).ConfigureAwait(true);
        }

        RetentionPassResult result = await this.Service(clearedHistory: true).PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(3, result.MessagesTombstoned);
        Assert.Equal(5L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND room_id = '{keepRoom}' AND body IS NOT NULL;").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND room_id = '{partialRoom}' AND body IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClearedHistory_LockedRow_IsSkipped_WatermarkDoesNotPassIt_AndIsPurgedOnceUnlocked()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("lock").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member, allowNewMemberHistory: false, cleared: 5).ConfigureAwait(true);
        Guid locked = Guid.Empty;
        for (int seq = 1; seq <= 5; seq++)
        {
            Guid id = await this.SeedMessageAsync(org, room, member, seq, null).ConfigureAwait(true);
            if (seq == 3)
            {
                locked = id;
            }
        }

        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await conn.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                using (NpgsqlCommand lockCmd = new($"SELECT 1 FROM message WHERE organization_id = '{org.Value}' AND id = '{locked}' FOR UPDATE;", conn, tx))
                {
                    _ = await lockCmd.ExecuteScalarAsync().ConfigureAwait(true);
                }

                RetentionPassResult during = await this.Service(clearedHistory: true).PurgeOrganizationAsync(org, default).ConfigureAwait(true);

                Assert.Equal(4, during.MessagesTombstoned);
                Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT purged_below_seq FROM room WHERE organization_id = '{org.Value}' AND id = '{room}';").ConfigureAwait(true));
                Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND id = '{locked}' AND body IS NOT NULL;").ConfigureAwait(true));
                await tx.RollbackAsync().ConfigureAwait(true);
            }
        }

        RetentionPassResult after = await this.Service(clearedHistory: true).PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(1, after.MessagesTombstoned);
        Assert.Equal(5L, await this.ScalarAsync<long>($"SELECT purged_below_seq FROM room WHERE organization_id = '{org.Value}' AND id = '{room}';").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND id = '{locked}' AND body IS NOT NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClearedHistory_AllowNewMemberHistory_IsKept()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("hist").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member, allowNewMemberHistory: true, cleared: 5).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, null).ConfigureAwait(true);

        RetentionPassResult result = await this.Service(clearedHistory: true).PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(0, result.MessagesTombstoned);
    }

    [Fact]
    public async Task ClearedHistory_DisabledByDefault_AndRerunScansNoRoomAfterWatermark()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("wm").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member, allowNewMemberHistory: false, cleared: 4).ConfigureAwait(true);
        for (int seq = 1; seq <= 4; seq++)
        {
            _ = await this.SeedMessageAsync(org, room, member, seq, null).ConfigureAwait(true);
        }

        RetentionPassResult off = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);
        Assert.Equal(0, off.MessagesTombstoned);

        PostgresRetentionStore store = new(_runtime!);
        _ = Assert.Single(await store.ListClearedHistoryRoomsAsync(org, 10, default).ConfigureAwait(true));
        _ = await this.Service(clearedHistory: true).PurgeOrganizationAsync(org, default).ConfigureAwait(true);
        Assert.Empty(await store.ListClearedHistoryRoomsAsync(org, 10, default).ConfigureAwait(true));
    }

    [Fact]
    public async Task AuditLog_SignInOlderThan365_Deleted_OtherActionOlderThan365_Kept_OlderThan730_Deleted()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("audit").ConfigureAwait(true);
        Guid oldSignIn = await this.SeedAuditAsync(org, member, 6, s_now.AddDays(-366)).ConfigureAwait(true);
        Guid newSignIn = await this.SeedAuditAsync(org, member, 6, s_now.AddDays(-364)).ConfigureAwait(true);
        Guid oldOther = await this.SeedAuditAsync(org, member, 1, s_now.AddDays(-400)).ConfigureAwait(true);
        Guid veryOldOther = await this.SeedAuditAsync(org, member, 1, s_now.AddDays(-731)).ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(2, result.AuditRowsDeleted);
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{org.Value}' AND id IN ('{oldSignIn}', '{veryOldOther}');").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{org.Value}' AND id IN ('{newSignIn}', '{oldOther}');").ConfigureAwait(true));
    }

    [Fact]
    public async Task AuditLogDelete_ByRuntimeRole_DirectDeleteStatement_Fails42501()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("append").ConfigureAwait(true);
        _ = await this.SeedAuditAsync(org, member, 1, s_now.AddDays(-800)).ConfigureAwait(true);

        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            NpgsqlConnection conn = await _runtime!.OpenConnectionAsync().ConfigureAwait(false);
            await using (conn.ConfigureAwait(false))
            {
                NpgsqlTransaction tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
                await using (tx.ConfigureAwait(false))
                {
                    using NpgsqlCommand pin = new($"SELECT set_config('nx.organization_id', '{org.Value}', true);", conn, tx);
                    _ = await pin.ExecuteNonQueryAsync().ConfigureAwait(false);
                    using NpgsqlCommand del = new($"DELETE FROM audit_log WHERE organization_id = '{org.Value}';", conn, tx);
                    _ = await del.ExecuteNonQueryAsync().ConfigureAwait(false);
                }
            }
        }).ConfigureAwait(true);

        Assert.Equal("42501", ex.SqlState);
    }

    [Fact]
    public async Task PurgeAuditLogFunction_WithMismatchedOrganization_Raises()
    {
        (OrganizationId orgA, Guid memberA) = await this.SeedOrgAsync("fn-a").ConfigureAwait(true);
        (OrganizationId orgB, Guid memberB) = await this.SeedOrgAsync("fn-b").ConfigureAwait(true);
        _ = await this.SeedAuditAsync(orgB, memberB, 1, s_now.AddDays(-800)).ConfigureAwait(true);
        _ = memberA;

        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            NpgsqlConnection conn = await _runtime!.OpenConnectionAsync().ConfigureAwait(false);
            await using (conn.ConfigureAwait(false))
            {
                NpgsqlTransaction tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
                await using (tx.ConfigureAwait(false))
                {
                    using NpgsqlCommand pin = new($"SELECT set_config('nx.organization_id', '{orgA.Value}', true);", conn, tx);
                    _ = await pin.ExecuteNonQueryAsync().ConfigureAwait(false);
                    using NpgsqlCommand call = new($"SELECT nx_purge_audit_log('{orgB.Value}'::uuid, now(), now(), 100);", conn, tx);
                    _ = await call.ExecuteScalarAsync().ConfigureAwait(false);
                }
            }
        }).ConfigureAwait(true);

        Assert.Equal("42501", ex.SqlState);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{orgB.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task DeviceSessions_RevokedOrExpiredBeforeCutoff_Deleted_LookupRowsCascade_ActiveSessionKept()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("sessions").ConfigureAwait(true);
        Guid revoked = await this.SeedSessionAsync(org, member, s_now.AddDays(-400), revoked: true).ConfigureAwait(true);
        Guid expired = await this.SeedSessionAsync(org, member, s_now.AddDays(-400), revoked: false).ConfigureAwait(true);
        Guid active = await this.SeedSessionAsync(org, member, s_now.AddDays(30), revoked: false).ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(org, default).ConfigureAwait(true);

        Assert.Equal(2, result.DeviceSessionsDeleted);
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM device_session WHERE organization_id = '{org.Value}' AND id IN ('{revoked}', '{expired}');").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM device_session_token_lookup WHERE organization_id = '{org.Value}' AND session_id IN ('{revoked}', '{expired}');").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM device_session_token_lookup WHERE organization_id = '{org.Value}' AND session_id = '{active}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task CrossOrganization_PurgeOfOrgA_NeverTouchesOrgBRows()
    {
        (OrganizationId orgA, Guid memberA) = await this.SeedOrgAsync("x-a").ConfigureAwait(true);
        (OrganizationId orgB, Guid memberB) = await this.SeedOrgAsync("x-b").ConfigureAwait(true);
        foreach ((OrganizationId org, Guid member) in new[] { (orgA, memberA), (orgB, memberB) })
        {
            Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
            Guid obj = await this.SeedObjectAsync(org, member).ConfigureAwait(true);
            _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2), obj).ConfigureAwait(true);
            _ = await this.SeedAuditAsync(org, member, 6, s_now.AddDays(-400)).ConfigureAwait(true);
            _ = await this.SeedSessionAsync(org, member, s_now.AddDays(-400), revoked: true).ConfigureAwait(true);
        }

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(orgA, default).ConfigureAwait(true);

        Assert.Equal(new RetentionPassResult(1, 1, 1, 0, 1, 1), result);
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{orgB.Value}' AND body IS NOT NULL;").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{orgB.Value}' AND status = 2;").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM audit_log WHERE organization_id = '{orgB.Value}';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM device_session WHERE organization_id = '{orgB.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task MissingTenantContext_FailsClosed()
    {
        (OrganizationId org, Guid member) = await this.SeedOrgAsync("closed").ConfigureAwait(true);
        Guid room = await this.SeedRoomAsync(org, member).ConfigureAwait(true);
        _ = await this.SeedMessageAsync(org, room, member, 1, s_now.AddHours(-2)).ConfigureAwait(true);
        _ = await this.SeedSessionAsync(org, member, s_now.AddDays(-400), revoked: true).ConfigureAwait(true);

        // Run each statement WITHOUT pinning nx.organization_id, as the runtime role: RLS must yield zero rows or fail closed.
        foreach (string sql in new[]
        {
            $"UPDATE message SET body = NULL WHERE organization_id = '{org.Value}';",
            $"DELETE FROM device_session WHERE organization_id = '{org.Value}';",
            $"UPDATE storage_object SET status = 3 WHERE organization_id = '{org.Value}';",
        })
        {
            NpgsqlConnection conn = await _runtime!.OpenConnectionAsync().ConfigureAwait(true);
            await using (conn.ConfigureAwait(true))
            {
                using NpgsqlCommand cmd = new(sql, conn);
                try
                {
                    Assert.Equal(0, await cmd.ExecuteNonQueryAsync().ConfigureAwait(true));
                }
                catch (PostgresException)
                {
                    // Failing closed is equally acceptable.
                }
            }
        }

        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM message WHERE organization_id = '{org.Value}' AND body IS NOT NULL;").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM device_session WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
    }

    private static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss+00", CultureInfo.InvariantCulture);

    private RetentionPurgeService Service(bool clearedHistory = false)
        => new(
            new PostgresRetentionStore(_runtime!),
            new PostgresStorageObjectStore(_runtime!),
            _inspector,
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults with { PurgeClearedHistory = clearedHistory }),
            _time,
            NullLogger.Instance);

    private async Task<(OrganizationId Org, Guid Member)> SeedOrgAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);").ConfigureAwait(false);
        return (org, await this.SeedMemberAsync(org, "Member").ConfigureAwait(false));
    }

    private async Task<Guid> SeedMemberAsync(OrganizationId org, string name)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{org.Value}', '{id}', '{name}', 1, 1);").ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> SeedRoomAsync(OrganizationId org, Guid member, bool legalHold = false, bool allowNewMemberHistory = true, long cleared = 0)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO room (organization_id, id, kind, name, allow_new_member_history, legal_hold, created_by)
            VALUES ('{org.Value}', '{id}', 2, 'room', {(allowNewMemberHistory ? "true" : "false")}, {(legalHold ? "true" : "false")}, '{member}');
            """).ConfigureAwait(false);
        await this.AddRoomMemberAsync(org, id, member, cleared).ConfigureAwait(false);
        return id;
    }

    private Task AddRoomMemberAsync(OrganizationId org, Guid room, Guid member, long cleared)
        => this.ExecAsync($"INSERT INTO room_member (organization_id, room_id, member_id, cleared_before_seq) VALUES ('{org.Value}', '{room}', '{member}', {cleared});");

    private async Task<Guid> SeedObjectAsync(OrganizationId org, Guid member, short purpose = 4)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{org.Value}', '{id}', '{member}', {purpose}, '{org.Value:N}/attachments/{id:N}', 'f.bin', 'application/octet-stream', 5, 2, now(), now());
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> SeedMessageAsync(OrganizationId org, Guid room, Guid member, long seq, DateTimeOffset? expiresAt, Guid? attachment = null)
    {
        Guid id = Guid.CreateVersion7();
        string expires = expiresAt is { } e ? $"'{Iso(e)}'" : "NULL";
        string attach = attachment is { } a ? $"'{a}'" : "NULL";
        string count = attachment is null ? "0" : "1";
        await this.ExecAsync(
            $"""
            INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, kind, body, attachment_count, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, attachment_width, attachment_height, expires_at)
            VALUES ('{org.Value}', '{id}', '{room}', {seq}, {seq}, '{member}', 0, 'hello {seq}', {count}, {attach}, 'f.bin', 'application/octet-stream', 5, 1, 1, {expires});
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> SeedAuditAsync(OrganizationId org, Guid member, short action, DateTimeOffset createdAt)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO audit_log (organization_id, id, actor_member_id, action, created_at) VALUES ('{org.Value}', '{id}', '{member}', {action}, '{Iso(createdAt)}');").ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> SeedSessionAsync(OrganizationId org, Guid member, DateTimeOffset absoluteExpiresAt, bool revoked)
    {
        Guid id = Guid.CreateVersion7();
        string revokedAt = revoked ? $"'{Iso(s_now.AddDays(-390))}'" : "NULL";
        await this.ExecAsync(
            $"""
            INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash, idle_expires_at, absolute_expires_at, revoked_at)
            VALUES ('{org.Value}', '{id}', '{member}', '{Guid.CreateVersion7()}', 'dev', decode('{Guid.NewGuid():N}', 'hex'), '{Iso(absoluteExpiresAt)}', '{Iso(absoluteExpiresAt)}', {revokedAt});
            INSERT INTO device_session_token_lookup (token_hash, organization_id, session_id)
            SELECT token_hash, organization_id, id FROM device_session WHERE organization_id = '{org.Value}' AND id = '{id}';
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
