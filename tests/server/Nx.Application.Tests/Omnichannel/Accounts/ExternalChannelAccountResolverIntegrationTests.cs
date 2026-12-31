// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Persistence.Migrations;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Accounts;

[Trait("Category", "Integration")]
public sealed class ExternalChannelAccountResolverIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresChannelAccountStore? _accounts;
    private PostgresExternalChannelAccountResolver? _resolver;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnection = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnection);
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);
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

        NpgsqlConnectionStringBuilder runtime = new(adminConnection) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _accounts = new PostgresChannelAccountStore(_runtime);
        _resolver = new PostgresExternalChannelAccountResolver(_runtime);
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (_admin is not null)
        {
            await _admin.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task FacebookAccountUpsert_FillsRegistryExternalUid_AndFindAsyncResolvesIt()
    {
        OrganizationId organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        Guid account = Guid.CreateVersion7();
        _ = await _accounts!.UpsertChannelAccountAsync(NewAccount(organization, account, ChannelKind.FacebookPage, "PAGE-1")).ConfigureAwait(true);

        (OrganizationId OrganizationId, Guid ChannelAccountId)? found =
            await _resolver!.FindAsync(ChannelKind.FacebookPage, "PAGE-1").ConfigureAwait(true);

        _ = Assert.NotNull(found);
        Assert.Equal(organization, found.Value.OrganizationId);
        Assert.Equal(account, found.Value.ChannelAccountId);
    }

    [Fact]
    public async Task FindAsync_UnknownUid_ReturnsNull()
        => Assert.Null(await _resolver!.FindAsync(ChannelKind.FacebookPage, "NO-SUCH-PAGE").ConfigureAwait(true));

    [Fact]
    public async Task FindAsync_ZaloKindWithSameUid_IsNotReturnedForFacebookKind()
    {
        OrganizationId organization = await this.SeedOrganizationAsync().ConfigureAwait(true);
        _ = await _accounts!.UpsertChannelAccountAsync(NewAccount(organization, Guid.CreateVersion7(), ChannelKind.ZaloPersonal, "SHARED-UID")).ConfigureAwait(true);

        Assert.Null(await _resolver!.FindAsync(ChannelKind.FacebookPage, "SHARED-UID").ConfigureAwait(true));
        _ = Assert.NotNull(await _resolver.FindAsync(ChannelKind.ZaloPersonal, "SHARED-UID").ConfigureAwait(true));
    }

    [Fact]
    public async Task SamePageInSecondOrganization_ViolatesUniqueIndexInsideTheUpsertTransaction()
    {
        OrganizationId organizationA = await this.SeedOrganizationAsync().ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync().ConfigureAwait(true);
        _ = await _accounts!.UpsertChannelAccountAsync(NewAccount(organizationA, Guid.CreateVersion7(), ChannelKind.FacebookPage, "PAGE-DUP")).ConfigureAwait(true);

        Guid second = Guid.CreateVersion7();
        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(
            () => _accounts.UpsertChannelAccountAsync(NewAccount(organizationB, second, ChannelKind.FacebookPage, "PAGE-DUP"))).ConfigureAwait(true);

        Assert.Equal("23505", ex.SqlState);
        long rows = await this.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_account WHERE organization_id = '{organizationB.Value}';").ConfigureAwait(true);
        Assert.Equal(0, rows);
        long registry = await this.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_account_registry WHERE channel_account_id = '{second}';").ConfigureAwait(true);
        Assert.Equal(0, registry);
    }

    [Fact]
    public async Task SameZaloUidInTwoOrganizations_StillAllowed()
    {
        OrganizationId organizationA = await this.SeedOrganizationAsync().ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync().ConfigureAwait(true);

        _ = await _accounts!.UpsertChannelAccountAsync(NewAccount(organizationA, Guid.CreateVersion7(), ChannelKind.ZaloPersonal, "ZALO-UID")).ConfigureAwait(true);
        _ = await _accounts.UpsertChannelAccountAsync(NewAccount(organizationB, Guid.CreateVersion7(), ChannelKind.ZaloPersonal, "ZALO-UID")).ConfigureAwait(true);

        long rows = await this.ScalarAsync<long>("SELECT count(*) FROM omni_channel_account_registry WHERE external_account_uid = 'ZALO-UID';").ConfigureAwait(true);
        Assert.Equal(2, rows);
    }

    [Fact]
    public async Task Migration_AppliedTwice_IsIdempotent()
    {
        IReadOnlyList<string> before = await SchemaCatalogDump.ReadAsync(_admin!).ConfigureAwait(true);
        await SqlMigrationRunner.MigrateAsync(_admin!).ConfigureAwait(true);
        IReadOnlyList<string> after = await SchemaCatalogDump.ReadAsync(_admin!).ConfigureAwait(true);

        Assert.Equal(before, after);
    }

    private static ChannelAccountRecord NewAccount(OrganizationId organization, Guid id, ChannelKind kind, string uid)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            Kind = kind,
            DisplayName = "Account",
            ExternalAccountUid = uid,
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        };

    private async Task<OrganizationId> SeedOrganizationAsync()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', 'ext-{organization.Value:N}', 'Ext test', 1);").ConfigureAwait(false);
        return organization;
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection connection = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, connection);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection connection = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, connection);
            return (T)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }
}
