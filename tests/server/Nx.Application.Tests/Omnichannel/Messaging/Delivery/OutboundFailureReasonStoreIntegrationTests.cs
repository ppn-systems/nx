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

/// <summary>The reason is stored on the message by every statement that ends it failed or partially sent (real PostgreSQL, forced RLS).</summary>
[Trait("Category", "Integration")]
public sealed class OutboundFailureReasonStoreIntegrationTests : IAsyncLifetime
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

    [Fact]
    public async Task SingleJob_StoresTheReasonWithTheFailureAndMovesTheChangeCursor()
    {
        Sent s = await this.SeedAsync("single", withAttachment: false).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        ChannelMessageRecord before = await this.MessageAsync(s).ConfigureAwait(true);
        Assert.Equal(DeliveryFailureReason.None, before.FailureReason);

        await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, s.FirstJob, OutboundFailureCodes.WindowClosed, null).ConfigureAwait(true);

        ChannelMessageRecord after = await this.MessageAsync(s).ConfigureAwait(true);
        Assert.Equal((DeliveryState.Failed, DeliveryFailureReason.ReplyWindowClosed), (after.DeliveryState, after.FailureReason));
        Assert.True(after.ModSeq > before.ModSeq);
    }

    [Fact]
    public async Task SingleJob_ScheduledForARetry_HasNoReason()
    {
        Sent s = await this.SeedAsync("retrying", withAttachment: false).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);

        await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, s.FirstJob, OutboundFailureCodes.TransportError, DateTimeOffset.UtcNow.AddMinutes(1)).ConfigureAwait(true);

        ChannelMessageRecord message = await this.MessageAsync(s).ConfigureAwait(true);
        Assert.Equal((DeliveryState.Pending, DeliveryFailureReason.None), (message.DeliveryState, message.FailureReason));
    }

    [Fact]
    public async Task ManyJobs_EachMessageGetsTheReason_AndAnotherOrganizationIsUntouched()
    {
        Sent a = await this.SeedAsync("many-a", withAttachment: false).ConfigureAwait(true);
        Sent b = await this.SeedAsync("many-b", withAttachment: false).ConfigureAwait(true);
        _ = await this.ClaimAsync(a).ConfigureAwait(true);
        _ = await this.ClaimAsync(b).ConfigureAwait(true);

        await _stores!.OutboundJobs.FailOutboundJobsAsync(a.Organization, [a.FirstJob, b.FirstJob], OutboundFailureCodes.RateLimited).ConfigureAwait(true);

        ChannelMessageRecord own = await this.MessageAsync(a).ConfigureAwait(true);
        ChannelMessageRecord foreign = await this.MessageAsync(b).ConfigureAwait(true);
        Assert.Equal((DeliveryState.Failed, DeliveryFailureReason.Throttled), (own.DeliveryState, own.FailureReason));
        Assert.Equal((DeliveryState.Pending, DeliveryFailureReason.None), (foreign.DeliveryState, foreign.FailureReason));
    }

    [Theory]
    [InlineData(false, DeliveryFailureReason.Other)]
    [InlineData(true, DeliveryFailureReason.OutcomeUnknown)]
    public async Task StaleClaim_StoresTheReason(bool sendStarted, DeliveryFailureReason expected)
    {
        Sent s = await this.SeedAsync("stale-" + sendStarted, withAttachment: false).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        if (sendStarted)
        {
            Assert.True(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, s.FirstJob).ConfigureAwait(true));
        }

        // One attempt is allowed, so an unstarted claim fails instead of being queued again.
        _ = await _stores!.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 1).ConfigureAwait(true);

        ChannelMessageRecord message = await this.MessageAsync(s).ConfigureAwait(true);
        Assert.Equal((DeliveryState.Failed, expected), (message.DeliveryState, message.FailureReason));
    }

    [Theory]
    [InlineData(false, DeliveryFailureReason.AccountReconnectRequired)]
    [InlineData(true, DeliveryFailureReason.OutcomeUnknown)]
    public async Task InactiveAccount_StoresTheReason(bool sendStarted, DeliveryFailureReason expected)
    {
        Sent s = await this.SeedAsync("inactive-" + sendStarted, withAttachment: false).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        if (sendStarted)
        {
            Assert.True(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, s.FirstJob).ConfigureAwait(true));
        }

        _ = await _stores!.OutboundJobs.FailStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, OutboundFailureCodes.AccountNotActive).ConfigureAwait(true);

        ChannelMessageRecord message = await this.MessageAsync(s).ConfigureAwait(true);
        Assert.Equal((DeliveryState.Failed, expected), (message.DeliveryState, message.FailureReason));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AttachmentPartFailed_TheMessageKeepsTheAttachmentReason(bool batched)
    {
        Sent s = await this.SeedAsync("attachment-" + batched, withAttachment: true).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);

        if (batched)
        {
            await _stores!.OutboundJobs.FailOutboundJobsAsync(s.Organization, [s.FirstJob], OutboundFailureCodes.AttachmentTooLarge).ConfigureAwait(true);
        }
        else
        {
            await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, s.FirstJob, OutboundFailureCodes.AttachmentTooLarge, null).ConfigureAwait(true);
        }

        ChannelMessageRecord message = await this.MessageAsync(s).ConfigureAwait(true);
        Assert.Equal((DeliveryState.Failed, DeliveryFailureReason.AttachmentRefused), (message.DeliveryState, message.FailureReason));
    }

    [Fact]
    public async Task TextPartFailed_ThePartiallySentMessageHasTheTextReason()
    {
        Sent s = await this.SeedAsync("text", withAttachment: true).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, s.FirstJob, "prov-file", string.Empty).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);

        await _stores.OutboundJobs.FailOutboundJobAsync(s.Organization, s.TextJob, OutboundFailureCodes.SendOutcomeUnknown, null).ConfigureAwait(true);

        ChannelMessageRecord message = await this.MessageAsync(s).ConfigureAwait(true);
        Assert.Equal((DeliveryState.PartiallySent, DeliveryFailureReason.OutcomeUnknown), (message.DeliveryState, message.FailureReason));
    }

    [Fact]
    public async Task SentMessage_HasNoReason_AlsoWhenALateCompletionFollowsAFailure()
    {
        Sent s = await this.SeedAsync("sent", withAttachment: false).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, s.FirstJob, OutboundFailureCodes.SendOutcomeUnknown, null).ConfigureAwait(true);

        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Organization, s.FirstJob, "prov-late", "cli-late").ConfigureAwait(true);

        ChannelMessageRecord message = await this.MessageAsync(s).ConfigureAwait(true);
        Assert.Equal((DeliveryState.Sent, DeliveryFailureReason.None), (message.DeliveryState, message.FailureReason));
    }

    [Fact]
    public async Task LateTextCompletion_ClearsTheReasonOfAPartiallySentMessage()
    {
        Sent s = await this.SeedAsync("late-text", withAttachment: true).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, s.FirstJob, "prov-file", string.Empty).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        Assert.True(await _stores.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, s.TextJob).ConfigureAwait(true));
        _ = await _stores.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 1).ConfigureAwait(true);
        ChannelMessageRecord stale = await this.MessageAsync(s).ConfigureAwait(true);
        Assert.Equal((DeliveryState.PartiallySent, DeliveryFailureReason.OutcomeUnknown), (stale.DeliveryState, stale.FailureReason));

        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Organization, s.TextJob, "prov-text", "cli-text").ConfigureAwait(true);

        ChannelMessageRecord message = await this.MessageAsync(s).ConfigureAwait(true);
        Assert.Equal((DeliveryState.Sent, DeliveryFailureReason.None), (message.DeliveryState, message.FailureReason));
    }

    private async Task<ChannelMessageRecord> MessageAsync(Sent s)
        => (await _stores!.Messages.GetMessageAsync(s.Organization, s.MessageId).ConfigureAwait(false))!;

    private Task<IReadOnlyList<OutboundJobRecord>> ClaimAsync(Sent s) => _stores!.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 50);

    private async Task<Sent> SeedAsync(string slug, bool withAttachment)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);").ConfigureAwait(false);
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Fanpage",
            ExternalAccountUid = "page-" + Guid.CreateVersion7().ToString("N"),
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        ApplyInboundResult inbound = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, new InboundMessageInput
        {
            ChannelAccountId = accountId,
            ProviderThreadId = "1234567",
            ProviderUserId = "1234567",
            DisplayName = "Khách",
            ProviderMessageId = "prov-in-1",
            ProviderCliMessageId = "cli-in-1",
            Body = "xin chào",
            SentAt = new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero),
        }).ConfigureAwait(false);

        Guid file = Guid.CreateVersion7();
        await this.ExecAsync($"WITH uploader AS (INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', gen_random_uuid(), 'Uploader', 1, 2) RETURNING id) INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at) SELECT '{organization.Value}', '{file}', id, 4, 'test/{file:N}', 'f.png', 'image/png', 10, 2, now(), now() FROM uploader;").ConfigureAwait(false);
        ChannelAttachment attachment = new(file, "bang-gia.pdf", "application/pdf", 2048);
        AppendOutboundResult reply = (await _stores.OutboundMessages.AppendOutboundMessageAsync(
            organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "bảng giá", withAttachment ? attachment : null, null, true, []).ConfigureAwait(false))!.Value;
        Guid textJob = withAttachment
            ? await this.ScalarAsync<Guid>($"SELECT id FROM omni_outbound_job WHERE message_id = '{reply.MessageId}' AND part = 2;").ConfigureAwait(false)
            : Guid.Empty;
        return new Sent(organization, accountId, reply.MessageId, reply.JobId!.Value, textJob);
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

    private sealed record Sent(OrganizationId Organization, Guid AccountId, Guid MessageId, Guid FirstJob, Guid TextJob);
}
