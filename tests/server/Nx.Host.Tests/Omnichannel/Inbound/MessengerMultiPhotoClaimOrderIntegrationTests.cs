// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>
/// The photos of one Messenger message, staged by the Sidecar's processor into PostgreSQL, are claimed in the order Meta sent
/// them, by the media pass and by the host.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MessengerMultiPhotoClaimOrderIntegrationTests : IAsyncLifetime
{
    private const int Photos = 12;

    // A fixed permutation of 0..11: the order the rows are rewritten in, which also moves where they lie in the table.
    private static readonly int[] s_shuffled = [7, 2, 11, 4, 0, 9, 5, 1, 10, 3, 8, 6];

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;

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
    public async Task ManyPhotos_AreClaimedAsSent_ByTheMediaPassAndTheHost()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', 'album-{organization.Value:N}', 'Organization album', 1);").ConfigureAwait(true);
        _ = await new PostgresChannelAccountStore(_runtimeDataSource!).UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = account,
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Page",
            ExternalAccountUid = "1000",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(true);
        PostgresInboundEventStore events = new(_runtimeDataSource!);
        PostgresInboundMediaStore media = new(_runtimeDataSource!);
        string[] sent = [.. Enumerable.Range(1, Photos).Select(static i => "https://cdn.test/" + i.ToString(CultureInfo.InvariantCulture))];
        string attachments = string.Join(',', sent.Select(static url => "{\"type\":\"image\",\"payload\":{\"url\":\"" + url + "\"}}"));

        await MessengerMultiPhotoInboundTests.StageWithTheSidecarAsync(
            events,
            new PostgresExternalChannelAccountResolver(_runtimeDataSource!),
            "{\"object\":\"page\",\"entry\":[{\"id\":\"1000\",\"messaging\":[{\"sender\":{\"id\":\"2000\"},\"timestamp\":1800000000000,"
            + "\"message\":{\"mid\":\"mid.album\",\"attachments\":[" + attachments + "]}}]}]}").ConfigureAwait(true);
        foreach (int i in s_shuffled)
        {
            await this.ExecAsync($"UPDATE omni_inbound_event SET last_error = '' WHERE organization_id = '{organization.Value}' AND payload #>> '{{attachments,0,sourceUrl}}' = '{sent[i]}';").ConfigureAwait(true);
        }

        IReadOnlyList<InboundEventRecord> forMedia = await media.ClaimMediaEventsAsync(organization, account, Photos).ConfigureAwait(true);

        Assert.Equal(sent, forMedia.Select(static e => Assert.Single(Parse(e).Attachments!).SourceUrl));

        // The media pass is done with them in another order; each keeps its place in the queue.
        foreach (int i in s_shuffled)
        {
            InboundEventPayload payload = Parse(forMedia[i]);
            string rehosted = JsonSerializer.Serialize(
                payload with { Attachments = [new InboundEventAttachment("image")] },
                OmnichannelPayloadJsonContext.Default.InboundEventPayload);
            Assert.True(await media.CompleteMediaAsync(organization, forMedia[i].Id, rehosted, null).ConfigureAwait(true));
        }

        IReadOnlyList<InboundEventRecord> forHost = await events.ClaimInboundEventsAsync(organization, Photos).ConfigureAwait(true);

        Assert.Equal(forMedia.Select(static e => e.ProviderEventKey), forHost.Select(static e => e.ProviderEventKey));
    }

    private static InboundEventPayload Parse(InboundEventRecord record)
        => JsonSerializer.Deserialize(record.PayloadJson, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection connection = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(sql, connection);
            _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
