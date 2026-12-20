// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class InboxContactMergeChainIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresInboxQueryStore? _query;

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

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
            MaxPoolSize = 100,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _query = new PostgresInboxQueryStore(_runtimeDataSource);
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
    public async Task Chain_OfEightHops_ResolvesToRoot_ForBothResolvePaths()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("chain8").ConfigureAwait(true);
        Guid[] ids = await this.ChainAsync(organization, 8).ConfigureAwait(true);

        ContactProfile? profile = await _query!.GetContactAsync(organization, ids[0]).ConfigureAwait(true);
        Assert.NotNull(profile);
        Assert.Equal(ids[8], profile.Id);
        Assert.Equal("root", profile.DisplayName);

        ContactProfile? updated = await _query.UpdateContactAsync(organization, ids[0], "renamed", null, s_now).ConfigureAwait(true);
        Assert.NotNull(updated);
        Assert.Equal(ids[8], updated.Id);
        Assert.Equal("renamed", updated.DisplayName);
        Assert.Equal("renamed", await this.DisplayNameAsync(organization, ids[8]).ConfigureAwait(true));
    }

    [Fact]
    public async Task Chain_OfNineHops_FailsClosedToNull_ForBothResolvePaths()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("chain9").ConfigureAwait(true);
        Guid[] ids = await this.ChainAsync(organization, 9).ConfigureAwait(true);

        Assert.Null(await _query!.GetContactAsync(organization, ids[0]).ConfigureAwait(true));
        Assert.Null(await _query.UpdateContactAsync(organization, ids[0], "renamed", null, s_now).ConfigureAwait(true));

        for (int i = 0; i < 9; i++)
        {
            Assert.Equal($"c{i}", await this.DisplayNameAsync(organization, ids[i]).ConfigureAwait(true));
        }

        Assert.Equal("root", await this.DisplayNameAsync(organization, ids[9]).ConfigureAwait(true));

        ContactProfile? closer = await _query.GetContactAsync(organization, ids[1]).ConfigureAwait(true);
        Assert.NotNull(closer);
        Assert.Equal(ids[9], closer.Id);
    }

    [Fact]
    public async Task MergeCycle_FailsClosedToNull()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("cycle").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        await this.InsertContactAsync(organization, a, "A", null).ConfigureAwait(true);
        await this.InsertContactAsync(organization, b, "B", a).ConfigureAwait(true);
        await this.ExecAsync(
            "UPDATE omni_contact SET merged_into_id = @m WHERE organization_id = @o AND id = @id",
            ("m", b),
            ("o", organization.Value),
            ("id", a)).ConfigureAwait(true);

        Assert.Null(await _query!.GetContactAsync(organization, a).ConfigureAwait(true));
        Assert.Null(await _query.GetContactAsync(organization, b).ConfigureAwait(true));
    }

    [Fact]
    public async Task MergedIntoPointingAtAnotherOrganizationsContact_IsNeverFollowed()
    {
        OrganizationId organizationA = await this.SeedOrganizationAsync("xorg-a").ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync("xorg-b").ConfigureAwait(true);
        Guid foreign = Guid.CreateVersion7();
        Guid local = Guid.CreateVersion7();
        await this.InsertContactAsync(organizationB, foreign, "FOREIGN", null).ConfigureAwait(true);
        await this.InsertContactAsync(organizationA, local, "local", foreign).ConfigureAwait(true);

        Assert.Null(await _query!.GetContactAsync(organizationA, local).ConfigureAwait(true));
        Assert.Null(await _query.UpdateContactAsync(organizationA, local, "pwn", null, s_now).ConfigureAwait(true));
        Assert.Equal("FOREIGN", await this.DisplayNameAsync(organizationB, foreign).ConfigureAwait(true));
        Assert.Equal("local", await this.DisplayNameAsync(organizationA, local).ConfigureAwait(true));

        ContactProfile? own = await _query.GetContactAsync(organizationB, foreign).ConfigureAwait(true);
        Assert.NotNull(own);
        Assert.Equal(foreign, own.Id);
        Assert.Equal("FOREIGN", own.DisplayName);
        Assert.Null(await _query.GetContactAsync(organizationB, local).ConfigureAwait(true));
    }

    [Fact]
    public async Task ChainThatCrossesIntoAnotherOrganizationMidWay_FailsClosedToNull()
    {
        OrganizationId organizationA = await this.SeedOrganizationAsync("mid-a").ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync("mid-b").ConfigureAwait(true);
        Guid foreign = Guid.CreateVersion7();
        Guid a1 = Guid.CreateVersion7();
        Guid a0 = Guid.CreateVersion7();
        await this.InsertContactAsync(organizationB, foreign, "FOREIGN", null).ConfigureAwait(true);
        await this.InsertContactAsync(organizationA, a1, "a1", foreign).ConfigureAwait(true);
        await this.InsertContactAsync(organizationA, a0, "a0", a1).ConfigureAwait(true);

        Assert.Null(await _query!.GetContactAsync(organizationA, a0).ConfigureAwait(true));
        Assert.Null(await _query.GetContactAsync(organizationA, a1).ConfigureAwait(true));
    }

    [Fact]
    public async Task SameIdInBothOrganizations_ResolvesOnlyWithinTheAskingOrganization()
    {
        OrganizationId organizationA = await this.SeedOrganizationAsync("same-a").ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync("same-b").ConfigureAwait(true);
        Guid shared = Guid.CreateVersion7();
        Guid local = Guid.CreateVersion7();
        await this.InsertContactAsync(organizationA, shared, "A-root", null).ConfigureAwait(true);
        await this.InsertContactAsync(organizationB, shared, "B-root", null).ConfigureAwait(true);
        await this.InsertContactAsync(organizationA, local, "local", shared).ConfigureAwait(true);

        ContactProfile? viaA = await _query!.GetContactAsync(organizationA, local).ConfigureAwait(true);
        Assert.NotNull(viaA);
        Assert.Equal("A-root", viaA.DisplayName);

        ContactProfile? viaB = await _query.GetContactAsync(organizationB, shared).ConfigureAwait(true);
        Assert.NotNull(viaB);
        Assert.Equal("B-root", viaB.DisplayName);
    }

    private async Task<OrganizationId> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);
        return organization;
    }

    private Task InsertContactAsync(OrganizationId organization, Guid id, string displayName, Guid? mergedInto)
        => this.ExecAsync(
            "INSERT INTO omni_contact (organization_id, id, display_name, merged_into_id) VALUES (@o, @id, @n, @m)",
            ("o", organization.Value),
            ("id", id),
            ("n", displayName),
            ("m", mergedInto));

    /// <summary>Inserts <paramref name="hops"/> + 1 contacts <c>c0..cN</c>; <c>c{i}</c> merges into <c>c{i+1}</c>; the last is the root.</summary>
    private async Task<Guid[]> ChainAsync(OrganizationId organization, int hops)
    {
        Guid[] ids = new Guid[hops + 1];
        for (int i = 0; i <= hops; i++)
        {
            ids[i] = Guid.CreateVersion7();
        }

        await this.InsertContactAsync(organization, ids[hops], "root", null).ConfigureAwait(false);
        for (int i = hops - 1; i >= 0; i--)
        {
            await this.InsertContactAsync(organization, ids[i], $"c{i}", ids[i + 1]).ConfigureAwait(false);
        }

        return ids;
    }

    private async Task<string?> DisplayNameAsync(OrganizationId organization, Guid id)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new("SELECT display_name FROM omni_contact WHERE organization_id = @o AND id = @id", conn);
            _ = cmd.Parameters.AddWithValue("o", organization.Value);
            _ = cmd.Parameters.AddWithValue("id", id);
            return (string?)await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        }
    }

    private async Task ExecAsync(string sql, params (string Name, object? Value)[] parameters)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach ((string name, object? value) in parameters)
            {
                _ = cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
