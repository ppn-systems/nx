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
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence;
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
/// PostgreSQL-backed tests for how the inbound worker consumes a Messenger payload re-hosted by the connector (committed
/// <c>OmniMedia</c> object, no provider URL).
/// </summary>
[Trait("Category", "Integration")]
public sealed class MessengerInboundMediaTests : IAsyncLifetime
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
    public async Task RehostedPayload_AttachesCommittedOmniMedia_ToTheInboxMessage()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("media-ok").ConfigureAwait(true);
        StorageObjectId media = await this.InsertOmniMediaAsync(organization).ConfigureAwait(true);
        await this.EnqueueAsync(organization, account, "m1", Payload(null, Attachment(media.Value))).ConfigureAwait(true);

        int created = await this.CreateWorker().ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, created);
        (_, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Equal(media.Value, message.AttachmentObjectId);
        Assert.Equal("image/jpeg", message.AttachmentContentType);
        Assert.Equal(string.Empty, message.Body);
    }

    [Fact]
    public async Task RehostedPayload_WithObjectOfAnotherOrganization_FallsBackToPlaceholder()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("media-foreign-a").ConfigureAwait(true);
        (OrganizationId otherOrganization, _) = await this.SeedAccountAsync("media-foreign-b").ConfigureAwait(true);
        StorageObjectId foreign = await this.InsertOmniMediaAsync(otherOrganization).ConfigureAwait(true);
        await this.EnqueueAsync(organization, account, "m1", Payload(null, Attachment(foreign.Value))).ConfigureAwait(true);

        _ = await this.CreateWorker().ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        (_, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Null(message.AttachmentObjectId);
        Assert.Equal("[image]", message.Body);
    }

    [Fact]
    public async Task RehostedPayload_WithPendingOrWrongPurposeObject_FallsBackToPlaceholder()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("media-pending").ConfigureAwait(true);
        StorageObjectId pending = await this.InsertOmniMediaAsync(organization).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE storage_object SET status = 1 WHERE organization_id = '{organization.Value}' AND id = '{pending.Value}';").ConfigureAwait(true);
        await this.EnqueueAsync(organization, account, "m1", Payload(null, Attachment(pending.Value))).ConfigureAwait(true);

        _ = await this.CreateWorker().ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        (_, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Null(message.AttachmentObjectId);
        Assert.Equal("[image]", message.Body);

        // A non-OmniMedia object (a member's chat upload) can only exist with an uploader, so the purpose rule is checked on the applier.
        OrganizationId other = OrganizationId.NewVersion7();
        StorageObjectRecord chat = new()
        {
            OrganizationId = other,
            Id = StorageObjectId.NewVersion7(),
            UploaderId = MemberId.NewVersion7(),
            Purpose = StorageObjectPurpose.ChatAttachment,
            ObjectKey = "k",
            OriginalFileName = "f.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 1,
            Status = StorageObjectStatus.Committed,
            CreatedAt = _time.GetUtcNow(),
        };
        IMediaObjectStore mediaStore = Substitute.For<IMediaObjectStore>();
        _ = mediaStore.GetMediaObjectAsync(other, chat.Id.Value, Arg.Any<CancellationToken>()).Returns(chat);
        IInboundMessageStore messages = Substitute.For<IInboundMessageStore>();
        InboundMessageInput? applied = null;
        _ = messages.ApplyInboundMessageAsync(other, Arg.Do<InboundMessageInput>(i => applied = i), Arg.Any<CancellationToken>())
            .Returns(new ApplyInboundResult(true, Guid.Empty, 1, Guid.Empty, InboundPlacement.Appended));
        InboundEventApplier applier = new(messages, mediaStore, _time, NullLogger.Instance);
        InboundEventRecord inbound = new()
        {
            OrganizationId = other,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            ProviderEventKey = "msg:m1",
            PayloadJson = Payload(null, Attachment(chat.Id.Value)),
            ChannelKind = ChannelKind.FacebookPage,
        };

        _ = await applier.ApplyAsync(other, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.NotNull(applied);
        Assert.Null(applied.AttachmentObjectId);
        Assert.Equal("[image]", applied.Body);
    }

    [Fact]
    public async Task RehostedPayload_WithEmptyObjectId_KeepsPlaceholder()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("media-empty").ConfigureAwait(true);
        await this.EnqueueAsync(organization, account, "m1", Payload(null, Attachment(Guid.Empty))).ConfigureAwait(true);

        _ = await this.CreateWorker().ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true);

        (_, ChannelMessageRecord message) = Assert.Single(_realtime.Messages);
        Assert.Null(message.AttachmentObjectId);
        Assert.Equal("[image]", message.Body);
    }

    [Fact]
    public async Task AttachmentSurvivesPayloadRedaction()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("redact").ConfigureAwait(true);
        StorageObjectId media = await this.InsertOmniMediaAsync(organization).ConfigureAwait(true);
        await this.EnqueueAsync(organization, account, "m1", Payload(null, Attachment(media.Value))).ConfigureAwait(true);
        Assert.Equal(1, await this.CreateWorker().ProcessOrganizationAsync(organization, CancellationToken.None).ConfigureAwait(true));

        // processed_at is the database clock; the redactor runs on the injected clock 25 hours later.
        _time.SetUtcNow(DateTimeOffset.UtcNow + TimeSpan.FromHours(25));
        await new InboundPayloadRedactor(_stores!.InboundEvents, _time, NullLogger.Instance).RedactIfDueAsync(organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("{}", await this.ScalarAsync<string>($"SELECT payload::text FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(
            media.Value,
            await this.ScalarAsync<Guid>($"SELECT attachment_object_id FROM omni_message WHERE organization_id = '{organization.Value}' AND provider_message_id = 'mid-m1';").ConfigureAwait(true));
    }

    private static InboundEventAttachment Attachment(Guid objectId)
        => new("image", "image.jpg", objectId, "image/jpeg", 5);

    private static string Payload(string? text, params InboundEventAttachment[] attachments)
        => JsonSerializer.Serialize(
            new InboundEventPayload(InboundEventPayload.CurrentVersion, "psid-1", "mid-m1", TimestampMs: 1_800_000_000_000, Text: text, Placeholder: "[image]", Attachments: attachments),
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
                OriginalFileName = "image.jpg",
                ContentType = "image/jpeg",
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
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Page",
            ExternalAccountUid = "page-" + organization.Value.ToString("N"),
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return (organization, accountId);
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
