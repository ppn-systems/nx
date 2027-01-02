// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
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
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging.Delivery;

/// <summary><c>FailOutboundJob</c> only applies to a job that is still claimed (real PostgreSQL, forced RLS).</summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelOutboundFailGuardStoreIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_zero = TimeSpan.Zero;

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailOutboundJob_OnSentJob_IsNoOp(bool withRetry)
    {
        Seeded s = await this.SeedConversationAsync("sent").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, job.Id, "prov-1", "cli-1").ConfigureAwait(true);
        DateTime dueBefore = await this.ScalarAsync<DateTime>($"SELECT due_at FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true);
        DateTime updatedBefore = await this.ScalarAsync<DateTime>($"SELECT updated_at FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true);

        DateTimeOffset? retryAt = withRetry ? DateTimeOffset.UtcNow.AddSeconds(30) : null;
        await _stores.OutboundJobs.FailOutboundJobAsync(s.Organization, job.Id, OutboundFailureCodes.ProviderApiError, retryAt).ConfigureAwait(true);

        Assert.Equal(3, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal(string.Empty, await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal("prov-1", await this.ScalarAsync<string>($"SELECT provider_message_id FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal(dueBefore, await this.ScalarAsync<DateTime>($"SELECT due_at FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal(updatedBefore, await this.ScalarAsync<DateTime>($"SELECT updated_at FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal(DeliveryState.Sent, (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!.DeliveryState);
        Assert.Empty(await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task FailOutboundJob_OnSweepFailedJob_DoesNotResurrect()
    {
        Seeded s = await this.SeedConversationAsync("swept").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        Assert.True(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, job.Id).ConfigureAwait(true));
        _ = await _stores.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 4).ConfigureAwait(true);
        Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));

        await _stores.OutboundJobs.FailOutboundJobAsync(s.Organization, job.Id, OutboundFailureCodes.ProviderApiError, DateTimeOffset.UtcNow.AddSeconds(30)).ConfigureAwait(true);

        Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal("send_outcome_unknown", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Empty(await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 10).ConfigureAwait(true));
        Assert.Equal(DeliveryState.Failed, (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!.DeliveryState);
    }

    [Fact]
    public async Task FailOutboundJob_OnRequeuedJob_IsNoOp()
    {
        Seeded s = await this.SeedConversationAsync("requeued").ConfigureAwait(true);
        (_, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        _ = await _stores!.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 4).ConfigureAwait(true);
        Assert.Equal(1, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));

        await _stores.OutboundJobs.FailOutboundJobAsync(s.Organization, job.Id, OutboundFailureCodes.ProviderApiError, null).ConfigureAwait(true);

        Assert.Equal(1, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal("lease_expired", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        OutboundJobRecord again = Assert.Single(await _stores.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 10).ConfigureAwait(true));
        Assert.Equal(job.Id, again.Id);
        Assert.Equal(2, again.Attempts);
    }

    [Fact]
    public async Task FailOutboundJob_OnClaimedJob_Permanent_FailsJobAndMessage()
    {
        Seeded s = await this.SeedConversationAsync("permanent").ConfigureAwait(true);
        (AppendOutboundResult reply, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);

        await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, job.Id, OutboundFailureCodes.ProviderApiError, null).ConfigureAwait(true);

        Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal(OutboundFailureCodes.ProviderApiError, await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal(DeliveryState.Failed, (await _stores.Messages.GetMessageAsync(s.Organization, reply.MessageId).ConfigureAwait(true))!.DeliveryState);
    }

    [Fact]
    public async Task FailOutboundJob_OnClaimedJob_WithRetry_RequeuesWithDueAt()
    {
        Seeded s = await this.SeedConversationAsync("retry").ConfigureAwait(true);
        (_, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);
        DateTimeOffset retryAt = new(DateTimeOffset.UtcNow.AddMinutes(5).UtcDateTime.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero);

        await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, job.Id, "transport_error", retryAt).ConfigureAwait(true);

        Assert.Equal(1, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.Equal(retryAt.UtcDateTime, await this.ScalarAsync<DateTime>($"SELECT due_at FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT claimed_at IS NULL FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task FailOutboundJob_AsOtherOrganization_IsNoOp()
    {
        Seeded a = await this.SeedConversationAsync("iso-a").ConfigureAwait(true);
        Seeded b = await this.SeedConversationAsync("iso-b").ConfigureAwait(true);
        (_, OutboundJobRecord jobA) = await this.ReplyAndClaimAsync(a).ConfigureAwait(true);

        await _stores!.OutboundJobs.FailOutboundJobAsync(b.Organization, jobA.Id, OutboundFailureCodes.ProviderApiError, null).ConfigureAwait(true);

        Assert.Equal(2, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{jobA.Id}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task FailOutboundJobs_OnTwoClaimedJobs_FailsBothJobsAndMessages()
    {
        Seeded s = await this.SeedConversationAsync("batch").ConfigureAwait(true);
        ((AppendOutboundResult firstReply, OutboundJobRecord first), (AppendOutboundResult secondReply, OutboundJobRecord second)) = await this.ReplyTwiceAndClaimAsync(s).ConfigureAwait(true);

        await _stores!.OutboundJobs.FailOutboundJobsAsync(s.Organization, [first.Id, second.Id], "account_not_active").ConfigureAwait(true);

        foreach (Guid id in new[] { first.Id, second.Id })
        {
            Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{id}';").ConfigureAwait(true));
            Assert.Equal("account_not_active", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{id}';").ConfigureAwait(true));
            Assert.True(await this.ScalarAsync<bool>($"SELECT claimed_at IS NULL FROM omni_outbound_job WHERE id = '{id}';").ConfigureAwait(true));
        }

        Assert.Equal(DeliveryState.Failed, (await _stores.Messages.GetMessageAsync(s.Organization, firstReply.MessageId).ConfigureAwait(true))!.DeliveryState);
        Assert.Equal(DeliveryState.Failed, (await _stores.Messages.GetMessageAsync(s.Organization, secondReply.MessageId).ConfigureAwait(true))!.DeliveryState);
    }

    [Fact]
    public async Task FailOutboundJobs_SkipsJobsThatAreNotClaimed()
    {
        Seeded s = await this.SeedConversationAsync("batch-skip").ConfigureAwait(true);
        ((AppendOutboundResult claimedReply, OutboundJobRecord claimed), (AppendOutboundResult sentReply, OutboundJobRecord sent)) = await this.ReplyTwiceAndClaimAsync(s).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, sent.Id, "prov-1", "cli-1").ConfigureAwait(true);

        await _stores.OutboundJobs.FailOutboundJobsAsync(s.Organization, [claimed.Id, sent.Id], "account_not_active").ConfigureAwait(true);

        Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{claimed.Id}';").ConfigureAwait(true));
        Assert.Equal(DeliveryState.Failed, (await _stores.Messages.GetMessageAsync(s.Organization, claimedReply.MessageId).ConfigureAwait(true))!.DeliveryState);
        Assert.Equal(3, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{sent.Id}';").ConfigureAwait(true));
        Assert.Equal(string.Empty, await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{sent.Id}';").ConfigureAwait(true));
        Assert.Equal(DeliveryState.Sent, (await _stores.Messages.GetMessageAsync(s.Organization, sentReply.MessageId).ConfigureAwait(true))!.DeliveryState);
    }

    [Fact]
    public async Task FailOutboundJobs_AsOtherOrganization_IsNoOp()
    {
        Seeded a = await this.SeedConversationAsync("batch-iso-a").ConfigureAwait(true);
        Seeded b = await this.SeedConversationAsync("batch-iso-b").ConfigureAwait(true);
        (_, OutboundJobRecord jobA) = await this.ReplyAndClaimAsync(a).ConfigureAwait(true);

        await _stores!.OutboundJobs.FailOutboundJobsAsync(b.Organization, [jobA.Id], "account_not_active").ConfigureAwait(true);

        Assert.Equal(2, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{jobA.Id}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task FailOutboundJobs_WithEmptyIds_IsNoOp()
    {
        Seeded s = await this.SeedConversationAsync("batch-empty").ConfigureAwait(true);
        (_, OutboundJobRecord job) = await this.ReplyAndClaimAsync(s).ConfigureAwait(true);

        await _stores!.OutboundJobs.FailOutboundJobsAsync(s.Organization, [], "account_not_active").ConfigureAwait(true);

        Assert.Equal(2, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{job.Id}';").ConfigureAwait(true));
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

    private async Task<Seeded> SeedConversationAsync(string slug)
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
        ApplyInboundResult inbound = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, Inbound(accountId, "prov-in-1", "cli-in-1", "xin chào")).ConfigureAwait(false);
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
