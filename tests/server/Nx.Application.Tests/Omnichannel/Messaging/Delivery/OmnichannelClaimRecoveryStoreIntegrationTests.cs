// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Application.Tests.Fixtures;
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
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging.Delivery;

/// <summary>The claim-lease recovery operations of omni_outbound_job and omni_connector_command (real PostgreSQL, forced RLS).</summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelClaimRecoveryStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private string _runtimeConnectionString = string.Empty;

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
        _runtimeConnectionString = runtime.ConnectionString;
        _runtimeDataSource = PostgresDataSourceFactory.Create(_runtimeConnectionString);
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

    private static readonly TimeSpan s_zero = TimeSpan.Zero;
    private static readonly TimeSpan s_lease = TimeSpan.FromMinutes(15);

    [Fact]
    public async Task JobTakenBack_IsClaimedInTheSamePass()
    {
        Seeded s = await this.SeedConversationAsync("samepass").ConfigureAwait(true);
        (_, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        await this.AgeClaimsAsync().ConfigureAwait(true);
        OutboundReclaimResult taken = default;

        OutboundJobRecord again = Assert.Single(await _stores!.OutboundJobs
            .ClaimOutboundJobsAsync(s.Organization, s.AccountId, new OutboundTakeBack(s_lease, s_lease, 4) { TakenBack = result => taken = result }, 10)
            .ConfigureAwait(true));

        Assert.Equal(new OutboundReclaimResult(1, 0), taken);
        Assert.Equal(job.Id, again.Id);
        Assert.Equal(2, again.Attempts);
    }

    [Fact]
    public async Task TwoWorkers_NeverClaimOneJob_AlsoWhenBothFindTheSameStaleClaim()
    {
        Seeded s = await this.SeedConversationAsync("twoworkers").ConfigureAwait(true);
        _ = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        OutboundTakeBack takeBack = new(s_lease, s_lease, 100);

        for (int round = 0; round < 10; round++)
        {
            await this.AgeClaimsAsync().ConfigureAwait(true);

            IReadOnlyList<OutboundJobRecord>[] claimed = await Task.WhenAll(
                _stores!.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, takeBack, 10),
                _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, takeBack, 10)).ConfigureAwait(true);

            _ = Assert.Single(claimed.SelectMany(static jobs => jobs));
        }
    }

    [Fact]
    public async Task SendStartedByADeadWorker_IsLeftUnknown_AndTheSamePassDoesNotClaimIt()
    {
        Seeded s = await this.SeedConversationAsync("deadworker").ConfigureAwait(true);
        (_, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        Assert.True(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, job.Id).ConfigureAwait(true));
        await this.AgeClaimsAsync().ConfigureAwait(true);

        Assert.Empty(await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, new OutboundTakeBack(s_lease, s_lease, 4), 10).ConfigureAwait(true));

        Assert.Equal("send_outcome_unknown", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
    }

    /// <summary>
    /// The job store's part of one text message: claim 2, dispatch read 2, send fence 2 and completion 3 round trips.
    /// </summary>
    [Fact]
    public async Task SentTextMessage_TakesNineRoundTrips_FromClaimToCompletion()
    {
        Seeded s = await this.SeedConversationAsync("sendtrips").ConfigureAwait(true);
        _ = Assert.NotNull(await _stores!.OutboundMessages.AppendOutboundMessageAsync(
            s.Organization, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "x", null, null, false, []).ConfigureAwait(true));
        NpgsqlConnectionStringBuilder relayed = new(_runtimeConnectionString);
        PgTurnCountingRelay relay = new(relayed.Host!, relayed.Port);
        await using (relay.ConfigureAwait(true))
        {
            relay.Start();
            relayed.Host = "127.0.0.1";
            relayed.Port = relay.Port;
            relayed.SslMode = SslMode.Disable;
            relayed.MaxPoolSize = 1;
            relayed.MinPoolSize = 1;
            using NpgsqlDataSource data = PostgresDataSourceFactory.Create(relayed.ConnectionString);
            PostgresOmnichannelTestStores stores = new(data);
            _ = await stores.OutboundJobs.GetOutboundDispatchAsync(s.Organization, Guid.CreateVersion7()).ConfigureAwait(true);

            relay.Reset();
            OutboundJobRecord job = Assert.Single(await stores.OutboundJobs
                .ClaimOutboundJobsAsync(s.Organization, s.AccountId, new OutboundTakeBack(s_lease, s_lease, 4), 10)
                .ConfigureAwait(true));
            Assert.NotNull(await stores.OutboundJobs.GetOutboundDispatchAsync(s.Organization, job.Id).ConfigureAwait(true));
            Assert.True(await stores.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, job.Id).ConfigureAwait(true));
            await stores.OutboundJobs.CompleteOutboundJobAsync(s.Organization, job.Id, "provider-id", "cli-id").ConfigureAwait(true);

            Assert.Equal(9, relay.Turns);
        }
    }

    /// <summary>A pass is one round trip for the pinned batch and one for the commit, idle or claiming.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("account_not_active")]
    public async Task Pass_TakesTwoRoundTrips_IdleAndClaiming(string? inactiveReason)
    {
        Seeded s = await this.SeedConversationAsync("roundtrips").ConfigureAwait(true);
        NpgsqlConnectionStringBuilder relayed = new(_runtimeConnectionString);
        PgTurnCountingRelay relay = new(relayed.Host!, relayed.Port);
        await using (relay.ConfigureAwait(true))
        {
            relay.Start();
            relayed.Host = "127.0.0.1";
            relayed.Port = relay.Port;
            relayed.SslMode = SslMode.Disable;
            relayed.MaxPoolSize = 1;
            relayed.MinPoolSize = 1;
            using NpgsqlDataSource data = PostgresDataSourceFactory.Create(relayed.ConnectionString);
            PostgresOmnichannelTestStores stores = new(data);
            OutboundTakeBack takeBack = new(s_lease, s_lease, 4) { InactiveReason = inactiveReason };
            _ = await stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, takeBack, 10).ConfigureAwait(true);

            relay.Reset();
            Assert.Empty(await stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, takeBack, 10).ConfigureAwait(true));
            Assert.Equal(2, relay.Turns);

            _ = Assert.NotNull(await _stores!.OutboundMessages.AppendOutboundMessageAsync(
                s.Organization, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "x", null, null, false, []).ConfigureAwait(true));
            relay.Reset();
            _ = Assert.Single(await stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, takeBack, 10).ConfigureAwait(true));
            Assert.Equal(2, relay.Turns);
        }
    }

    [Fact]
    public async Task StaleClaimedJob_NeverStarted_IsRequeued_AndClaimableAgain()
    {
        Seeded s = await this.SeedConversationAsync("requeue").ConfigureAwait(true);
        (_, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        Assert.Equal(1, job.Attempts);

        OutboundReclaimResult result = await _stores!.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 4).ConfigureAwait(true);

        Assert.Equal(new OutboundReclaimResult(1, 0), result);
        Assert.Equal(1, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal("lease_expired", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        OutboundJobRecord again = Assert.Single(await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 10).ConfigureAwait(true));
        Assert.Equal(job.Id, again.Id);
        Assert.Equal(2, again.Attempts);
    }

    [Fact]
    public async Task StaleClaimedJob_AtMaxAttempts_FailsAsClaimExpired_AndMessageIsFailed()
    {
        Seeded s = await this.SeedConversationAsync("claimexpired").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);

        OutboundReclaimResult result = await _stores!.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 1).ConfigureAwait(true);

        Assert.Equal(new OutboundReclaimResult(0, 1), result);
        Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal("claim_expired", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal(DeliveryState.Failed, (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!.DeliveryState);
    }

    [Fact]
    public async Task StaleStartedSend_FailsAsSendOutcomeUnknown_AndIsNeverRequeued()
    {
        Seeded s = await this.SeedConversationAsync("unknown").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        Assert.True(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, job.Id).ConfigureAwait(true));

        OutboundReclaimResult result = await _stores.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 10).ConfigureAwait(true);

        Assert.Equal(new OutboundReclaimResult(0, 1), result);
        Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal("send_outcome_unknown", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal(DeliveryState.Failed, (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!.DeliveryState);
        Assert.Empty(await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task StaleStartedReaction_IsRequeued_NotFailed()
    {
        Seeded s = await this.SeedConversationAsync("actions").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord sendJob) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, sendJob.Id, "prov-out-1", "cli-out-1").ConfigureAwait(true);
        EnqueueReactionResult react = (await _stores.MessageActions.EnqueueReactionAsync(s.Organization, s.ConversationId, reply.MessageId, MemberId.NewVersion7(), Reaction.Heart, DateTimeOffset.UtcNow).ConfigureAwait(true))!.Value;
        IReadOnlyList<OutboundJobRecord> claimed = await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 10).ConfigureAwait(true);
        _ = Assert.Single(claimed);
        Assert.True(await _stores.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, react.JobId).ConfigureAwait(true));

        OutboundReclaimResult result = await _stores.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 10).ConfigureAwait(true);

        Assert.Equal(new OutboundReclaimResult(1, 0), result);
        Assert.Equal(DeliveryState.Sent, (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!.DeliveryState);
        _ = Assert.Single(await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task MarkOutboundSendStarted_IsFenced()
    {
        Seeded s = await this.SeedConversationAsync("fence").ConfigureAwait(true);
        Seeded other = await this.SeedConversationAsync("fence-other").ConfigureAwait(true);
        (_, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);

        Assert.False(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(other.Organization, job.Id).ConfigureAwait(true));
        Assert.True(await _stores.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, job.Id).ConfigureAwait(true));
        Assert.False(await _stores.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, job.Id).ConfigureAwait(true));

        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Organization, job.Id, "prov-fence", "cli-fence").ConfigureAwait(true);
        (_, OutboundJobRecord second) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        _ = await _stores.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 4).ConfigureAwait(true);
        Assert.False(await _stores.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, second.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task FreshClaim_IsNotReclaimed_WithRealLeases()
    {
        Seeded s = await this.SeedConversationAsync("fresh").ConfigureAwait(true);
        (_, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        Assert.True(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, job.Id).ConfigureAwait(true));

        OutboundReclaimResult result = await _stores.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(10), 4).ConfigureAwait(true);

        Assert.Equal(new OutboundReclaimResult(0, 0), result);
        Assert.Equal(2, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ReleaseUnstarted_RefundsAttempt_AndIgnoresStartedJobs()
    {
        Seeded s = await this.SeedConversationAsync("release").ConfigureAwait(true);
        ((_, OutboundJobRecord unstarted), (_, OutboundJobRecord started)) = await this.ReplyTwiceAndClaimAsync(s).ConfigureAwait(true);
        Assert.True(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, started.Id).ConfigureAwait(true));

        await _stores.OutboundJobs.ReleaseUnstartedOutboundJobsAsync(s.Organization, [unstarted.Id, started.Id]).ConfigureAwait(true);

        Assert.Equal(1, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{unstarted.Id}';").ConfigureAwait(true));
        Assert.Equal((short)0, await this.ScalarAsync<short>($"SELECT attempts FROM omni_outbound_job WHERE id = '{unstarted.Id}';").ConfigureAwait(true));
        Assert.Equal(2, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{started.Id}';").ConfigureAwait(true));
        Assert.Equal((short)1, await this.ScalarAsync<short>($"SELECT attempts FROM omni_outbound_job WHERE id = '{started.Id}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task LateCompletion_AfterSweepFailed_RecordsTheSend()
    {
        Seeded s = await this.SeedConversationAsync("late").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        Assert.True(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, job.Id).ConfigureAwait(true));
        _ = await _stores.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 4).ConfigureAwait(true);
        Assert.Equal(DeliveryState.Failed, (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!.DeliveryState);

        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Organization, job.Id, "prov-late", "cli-late").ConfigureAwait(true);

        Assert.Equal(DeliveryState.Sent, (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!.DeliveryState);
    }

    [Fact]
    public async Task Reclaim_IsIsolatedByOrganization()
    {
        Seeded a = await this.SeedConversationAsync("iso-a").ConfigureAwait(true);
        Seeded b = await this.SeedConversationAsync("iso-b").ConfigureAwait(true);
        (_, OutboundJobRecord jobB) = await this.ReplyAndClaimAsync(b).ConfigureAwait(true);

        OutboundReclaimResult forA = await _stores!.OutboundJobs.ReclaimStaleOutboundJobsAsync(a.Organization, b.AccountId, s_zero, s_zero, 1).ConfigureAwait(true);

        Assert.Equal(new OutboundReclaimResult(0, 0), forA);
        Assert.Equal(2, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{jobB.Id}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimConnectorCommands_ExpiresRunningAndOverduePending_OnlyForOwnOrganization()
    {
        Seeded a = await this.SeedConversationAsync("cmd-a").ConfigureAwait(true);
        Seeded b = await this.SeedConversationAsync("cmd-b").ConfigureAwait(true);
        Guid runningOverdue = await this.InsertCommandAsync(a.Organization, 2, "now() - interval '5 minutes'").ConfigureAwait(true);
        Guid pendingOverdue = await this.InsertCommandAsync(a.Organization, 1, "now() - interval '5 minutes'").ConfigureAwait(true);
        Guid withinGrace = await this.InsertCommandAsync(a.Organization, 2, "now() - interval '10 seconds'").ConfigureAwait(true);
        Guid fresh = await this.InsertCommandAsync(a.Organization, 2, "now() + interval '5 minutes'").ConfigureAwait(true);
        Guid otherOrganization = await this.InsertCommandAsync(b.Organization, 2, "now() - interval '5 minutes'").ConfigureAwait(true);

        ConnectorCommandClaim claim = await _stores!.Commands.ClaimConnectorCommandsAsync(a.Organization, ChannelKind.ZaloPersonal, 10, TimeSpan.FromSeconds(60)).ConfigureAwait(true);

        Assert.Equal(2, claim.Expired);
        Assert.Empty(claim.Commands);
        foreach (Guid id in new[] { runningOverdue, pendingOverdue })
        {
            Assert.Equal(5, await this.ScalarAsync<short>($"SELECT state FROM omni_connector_command WHERE id = '{id}';").ConfigureAwait(true));
            Assert.Equal("expired", await this.ScalarAsync<string>($"SELECT result->>'status' FROM omni_connector_command WHERE id = '{id}';").ConfigureAwait(true));
        }

        foreach (Guid id in new[] { withinGrace, fresh, otherOrganization })
        {
            Assert.Equal(2, await this.ScalarAsync<short>($"SELECT state FROM omni_connector_command WHERE id = '{id}';").ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task ClaimConnectorCommands_ExpiresStaleAndClaimsFreshPending_InOneCall()
    {
        Seeded a = await this.SeedConversationAsync("cmd-one-a").ConfigureAwait(true);
        Seeded b = await this.SeedConversationAsync("cmd-one-b").ConfigureAwait(true);
        Guid overdue = await this.InsertCommandAsync(a.Organization, 1, "now() - interval '5 minutes'").ConfigureAwait(true);
        Guid freshPending = await this.InsertCommandAsync(a.Organization, 1, "now() + interval '5 minutes'").ConfigureAwait(true);
        Guid otherOrganization = await this.InsertCommandAsync(b.Organization, 1, "now() + interval '5 minutes'").ConfigureAwait(true);

        ConnectorCommandClaim claim = await _stores!.Commands.ClaimConnectorCommandsAsync(a.Organization, ChannelKind.ZaloPersonal, 10, TimeSpan.FromSeconds(60)).ConfigureAwait(true);

        Assert.Equal(1, claim.Expired);
        ConnectorCommandRecord claimed = Assert.Single(claim.Commands);
        Assert.Equal(freshPending, claimed.Id);
        Assert.Equal(5, await this.ScalarAsync<short>($"SELECT state FROM omni_connector_command WHERE id = '{overdue}';").ConfigureAwait(true));
        Assert.Equal(2, await this.ScalarAsync<short>($"SELECT state FROM omni_connector_command WHERE id = '{freshPending}';").ConfigureAwait(true));
        Assert.Equal(1, await this.ScalarAsync<short>($"SELECT state FROM omni_connector_command WHERE id = '{otherOrganization}';").ConfigureAwait(true));
    }

    private Task AgeClaimsAsync()
        => this.ExecAsync("UPDATE omni_outbound_job SET claimed_at = now() - interval '1 hour', send_started_at = send_started_at - interval '1 hour' WHERE state = 2;");

    private async Task<Guid> InsertCommandAsync(OrganizationId organization, int state, string expiresAtSql)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO omni_connector_command (organization_id, id, channel_kind, kind, state, requested_by_member_id, expires_at)
            VALUES ('{organization.Value}', '{id}', {(short)ChannelKind.ZaloPersonal}, 1, {state}, '{Guid.CreateVersion7()}', {expiresAtSql});
            """).ConfigureAwait(false);
        return id;
    }

    // Both are appended before the one claim: a later message of a conversation is not claimed while an earlier one is being sent.
    private async Task<((AppendOutboundResult Reply, OutboundJobRecord Job) First, (AppendOutboundResult Reply, OutboundJobRecord Job) Second)> ReplyTwiceAndClaimAsync(Seeded s)
    {
        AppendOutboundResult[] replies = new AppendOutboundResult[2];
        for (int i = 0; i < replies.Length; i++)
        {
            replies[i] = (await _stores!.OutboundMessages.AppendOutboundMessageAsync(
                s.Organization, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null, null, false, []).ConfigureAwait(false))!.Value;
        }

        IReadOnlyList<OutboundJobRecord> claimed = await _stores!.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 50).ConfigureAwait(false);
        return ((replies[0], Assert.Single(claimed, j => j.Id == replies[0].JobId)), (replies[1], Assert.Single(claimed, j => j.Id == replies[1].JobId)));
    }

    private async Task<(AppendOutboundResult Reply, OutboundJobRecord Job)> ReplyAndClaimAsync(Seeded s)
    {
        AppendOutboundResult reply = (await _stores!.OutboundMessages.AppendOutboundMessageAsync(
            s.Organization, s.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null, null, false, []).ConfigureAwait(false))!.Value;
        IReadOnlyList<OutboundJobRecord> claimed = await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 50).ConfigureAwait(false);
        OutboundJobRecord job = Assert.Single(claimed, j => j.Id == reply.JobId);
        return (reply, job);
    }

    private static InboundMessageInput Inbound(Guid account, string providerId, string cliId, string body)
        => new()
        {
            ChannelAccountId = account,
            ProviderThreadId = "thread-1",
            ProviderUserId = "user-1",
            DisplayName = "Khách",
            ProviderMessageId = providerId,
            ProviderCliMessageId = cliId,
            Body = body,
            SentAt = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero),
        };

    private async Task<Seeded> SeedConversationAsync(string slug, string? body = null)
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
            ExternalAccountUid = "uid-account",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        ApplyInboundResult inbound = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, Inbound(accountId, "prov-in-1", "cli-in-1", body ?? "xin chào")).ConfigureAwait(false);
        return new Seeded(organization, accountId, inbound.ConversationId, inbound.MessageId);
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

    private sealed record Seeded(OrganizationId Organization, Guid AccountId, Guid ConversationId, Guid InboundMessageId);
}
