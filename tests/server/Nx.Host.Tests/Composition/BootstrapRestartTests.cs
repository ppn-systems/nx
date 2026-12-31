// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests.Composition;

/// <summary>Every start of the host bootstraps with the same values; only the first may create an account.</summary>
[Trait("Category", "Integration")]
public sealed class BootstrapRestartTests : IAsyncLifetime
{
    private const string Slug = "restart-organization";
    private const string Email = "owner@restart.example";

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Theory]
    // The email changed by an administrator, erased with the owner's data (which also disables), and a disabled owner.
    [InlineData("UPDATE member SET email_normalized = 'renamed@restart.example'")]
    [InlineData("UPDATE member SET email_normalized = NULL, password_hash = NULL, status = 3")]
    [InlineData("UPDATE member SET status = 3")]
    public async Task SecondStart_AfterTheFirstOwnerChanged_CreatesNoAccount(string change)
    {
        await this.StartHostAsync(Options()).ConfigureAwait(true);
        List<string> before = await this.MembersAsync(Slug).ConfigureAwait(true);
        _ = Assert.Single(before);
        await this.ExecuteAsync(change).ConfigureAwait(true);

        await this.StartHostAsync(Options()).ConfigureAwait(true);

        Assert.Equal(before, await this.MembersAsync(Slug).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoStartsAtOnce_OnAnEmptyDatabase_CreateOneOrganizationAndOneOwner()
    {
        for (int round = 0; round < 8; round++)
        {
            string slug = "race-" + round;
            using Barrier barrier = new(2);
            Task Start() => Task.Run(async () =>
            {
                _ = barrier.SignalAndWait(TimeSpan.FromSeconds(30));
                await this.StartHostAsync(Options(slug)).ConfigureAwait(false);
            });

            await Task.WhenAll(Start(), Start()).ConfigureAwait(true);

            _ = Assert.Single(await this.MembersAsync(slug).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task StartCutOffAfterTheOrganizationWasCreated_IsCompletedByTheNextOne()
    {
        await this.ExecuteAsync(
            $"INSERT INTO organization (id, slug, name, status, permission_epoch, created_at) VALUES ('{Guid.CreateVersion7()}', '{Slug}', 'Cut off', 1, 1, now())")
            .ConfigureAwait(true);

        await this.StartHostAsync(Options()).ConfigureAwait(true);

        _ = Assert.Single(await this.MembersAsync(Slug).ConfigureAwait(true));
    }

    [Fact]
    public async Task SecondOrganization_IsUntouchedByAnotherOrganizationsRestart()
    {
        await this.StartHostAsync(Options("other-organization")).ConfigureAwait(true);
        List<string> other = await this.MembersAsync("other-organization").ConfigureAwait(true);
        await this.StartHostAsync(Options()).ConfigureAwait(true);
        await this.ExecuteAsync(
            "UPDATE member SET email_normalized = NULL WHERE organization_id = (SELECT id FROM organization WHERE slug = '" + Slug + "')")
            .ConfigureAwait(true);

        await this.StartHostAsync(Options()).ConfigureAwait(true);

        Assert.Equal(other, await this.MembersAsync("other-organization").ConfigureAwait(true));
        _ = Assert.Single(await this.MembersAsync(Slug).ConfigureAwait(true));
    }

    private static HostOptions Options(string slug = Slug) => new()
    {
        BootstrapOrganizationSlug = slug,
        BootstrapOwnerEmail = Email,
        BootstrapOwnerPassword = "Restart-Owner-Passw0rd!",
    };

    private Task StartHostAsync(HostOptions options)
        => IdentityComposition.BootstrapAsync(options, PostgresStores.Create(_dataSource!), new CapturingLogger(), CancellationToken.None);

    private async Task ExecuteAsync(string sql)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<List<string>> MembersAsync(string slug)
    {
        using NpgsqlCommand command = _dataSource!.CreateCommand(
            "SELECT m.id::text FROM member m JOIN organization o ON o.id = m.organization_id WHERE o.slug = $1 ORDER BY m.id");
        _ = command.Parameters.AddWithValue(slug);
        NpgsqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            List<string> ids = [];
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                ids.Add(reader.GetString(0));
            }

            return ids;
        }
    }
}
