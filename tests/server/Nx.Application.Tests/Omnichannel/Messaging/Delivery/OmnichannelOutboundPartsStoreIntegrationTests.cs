// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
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

/// <summary>The ordered attachment-then-text outbound parts of one message (real PostgreSQL, forced RLS).</summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelOutboundPartsStoreIntegrationTests : IAsyncLifetime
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
    public async Task SplitMessage_TextPartIsNotClaimableBeforeAttachmentPartIsSent()
    {
        Split s = await this.SeedSplitAsync("order").ConfigureAwait(true);

        OutboundJobRecord first = Assert.Single(await this.ClaimAsync(s).ConfigureAwait(true));
        Assert.Equal(s.AttachmentJob, first.Id);
        Assert.Empty(await this.ClaimAsync(s).ConfigureAwait(true));

        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, s.AttachmentJob, "prov-file", string.Empty).ConfigureAwait(true);

        OutboundJobRecord second = Assert.Single(await this.ClaimAsync(s).ConfigureAwait(true));
        Assert.Equal(s.TextJob, second.Id);
    }

    [Fact]
    public async Task AttachmentPartRetryPending_TextPartStaysUnclaimable()
    {
        Split s = await this.SeedSplitAsync("retry").ConfigureAwait(true);
        _ = Assert.Single(await this.ClaimAsync(s).ConfigureAwait(true));

        await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, s.AttachmentJob, "media_unavailable", DateTimeOffset.UtcNow.AddSeconds(-1)).ConfigureAwait(true);

        OutboundJobRecord again = Assert.Single(await this.ClaimAsync(s).ConfigureAwait(true));
        Assert.Equal(s.AttachmentJob, again.Id);
        Assert.Equal(2, again.Attempts);
        Assert.Equal(1, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{s.TextJob}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task BothPartsSent_MarksMessageSentOnlyAfterTheSecond()
    {
        Split s = await this.SeedSplitAsync("both").ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);

        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, s.AttachmentJob, "prov-file", "cli-file").ConfigureAwait(true);

        ChannelMessageRecord afterFirst = (await _stores.Messages.GetMessageAsync(s.Organization, s.MessageId).ConfigureAwait(true))!;
        Assert.Equal(DeliveryState.Pending, afterFirst.DeliveryState);
        Assert.Equal("prov-file", afterFirst.ProviderMessageId);

        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        await _stores.OutboundJobs.CompleteOutboundJobAsync(s.Organization, s.TextJob, "prov-text", "cli-text").ConfigureAwait(true);

        ChannelMessageRecord afterSecond = (await _stores.Messages.GetMessageAsync(s.Organization, s.MessageId).ConfigureAwait(true))!;
        Assert.Equal(DeliveryState.Sent, afterSecond.DeliveryState);
        Assert.Equal("prov-file", afterSecond.ProviderMessageId);
        Assert.Equal("cli-file", afterSecond.ProviderCliMessageId);
    }

    [Fact]
    public async Task AttachmentPartFailedPermanently_FailsTextPartAndMessage()
    {
        Split s = await this.SeedSplitAsync("attfail").ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);

        await _stores!.OutboundJobs.FailOutboundJobAsync(s.Organization, s.AttachmentJob, "attachment_content_mismatch", null).ConfigureAwait(true);

        Assert.Equal(4, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{s.TextJob}';").ConfigureAwait(true));
        Assert.Equal("previous_part_failed", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{s.TextJob}';").ConfigureAwait(true));
        Assert.Equal(DeliveryState.Failed, (await _stores.Messages.GetMessageAsync(s.Organization, s.MessageId).ConfigureAwait(true))!.DeliveryState);
        Assert.Empty(await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task TextPartFailedPermanently_MessagePartiallySentAndAttachmentJobStaysSent()
    {
        Split s = await this.SeedSplitAsync("textfail").ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, s.AttachmentJob, "prov-file", string.Empty).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);

        await _stores.OutboundJobs.FailOutboundJobAsync(s.Organization, s.TextJob, "text_too_long", null).ConfigureAwait(true);

        Assert.Equal(3, await this.ScalarAsync<short>($"SELECT state FROM omni_outbound_job WHERE id = '{s.AttachmentJob}';").ConfigureAwait(true));
        Assert.Equal("prov-file", await this.ScalarAsync<string>($"SELECT provider_message_id FROM omni_outbound_job WHERE id = '{s.AttachmentJob}';").ConfigureAwait(true));
        ChannelMessageRecord message = (await _stores.Messages.GetMessageAsync(s.Organization, s.MessageId).ConfigureAwait(true))!;
        Assert.Equal(DeliveryState.PartiallySent, message.DeliveryState);
        Assert.Equal("prov-file", message.ProviderMessageId);
        Assert.Empty(await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task StaleStartedAttachmentPart_FailsAsSendOutcomeUnknownAndNeverRequeues()
    {
        Split s = await this.SeedSplitAsync("stale").ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        Assert.True(await _stores!.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, s.AttachmentJob).ConfigureAwait(true));

        OutboundReclaimResult result = await _stores.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 4).ConfigureAwait(true);

        Assert.Equal(new OutboundReclaimResult(0, 1), result);
        Assert.Equal("send_outcome_unknown", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{s.AttachmentJob}';").ConfigureAwait(true));
        Assert.Equal("previous_part_failed", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{s.TextJob}';").ConfigureAwait(true));
        Assert.Equal(DeliveryState.Failed, (await _stores.Messages.GetMessageAsync(s.Organization, s.MessageId).ConfigureAwait(true))!.DeliveryState);
        Assert.Empty(await this.ClaimAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task StaleStartedTextPart_AfterAttachmentSent_MessagePartiallySent()
    {
        Split s = await this.SeedSplitAsync("stalepartial").ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, s.AttachmentJob, "prov-file", string.Empty).ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);
        Assert.True(await _stores.OutboundJobs.MarkOutboundSendStartedAsync(s.Organization, s.TextJob).ConfigureAwait(true));

        _ = await _stores.OutboundJobs.ReclaimStaleOutboundJobsAsync(s.Organization, s.AccountId, s_zero, s_zero, 4).ConfigureAwait(true);

        Assert.Equal("send_outcome_unknown", await this.ScalarAsync<string>($"SELECT last_error FROM omni_outbound_job WHERE id = '{s.TextJob}';").ConfigureAwait(true));
        Assert.Equal(DeliveryState.PartiallySent, (await _stores.Messages.GetMessageAsync(s.Organization, s.MessageId).ConfigureAwait(true))!.DeliveryState);
    }

    [Fact]
    public async Task CompletingAttachmentPart_NotifiesOutboundChannelWithIdsOnly()
    {
        Split s = await this.SeedSplitAsync("notify").ConfigureAwait(true);
        _ = await this.ClaimAsync(s).ConfigureAwait(true);

        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            List<string> received = [];
            listener.Notification += (_, e) =>
            {
                lock (received)
                {
                    received.Add($"{e.Channel}|{e.Payload}");
                }
            };
            using (NpgsqlCommand listen = new("LISTEN nx_omni_outbound;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            await _stores!.OutboundJobs.CompleteOutboundJobAsync(s.Organization, s.AttachmentJob, "prov-file", string.Empty).ConfigureAwait(true);

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            while (true)
            {
                lock (received)
                {
                    if (received.Count >= 1)
                    {
                        break;
                    }
                }

                await listener.WaitAsync(timeout.Token).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            lock (received)
            {
                string expected = $"nx_omni_outbound|{s.Organization.Value}:{s.TextJob}:{s.AccountId}";
                Assert.Equal(expected, received[0]);
                string[] ids = received[0].Split('|')[1].Split(':');
                Assert.Equal(3, ids.Length);
                Assert.All(ids, id => Assert.True(Guid.TryParse(id, out _)));
            }
        }
    }

    [Fact]
    public async Task ClaimOfAnotherOrganization_ReturnsNeitherPart()
    {
        Split a = await this.SeedSplitAsync("iso-a").ConfigureAwait(true);
        Split b = await this.SeedSplitAsync("iso-b").ConfigureAwait(true);

        IReadOnlyList<OutboundJobRecord> foreign = await _stores!.OutboundJobs.ClaimOutboundJobsAsync(b.Organization, a.AccountId, 50).ConfigureAwait(true);

        Assert.Empty(foreign);
        OutboundJobRecord own = Assert.Single(await this.ClaimAsync(a).ConfigureAwait(true));
        Assert.Equal(a.AttachmentJob, own.Id);
    }

    private Task<IReadOnlyList<OutboundJobRecord>> ClaimAsync(Split s) => _stores!.OutboundJobs.ClaimOutboundJobsAsync(s.Organization, s.AccountId, 50);

    private async Task<Split> SeedSplitAsync(string slug)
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
            organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "bảng giá", attachment, null, true, []).ConfigureAwait(false))!.Value;
        Guid textJob = await this.ScalarAsync<Guid>($"SELECT id FROM omni_outbound_job WHERE message_id = '{reply.MessageId}' AND part = 2;").ConfigureAwait(false);
        Assert.Equal(1, await this.ScalarAsync<short>($"SELECT part FROM omni_outbound_job WHERE id = '{reply.JobId}';").ConfigureAwait(false));
        return new Split(organization, accountId, reply.MessageId, reply.JobId!.Value, textJob);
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

    private sealed record Split(OrganizationId Organization, Guid AccountId, Guid MessageId, Guid AttachmentJob, Guid TextJob);
}
