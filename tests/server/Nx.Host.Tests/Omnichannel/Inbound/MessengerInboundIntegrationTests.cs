// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Npgsql;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Host.Composition;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>PostgreSQL-backed tests of the Messenger inbound path: claim by channel kind, translation, quotes and isolation.</summary>
[Trait("Category", "Integration")]
public sealed class MessengerInboundIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_sweepInterval = TimeSpan.FromMinutes(30);

    private readonly PostgresTestDatabase _postgres = new();

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private OmnichannelStores? _stores;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string admin = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(admin);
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
        NpgsqlConnectionStringBuilder runtime = new(admin) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _stores = OmnichannelComposition.CreateStores(_runtimeDataSource);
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
    public async Task ClaimInboundEvents_FacebookAccount_ReturnsFacebookPageKind()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("claim-fb", ChannelKind.FacebookPage, "page-1").ConfigureAwait(true);
        await this.StageAsync(organization, account, Payload("psid-1", "mid-1")).ConfigureAwait(true);

        IReadOnlyList<InboundEventRecord> claimed = await _stores!.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true);

        Assert.Equal(ChannelKind.FacebookPage, Assert.Single(claimed).ChannelKind);
    }

    [Fact]
    public async Task ClaimInboundEvents_ZaloAccount_ReturnsZaloPersonalKind()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("claim-zalo", ChannelKind.ZaloPersonal, "uid-1").ConfigureAwait(true);
        await this.StageAsync(organization, account, Payload("psid-1", "mid-1")).ConfigureAwait(true);

        IReadOnlyList<InboundEventRecord> claimed = await _stores!.InboundEvents.ClaimInboundEventsAsync(organization, 10).ConfigureAwait(true);

        Assert.Equal(ChannelKind.ZaloPersonal, Assert.Single(claimed).ChannelKind);
    }

    [Fact]
    public async Task Worker_MessengerMessage_CreatesConversationContactIdentityAndMessage()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("create", ChannelKind.FacebookPage, "page-1").ConfigureAwait(true);
        InboundEventPayload payload = Payload("psid-1", "mid-1");
        await this.StageAsync(organization, account, payload).ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());

        Assert.Equal(1, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        string o = organization.Value.ToString();
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation WHERE organization_id = '{o}' AND provider_thread_id = 'psid-1' AND channel_account_id = '{account}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT last_inbound_at IS NOT NULL AND state = {(short)ConversationState.Open} FROM omni_conversation WHERE organization_id = '{o}';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{o}' AND provider_message_id = 'mid-1' AND body = 'hello' AND direction = {(short)MessageDirection.Inbound} AND created_at = to_timestamp({payload.TimestampMs} / 1000.0);").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_identity WHERE organization_id = '{o}' AND provider_user_id = 'psid-1';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_contact WHERE organization_id = '{o}';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{o}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
        _ = Assert.Single(_realtime.Messages);
    }

    [Fact]
    public async Task Worker_DisabledFacebookPage_CreatesNoConversationContactIdentityOrMessage()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("disabled", ChannelKind.FacebookPage, "page-1").ConfigureAwait(true);
        await _stores!.Accounts.SetChannelAccountStateAsync(organization, account, ChannelAccountState.Disabled, "disconnected").ConfigureAwait(true);
        await this.StageAsync(organization, account, Payload("psid-1", "mid-1")).ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());

        Assert.Equal(0, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        string o = organization.Value.ToString();
        foreach (string table in new[] { "omni_conversation", "omni_message", "omni_contact", "omni_channel_identity" })
        {
            Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM {table} WHERE organization_id = '{o}';").ConfigureAwait(true));
        }

        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{o}' AND processed_at IS NOT NULL AND dead_lettered_at IS NULL AND attempts = 1;").ConfigureAwait(true));
        Assert.Empty(_realtime.Messages);
    }

    [Fact]
    public async Task Worker_DisabledFacebookPageThenReconnected_DeliversLaterEvents()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("reconnect", ChannelKind.FacebookPage, "page-1").ConfigureAwait(true);
        await _stores!.Accounts.SetChannelAccountStateAsync(organization, account, ChannelAccountState.Disabled, "disconnected").ConfigureAwait(true);
        await this.StageAsync(organization, account, Payload("psid-1", "mid-1")).ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());
        Assert.Equal(0, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        await _stores.Accounts.SetChannelAccountStateAsync(organization, account, ChannelAccountState.Active, string.Empty).ConfigureAwait(true);
        await this.StageAsync(organization, account, Payload("psid-1", "mid-2")).ConfigureAwait(true);
        Assert.Equal(1, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        string o = organization.Value.ToString();
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{o}';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{o}' AND provider_message_id = 'mid-2';").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{o}' AND provider_message_id = 'mid-1';").ConfigureAwait(true));
        _ = Assert.Single(_realtime.Messages);
    }

    [Fact]
    public async Task Worker_DisabledPageInOrganizationA_DoesNotAffectActivePageInOrganizationB()
    {
        (OrganizationId organizationA, Guid pageA) = await this.SeedAsync("dis-a", ChannelKind.FacebookPage, "page-da").ConfigureAwait(true);
        (OrganizationId organizationB, Guid pageB) = await this.SeedAsync("dis-b", ChannelKind.FacebookPage, "page-db").ConfigureAwait(true);
        await _stores!.Accounts.SetChannelAccountStateAsync(organizationA, pageA, ChannelAccountState.Disabled, "disconnected").ConfigureAwait(true);
        await this.StageAsync(organizationA, pageA, Payload("psid-1", "mid-a")).ConfigureAwait(true);
        await this.StageAsync(organizationB, pageB, Payload("psid-1", "mid-b")).ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());

        Assert.Equal(0, await worker.ProcessOrganizationAsync(organizationA, CancellationToken.None).ConfigureAwait(true));
        Assert.Equal(1, await worker.ProcessOrganizationAsync(organizationB, CancellationToken.None).ConfigureAwait(true));

        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organizationA.Value}';").ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organizationB.Value}' AND provider_message_id = 'mid-b';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Worker_MessengerAttachmentOnly_StoresTypedPlaceholderAndNoUrl()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("attach", ChannelKind.FacebookPage, "page-1").ConfigureAwait(true);
        InboundEventPayload payload = Payload("psid-1", "mid-1") with { Text = null, Placeholder = "[image]", Attachments = [new InboundEventAttachment("image", SourceUrl: "https://cdn.example.com/token/a.jpg")] };
        await this.StageAsync(organization, account, payload).ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());

        // A fresh event that still carries a source URL is held for the connector's media re-hosting ...
        Assert.Equal(0, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));

        // ... and applied with its placeholder once the hold has expired (connector down or too slow).
        await this.ExecAsync($"UPDATE omni_inbound_event SET received_at = now() - interval '11 minutes' WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);
        Assert.Equal(1, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        Assert.Equal("[image]", await this.ScalarAsync<string>($"SELECT body FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT attachment_object_id IS NULL FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>("SELECT count(*) FROM omni_message WHERE body LIKE '%https://%';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Worker_MessengerReplyToKnownMid_LinksQuotedMessage()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("quote", ChannelKind.FacebookPage, "page-1").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());
        await this.StageAsync(organization, account, Payload("psid-1", "mid-1")).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);
        await this.StageAsync(organization, account, Payload("psid-1", "mid-2") with { QuotedMessageId = "mid-1" }).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.True(await this.ScalarAsync<bool>(
            $"SELECT m2.quoted_message_id = m1.id FROM omni_message m1, omni_message m2 WHERE m1.organization_id = '{organization.Value}' AND m2.organization_id = '{organization.Value}' AND m1.provider_message_id = 'mid-1' AND m2.provider_message_id = 'mid-2';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Worker_MessengerReplyToUnknownMid_LeavesQuoteNull()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("quote-unknown", ChannelKind.FacebookPage, "page-1").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());
        await this.StageAsync(organization, account, Payload("psid-1", "mid-2") with { QuotedMessageId = "never-staged" }).ConfigureAwait(true);

        Assert.Equal(1, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        Assert.True(await this.ScalarAsync<bool>($"SELECT quoted_message_id IS NULL FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Worker_MessengerReplyToMidOfAnotherConversation_LeavesQuoteNull()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("quote-other", ChannelKind.FacebookPage, "page-1").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());
        await this.StageAsync(organization, account, Payload("psid-1", "mid-1")).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);
        await this.StageAsync(organization, account, Payload("psid-2", "mid-2") with { QuotedMessageId = "mid-1" }).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT quoted_message_id IS NULL FROM omni_message WHERE organization_id = '{organization.Value}' AND provider_message_id = 'mid-2';").ConfigureAwait(true));
    }

    // The Zalo connector names the quoted message by the id that message was stored with; the worker links them for that platform too.
    [Fact]
    public async Task Worker_ZaloQuote_LinksAStoredMessage_AndStoresAnUnknownOneWithoutALink()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("quote-zalo", ChannelKind.ZaloPersonal, "uid-1").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());
        await this.StageAsync(organization, account, Payload("thread-1", "6500000000001")).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);
        await this.StageAsync(organization, account, Payload("thread-1", "6500000000002") with { QuotedMessageId = "6500000000001" }).ConfigureAwait(true);
        await this.StageAsync(organization, account, Payload("thread-1", "6500000000003") with { QuotedMessageId = "6599999999999" }).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        string o = organization.Value.ToString();
        Assert.Equal(3L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{o}';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>(
            $"SELECT m2.quoted_message_id = m1.id FROM omni_message m1, omni_message m2 WHERE m1.organization_id = '{o}' AND m2.organization_id = '{o}' AND m1.provider_message_id = '6500000000001' AND m2.provider_message_id = '6500000000002';").ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT quoted_message_id IS NULL FROM omni_message WHERE organization_id = '{o}' AND provider_message_id = '6500000000003';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Worker_DuplicateMid_IsIdempotent()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("dup", ChannelKind.FacebookPage, "page-1").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());
        InboundEventPayload payload = Payload("psid-1", "mid-1");
        Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "mid-1", Serialize(payload)).ConfigureAwait(true));
        Assert.False(await _stores.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "mid-1", Serialize(payload)).ConfigureAwait(true));
        Assert.Equal(1, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        Assert.True(await _stores.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "history:mid-1", Serialize(payload)).ConfigureAwait(true));
        Assert.Equal(0, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}' AND processed_at IS NOT NULL;").ConfigureAwait(true));
        _ = Assert.Single(_realtime.Messages);
    }

    [Fact]
    public async Task Worker_SamePsidOnTwoPages_CreatesTwoContactsAndConversations()
    {
        (OrganizationId organization, Guid pageA) = await this.SeedAsync("two-pages", ChannelKind.FacebookPage, "page-a").ConfigureAwait(true);
        Guid pageB = await this.AddAccountAsync(organization, ChannelKind.FacebookPage, "page-b").ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());
        await this.StageAsync(organization, pageA, Payload("psid-1", "mid-a")).ConfigureAwait(true);
        await this.StageAsync(organization, pageB, Payload("psid-1", "mid-b")).ConfigureAwait(true);

        Assert.Equal(2, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        string o = organization.Value.ToString();
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_identity WHERE organization_id = '{o}';").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_contact WHERE organization_id = '{o}';").ConfigureAwait(true));
        Assert.Equal(2L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation WHERE organization_id = '{o}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Worker_CrossOrganization_NeverMixesRowsOrQuotes()
    {
        (OrganizationId organizationA, Guid pageA) = await this.SeedAsync("x-a", ChannelKind.FacebookPage, "page-xa").ConfigureAwait(true);
        (OrganizationId organizationB, Guid pageB) = await this.SeedAsync("x-b", ChannelKind.FacebookPage, "page-xb").ConfigureAwait(true);
        await this.StageAsync(organizationA, pageA, Payload("psid-1", "mid-1")).ConfigureAwait(true);
        await this.StageAsync(organizationB, pageB, Payload("psid-1", "mid-1") with { QuotedMessageId = "mid-1" }).ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());

        Assert.Equal(1, await worker.ProcessOrganizationAsync(organizationB, CancellationToken.None).ConfigureAwait(true));
        Assert.True(await this.ScalarAsync<bool>($"SELECT processed_at IS NULL AND attempts = 0 FROM omni_inbound_event WHERE organization_id = '{organizationA.Value}';").ConfigureAwait(true));
        Assert.Equal(1, await worker.ProcessOrganizationAsync(organizationA, CancellationToken.None).ConfigureAwait(true));

        foreach (OrganizationId organization in new[] { organizationA, organizationB })
        {
            string o = organization.Value.ToString();
            Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_conversation WHERE organization_id = '{o}';").ConfigureAwait(true));
            Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{o}';").ConfigureAwait(true));
            Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_contact WHERE organization_id = '{o}';").ConfigureAwait(true));
        }

        Assert.True(await this.ScalarAsync<bool>($"SELECT quoted_message_id IS NULL FROM omni_message WHERE organization_id = '{organizationB.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task Worker_UnknownKindInDatabase_DeadLettersWithUnsupportedChannelKind()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("unknown-kind", ChannelKind.FacebookPage, "page-1").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_channel_account SET channel_kind = 9 WHERE organization_id = '{organization.Value}' AND id = '{account}';").ConfigureAwait(true);
        await this.StageAsync(organization, account, Payload("psid-1", "mid-1")).ConfigureAwait(true);
        using OmnichannelInboundWorker worker = this.CreateWorker(new RecordingLogger());

        Assert.Equal(0, await worker.ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        Assert.True(await this.ScalarAsync<bool>($"SELECT dead_lettered_at IS NOT NULL AND last_error = 'unsupported_channel_kind' FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    private static InboundEventPayload Payload(string psid, string mid)
        => new(InboundEventPayload.CurrentVersion, psid, mid, TimestampMs: 1_800_000_000_000, Text: "hello", Placeholder: "[message]");

    private static string Serialize(InboundEventPayload payload)
        => JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);

    private async Task StageAsync(OrganizationId organization, Guid account, InboundEventPayload payload)
        => Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, payload.MessageId, Serialize(payload)).ConfigureAwait(false));

    private async Task<(OrganizationId Organization, Guid AccountId)> SeedAsync(string slug, ChannelKind kind, string externalUid)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);
        return (organization, await this.AddAccountAsync(organization, kind, externalUid).ConfigureAwait(false));
    }

    private async Task<Guid> AddAccountAsync(OrganizationId organization, ChannelKind kind, string externalUid)
    {
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = kind,
            DisplayName = "Account",
            ExternalAccountUid = externalUid,
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return accountId;
    }

    private OmnichannelInboundWorker CreateWorker(ILogger logger)
        => new(
            new PostgresOrganizationDirectory(_runtimeDataSource!),
            _stores!.InboundEvents,
            _stores.InboundMessages,
            _stores.Media,
            _stores.Conversations,
            _stores.Messages,
            new IdleListener(), _realtime, _realtime, Substitute.For<IDealRealtimeNotifier>(), _time, s_sweepInterval, logger, Substitute.For<IRoutingService>(), Substitute.For<IInboxStore>());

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
            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)value!;
        }
    }

    private sealed class IdleListener : IPostgresNotificationListener
    {
        public Task RunAsync(
            IReadOnlyList<string> channels,
            Func<string, string, CancellationToken, Task> onNotification,
            Func<CancellationToken, Task> onConnected,
            CancellationToken ct)
            => Task.Delay(Timeout.Infinite, ct);
    }
}
