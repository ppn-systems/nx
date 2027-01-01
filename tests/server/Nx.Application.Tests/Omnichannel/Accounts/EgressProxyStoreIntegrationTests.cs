// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Accounts;

[Trait("Category", "Integration")]
public sealed class EgressProxyStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 3, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();
    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresEgressProxyStore _proxies = null!;
    private PostgresChannelAccountStore _accounts = null!;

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
        _proxies = new PostgresEgressProxyStore(_runtime);
        _accounts = new PostgresChannelAccountStore(_runtime);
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
    public async Task Proxy_IsStored_AssignedAndAudited_WithIdsOnly()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("px-a").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        EgressProxyRecord proxy = New(organization) with { EncryptedCredentials = [1, 2, 3] };

        Assert.Equal(EgressProxyChange.Applied, await _proxies.CreateEgressProxyAsync(proxy, by, s_now).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.Applied, await _proxies.SetChannelAccountProxyAsync(organization, account, proxy.Id, by, s_now).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.Unchanged, await _proxies.SetChannelAccountProxyAsync(organization, account, proxy.Id, by, s_now).ConfigureAwait(true));

        EgressProxyUsage usage = Assert.Single(await _proxies.ListEgressProxiesAsync(organization).ConfigureAwait(true));
        Assert.Equal(1, usage.AccountCount);
        Assert.Equal([1, 2, 3], usage.Proxy.EncryptedCredentials!);
        Assert.Equal(proxy.Id, (await _accounts.GetChannelAccountAsync(organization, account).ConfigureAwait(true))!.EgressProxyId);
        Assert.Equal(new EgressProxyBinding(proxy.Id, 1), (await _proxies.ListProxyBindingsAsync(organization).ConfigureAwait(true))[account]);

        Assert.Equal(EgressProxyChange.Conflict, await _proxies.DeleteEgressProxyAsync(organization, proxy.Id, by, s_now).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.Applied, await _proxies.UpdateEgressProxyAsync(proxy with { Port = 9000, Revision = 2 }, 1, by, s_now).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.Conflict, await _proxies.UpdateEgressProxyAsync(proxy with { Port = 9001, Revision = 2 }, 1, by, s_now).ConfigureAwait(true));
        Assert.Equal(new EgressProxyBinding(proxy.Id, 2), (await _proxies.ListProxyBindingsAsync(organization).ConfigureAwait(true))[account]);
        Assert.Equal(EgressProxyChange.Applied, await _proxies.SetChannelAccountProxyAsync(organization, account, null, by, s_now).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.Applied, await _proxies.DeleteEgressProxyAsync(organization, proxy.Id, by, s_now).ConfigureAwait(true));

        List<string> audits = await this.TextRowsAsync("SELECT audit_log::text FROM audit_log WHERE action BETWEEN 58 AND 61").ConfigureAwait(true);
        Assert.Equal(5, audits.Count);
        // One action covers assignment and removal; the detail tells them apart.
        _ = Assert.Single(audits, static row => row.Contains("removed", StringComparison.Ordinal) && row.Contains("true", StringComparison.Ordinal) && !row.Contains("false", StringComparison.Ordinal));
        Assert.All(audits, static row =>
        {
            Assert.DoesNotContain("proxy-host", row, StringComparison.Ordinal);
            Assert.DoesNotContain("Office", row, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AnotherOrganization_CannotReadOrWrite()
    {
        (OrganizationId owner, Guid account) = await this.SeedAsync("px-own").ConfigureAwait(true);
        (OrganizationId other, Guid otherAccount) = await this.SeedAsync("px-other").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        EgressProxyRecord proxy = New(owner);
        Assert.Equal(EgressProxyChange.Applied, await _proxies.CreateEgressProxyAsync(proxy, by, s_now).ConfigureAwait(true));

        Assert.Empty(await _proxies.ListEgressProxiesAsync(other).ConfigureAwait(true));
        Assert.Null(await _proxies.GetEgressProxyAsync(other, proxy.Id).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.Conflict, await _proxies.UpdateEgressProxyAsync(proxy with { OrganizationId = other }, 1, by, s_now).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.NotFound, await _proxies.DeleteEgressProxyAsync(other, proxy.Id, by, s_now).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.NotFound, await _proxies.SetChannelAccountProxyAsync(other, otherAccount, proxy.Id, by, s_now).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.NotFound, await _proxies.SetChannelAccountProxyAsync(other, account, null, by, s_now).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.NotFound, await _proxies.TryCreateProxyCheckAsync(Check(other, proxy.Id), proxy.Id).ConfigureAwait(true));
        await _proxies.SaveProxyCheckAsync(other, proxy.Id, 1, EgressProxyCheckOutcome.Works, s_now).ConfigureAwait(true);
        Assert.Equal(EgressProxyCheckOutcome.None, (await _proxies.GetEgressProxyAsync(owner, proxy.Id).ConfigureAwait(true))!.CheckOutcome);
    }

    [Fact]
    public async Task TheHundredAndFirstProxy_AndASecondPendingCheck_AreRefused()
    {
        (OrganizationId organization, _) = await this.SeedAsync("px-limit").ConfigureAwait(true);
        MemberId by = MemberId.NewVersion7();
        EgressProxyRecord first = New(organization);
        Assert.Equal(EgressProxyChange.Applied, await _proxies.CreateEgressProxyAsync(first, by, s_now).ConfigureAwait(true));
        for (int i = 1; i < EgressProxyRules.MaxPerOrganization; i++)
        {
            Assert.Equal(EgressProxyChange.Applied, await _proxies.CreateEgressProxyAsync(New(organization), by, s_now).ConfigureAwait(true));
        }

        Assert.Equal(EgressProxyChange.LimitReached, await _proxies.CreateEgressProxyAsync(New(organization), by, s_now).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.Applied, await _proxies.TryCreateProxyCheckAsync(Check(organization, first.Id), first.Id).ConfigureAwait(true));
        Assert.Equal(EgressProxyChange.Conflict, await _proxies.TryCreateProxyCheckAsync(Check(organization, first.Id), first.Id).ConfigureAwait(true));
        await _proxies.SaveProxyCheckAsync(organization, first.Id, 1, EgressProxyCheckOutcome.Works, s_now).ConfigureAwait(true);
        Assert.Equal(EgressProxyCheckOutcome.Works, (await _proxies.GetEgressProxyAsync(organization, first.Id).ConfigureAwait(true))!.CheckOutcome);
    }

    [Fact]
    public async Task ProxiedAccount_IsCreatedWithItsAssignment_OrNotAtAll()
    {
        (OrganizationId organization, _) = await this.SeedAsync("px-new").ConfigureAwait(true);
        EgressProxyRecord proxy = New(organization);
        Assert.Equal(EgressProxyChange.Applied, await _proxies.CreateEgressProxyAsync(proxy, MemberId.NewVersion7(), s_now).ConfigureAwait(true));
        ChannelAccountRecord account = new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            ExternalAccountUid = "uid-new",
            State = ChannelAccountState.Connecting,
            CreatedByMemberId = MemberId.NewVersion7(),
            EgressProxyId = Guid.CreateVersion7(),
        };

        // The proxy is gone: no row and no registry entry is left behind.
        Assert.False(await _accounts.TryCreateProxiedChannelAccountAsync(account).ConfigureAwait(true));
        Assert.Null(await _accounts.GetChannelAccountAsync(organization, account.Id).ConfigureAwait(true));

        Assert.True(await _accounts.TryCreateProxiedChannelAccountAsync(account with { EgressProxyId = proxy.Id }).ConfigureAwait(true));
        Assert.Equal(proxy.Id, (await _accounts.GetChannelAccountAsync(organization, account.Id).ConfigureAwait(true))!.EgressProxyId);
        _ = Assert.Single(await this.TextRowsAsync($"SELECT audit_log::text FROM audit_log WHERE action = 61 AND organization_id = '{organization.Value}'").ConfigureAwait(true));
    }

    private static EgressProxyRecord New(OrganizationId organization)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            Name = "Office",
            Kind = EgressProxyKind.Http,
            Host = "proxy-host.example",
            Port = 8080,
        };

    private static ConnectorCommandRecord Check(OrganizationId organization, Guid proxyId)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.CheckProxy,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = MemberId.NewVersion7(),
            PayloadJson = "{\"proxyId\":\"" + proxyId.ToString("D") + "\"}",
            CreatedAt = s_now,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        };

    private async Task<(OrganizationId Organization, Guid Account)> SeedAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}', 'Test', 1)").ConfigureAwait(false);
        _ = await _accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
            CreatedAt = s_now,
            UpdatedAt = s_now,
        }).ConfigureAwait(false);
        return (organization, account);
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<List<string>> TextRowsAsync(string sql)
    {
        List<string> rows = [];
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        using NpgsqlDataReader reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }
}
