// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Retention;
using Nx.Application.Retention;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.QuickReplies;
using Nx.Domain.Retention;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Retention;

/// <summary>The sweep of chat files that no message holds, and the writers that race it, under the RLS-bound runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresUnsentChatFileIntegrationTests : IAsyncLifetime
{
    private const short Committed = 2;
    private const short PendingDelete = 3;
    private const short Recalled = 4;

    // A deferred row trigger fires at commit, after every lock of the save.
    private const string AtCommitOfAReply = "AFTER INSERT ON omni_quick_reply DEFERRABLE INITIALLY DEFERRED FOR EACH ROW";

    private static readonly DateTimeOffset s_uploaded = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_due = s_uploaded.AddHours(25);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    /// <summary>The runtime role under the application name that <see cref="PauseWritersAsync"/> stops.</summary>
    private NpgsqlDataSource? _paused;

    public enum Writer
    {
        ChatMessage,
        OutboundMessage,
        QuickReply,
    }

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
        runtimeBuilder.ApplicationName = "paused-writer";
        _paused = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        if (_paused is not null)
        {
            await _paused.DisposeAsync().ConfigureAwait(false);
        }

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
    public async Task UnsentFile_IsQueuedAfter24Hours_NotBefore_AndNotWhenOlderThanTheWindow()
    {
        Seeded s = await this.SeedAsync("window").ConfigureAwait(true);
        Guid unsent = await this.SeedFileAsync(s).ConfigureAwait(true);
        Guid inRoom = await this.SeedFileAsync(s, room: s.Room).ConfigureAwait(true);
        Guid old = await this.SeedFileAsync(s, committedAt: s_uploaded.AddDays(-30)).ConfigureAwait(true);

        RetentionPassResult early = await this.PurgeAsync(s, s_uploaded.AddHours(24).AddSeconds(-1)).ConfigureAwait(true);
        RetentionPassResult due = await this.PurgeAsync(s, s_uploaded.AddHours(24).AddSeconds(1)).ConfigureAwait(true);

        Assert.Equal(0, early.ObjectsQueued);
        Assert.Equal(2, due.ObjectsQueued);
        Assert.Equal(2, due.ObjectsDeleted);
        await this.AssertCommittedAsync(s, [old]).ConfigureAwait(true);
        Assert.DoesNotContain(unsent, await this.ObjectsAsync(s).ConfigureAwait(true));
        Assert.DoesNotContain(inRoom, await this.ObjectsAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task FilesHeldByAMessage_AnOutboundMessageOrAQuickReply_AreNeverQueued()
    {
        Seeded s = await this.SeedAsync("held").ConfigureAwait(true);
        Guid inMessage = await this.SeedFileAsync(s, room: s.Room).ConfigureAwait(true);
        Guid inOutbound = await this.SeedFileAsync(s).ConfigureAwait(true);
        Guid inReply = await this.SeedFileAsync(s).ConfigureAwait(true);
        Guid secondOfReply = await this.SeedFileAsync(s).ConfigureAwait(true);
        Assert.True(await this.WriteAsync(Writer.ChatMessage, s, inMessage, _runtime!).ConfigureAwait(true));
        Assert.True(await this.WriteAsync(Writer.OutboundMessage, s, inOutbound, _runtime!).ConfigureAwait(true));
        _ = await this.SaveReplyAsync(s, "one", [inReply, secondOfReply]).ConfigureAwait(true);

        Assert.Equal(0, await this.SweepAsync(s).ConfigureAwait(true));

        await this.AssertCommittedAsync(s, [inMessage, inOutbound, inReply, secondOfReply]).ConfigureAwait(true);
    }

    [Fact]
    public async Task ForwardedCopyAndItsSource_AreIndependent_AndARecalledFileIsLeftToItsOwnPath()
    {
        Seeded s = await this.SeedAsync("copy").ConfigureAwait(true);
        Guid heldSource = await this.SeedFileAsync(s, room: s.Room).ConfigureAwait(true);
        Guid unsentCopy = await this.SeedFileAsync(s, room: s.Room, key: Key(s, heldSource)).ConfigureAwait(true);
        Guid unsentSource = await this.SeedFileAsync(s, room: s.Room).ConfigureAwait(true);
        Guid heldCopy = await this.SeedFileAsync(s, room: s.Room, key: Key(s, unsentSource)).ConfigureAwait(true);
        Guid recalled = await this.SeedFileAsync(s, room: s.Room).ConfigureAwait(true);
        Assert.True(await this.WriteAsync(Writer.ChatMessage, s, heldSource, _runtime!).ConfigureAwait(true));
        Assert.True(await this.WriteAsync(Writer.ChatMessage, s, heldCopy, _runtime!).ConfigureAwait(true));
        await this.ExecAsync($"UPDATE storage_object SET status = {Recalled} WHERE id = '{recalled}';").ConfigureAwait(true);

        Assert.Equal(2, await this.SweepAsync(s).ConfigureAwait(true));

        await this.AssertCommittedAsync(s, [heldSource, heldCopy]).ConfigureAwait(true);
        Assert.Equal(PendingDelete, await this.StatusAsync(unsentCopy).ConfigureAwait(true));
        Assert.Equal(PendingDelete, await this.StatusAsync(unsentSource).ConfigureAwait(true));
        Assert.Equal(Recalled, await this.StatusAsync(recalled).ConfigureAwait(true));
    }

    [Fact]
    public async Task LegalHoldOfTheOrganizationOrTheRoom_KeepsUnsentFiles()
    {
        Seeded held = await this.SeedAsync("whole-hold").ConfigureAwait(true);
        Seeded roomHeld = await this.SeedAsync("room-held").ConfigureAwait(true);
        Guid heldFile = await this.SeedFileAsync(held).ConfigureAwait(true);
        Guid roomFile = await this.SeedFileAsync(roomHeld, room: roomHeld.Room).ConfigureAwait(true);
        Guid roomlessFile = await this.SeedFileAsync(roomHeld).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{held.Organization.Value}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE room SET legal_hold = true WHERE organization_id = '{roomHeld.Organization.Value}';").ConfigureAwait(true);

        Assert.Equal(0, await this.SweepAsync(held).ConfigureAwait(true));
        Assert.Equal(1, await this.SweepAsync(roomHeld).ConfigureAwait(true));

        await this.AssertCommittedAsync(held, [heldFile]).ConfigureAwait(true);
        await this.AssertCommittedAsync(roomHeld, [roomFile]).ConfigureAwait(true);
        Assert.Equal(PendingDelete, await this.StatusAsync(roomlessFile).ConfigureAwait(true));
    }

    [Fact]
    public async Task SweepOfOneOrganization_LeavesAnotherUntouched()
    {
        Seeded a = await this.SeedAsync("sweep-a").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("sweep-b").ConfigureAwait(true);
        _ = await this.SeedFileAsync(a).ConfigureAwait(true);
        Guid other = await this.SeedFileAsync(b).ConfigureAwait(true);

        Assert.Equal(1, await this.SweepAsync(a).ConfigureAwait(true));

        await this.AssertCommittedAsync(a, []).ConfigureAwait(true);
        await this.AssertCommittedAsync(b, [other]).ConfigureAwait(true);
    }

    [Fact]
    public async Task MoreHeldFilesThanOneBatch_DoNotHideAnUnheldOne()
    {
        Seeded s = await this.SeedAsync("batch").ConfigureAwait(true);
        for (int i = 0; i < 5; i++)
        {
            Guid used = await this.SeedFileAsync(s, room: s.Room, committedAt: s_uploaded.AddMinutes(-10 + i)).ConfigureAwait(true);
            Assert.True(await this.WriteAsync(Writer.ChatMessage, s, used, _runtime!).ConfigureAwait(true));
        }

        Guid unsent = await this.SeedFileAsync(s).ConfigureAwait(true);

        Assert.Equal(1, await this.SweepAsync(s, limit: 2).ConfigureAwait(true));
        Assert.Equal(PendingDelete, await this.StatusAsync(unsent).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeletingAQuickReply_QueuesItsFiles_ExceptThoseSomethingElseHolds()
    {
        Seeded s = await this.SeedAsync("qr-delete").ConfigureAwait(true);
        Guid own = await this.SeedFileAsync(s).ConfigureAwait(true);
        Guid sent = await this.SeedFileAsync(s).ConfigureAwait(true);
        Guid shared = await this.SeedFileAsync(s).ConfigureAwait(true);
        QuickReplyRecord deleted = await this.SaveReplyAsync(s, "one", [own, sent, shared]).ConfigureAwait(true);
        _ = await this.SaveReplyAsync(s, "two", [shared]).ConfigureAwait(true);
        Assert.True(await this.WriteAsync(Writer.OutboundMessage, s, sent, _runtime!).ConfigureAwait(true));

        Assert.True(await new PostgresQuickReplyStore(_runtime!).DeleteAsync(s.Organization, deleted.Id).ConfigureAwait(true));

        Assert.Equal(PendingDelete, await this.StatusAsync(own).ConfigureAwait(true));
        await this.AssertCommittedAsync(s, [sent, shared]).ConfigureAwait(true);
    }

    [Fact]
    public async Task ReplacingOneFileOfAQuickReply_QueuesOnlyTheDroppedOne_UnlessSomethingElseHoldsIt()
    {
        Seeded s = await this.SeedAsync("qr-replace").ConfigureAwait(true);
        Guid kept = await this.SeedFileAsync(s).ConfigureAwait(true);
        Guid dropped = await this.SeedFileAsync(s).ConfigureAwait(true);
        Guid added = await this.SeedFileAsync(s).ConfigureAwait(true);
        Guid droppedButSent = await this.SeedFileAsync(s).ConfigureAwait(true);
        Guid droppedButShared = await this.SeedFileAsync(s).ConfigureAwait(true);
        QuickReplyRecord first = await this.SaveReplyAsync(s, "one", [kept, dropped]).ConfigureAwait(true);
        QuickReplyRecord second = await this.SaveReplyAsync(s, "two", [droppedButSent, droppedButShared]).ConfigureAwait(true);
        _ = await this.SaveReplyAsync(s, "three", [droppedButShared]).ConfigureAwait(true);
        Assert.True(await this.WriteAsync(Writer.OutboundMessage, s, droppedButSent, _runtime!).ConfigureAwait(true));

        _ = await this.SaveReplyAsync(s, "one", [kept, added], first.Id).ConfigureAwait(true);
        _ = await this.SaveReplyAsync(s, "two", [], second.Id).ConfigureAwait(true);

        Assert.Equal(PendingDelete, await this.StatusAsync(dropped).ConfigureAwait(true));
        await this.AssertCommittedAsync(s, [kept, added, droppedButSent, droppedButShared]).ConfigureAwait(true);
    }

    [Fact]
    public async Task DeletingAQuickReply_WaitsForAMessageThatIsStoringItsFile_AndKeepsTheFile()
    {
        Seeded s = await this.SeedAsync("qr-inflight").ConfigureAwait(true);
        Guid file = await this.SeedFileAsync(s).ConfigureAwait(true);
        QuickReplyRecord reply = await this.SaveReplyAsync(s, "one", [file]).ConfigureAwait(true);
        await this.PauseWritersAsync("BEFORE INSERT ON omni_message FOR EACH STATEMENT").ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task<bool> send = this.WriteAsync(Writer.OutboundMessage, s, file, _paused!);
            await this.WaitForLockWaitersAsync(1, send).ConfigureAwait(true);
            Task<bool> delete = new PostgresQuickReplyStore(_runtime!).DeleteAsync(s.Organization, reply.Id);
            await this.WaitForLockWaitersAsync(2, delete).ConfigureAwait(true);

            await OpenGateAsync(gate).ConfigureAwait(true);

            Assert.True(await send.ConfigureAwait(true));
            Assert.True(await delete.ConfigureAwait(true));
        }

        Assert.Equal(Committed, await this.StatusAsync(file).ConfigureAwait(true));
    }

    [Fact]
    public async Task EditingAQuickReplyToDropAFile_WaitsForAMessageThatIsStoringIt_AndKeepsTheFile()
    {
        Seeded s = await this.SeedAsync("qr-edit-drop").ConfigureAwait(true);
        Guid file = await this.SeedFileAsync(s).ConfigureAwait(true);
        QuickReplyRecord reply = await this.SaveReplyAsync(s, "one", [file]).ConfigureAwait(true);
        await this.PauseWritersAsync("BEFORE INSERT ON omni_message FOR EACH STATEMENT").ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task<bool> send = this.WriteAsync(Writer.OutboundMessage, s, file, _paused!);
            await this.WaitForLockWaitersAsync(1, send).ConfigureAwait(true);
            Task<QuickReplyRecord> edit = this.SaveReplyAsync(s, "one", [], reply.Id);
            await this.WaitForLockWaitersAsync(2, edit).ConfigureAwait(true);

            await OpenGateAsync(gate).ConfigureAwait(true);

            Assert.True(await send.ConfigureAwait(true));
            Assert.Empty((await edit.ConfigureAwait(true)).AttachmentObjectIds);
        }

        Assert.Equal(Committed, await this.StatusAsync(file).ConfigureAwait(true));
    }

    [Fact]
    public async Task EditingAQuickReplyToAddAFileBeingQueued_Waits_ThenChangesNothing()
    {
        Seeded s = await this.SeedAsync("qr-edit-add").ConfigureAwait(true);
        Guid file = await this.SeedFileAsync(s).ConfigureAwait(true);
        QuickReplyRecord reply = await this.SaveReplyAsync(s, "one", []).ConfigureAwait(true);

        NpgsqlConnection sweep = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (sweep.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await sweep.BeginTransactionAsync().ConfigureAwait(true);
            using NpgsqlCommand queue = new($"UPDATE storage_object SET status = {PendingDelete} WHERE id = '{file}';", sweep, transaction);
            _ = await queue.ExecuteNonQueryAsync().ConfigureAwait(true);

            Task<QuickReplyWriteResult> edit = new PostgresQuickReplyStore(_runtime!)
                .UpsertAsync(s.Organization, Reply("one", [file], reply.Id), new MemberId(s.Member), 500, 200, s_uploaded);
            await this.WaitForLockWaitersAsync(1, edit).ConfigureAwait(true);
            await transaction.CommitAsync().ConfigureAwait(true);

            Assert.Equal(QuickReplyWriteStatus.AttachmentUnavailable, (await edit.ConfigureAwait(true)).Status);
        }

        Assert.Equal(0L, await this.HoldersAsync(file).ConfigureAwait(true));
    }

    [Fact]
    public async Task ErasingAMembersQuickReplies_WaitsForAMessageThatIsStoringAFile_AndKeepsTheFile()
    {
        Seeded s = await this.SeedAsync("qr-erase").ConfigureAwait(true);
        Guid sent = await this.SeedFileAsync(s).ConfigureAwait(true);
        Guid own = await this.SeedFileAsync(s).ConfigureAwait(true);
        QuickReplyRecord personal = Reply("mine", [sent, own]) with { Scope = QuickReplyScope.Personal, OwnerMemberId = s.Member };
        QuickReplyWriteResult saved = await new PostgresQuickReplyStore(_runtime!)
            .UpsertAsync(s.Organization, personal, new MemberId(s.Member), 500, 200, s_uploaded)
            .ConfigureAwait(true);
        Assert.Equal(QuickReplyWriteStatus.Ok, saved.Status);
        await this.PauseWritersAsync("BEFORE INSERT ON omni_message FOR EACH STATEMENT").ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task<bool> send = this.WriteAsync(Writer.OutboundMessage, s, sent, _paused!);
            await this.WaitForLockWaitersAsync(1, send).ConfigureAwait(true);
            Task<int> erase = new PostgresDataSubjectErasureStore(_runtime!)
                .DeleteMemberQuickRepliesBatchAsync(s.Organization, new MemberId(s.Member), s_uploaded, 10);
            await this.WaitForLockWaitersAsync(2, erase).ConfigureAwait(true);

            await OpenGateAsync(gate).ConfigureAwait(true);

            Assert.True(await send.ConfigureAwait(true));
            Assert.Equal(1, await erase.ConfigureAwait(true));
        }

        Assert.Equal(Committed, await this.StatusAsync(sent).ConfigureAwait(true));
        Assert.Equal(PendingDelete, await this.StatusAsync(own).ConfigureAwait(true));
    }

    [Fact]
    public async Task SavingUnderTheShortcutOfAReplyBeingDeleted_WithItsFile_DoesNotDeadlock()
    {
        Seeded s = await this.SeedAsync("qr-shortcut").ConfigureAwait(true);
        Guid file = await this.SeedFileAsync(s).ConfigureAwait(true);
        QuickReplyRecord reply = await this.SaveReplyAsync(s, "one", [file]).ConfigureAwait(true);
        await this.PauseWritersAsync("AFTER DELETE ON omni_quick_reply FOR EACH STATEMENT").ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task<bool> delete = new PostgresQuickReplyStore(_paused!).DeleteAsync(s.Organization, reply.Id);
            await this.WaitForLockWaitersAsync(1, delete).ConfigureAwait(true);
            Task<bool> save = this.WriteAsync(Writer.QuickReply, s, file, _runtime!, shortcut: "one");
            await this.WaitForLockWaitersAsync(2, save).ConfigureAwait(true);

            await OpenGateAsync(gate).ConfigureAwait(true);

            // The delete queues the file before the save reads it.
            Assert.True(await delete.ConfigureAwait(true));
            Assert.False(await save.ConfigureAwait(true));
        }

        Assert.Equal(PendingDelete, await this.StatusAsync(file).ConfigureAwait(true));
    }

    [Fact]
    public async Task SweepPick_ReadsTheQuickReplyFilesOnce_EvenWhenTheyDoNotFitInHashMemory()
    {
        Seeded s = await this.SeedAsync("qr-plan").ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO omni_quick_reply (organization_id, id, scope, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, created_at, updated_at, updated_by)
            SELECT '{s.Organization.Value}', gen_random_uuid(), 1, 's' || i, 't', 'b', ARRAY[gen_random_uuid()], false, 0, now(), now(), '{s.Member}'
            FROM generate_series(1, 2000) AS i;
            ANALYZE omni_quick_reply;
            """).ConfigureAwait(true);

        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand memory = new("SET work_mem = '64kB';", conn);
            _ = await memory.ExecuteNonQueryAsync().ConfigureAwait(true);
            using NpgsqlCommand explain = new("EXPLAIN (FORMAT JSON) " + RetentionSql.LockUnsentChatAttachments.TrimEnd().TrimEnd(';'), conn);
            _ = explain.Parameters.AddWithValue(s.Organization.Value);
            _ = explain.Parameters.AddWithValue(s_uploaded.AddDays(-30));
            _ = explain.Parameters.AddWithValue(s_uploaded);
            _ = explain.Parameters.AddWithValue(10);
            using JsonDocument plan = JsonDocument.Parse((string)(await explain.ExecuteScalarAsync().ConfigureAwait(true))!);

            // A subplan runs again for every candidate file once its result is too large to hash.
            Assert.False(ReadInSubPlan(plan.RootElement[0].GetProperty("Plan"), "omni_quick_reply", false), plan.RootElement.GetRawText());
        }
    }

    [Fact]
    public async Task SweepPick_ReadsTheQuickReplyFilesOnce_WhenTheStatisticsExpectNone()
    {
        Seeded s = await this.SeedAsync("qr-stale").ConfigureAwait(true);
        string organization = $"'{s.Organization.Value}'";
        await this.ExecAsync(
            $"""
            ALTER TABLE omni_quick_reply SET (autovacuum_enabled = off);
            ANALYZE omni_quick_reply;
            INSERT INTO omni_quick_reply (organization_id, id, scope, shortcut, title, body, attachment_object_ids, send_immediately, sort_order, created_at, updated_at, updated_by)
            SELECT {organization}, gen_random_uuid(), 1, 's' || i, 't', 'b', ARRAY[gen_random_uuid()], false, 0, now(), now(), '{s.Member}'
            FROM generate_series(1, 2000) AS i;
            INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            SELECT {organization}, attachment_object_ids[1], '{s.Member}', 4, 'k/' || id, 'f.png', 'image/png', 5, 2, '2026-12-19T09:00:00Z', '2026-12-19T09:00:00Z'
            FROM omni_quick_reply LIMIT 500;
            ANALYZE storage_object;
            """).ConfigureAwait(true);

        await PostgresPlan.AssertReadOnceAsync(
            _admin!,
            RetentionSql.LockUnsentChatAttachments,
            "omni_quick_reply",
            s.Organization.Value,
            s_uploaded.AddDays(-30),
            s_uploaded.AddDays(1),
            500).ConfigureAwait(true);
    }

    private static bool ReadInSubPlan(JsonElement node, string relation, bool inSubPlan)
    {
        inSubPlan |= node.TryGetProperty("Parent Relationship", out JsonElement parent) && parent.GetString() == "SubPlan";
        if (inSubPlan && node.TryGetProperty("Relation Name", out JsonElement name) && name.GetString() == relation)
        {
            return true;
        }

        return node.TryGetProperty("Plans", out JsonElement plans)
            && plans.EnumerateArray().Any(child => ReadInSubPlan(child, relation, inSubPlan));
    }

    [Theory]
    [InlineData(Writer.ChatMessage)]
    [InlineData(Writer.OutboundMessage)]
    [InlineData(Writer.QuickReply)]
    public async Task SweepFirst_TheWriterWaits_ThenStoresNothing(Writer writer)
    {
        Seeded s = await this.SeedAsync("sweepfirst").ConfigureAwait(true);
        Guid file = await this.SeedFileAsync(s, room: writer == Writer.ChatMessage ? s.Room : null).ConfigureAwait(true);

        NpgsqlConnection sweep = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (sweep.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await sweep.BeginTransactionAsync().ConfigureAwait(true);
            using NpgsqlCommand queue = new($"UPDATE storage_object SET status = {PendingDelete} WHERE id = '{file}';", sweep, transaction);
            _ = await queue.ExecuteNonQueryAsync().ConfigureAwait(true);

            Task<bool> write = this.WriteAsync(writer, s, file, _runtime!);
            await this.WaitForLockWaitersAsync(1, write).ConfigureAwait(true);
            Assert.False(write.IsCompleted, "The writer finished without waiting for the lock.");
            await transaction.CommitAsync().ConfigureAwait(true);

            Assert.False(await write.ConfigureAwait(true));
        }

        Assert.Equal(0L, await this.HoldersAsync(file).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(Writer.ChatMessage, "message")]
    [InlineData(Writer.OutboundMessage, "omni_message")]
    [InlineData(Writer.QuickReply, "omni_quick_reply")]
    public async Task WriterNotYetCommitted_HoldsTheFile_SoTheSweepSkipsIt(Writer writer, string table)
    {
        Seeded s = await this.SeedAsync("inflight").ConfigureAwait(true);
        Guid file = await this.SeedFileAsync(s, room: writer == Writer.ChatMessage ? s.Room : null).ConfigureAwait(true);
        await this.PauseWritersAsync(writer == Writer.QuickReply ? AtCommitOfAReply : $"BEFORE INSERT ON {table} FOR EACH STATEMENT").ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task<bool> write = this.WriteAsync(writer, s, file, _paused!);
            await this.WaitForLockWaitersAsync(1, write).ConfigureAwait(true);

            int queued = await this.SweepAsync(s).ConfigureAwait(true);
            await OpenGateAsync(gate).ConfigureAwait(true);

            Assert.True(await write.ConfigureAwait(true));
            Assert.Equal(0, queued);
        }

        Assert.Equal(Committed, await this.StatusAsync(file).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(Writer.ChatMessage)]
    [InlineData(Writer.OutboundMessage)]
    [InlineData(Writer.QuickReply)]
    public async Task WriterCommittedWhileTheSweepWasReading_KeepsTheFile(Writer writer)
    {
        Seeded s = await this.SeedAsync("writerfirst").ConfigureAwait(true);
        Guid file = await this.SeedFileAsync(s, room: writer == Writer.ChatMessage ? s.Room : null).ConfigureAwait(true);

        // Stops the sweep's picking statement after it took its snapshot and before it locked a row.
        await this.ExecAsync(
            """
            CREATE FUNCTION test_pause_sweep() RETURNS boolean LANGUAGE plpgsql VOLATILE AS $f$
            BEGIN
                IF current_query() LIKE '%SKIP LOCKED%' THEN
                    PERFORM pg_advisory_xact_lock_shared(530);
                END IF;
                RETURN true;
            END
            $f$;
            CREATE POLICY test_pause_sweep ON storage_object AS RESTRICTIVE FOR SELECT TO nx_app USING (test_pause_sweep());
            """).ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task<int> sweep = this.SweepAsync(s);
            await this.WaitForLockWaitersAsync(1, sweep).ConfigureAwait(true);
            Assert.True(await this.WriteAsync(writer, s, file, _runtime!).ConfigureAwait(true));

            await OpenGateAsync(gate).ConfigureAwait(true);

            Assert.Equal(0, await sweep.ConfigureAwait(true));
        }

        Assert.Equal(Committed, await this.StatusAsync(file).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(Writer.ChatMessage, "room")]
    [InlineData(Writer.OutboundMessage, "omni_conversation")]
    public async Task RepeatOfASendThatWasStoredWhileItWaited_KeepsAnsweringAsStored(Writer writer, string parent)
    {
        Seeded s = await this.SeedAsync("repeat").ConfigureAwait(true);
        Guid file = await this.SeedFileAsync(s, room: writer == Writer.ChatMessage ? s.Room : null).ConfigureAwait(true);
        Guid clientMessageId = Guid.CreateVersion7();

        NpgsqlConnection first = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (first.ConfigureAwait(true))
        {
            // The first send, holding its room or conversation, stores the message; the file is recalled before the repeat reads it.
            NpgsqlTransaction transaction = await first.BeginTransactionAsync().ConfigureAwait(true);
            string parentId = writer == Writer.ChatMessage ? $"{s.Room}" : $"{s.Conversation}";
            using NpgsqlCommand hold = new($"SELECT 1 FROM {parent} WHERE id = '{parentId}' FOR UPDATE;", first, transaction);
            _ = await hold.ExecuteScalarAsync().ConfigureAwait(true);

            Task<bool> repeat = this.WriteAsync(writer, s, file, _runtime!, clientMessageId);
            await this.WaitForLockWaitersAsync(1, repeat).ConfigureAwait(true);

            using NpgsqlCommand store = new(
                writer == Writer.ChatMessage
                    ? $"INSERT INTO message (organization_id, id, room_id, seq, mod_seq, sender_id, client_msg_id, kind, body, created_at, attachment_object_id) VALUES ('{s.Organization.Value}', '{Guid.CreateVersion7()}', '{s.Room}', 100, 100, '{s.Member}', '{clientMessageId}', 0, 'x', now(), '{file}');"
                    : $"INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, client_message_id, sender_member_id, body, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, delivery_state, created_at) VALUES ('{s.Organization.Value}', '{s.Conversation}', 100, '{Guid.CreateVersion7()}', 2, '{clientMessageId}', '{s.Member}', 'x', '{file}', 'f.png', 'image/png', 5, 1, now());",
                first,
                transaction);
            _ = await store.ExecuteNonQueryAsync().ConfigureAwait(true);
            using NpgsqlCommand recall = new($"UPDATE storage_object SET status = {Recalled} WHERE id = '{file}';", first, transaction);
            _ = await recall.ExecuteNonQueryAsync().ConfigureAwait(true);
            await transaction.CommitAsync().ConfigureAwait(true);

            Assert.True(await repeat.ConfigureAwait(true));
        }

        Assert.Equal(1L, await this.HoldersAsync(file).ConfigureAwait(true));
    }

    private static string Key(Seeded s, Guid id) => $"{s.Organization.Value:N}/attachments/{id:N}";

    private static async Task OpenGateAsync(NpgsqlConnection gate)
    {
        using NpgsqlCommand open = new("SELECT pg_advisory_unlock(530);", gate);
        _ = await open.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<NpgsqlConnection> CloseGateAsync()
    {
        NpgsqlConnection gate = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        using NpgsqlCommand close = new("SELECT pg_advisory_lock(530);", gate);
        _ = await close.ExecuteNonQueryAsync().ConfigureAwait(false);
        return gate;
    }

    /// <summary>Stops a writer of <see cref="_paused"/> at the closed gate when the trigger of <paramref name="timing"/> fires.</summary>
    private Task PauseWritersAsync(string timing)
        => this.ExecAsync(
            $"""
            CREATE FUNCTION test_pause_writer() RETURNS trigger LANGUAGE plpgsql AS $f$
            BEGIN
                IF current_setting('application_name') = 'paused-writer' THEN
                    PERFORM pg_advisory_xact_lock_shared(530);
                END IF;
                RETURN NULL;
            END
            $f$;
            CREATE {(timing == AtCommitOfAReply ? "CONSTRAINT " : string.Empty)}TRIGGER test_pause_writer {timing} EXECUTE FUNCTION test_pause_writer();
            """);

    /// <summary>Stores the file through one of the three writers; <see langword="false"/> when it was refused as unavailable.</summary>
    private async Task<bool> WriteAsync(Writer writer, Seeded s, Guid file, NpgsqlDataSource source, Guid? clientMessageId = null, string shortcut = "write")
    {
        Guid clientId = clientMessageId ?? Guid.CreateVersion7();
        switch (writer)
        {
            case Writer.ChatMessage:
                ChatStoreAppendResult chat = await new PostgresRoomTimelineStore(source)
                    .AppendMessageAsync(
                        s.Organization,
                        new ChatStoreAppendRequest
                        {
                            RoomId = new RoomId(s.Room),
                            CandidateMessageId = MessageId.NewVersion7(),
                            SenderId = new MemberId(s.Member),
                            ClientMessageId = clientId,
                            Kind = MessageKind.User,
                            Body = "file",
                            NowUtc = s_uploaded,
                            AttachmentObjectId = new StorageObjectId(file),
                        })
                    .ConfigureAwait(false);
                Assert.Contains(chat.Status, new[] { ChatStoreAppendStatus.Appended, ChatStoreAppendStatus.Duplicate, ChatStoreAppendStatus.AttachmentUnavailable });
                return chat.Status != ChatStoreAppendStatus.AttachmentUnavailable;

            case Writer.OutboundMessage:
                AppendOutboundResult? outbound = await new PostgresOutboundMessageStore(source)
                    .AppendOutboundMessageAsync(
                        s.Organization,
                        s.Conversation,
                        clientId,
                        new MemberId(s.Member),
                        string.Empty,
                        new ChannelAttachment(file, "f.png", "image/png", 5),
                        null,
                        false,
                        [])
                    .ConfigureAwait(false);
                return !Assert.NotNull(outbound).AttachmentUnavailable;

            case Writer.QuickReply:
            default:
                QuickReplyWriteResult reply = await new PostgresQuickReplyStore(source)
                    .UpsertAsync(s.Organization, Reply(shortcut, [file]), new MemberId(s.Member), 500, 200, s_uploaded)
                    .ConfigureAwait(false);
                Assert.Contains(reply.Status, new[] { QuickReplyWriteStatus.Ok, QuickReplyWriteStatus.AttachmentUnavailable });
                return reply.Status == QuickReplyWriteStatus.Ok;
        }
    }

    private static QuickReplyRecord Reply(string shortcut, IReadOnlyList<Guid> files, Guid id = default)
        => new()
        {
            Id = id,
            Scope = QuickReplyScope.Organization,
            Shortcut = shortcut,
            Title = shortcut,
            Body = "body",
            AttachmentObjectIds = files,
        };

    private async Task<QuickReplyRecord> SaveReplyAsync(Seeded s, string shortcut, IReadOnlyList<Guid> files, Guid id = default)
    {
        QuickReplyWriteResult saved = await new PostgresQuickReplyStore(_runtime!)
            .UpsertAsync(s.Organization, Reply(shortcut, files, id), new MemberId(s.Member), 500, 200, s_uploaded)
            .ConfigureAwait(false);
        return Assert.IsType<QuickReplyRecord>(saved.QuickReply);
    }

    private Task<RetentionPassResult> PurgeAsync(Seeded s, DateTimeOffset now)
        => new RetentionPurgeService(
                new PostgresRetentionStore(_runtime!),
                new PostgresStorageObjectDeletionQueue(_runtime!),
                new FakeStoredObjectClient(),
                new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
                new FakeTimeProvider(now),
                RetentionFailureLogger.Instance)
            .PurgeOrganizationAsync(s.Organization, default);

    private Task<int> SweepAsync(Seeded s, int limit = 10)
        => new PostgresRetentionStore(_runtime!)
            .QueueUnheldFilesAsync(
                s.Organization,
                UnheldFileKind.ChatAttachment,
                s_due - RetentionPurgeService.UnsentChatAttachmentWindow,
                s_due - RetentionPurgeService.UnsentChatAttachmentGrace,
                s_due,
                limit,
                default)
            .WaitAsync(TimeSpan.FromSeconds(20));

    /// <summary>Waits until <paramref name="count"/> backends wait for a lock, or <paramref name="operation"/> ends.</summary>
    private async Task WaitForLockWaitersAsync(long count, Task operation)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!operation.IsCompleted
            && await this.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock';").ConfigureAwait(false) < count)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "The lock waiters did not appear.");
            await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
        }
    }

    private Task<long> HoldersAsync(Guid file)
        => this.ScalarAsync<long>(
            $"""
            SELECT (SELECT count(*) FROM message WHERE attachment_object_id = '{file}')
                 + (SELECT count(*) FROM omni_message WHERE attachment_object_id = '{file}')
                 + (SELECT count(*) FROM omni_quick_reply WHERE '{file}' = ANY(attachment_object_ids));
            """);

    private Task<short> StatusAsync(Guid file) => this.ScalarAsync<short>($"SELECT status FROM storage_object WHERE id = '{file}';");

    private Task<Guid[]> ObjectsAsync(Seeded s)
        => this.ScalarAsync<Guid[]>($"SELECT COALESCE(array_agg(id), '{{}}') FROM storage_object WHERE organization_id = '{s.Organization.Value}';");

    /// <summary>Asserts that the committed storage objects of the organization are exactly <paramref name="expected"/>.</summary>
    private async Task AssertCommittedAsync(Seeded s, IReadOnlyList<Guid> expected)
    {
        Guid[] committed = await this.ScalarAsync<Guid[]>($"SELECT COALESCE(array_agg(id), '{{}}') FROM storage_object WHERE organization_id = '{s.Organization.Value}' AND status = {Committed};").ConfigureAwait(false);
        Assert.Equal(expected.Order(), committed.Order());
    }

    private async Task<Seeded> SeedAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        Seeded s = new(organization, Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        Guid account = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        Guid tenant = organization.Value;
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{tenant}', '{slug}', 'Organization {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{tenant}', '{s.Member}', 'Member', 1, 2);
            INSERT INTO room (organization_id, id, kind, name, created_by) VALUES ('{tenant}', '{s.Room}', 2, 'room', '{s.Member}');
            INSERT INTO room_member (organization_id, room_id, member_id, role) VALUES ('{tenant}', '{s.Room}', '{s.Member}', 1);
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{tenant}', '{account}', 1, 'Zalo', 2, '{s.Member}');
            INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{tenant}', '{contact}', 'Placeholder');
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind) VALUES ('{tenant}', '{s.Conversation}', '{account}', '{contact}', 'thread', 1, 1);
            """).ConfigureAwait(false);
        return s;
    }

    private async Task<Guid> SeedFileAsync(Seeded s, Guid? room = null, DateTimeOffset? committedAt = null, string? key = null)
    {
        Guid id = Guid.CreateVersion7();
        string committed = (committedAt ?? s_uploaded).ToString("O", CultureInfo.InvariantCulture);
        string roomId = room is { } r ? $"'{r}'" : "NULL";
        await this.ExecAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{s.Organization.Value}', '{id}', '{s.Member}', {roomId}, 4, '{key ?? Key(s, id)}', 'f.png', 'image/png', 5, {Committed}, '{committed}', '{committed}');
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

    private sealed record Seeded(OrganizationId Organization, Guid Member, Guid Room, Guid Conversation);
}
