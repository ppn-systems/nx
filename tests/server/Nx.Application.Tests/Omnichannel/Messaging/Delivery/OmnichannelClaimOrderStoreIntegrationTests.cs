// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Push;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging.Delivery;

/// <summary>Claims return their rows in order, and a conversation's jobs leave in the order written (real PostgreSQL, forced RLS).</summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelClaimOrderStoreIntegrationTests : IAsyncLifetime
{
    private const int Rows = 20;

    // A fixed permutation of 0..19: the position of a row in time, by the order it is inserted or written.
    private static readonly int[] s_shuffled = [13, 2, 17, 8, 0, 19, 5, 11, 3, 15, 7, 1, 18, 10, 4, 16, 12, 6, 14, 9];

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);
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
        NpgsqlConnectionStringBuilder runtime = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
    }

    public async Task DisposeAsync()
    {
        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task ClaimOutboundJobs_ManyConversations_ReturnsThemByDueTime()
    {
        Seeded s = await this.SeedAccountAsync("due-order").ConfigureAwait(true);
        Guid[] jobs = new Guid[Rows];
        for (int i = 0; i < Rows; i++)
        {
            Guid conversation = await this.ConversationAsync(s, $"thread-{i}").ConfigureAwait(true);
            jobs[s_shuffled[i]] = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
            // Each due time counts from its own update: the gap between two ranks outlasts a slow setup.
            await this.DueAsync(jobs[s_shuffled[i]], -1000 + (10 * s_shuffled[i])).ConfigureAwait(true);
        }

        Assert.Equal(jobs, await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimOutboundJobs_OneConversation_ReturnsThemAsWritten_WhateverTheirDueTimes()
    {
        Seeded s = await this.SeedAccountAsync("seq-order").ConfigureAwait(true);
        Guid conversation = await this.ConversationAsync(s, "thread-1").ConfigureAwait(true);
        List<Guid> written = [];
        for (int i = 0; i < Rows; i++)
        {
            written.Add(await this.ReplyAsync(s, conversation).ConfigureAwait(true));
        }

        // Updating them shuffled also shuffles where the rows lie in the table.
        for (int i = 0; i < Rows; i++)
        {
            await this.DueAsync(written[s_shuffled[i]], -100 + i).ConfigureAwait(true);
        }

        Assert.Equal(written, await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimOutboundJobs_LimitCutsAConversationAtItsTail()
    {
        Seeded s = await this.SeedAccountAsync("limit").ConfigureAwait(true);
        Guid conversation = await this.ConversationAsync(s, "thread-1").ConfigureAwait(true);
        List<Guid> written = [];
        for (int i = 0; i < 6; i++)
        {
            written.Add(await this.ReplyAsync(s, conversation).ConfigureAwait(true));
        }

        // The first message was retried: its due time is now the latest of the conversation.
        await this.DueAsync(written[0], -1).ConfigureAwait(true);

        Assert.Equal(written.Take(3), await this.ClaimAsync(s, 3).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimOutboundJobs_EarlierRowLockedElsewhere_LeavesTheLaterOnes()
    {
        Seeded s = await this.SeedAccountAsync("locked").ConfigureAwait(true);
        Guid conversation = await this.ConversationAsync(s, "thread-1").ConfigureAwait(true);
        Guid other = await this.ConversationAsync(s, "thread-2").ConfigureAwait(true);
        Guid first = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        _ = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        Guid elsewhere = await this.ReplyAsync(s, other).ConfigureAwait(true);
        NpgsqlConnection holder = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                using NpgsqlCommand hold = new($"SELECT 1 FROM omni_outbound_job WHERE id = '{first}' FOR UPDATE;", holder, transaction);
                _ = await hold.ExecuteScalarAsync().ConfigureAwait(true);

                Assert.Equal([elsewhere], await this.ClaimAsync(s).ConfigureAwait(true));
            }
        }
    }

    [Fact]
    public async Task WaitingFirstMessage_HoldsItsConversationOnly()
    {
        Seeded s = await this.SeedAccountAsync("waiting").ConfigureAwait(true);
        Guid conversation = await this.ConversationAsync(s, "thread-1").ConfigureAwait(true);
        Guid other = await this.ConversationAsync(s, "thread-2").ConfigureAwait(true);
        Guid first = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        Assert.Equal([first], await this.ClaimAsync(s).ConfigureAwait(true));
        Guid second = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        Guid third = await this.ReplyAsync(s, other).ConfigureAwait(true);

        // Being sent.
        Assert.Equal([third], await this.ClaimAsync(s).ConfigureAwait(true));

        // Waiting for a retry.
        await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, first, "rate_limited", DateTimeOffset.UtcNow.AddMinutes(10)).ConfigureAwait(true);
        Assert.Empty(await this.ClaimAsync(s).ConfigureAwait(true));

        // Due again: both, the first one first.
        await this.DueAsync(first, -1).ConfigureAwait(true);
        Assert.Equal([first, second], await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeferredMessage_WaitsWithItsAttemptHandedBack_AndKeepsItsPlace()
    {
        Seeded s = await this.SeedAccountAsync("deferred").ConfigureAwait(true);
        Seeded stranger = await this.SeedAccountAsync("deferred-other").ConfigureAwait(true);
        Guid conversation = await this.ConversationAsync(s, "thread-1").ConfigureAwait(true);
        Guid first = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        Assert.Equal([first], await this.ClaimAsync(s).ConfigureAwait(true));
        Guid second = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        DateTimeOffset until = DateTimeOffset.UtcNow.AddMinutes(10);

        // Another organization cannot move the job.
        await _stores!.OutboundJobs.DeferOutboundJobAsync(stranger.Organization, first, "rate_limited", until).ConfigureAwait(true);
        Assert.Equal((short)1, await this.ScalarAsync<short>($"SELECT attempts FROM omni_outbound_job WHERE id = '{first}';").ConfigureAwait(true));

        await _stores.OutboundJobs.DeferOutboundJobAsync(s.Organization, first, "rate_limited", until).ConfigureAwait(true);

        Assert.Equal((short)0, await this.ScalarAsync<short>($"SELECT attempts FROM omni_outbound_job WHERE id = '{first}';").ConfigureAwait(true));
        Assert.Empty(await this.ClaimAsync(s).ConfigureAwait(true));
        await this.DueAsync(first, -1).ConfigureAwait(true);
        Assert.Equal([first, second], await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettledFirstMessage_ReleasesTheNext(bool sent)
    {
        Seeded s = await this.SeedAccountAsync($"settled-{sent}").ConfigureAwait(true);
        Guid conversation = await this.ConversationAsync(s, "thread-1").ConfigureAwait(true);
        Guid first = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        Guid second = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        if (sent)
        {
            await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, first, "prov-1", "cli-1").ConfigureAwait(true);
        }
        else
        {
            await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, first, OutboundFailureCodes.ProviderApiError, null).ConfigureAwait(true);
        }

        Assert.Equal([second], await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoParts_TextFollowsItsAttachment_AndALaterMessageFollowsBoth()
    {
        Seeded s = await this.SeedAccountAsync("parts").ConfigureAwait(true);
        Guid conversation = await this.ConversationAsync(s, "thread-1").ConfigureAwait(true);
        Guid file = Guid.CreateVersion7();
        await this.ExecAsync($"WITH uploader AS (INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{s.Organization.Value}', gen_random_uuid(), 'Uploader', 1, 2) RETURNING id) INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at) SELECT '{s.Organization.Value}', '{file}', id, 4, 'test/{file:N}', 'f.png', 'image/png', 10, 2, now(), now() FROM uploader;").ConfigureAwait(true);
        AppendOutboundResult split = (await _stores!.OutboundMessages.AppendOutboundMessageAsync(
            s.Organization, conversation, Guid.CreateVersion7(), MemberId.NewVersion7(), "chú thích",
            new ChannelAttachment(file, "a.png", "image/png", 10), null, true, []).ConfigureAwait(true))!.Value;
        Guid attachment = split.JobId!.Value;
        Guid next = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        Guid text = await this.ScalarAsync<Guid>($"SELECT id FROM omni_outbound_job WHERE message_id = '{split.MessageId}' AND part = 2;").ConfigureAwait(true);

        Assert.Equal([attachment], await this.ClaimAsync(s).ConfigureAwait(true));
        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Organization, attachment, "prov-1", "cli-1").ConfigureAwait(true);

        Assert.Equal([text, next], await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task Reactions_NeitherWaitNorHoldUpMessages()
    {
        Seeded s = await this.SeedAccountAsync("reactions").ConfigureAwait(true);
        Guid conversation = await this.ConversationAsync(s, "thread-1").ConfigureAwait(true);
        Guid inbound = await this.ScalarAsync<Guid>($"SELECT id FROM omni_message WHERE conversation_id = '{conversation}' AND seq = 1;").ConfigureAwait(true);
        Guid first = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, first, "rate_limited", DateTimeOffset.UtcNow.AddMinutes(10)).ConfigureAwait(true);

        // A reaction does not wait for the message that waits.
        Guid reaction = (await _stores.MessageActions.EnqueueReactionAsync(s.Organization, conversation, inbound, MemberId.NewVersion7(), Reaction.Like, DateTimeOffset.UtcNow.AddSeconds(-5)).ConfigureAwait(true))!.Value.JobId;
        Assert.Equal([reaction], await this.ClaimAsync(s).ConfigureAwait(true));

        // Nor does a reaction that is waiting or being sent hold a message.
        await this.ExecAsync($"UPDATE omni_outbound_job SET state = 4 WHERE id = '{first}';").ConfigureAwait(true);
        Guid second = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        Assert.Equal([second], await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimAndStaleFail_OfAnotherOrganization_TouchNothing()
    {
        Seeded a = await this.SeedAccountAsync("iso-a").ConfigureAwait(true);
        Seeded b = await this.SeedAccountAsync("iso-b").ConfigureAwait(true);
        Guid conversationA = await this.ConversationAsync(a, "thread-1").ConfigureAwait(true);
        Guid conversationB = await this.ConversationAsync(b, "thread-1").ConfigureAwait(true);
        Guid firstA = await this.ReplyAsync(a, conversationA).ConfigureAwait(true);
        _ = await this.ClaimAsync(a).ConfigureAwait(true);
        _ = await this.ReplyAsync(a, conversationA).ConfigureAwait(true);
        Guid firstB = await this.ReplyAsync(b, conversationB).ConfigureAwait(true);

        // A's claimed job holds only A's conversation, and B reaches neither of A's jobs.
        Assert.Equal([firstB], await this.ClaimAsync(b).ConfigureAwait(true));
        Assert.Empty(await this.ClaimAsync(b with { AccountId = a.AccountId }).ConfigureAwait(true));
        Assert.Equal(0, await _stores!.OutboundJobs.FailStaleOutboundJobsAsync(b.Organization, a.AccountId, TimeSpan.Zero, TimeSpan.Zero, "account_not_active").ConfigureAwait(true));
        Assert.Equal(2, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{firstA}';").ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false, "account_not_active")]
    [InlineData(true, "send_outcome_unknown")]
    public async Task FailStale_FailsTheClaimAndItsMessage_AndRequeuesNothing(bool started, string reason)
    {
        Seeded s = await this.SeedAccountAsync($"stale-{started}").ConfigureAwait(true);
        Guid conversation = await this.ConversationAsync(s, "thread-1").ConfigureAwait(true);
        Guid job = await this.ReplyAsync(s, conversation).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        if (started)
        {
            Assert.True(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, job).ConfigureAwait(true));
        }

        // A claim within its lease is left alone.
        Assert.Equal(0, await _stores!.OutboundJobs.FailStaleOutboundJobsAsync(s.Organization, s.AccountId, OutboundDeliveryPolicy.ClaimLease, OutboundDeliveryPolicy.SendLease, "account_not_active").ConfigureAwait(true));
        Assert.Equal(1, await _stores.OutboundJobs.FailStaleOutboundJobsAsync(s.Organization, s.AccountId, TimeSpan.Zero, TimeSpan.Zero, "account_not_active").ConfigureAwait(true));

        Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job}';").ConfigureAwait(true));
        Assert.Equal(reason, await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{job}';").ConfigureAwait(true));
        Assert.Equal((short)DeliveryState.Failed, await this.ScalarAsync<short>($"SELECT m.delivery_state FROM omni_message AS m JOIN omni_outbound_job AS j ON j.message_id = m.id WHERE j.id = '{job}';").ConfigureAwait(true));
        Assert.Empty(await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClaimInboundAndMediaEvents_ReturnThemByReceiptTime(bool media)
    {
        Seeded s = await this.SeedAccountAsync($"inbound-{media}").ConfigureAwait(true);
        string payload = media ? """{"attachments":[{"sourceUrl":"https://cdn.invalid/a"}]}""" : "{}";
        Guid[] events = new Guid[Rows];
        for (int i = 0; i < Rows; i++)
        {
            Guid id = Guid.CreateVersion7();
            events[s_shuffled[i]] = id;
            await this.ExecAsync(
                $"""
                INSERT INTO omni_inbound_event (organization_id, id, channel_account_id, provider_event_key, payload, received_at)
                VALUES ('{s.Organization.Value}', '{id}', '{s.AccountId}', 'order-{i}', '{payload}'::jsonb, now() - make_interval(secs => {100 - s_shuffled[i]}));
                """).ConfigureAwait(true);
        }

        IReadOnlyList<InboundEventRecord> claimed = media
            ? await new PostgresInboundMediaStore(_runtimeDataSource!).ClaimMediaEventsAsync(s.Organization, s.AccountId, Rows).ConfigureAwait(true)
            : await _stores!.InboundEvents.ClaimInboundEventsAsync(s.Organization, Rows).ConfigureAwait(true);

        Assert.Equal(events, claimed.Select(static e => e.Id));
    }

    [Fact]
    public async Task ClaimConnectorCommands_ReturnsThemByCreationTime()
    {
        Seeded s = await this.SeedAccountAsync("commands").ConfigureAwait(true);
        Guid[] commands = new Guid[Rows];
        for (int i = 0; i < Rows; i++)
        {
            Guid id = Guid.CreateVersion7();
            commands[s_shuffled[i]] = id;
            await this.ExecAsync(
                $"""
                INSERT INTO omni_connector_command (organization_id, id, channel_kind, channel_account_id, kind, state, requested_by_member_id, created_at, expires_at)
                VALUES ('{s.Organization.Value}', '{id}', {(int)ChannelKind.ZaloPersonal}, '{s.AccountId}', 4, 1, '{Guid.CreateVersion7()}',
                        now() - make_interval(secs => {100 - s_shuffled[i]}), now() + interval '1 hour');
                """).ConfigureAwait(true);
        }

        ConnectorCommandClaim claim = await _stores!.Commands.ClaimConnectorCommandsAsync(s.Organization, ChannelKind.ZaloPersonal, Rows, TimeSpan.FromMinutes(1)).ConfigureAwait(true);

        Assert.Equal(commands, claim.Commands.Select(static c => c.Id));
    }

    // The statistics a busy installation has when a burst arrives: a long history of sent jobs, analyzed while nothing waited.
    [Fact]
    public async Task ClaimOutboundJobs_BacklogUnknownToTheStatistics_EndsWellWithinAShortTimeout()
    {
        const int Waiting = 5000;
        const int Conversations = 100;
        Seeded s = await this.SeedAccountAsync("stale-statistics").ConfigureAwait(true);
        string organization = s.Organization.Value.ToString();
        await this.ExecAsync(
            $"""
            ALTER TABLE omni_outbound_job SET (autovacuum_enabled = false);
            ALTER TABLE omni_message SET (autovacuum_enabled = false);
            SET session_replication_role = replica;
            INSERT INTO omni_outbound_job (organization_id, id, channel_account_id, conversation_id, message_id, state)
            SELECT '{organization}', gen_random_uuid(), '{s.AccountId}', gen_random_uuid(), gen_random_uuid(), 3
            FROM generate_series(1, 100000);
            ANALYZE omni_outbound_job;
            ANALYZE omni_message;
            CREATE TABLE burst AS
            SELECT g, gen_random_uuid() AS message_id, gen_random_uuid() AS job_id,
                   ('00000000-0000-0000-0001-' || lpad((g % {Conversations})::text, 12, '0'))::uuid AS conversation_id
            FROM generate_series(1, {Waiting}) AS g;
            INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, delivery_state, created_at)
            SELECT '{organization}', conversation_id, g, message_id, 2, 'x', 1, now() FROM burst;
            INSERT INTO omni_outbound_job (organization_id, id, channel_account_id, conversation_id, message_id, state, due_at)
            SELECT '{organization}', job_id, '{s.AccountId}', conversation_id, message_id, 1, now() - interval '1 hour' + g * interval '1 millisecond'
            FROM burst;
            SET session_replication_role = DEFAULT;
            """).ConfigureAwait(true);
        NpgsqlConnectionStringBuilder impatient = new(_runtimeDataSource!.ConnectionString)
        {
            Password = "nx_runtime_test",
            // Many times what the claim needs, and far below what a plan quadratic in the backlog takes.
            CommandTimeout = 5,
        };
        NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(impatient.ConnectionString);
        await using (dataSource.ConfigureAwait(true))
        {
            IReadOnlyList<OutboundJobRecord> claimed = await new PostgresOutboundJobStore(dataSource)
                .ClaimOutboundJobsAsync(s.Organization, s.AccountId, Rows).ConfigureAwait(true);

            Guid[] expected = new Guid[Rows];
            for (int i = 0; i < Rows; i++)
            {
                expected[i] = await this.ScalarAsync<Guid>($"SELECT job_id FROM burst WHERE g = {i + 1};").ConfigureAwait(true);
            }

            Assert.Equal(expected, claimed.Select(static j => j.Id));
        }
    }

    private async Task<Guid[]> ClaimAsync(Seeded s, int limit = Rows)
        => [.. (await _stores!.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, limit).ConfigureAwait(false)).Select(static j => j.Id)];

    private async Task<Guid> ReplyAsync(Seeded s, Guid conversationId)
        => (await _stores!.OutboundMessages.AppendOutboundMessageAsync(
            s.Organization, conversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null, null, false, []).ConfigureAwait(false))!.Value.JobId!.Value;

    private Task DueAsync(Guid jobId, int secondsFromNow)
        => this.ExecAsync($"UPDATE omni_outbound_job SET due_at = now() + make_interval(secs => {secondsFromNow}) WHERE id = '{jobId}';");

    private async Task<Guid> ConversationAsync(Seeded s, string thread)
        => (await _stores!.InboundMessages.ApplyInboundMessageAsync(s.Organization, new InboundMessageInput
        {
            ChannelAccountId = s.AccountId,
            ProviderThreadId = thread,
            ProviderUserId = "user-" + thread,
            DisplayName = "Khách",
            ProviderMessageId = "in-" + thread,
            ProviderCliMessageId = "cli-" + thread,
            Body = "xin chào",
            SentAt = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero),
        }).ConfigureAwait(false)).ConversationId;

    private async Task<Seeded> SeedAccountAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);").ConfigureAwait(false);
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            ExternalAccountUid = "uid-" + slug,
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return new Seeded(organization, accountId);
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private sealed record Seeded(OrganizationId Organization, Guid AccountId);
}
