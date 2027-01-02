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
using Nx.Abstractions.Persistence.Retention;
using Nx.Application.Retention;
using Nx.Application.Tests.Fixtures;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Retention;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Retention;

/// <summary>The sweep of customer media that nothing holds, and the writers that race it, under the RLS-bound runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresUnheldCustomerMediaIntegrationTests : IAsyncLifetime
{
    private const short Committed = 2;
    private const short PendingDelete = 3;

    private static readonly DateTimeOffset s_copied = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_due = s_copied.AddHours(25);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    /// <summary>The runtime role under the application name that <see cref="PauseWritersAsync"/> stops.</summary>
    private NpgsqlDataSource? _paused;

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
    public async Task UnheldCopy_IsQueuedAfter24Hours_NotBefore_AndNotWhenOlderThanTheWindow()
    {
        Seeded s = await this.SeedAsync("window").ConfigureAwait(true);
        Guid unheld = await this.SeedMediaAsync(s).ConfigureAwait(true);
        Guid old = await this.SeedMediaAsync(s, committedAt: s_copied.AddDays(-30)).ConfigureAwait(true);

        RetentionPassResult early = await this.PurgeAsync(s, s_copied.AddHours(24).AddSeconds(-1)).ConfigureAwait(true);
        RetentionPassResult due = await this.PurgeAsync(s, s_copied.AddHours(24).AddSeconds(1)).ConfigureAwait(true);

        Assert.Equal(0, early.ObjectsQueued);
        Assert.Equal(1, due.ObjectsQueued);
        Assert.Equal(1, due.ObjectsDeleted);
        await this.AssertCommittedAsync(s, [old]).ConfigureAwait(true);
        Assert.DoesNotContain(unheld, await this.ObjectsAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task CopiesHeldByAMessage_AContactPictureOrAnUnprocessedEvent_AreNeverQueued()
    {
        Seeded s = await this.SeedAsync("held").ConfigureAwait(true);
        Guid inMessage = await this.SeedMediaAsync(s).ConfigureAwait(true);
        Guid picture = await this.SeedMediaAsync(s).ConfigureAwait(true);
        Guid waiting = await this.SeedMediaAsync(s).ConfigureAwait(true);
        Guid secondOfEvent = await this.SeedMediaAsync(s).ConfigureAwait(true);
        Guid dead = await this.SeedMediaAsync(s).ConfigureAwait(true);
        Guid processed = await this.SeedMediaAsync(s).ConfigureAwait(true);
        _ = await this.SeedMediaAsync(s).ConfigureAwait(true);

        await this.StoreInMessageAsync(s, inMessage).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET avatar_object_id = '{picture}' WHERE id = '{s.Contact}';").ConfigureAwait(true);
        await this.SeedEventAsync(s, "waiting", Payload(waiting, secondOfEvent)).ConfigureAwait(true);
        await this.SeedEventAsync(s, "dead", Payload(dead), deadLettered: true).ConfigureAwait(true);
        await this.SeedEventAsync(s, "processed", Payload(processed), processed: true).ConfigureAwait(true);

        RetentionPassResult pass = await this.PurgeAsync(s, s_due).ConfigureAwait(true);

        // The processed event no longer holds its copy, and the unheld one shows that the pass ran.
        Assert.Equal(2, pass.ObjectsQueued);
        await this.AssertCommittedAsync(s, [inMessage, picture, waiting, secondOfEvent, dead]).ConfigureAwait(true);
        Assert.DoesNotContain(processed, await this.ObjectsAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task CopyOfADeadLetteredEvent_IsQueuedOnlyAfterItsPayloadIsEmptied()
    {
        Seeded s = await this.SeedAsync("dead-emptied").ConfigureAwait(true);
        Guid copy = await this.SeedMediaAsync(s).ConfigureAwait(true);
        await this.SeedEventAsync(s, "dead", Payload(copy), deadLettered: true).ConfigureAwait(true);

        Assert.Equal(0, await this.SweepAsync(s).ConfigureAwait(true));
        await this.AssertCommittedAsync(s, [copy]).ConfigureAwait(true);

        Assert.Equal(1, await new PostgresInboundEventStore(_runtime!)
            .RedactDeadLetteredInboundPayloadsAsync(s.Organization, DateTimeOffset.UtcNow.AddDays(1), 10).ConfigureAwait(true));

        Assert.Equal(1, await this.SweepAsync(s).ConfigureAwait(true));
        await this.AssertCommittedAsync(s, []).ConfigureAwait(true);
    }

    [Fact]
    public async Task CopyOfADuplicateEventAndOfAnEcho_Go_WhileTheFirstOneStays()
    {
        Seeded s = await this.SeedAsync("duplicate").ConfigureAwait(true);
        Guid first = await this.SeedMediaAsync(s).ConfigureAwait(true);
        Guid ofDuplicate = await this.SeedMediaAsync(s).ConfigureAwait(true);
        Guid ofEcho = await this.SeedMediaAsync(s).ConfigureAwait(true);
        PostgresInboundEventStore events = new(_runtime!);

        Assert.True(await events.TryEnqueueInboundEventAsync(s.Organization, s.Account, "key", Payload(first)).ConfigureAwait(true));
        Assert.False(await events.TryEnqueueInboundEventAsync(s.Organization, s.Account, "key", Payload(ofDuplicate)).ConfigureAwait(true));
        await this.ApplyAsync(s, "key", first, _runtime!).ConfigureAwait(true);
        Assert.True(await events.TryEnqueueInboundEventAsync(s.Organization, s.Account, "echo", Payload(ofEcho)).ConfigureAwait(true));
        await this.ApplyAsync(s, "echo", ofEcho, _runtime!).ConfigureAwait(true);

        RetentionPassResult pass = await this.PurgeAsync(s, s_due).ConfigureAwait(true);

        Assert.Equal(2, pass.ObjectsQueued);
        await this.AssertCommittedAsync(s, [first]).ConfigureAwait(true);
    }

    [Fact]
    public async Task OrganizationUnderLegalHold_KeepsItsCopies_AndAnotherOrganizationIsUntouched()
    {
        Seeded a = await this.SeedAsync("held-a").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("free-b").ConfigureAwait(true);
        Guid ofA = await this.SeedMediaAsync(a).ConfigureAwait(true);
        Guid ofB = await this.SeedMediaAsync(b).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{a.Organization.Value}';").ConfigureAwait(true);

        Assert.Equal(0, await this.SweepAsync(a).ConfigureAwait(true));
        await this.AssertCommittedAsync(a, [ofA]).ConfigureAwait(true);
        await this.AssertCommittedAsync(b, [ofB]).ConfigureAwait(true);

        await this.ExecAsync($"UPDATE organization SET legal_hold = false WHERE id = '{a.Organization.Value}';").ConfigureAwait(true);

        Assert.Equal(1, await this.SweepAsync(a).ConfigureAwait(true));
        await this.AssertCommittedAsync(a, []).ConfigureAwait(true);
        await this.AssertCommittedAsync(b, [ofB]).ConfigureAwait(true);
    }

    [Fact]
    public async Task HeldCopiesBeyondOneBatch_DoNotHideAnUnheldOne()
    {
        Seeded s = await this.SeedAsync("batch").ConfigureAwait(true);
        List<Guid> held = [];
        for (int i = 0; i < 5; i++)
        {
            Guid id = await this.SeedMediaAsync(s, committedAt: s_copied.AddMinutes(-10 + i)).ConfigureAwait(true);
            await this.SeedEventAsync(s, $"held{i}", Payload(id)).ConfigureAwait(true);
            held.Add(id);
        }

        _ = await this.SeedMediaAsync(s).ConfigureAwait(true);

        Assert.Equal(1, await this.SweepAsync(s, limit: 2).ConfigureAwait(true));
        await this.AssertCommittedAsync(s, held).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("""{{"attachments":{{"objectId":"{0}"}}}}""")]
    [InlineData("""{{"attachments":[[{{"objectId":"{0}"}}]]}}""")]
    [InlineData("""[{{"attachments":[{{"objectId":"{0}"}}]}}]""")]
    [InlineData("""{{"attachments":[7,null,"x",{{"objectId":5}},{{"objectId":null}},{{"objectId":"not a guid"}},{{"objectId":"{0}"}}]}}""")]
    public async Task EventOfAnotherShape_DoesNotStopTheSweep_AndItsReadableIdStillHolds(string shape)
    {
        Seeded s = await this.SeedAsync("malformed").ConfigureAwait(true);
        Guid named = await this.SeedMediaAsync(s).ConfigureAwait(true);
        _ = await this.SeedMediaAsync(s).ConfigureAwait(true);
        await this.SeedEventAsync(s, "shape", string.Format(CultureInfo.InvariantCulture, shape, named), deadLettered: true).ConfigureAwait(true);
        string[] others = ["\"text\"", "12", "null", "[]", "{}", """{"attachments":"x"}""", """{"attachments":[{"objectId":{"a":1}}]}"""];
        for (int i = 0; i < others.Length; i++)
        {
            await this.SeedEventAsync(s, $"other{i}", others[i]).ConfigureAwait(true);
        }

        Assert.Equal(1, await this.SweepAsync(s).ConfigureAwait(true));
        await this.AssertCommittedAsync(s, [named]).ConfigureAwait(true);
    }

    [Fact]
    public async Task EventAppliedAndProcessedWhileTheSweepWasReading_KeepsTheCopy()
    {
        Seeded s = await this.SeedAsync("applied-first").ConfigureAwait(true);
        Guid copy = await this.SeedMediaAsync(s).ConfigureAwait(true);
        await this.SeedEventAsync(s, "race", Payload(copy)).ConfigureAwait(true);
        await this.PauseSweepAsync().ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task<int> sweep = this.SweepAsync(s);
            await this.WaitForLockWaitersAsync(1, sweep).ConfigureAwait(true);
            await this.ApplyAsync(s, "race", copy, _runtime!).ConfigureAwait(true);

            await OpenGateAsync(gate).ConfigureAwait(true);

            Assert.Equal(0, await sweep.ConfigureAwait(true));
        }

        // A later pass, with the event gone from the unprocessed ones, finds the message.
        Assert.Equal(0, await this.SweepAsync(s).ConfigureAwait(true));
        await this.AssertCommittedAsync(s, [copy]).ConfigureAwait(true);
    }

    [Fact]
    public async Task SweepRunningWhileTheMessageIsNotYetCommitted_KeepsTheCopy()
    {
        Seeded s = await this.SeedAsync("sweep-first").ConfigureAwait(true);
        Guid copy = await this.SeedMediaAsync(s).ConfigureAwait(true);
        await this.SeedEventAsync(s, "race", Payload(copy)).ConfigureAwait(true);
        await this.PauseWritersAsync("BEFORE INSERT ON omni_message").ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task apply = this.ApplyAsync(s, "race", copy, _paused!);
            await this.WaitForLockWaitersAsync(1, apply).ConfigureAwait(true);

            int queued = await this.SweepAsync(s).ConfigureAwait(true);
            await OpenGateAsync(gate).ConfigureAwait(true);
            await apply.ConfigureAwait(true);

            Assert.Equal(0, queued);
        }

        Assert.Equal(0, await this.SweepAsync(s).ConfigureAwait(true));
        await this.AssertCommittedAsync(s, [copy]).ConfigureAwait(true);
    }

    // An agent may send a customer's picture again, long after it was copied: the only writer of an old copy's id that no
    // unprocessed event covers.
    [Fact]
    public async Task SendingAnOldCopyAgain_AfterTheSweepLockedIt_WaitsAndStoresNothing()
    {
        Seeded s = await this.SeedAsync("resend-late").ConfigureAwait(true);
        Guid copy = await this.SeedMediaAsync(s).ConfigureAwait(true);

        NpgsqlConnection sweep = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (sweep.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await sweep.BeginTransactionAsync().ConfigureAwait(true);
            using NpgsqlCommand queue = new($"UPDATE storage_object SET status = {PendingDelete} WHERE id = '{copy}';", sweep, transaction);
            _ = await queue.ExecuteNonQueryAsync().ConfigureAwait(true);

            Task<bool> send = this.SendAsync(s, copy, _runtime!);
            await this.WaitForLockWaitersAsync(1, send).ConfigureAwait(true);
            Assert.False(send.IsCompleted, "The send finished without waiting for the lock.");
            await transaction.CommitAsync().ConfigureAwait(true);

            Assert.False(await send.ConfigureAwait(true));
        }

        Assert.Equal(0L, await this.HoldersAsync(copy).ConfigureAwait(true));
    }

    [Fact]
    public async Task SendingAnOldCopyAgain_NotYetCommitted_HoldsIt_SoTheSweepSkipsIt()
    {
        Seeded s = await this.SeedAsync("resend-inflight").ConfigureAwait(true);
        Guid copy = await this.SeedMediaAsync(s).ConfigureAwait(true);
        await this.PauseWritersAsync("BEFORE INSERT ON omni_message").ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task<bool> send = this.SendAsync(s, copy, _paused!);
            await this.WaitForLockWaitersAsync(1, send).ConfigureAwait(true);

            int queued = await this.SweepAsync(s).ConfigureAwait(true);
            await OpenGateAsync(gate).ConfigureAwait(true);

            Assert.True(await send.ConfigureAwait(true));
            Assert.Equal(0, queued);
        }

        Assert.Equal(Committed, await this.StatusAsync(copy).ConfigureAwait(true));
    }

    [Fact]
    public async Task SendingAnOldCopyAgain_CommittedWhileTheSweepWasReading_KeepsIt()
    {
        Seeded s = await this.SeedAsync("resend-first").ConfigureAwait(true);
        Guid copy = await this.SeedMediaAsync(s).ConfigureAwait(true);
        await this.PauseSweepAsync().ConfigureAwait(true);

        NpgsqlConnection gate = await this.CloseGateAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            Task<int> sweep = this.SweepAsync(s);
            await this.WaitForLockWaitersAsync(1, sweep).ConfigureAwait(true);
            Assert.True(await this.SendAsync(s, copy, _runtime!).ConfigureAwait(true));

            await OpenGateAsync(gate).ConfigureAwait(true);

            Assert.Equal(0, await sweep.ConfigureAwait(true));
        }

        Assert.Equal(Committed, await this.StatusAsync(copy).ConfigureAwait(true));
    }

    [Fact]
    public async Task SweepPick_ReadsTheUnprocessedEventsOnce_EvenWhenTheyDoNotFitInHashMemory()
    {
        Seeded s = await this.SeedAsync("plan").ConfigureAwait(true);
        await this.ExecAsync(
            $$$"""
            INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload)
            SELECT '{{{s.Organization.Value}}}', gen_random_uuid(), '{{{s.Account}}}', 'k' || i,
                   jsonb_build_object('attachments', jsonb_build_array(jsonb_build_object('objectId', gen_random_uuid())))
            FROM generate_series(1, 2000) AS i;
            ANALYZE omni_inbound_event;
            """).ConfigureAwait(true);

        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand memory = new("SET work_mem = '64kB';", conn);
            _ = await memory.ExecuteNonQueryAsync().ConfigureAwait(true);
            using NpgsqlCommand explain = new("EXPLAIN (FORMAT JSON) " + RetentionSql.LockUnheldCustomerMedia.TrimEnd().TrimEnd(';'), conn);
            _ = explain.Parameters.AddWithValue(s.Organization.Value);
            _ = explain.Parameters.AddWithValue(s_copied.AddDays(-30));
            _ = explain.Parameters.AddWithValue(s_copied);
            _ = explain.Parameters.AddWithValue(10);
            using JsonDocument plan = JsonDocument.Parse((string)(await explain.ExecuteScalarAsync().ConfigureAwait(true))!);

            // A subplan runs again for every candidate object once its result is too large to hash.
            Assert.False(ReadInSubPlan(plan.RootElement[0].GetProperty("Plan"), "omni_inbound_event", false), plan.RootElement.GetRawText());
        }
    }

    // The statistics of a quiet inbox: taken when no event was waiting, and not yet taken again after a backlog arrived. The
    // messages name more files than there are copies, as older ones do, so the planner expects every copy to be held. It takes
    // this many copies for the planner to prefer the loop that read the events once per copy.
    [Fact]
    public async Task SweepPick_ReadsTheUnprocessedEventsOnce_WhenTheStatisticsExpectNone()
    {
        Seeded s = await this.SeedAsync("stale").ConfigureAwait(true);
        string organization = $"'{s.Organization.Value}'";
        await this.ExecAsync(
            $"""
            SET session_replication_role = replica;
            ALTER TABLE omni_inbound_event SET (autovacuum_enabled = off);
            INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload, processed_at)
            SELECT {organization}, gen_random_uuid(), '{s.Account}', 'p' || i, jsonb_build_object(), now() FROM generate_series(1, 2000) AS i;
            ANALYZE omni_inbound_event;
            CREATE TEMP TABLE copies AS SELECT i, gen_random_uuid() AS id FROM generate_series(1, 60000) AS i;
            INSERT INTO storage_object (organization_id, id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            SELECT {organization}, id, 5, 'k/' || id, 'f.png', 'image/png', 5, 2, '2026-12-19T09:00:00Z', '2026-12-19T09:00:00Z' FROM copies;
            INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, delivery_state, created_at)
            SELECT {organization}, '{s.Conversation}', i, gen_random_uuid(), 1, '', COALESCE(id, gen_random_uuid()), 'f.png', 'image/png', 5, 1, now()
            FROM generate_series(301, 90000) AS i LEFT JOIN copies USING (i);
            INSERT INTO omni_contact (organization_id, id, display_name, avatar_object_id)
            SELECT {organization}, gen_random_uuid(), 'Placeholder', CASE WHEN i <= 200 THEN gen_random_uuid() END FROM generate_series(1, 2000) AS i;
            INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload)
            SELECT {organization}, gen_random_uuid(), '{s.Account}', 'w' || i,
                   jsonb_build_object('attachments', jsonb_build_array(jsonb_build_object('objectId', id)))
            FROM copies WHERE i <= 100;
            ANALYZE storage_object;
            ANALYZE omni_message;
            ANALYZE omni_contact;
            DROP TABLE copies;
            RESET session_replication_role;
            """).ConfigureAwait(true);

        await PostgresPlan.AssertReadOnceAsync(
            _admin!,
            RetentionSql.LockUnheldCustomerMedia,
            "omni_inbound_event",
            s.Organization.Value,
            s_copied.AddDays(-30),
            s_copied.AddDays(1),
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

    private static string Payload(params Guid[] objects)
        => JsonSerializer.Serialize(new { v = 4, attachments = objects.Select(static id => new { type = "image", objectId = id }) });

    private static async Task OpenGateAsync(NpgsqlConnection gate)
    {
        using NpgsqlCommand open = new("SELECT pg_advisory_unlock(537);", gate);
        _ = await open.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<NpgsqlConnection> CloseGateAsync()
    {
        NpgsqlConnection gate = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        using NpgsqlCommand close = new("SELECT pg_advisory_lock(537);", gate);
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
                    PERFORM pg_advisory_xact_lock_shared(537);
                END IF;
                RETURN NULL;
            END
            $f$;
            CREATE TRIGGER test_pause_writer {timing} FOR EACH STATEMENT EXECUTE FUNCTION test_pause_writer();
            """);

    /// <summary>Stops the sweep's picking statement at the closed gate, after it took its snapshot and before it locked a row.</summary>
    private Task PauseSweepAsync()
        => this.ExecAsync(
            """
            CREATE FUNCTION test_pause_sweep() RETURNS boolean LANGUAGE plpgsql VOLATILE AS $f$
            BEGIN
                IF current_query() LIKE '%SKIP LOCKED%' THEN
                    PERFORM pg_advisory_xact_lock_shared(537);
                END IF;
                RETURN true;
            END
            $f$;
            CREATE POLICY test_pause_sweep ON storage_object AS RESTRICTIVE FOR SELECT TO nx_app USING (test_pause_sweep());
            """);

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

    /// <summary>Applies the event of <paramref name="key"/> as the Host does: the message commits first, then the event is marked.</summary>
    private async Task ApplyAsync(Seeded s, string key, Guid copy, NpgsqlDataSource source)
    {
        _ = await new PostgresInboundMessageStore(source)
            .ApplyInboundMessageAsync(
                s.Organization,
                new InboundMessageInput
                {
                    ChannelAccountId = s.Account,
                    ProviderThreadId = "thread",
                    ProviderUserId = "thread",
                    DisplayName = "Placeholder",
                    ProviderMessageId = "message",
                    SentAt = s_copied,
                    AttachmentObjectId = copy,
                    AttachmentFileName = "f.png",
                    AttachmentContentType = "image/png",
                    AttachmentSizeBytes = 5,
                })
            .ConfigureAwait(false);
        Guid eventId = await this.ScalarAsync<Guid>($"SELECT id FROM omni_inbound_event WHERE organization_id = '{s.Organization.Value}' AND provider_event_key = '{key}';").ConfigureAwait(false);
        await new PostgresInboundEventStore(source).MarkInboundEventProcessedAsync(s.Organization, eventId).ConfigureAwait(false);
    }

    /// <summary>Sends the object to the customer; <see langword="false"/> when it was refused as unavailable.</summary>
    private async Task<bool> SendAsync(Seeded s, Guid copy, NpgsqlDataSource source)
    {
        AppendOutboundResult? result = await new PostgresOutboundMessageStore(source)
            .AppendOutboundMessageAsync(
                s.Organization,
                s.Conversation,
                Guid.CreateVersion7(),
                new MemberId(s.Member),
                string.Empty,
                new ChannelAttachment(copy, "f.png", "image/png", 5),
                null,
                false,
                [])
            .ConfigureAwait(false);
        return !Assert.NotNull(result).AttachmentUnavailable;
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
                UnheldFileKind.CustomerMedia,
                s_due - RetentionPurgeService.UnheldCustomerMediaWindow,
                s_due - RetentionPurgeService.UnheldCustomerMediaGrace,
                s_due,
                limit,
                default)
            .WaitAsync(TimeSpan.FromSeconds(20));

    private Task<long> HoldersAsync(Guid copy)
        => this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE attachment_object_id = '{copy}';");

    private Task<short> StatusAsync(Guid copy) => this.ScalarAsync<short>($"SELECT status FROM storage_object WHERE id = '{copy}';");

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
        Seeded s = new(OrganizationId.NewVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        Guid tenant = s.Organization.Value;
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{tenant}', '{slug}', 'Organization {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{tenant}', '{s.Member}', 'Member', 1, 2);
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{tenant}', '{s.Account}', 1, 'Zalo', 2, '{s.Member}');
            INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{tenant}', '{s.Contact}', 'Placeholder');
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind) VALUES ('{tenant}', '{s.Conversation}', '{s.Account}', '{s.Contact}', 'other', 1, 1);
            """).ConfigureAwait(false);
        return s;
    }

    private async Task<Guid> SeedMediaAsync(Seeded s, DateTimeOffset? committedAt = null)
    {
        Guid id = Guid.CreateVersion7();
        string committed = (committedAt ?? s_copied).ToString("O", CultureInfo.InvariantCulture);
        await this.ExecAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{s.Organization.Value}', '{id}', 5, '{s.Organization.Value:N}/omni-media/{id:N}', 'f.png', 'image/png', 5, {Committed}, '{committed}', '{committed}');
            """).ConfigureAwait(false);
        return id;
    }

    private Task StoreInMessageAsync(Seeded s, Guid copy)
        => this.ExecAsync(
            $"""
            INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes, delivery_state, created_at)
            VALUES ('{s.Organization.Value}', '{s.Conversation}', 1, '{Guid.CreateVersion7()}', 1, '', '{copy}', 'f.png', 'image/png', 5, 1, now());
            """);

    private async Task SeedEventAsync(Seeded s, string key, string payload, bool processed = false, bool deadLettered = false)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                $"""
                INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload, processed_at, dead_lettered_at)
                VALUES ($1, $2, $3, $4, $5::jsonb, {(processed ? "now()" : "NULL")}, {(deadLettered ? "now()" : "NULL")});
                """,
                conn);
            _ = cmd.Parameters.AddWithValue(s.Organization.Value);
            _ = cmd.Parameters.AddWithValue(Guid.CreateVersion7());
            _ = cmd.Parameters.AddWithValue(s.Account);
            _ = cmd.Parameters.AddWithValue(key);
            _ = cmd.Parameters.AddWithValue(payload);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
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

    private sealed record Seeded(OrganizationId Organization, Guid Member, Guid Account, Guid Contact, Guid Conversation);
}
