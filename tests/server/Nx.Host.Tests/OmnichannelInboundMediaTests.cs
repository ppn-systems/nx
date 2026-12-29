// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Npgsql;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Storage;
using Nx.Host.Composition;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>
/// PostgreSQL-backed tests for how the inbound worker consumes payload V1 (legacy URL attachments) and V2 (re-hosted
/// <c>OmniMedia</c> objects, no provider URL).
/// </summary>
[Trait("Category", "Integration")]
public sealed class OmnichannelInboundMediaTests : IAsyncLifetime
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
    public async Task TextPayload_IsProcessed()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("text").ConfigureAwait(true);
        await this.EnqueueAsync(organization, account, "m1", Payload("m1", "xin chào", "chat.text", [])).ConfigureAwait(true);

        int created = await this.CreateWorker().ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, created);
        (_, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Equal("xin chào", message.Body);
        Assert.Null(message.AttachmentObjectId);
    }

    [Fact]
    public async Task UnstoredAttachment_IsProcessedWithPlaceholderAndNoObject()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("unstored").ConfigureAwait(true);
        await this.EnqueueAsync(
            organization,
            account,
            "m1",
            Payload("m1", null, "chat.photo", [new InboundEventAttachment("chat.photo", "a.jpg")])).ConfigureAwait(true);

        int created = await this.CreateWorker().ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, created);
        (_, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Equal("[chat.photo]", message.Body);
        Assert.Null(message.AttachmentObjectId);
    }

    [Fact]
    public async Task CommittedOmniMediaObject_IsLinkedToTheMessage()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("ok").ConfigureAwait(true);
        StorageObjectId media = await this.InsertOmniMediaAsync(organization).ConfigureAwait(true);
        await this.EnqueueAsync(
            organization,
            account,
            "m1",
            Payload("m1", null, "chat.photo", [new InboundEventAttachment("chat.photo", "a.png", media.Value, "image/png", 5)])).ConfigureAwait(true);

        int created = await this.CreateWorker().ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, created);
        (_, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Equal(media.Value, message.AttachmentObjectId);
        Assert.Equal("image/png", message.AttachmentContentType);
        Assert.DoesNotContain("[chat.photo]", message.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ObjectOfAnotherOrganization_IsIgnoredAndThePlaceholderIsKept()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("foreign-a").ConfigureAwait(true);
        (OrganizationId otherOrganization, _) = await this.SeedAccountAsync("foreign-b").ConfigureAwait(true);
        StorageObjectId foreign = await this.InsertOmniMediaAsync(otherOrganization).ConfigureAwait(true);
        await this.EnqueueAsync(
            organization,
            account,
            "m1",
            Payload("m1", null, "chat.photo", [new InboundEventAttachment("chat.photo", "a.png", foreign.Value, "image/png", 5)])).ConfigureAwait(true);

        _ = await this.CreateWorker().ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        (_, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Null(message.AttachmentObjectId);
        Assert.Equal("[chat.photo]", message.Body);
    }

    [Fact]
    public async Task MissingObject_IsIgnoredAndThePlaceholderIsKept()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("missing").ConfigureAwait(true);
        await this.EnqueueAsync(
            organization,
            account,
            "m1",
            Payload("m1", null, "chat.photo", [new InboundEventAttachment("chat.photo", "a.png", Guid.CreateVersion7(), "image/png", 5)])).ConfigureAwait(true);

        _ = await this.CreateWorker().ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        (_, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Null(message.AttachmentObjectId);
        Assert.Equal("[chat.photo]", message.Body);
    }

    private static string Payload(string messageId, string? text, string msgType, IReadOnlyList<InboundEventAttachment> attachments)
        => JsonSerializer.Serialize(
            new InboundEventPayload(InboundEventPayload.CurrentVersion, "thread-1", messageId, ContactName: "Khách Hàng", TimestampMs: 1_800_000_000_000, Text: text, Placeholder: "[" + msgType + "]", Attachments: attachments),
            OmnichannelPayloadJsonContext.Default.InboundEventPayload);

    private OmnichannelInboundWorker CreateWorker()
        => new(
            _stores!.Registry,
            _stores.InboundEvents,
            _stores.InboundMessages,
            _stores.Media,
            _stores.Conversations,
            _stores.Messages,
            new IdleListener(), _realtime, _realtime, Substitute.For<IDealRealtimeNotifier>(), _time, s_sweepInterval, NullLogger.Instance, Substitute.For<IRoutingService>(), Substitute.For<IInboxQueryStore>());

    private async Task EnqueueAsync(OrganizationId organization, Guid account, string key, string payload)
        => Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "msg:" + key, payload).ConfigureAwait(false));

    private async Task<StorageObjectId> InsertOmniMediaAsync(OrganizationId organization)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        await _stores!.Media.InsertOmniMediaObjectAsync(
            organization,
            new StorageObjectRecord
            {
                OrganizationId = organization,
                Id = id,
                UploaderId = default,
                Purpose = StorageObjectPurpose.OmniMedia,
                ObjectKey = StorageDomainPolicy.BuildObjectKey(organization, StorageObjectPurpose.OmniMedia, id),
                OriginalFileName = "a.png",
                ContentType = "image/png",
                SizeBytes = 5,
                Status = StorageObjectStatus.Committed,
                CreatedAt = _time.GetUtcNow(),
            }).ConfigureAwait(false);
        return id;
    }

    private async Task<(OrganizationId Organization, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return (organization, accountId);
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
