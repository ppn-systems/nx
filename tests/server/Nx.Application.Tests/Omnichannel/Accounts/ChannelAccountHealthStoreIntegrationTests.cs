// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Accounts;

/// <summary>Down since and served by a connector, against real PostgreSQL.</summary>
[Trait("Category", "Integration")]
public sealed class ChannelAccountHealthStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresAccessTokenAccountStore? _tokens;
    private PostgresIdentityStores? _identity;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);
        await this.ExecuteAsync(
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
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
        _tokens = new PostgresAccessTokenAccountStore(_runtimeDataSource);
        _identity = new PostgresIdentityStores(_runtimeDataSource);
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
    public async Task DownSince_KeepsTheFirstMoment_UntilTheAccountIsActive()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("down-walk").ConfigureAwait(true);
        Assert.Null((await this.ReadAsync(organization, account).ConfigureAwait(true)).DownSince);

        await this.SetStateAsync(organization, account, ChannelAccountState.Degraded).ConfigureAwait(true);
        DateTimeOffset first = (await this.ReadAsync(organization, account).ConfigureAwait(true)).DownSince!.Value;

        foreach (ChannelAccountState state in new[] { ChannelAccountState.Degraded, ChannelAccountState.Connecting, ChannelAccountState.NeedsRelogin })
        {
            await this.SetStateAsync(organization, account, state).ConfigureAwait(true);
            Assert.Equal(first, (await this.ReadAsync(organization, account).ConfigureAwait(true)).DownSince);
        }

        await this.SetStateAsync(organization, account, ChannelAccountState.Active).ConfigureAwait(true);
        Assert.Null((await this.ReadAsync(organization, account).ConfigureAwait(true)).DownSince);

        await this.SetStateAsync(organization, account, ChannelAccountState.NeedsRelogin).ConfigureAwait(true);
        Assert.True((await this.ReadAsync(organization, account).ConfigureAwait(true)).DownSince > first);
        await this.SetStateAsync(organization, account, ChannelAccountState.Disabled).ConfigureAwait(true);
        Assert.Null((await this.ReadAsync(organization, account).ConfigureAwait(true)).DownSince);
    }

    [Fact]
    public async Task DownSince_IsClearedByTheTokenUpsertAndTheDisconnect()
    {
        (OrganizationId organization, MemberId owner, Guid account) = await this.SeedTokenAccountAsync("down-token").ConfigureAwait(true);

        await this.SetStateAsync(organization, account, ChannelAccountState.NeedsRelogin).ConfigureAwait(true);
        _ = Assert.NotNull((await this.ReadAsync(organization, account).ConfigureAwait(true)).DownSince);
        AccessTokenAccountChange replaced = await _tokens!
            .ConnectAccessTokenAccountAsync(TokenAccount(organization, account, owner), [4, 5, 6], owner, s_now, replacesExistingToken: true)
            .ConfigureAwait(true);
        Assert.Equal(AccessTokenAccountChange.Applied, replaced);
        Assert.Null((await this.ReadAsync(organization, account).ConfigureAwait(true)).DownSince);

        await this.SetStateAsync(organization, account, ChannelAccountState.NeedsRelogin).ConfigureAwait(true);
        AccessTokenAccountChange disconnected = await _tokens
            .DisconnectAccessTokenAccountAsync(organization, ChannelKind.FacebookPage, account, owner, s_now)
            .ConfigureAwait(true);
        Assert.Equal(AccessTokenAccountChange.Applied, disconnected);
        ChannelAccountRecord record = await this.ReadAsync(organization, account).ConfigureAwait(true);
        Assert.Equal(ChannelAccountState.Disabled, record.State);
        Assert.Null(record.DownSince);
    }

    [Fact]
    public async Task Stamp_ChangesOnlyTheGivenOrganizationsRows_AndSendsNoAccountNotification()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAsync("stamp-a").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAsync("stamp-b").ConfigureAwait(true);

        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            List<string> received = [];
            listener.Notification += (_, e) => received.Add(e.Payload);
            using (NpgsqlCommand listen = new("LISTEN nx_omni_account;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            await _stores!.Accounts.MarkChannelAccountsServedAsync(organizationA, [accountA, accountB]).ConfigureAwait(true);

            Assert.True(await this.IsStampedAsync(accountA).ConfigureAwait(true));
            Assert.False(await this.IsStampedAsync(accountB).ConfigureAwait(true));

            // The positive control: a later state write is the first notification that arrives.
            await this.SetStateAsync(organizationB, accountB, ChannelAccountState.Degraded).ConfigureAwait(true);
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            while (received.Count == 0)
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }

            Assert.Equal([$"{organizationB.Value}:{accountB}"], received);
        }
    }

    [Theory]
    [InlineData(null, 6, true)]
    [InlineData(null, 4, false)]
    [InlineData(6, 60, true)]
    [InlineData(4, 60, false)]
    public async Task Unserved_IsAnActiveAccountWithoutAFreshStamp(int? stampMinutesAgo, int updatedMinutesAgo, bool unserved)
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("unserved").ConfigureAwait(true);
        await this.AgeAsync(account, stampMinutesAgo, updatedMinutesAgo).ConfigureAwait(true);

        ChannelAccountRecord record = await this.ReadAsync(organization, account).ConfigureAwait(true);
        ChannelAccountRecord listed = Assert.Single(await _stores!.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));

        Assert.Equal(unserved, record.UnservedSince is not null);
        Assert.Equal(record.UnservedSince, listed.UnservedSince);
        Assert.Equal(ChannelAccountState.Active, record.State);
        if (unserved)
        {
            TimeSpan age = await this.AgeOfAsync(record.UnservedSince!.Value).ConfigureAwait(true);
            Assert.InRange(age.TotalMinutes, stampMinutesAgo is { } stamp ? stamp - 1 : updatedMinutesAgo - 1, stampMinutesAgo is { } upper ? upper + 1 : updatedMinutesAgo + 1);
        }
    }

    [Theory]
    [InlineData(ChannelAccountState.Connecting)]
    [InlineData(ChannelAccountState.Degraded)]
    [InlineData(ChannelAccountState.NeedsRelogin)]
    [InlineData(ChannelAccountState.Disabled)]
    public async Task Unserved_IsNeverAnAccountThatIsNotActive(ChannelAccountState state)
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("not-active").ConfigureAwait(true);
        await this.SetStateAsync(organization, account, state).ConfigureAwait(true);
        await this.AgeAsync(account, 60, 60).ConfigureAwait(true);

        Assert.Null((await this.ReadAsync(organization, account).ConfigureAwait(true)).UnservedSince);
    }

    [Fact]
    public async Task TurningActiveAgain_ForgetsTheStampOfTheEarlierTime_ButRepeatingActiveKeepsIt()
    {
        (OrganizationId organization, Guid account) = await this.SeedAsync("back-active").ConfigureAwait(true);
        await this.AgeAsync(account, 60, 60).ConfigureAwait(true);
        await this.SetStateAsync(organization, account, ChannelAccountState.Active).ConfigureAwait(true);
        _ = Assert.NotNull((await this.ReadAsync(organization, account).ConfigureAwait(true)).UnservedSince);

        await this.SetStateAsync(organization, account, ChannelAccountState.Degraded).ConfigureAwait(true);
        await this.SetStateAsync(organization, account, ChannelAccountState.Active).ConfigureAwait(true);

        Assert.Null((await this.ReadAsync(organization, account).ConfigureAwait(true)).UnservedSince);
        Assert.False(await this.IsStampedAsync(account).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReconnectingATokenAccount_ForgetsTheStampOfTheEarlierTime()
    {
        (OrganizationId organization, MemberId owner, Guid account) = await this.SeedTokenAccountAsync("back-token").ConfigureAwait(true);
        await this.SetStateAsync(organization, account, ChannelAccountState.NeedsRelogin).ConfigureAwait(true);
        await this.AgeAsync(account, 60, 60).ConfigureAwait(true);

        _ = await _tokens!
            .ConnectAccessTokenAccountAsync(TokenAccount(organization, account, owner), [4, 5, 6], owner, DateTimeOffset.UtcNow, replacesExistingToken: true)
            .ConfigureAwait(true);

        Assert.Null((await this.ReadAsync(organization, account).ConfigureAwait(true)).UnservedSince);
        Assert.False(await this.IsStampedAsync(account).ConfigureAwait(true));
    }

    private static ChannelAccountRecord TokenAccount(OrganizationId organization, Guid id, MemberId owner)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Page",
            ExternalAccountUid = "page-" + id.ToString("N"),
            State = ChannelAccountState.Active,
            CreatedByMemberId = owner,
        };

    private async Task<(OrganizationId Organization, MemberId Owner)> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId owner = MemberId.NewVersion7();
        await _identity!.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);

        await _identity.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = owner,
                DisplayName = "Owner",
                EmailNormalized = $"{slug}-owner@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [],
            AuditLogEntry.Create(organization, null, AuditAction.MemberProvisioned, s_now, targetMemberId: owner)).ConfigureAwait(false);
        return (organization, owner);
    }

    private async Task<(OrganizationId Organization, Guid Account)> SeedAsync(string slug)
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync(slug).ConfigureAwait(false);
        Guid account = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = owner,
        }).ConfigureAwait(false);
        return (organization, account);
    }

    private async Task<(OrganizationId Organization, MemberId Owner, Guid Account)> SeedTokenAccountAsync(string slug)
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync(slug).ConfigureAwait(false);
        Guid account = Guid.CreateVersion7();
        _ = await _tokens!.ConnectAccessTokenAccountAsync(TokenAccount(organization, account, owner), [1, 2, 3], owner, s_now).ConfigureAwait(false);
        return (organization, owner, account);
    }

    private Task SetStateAsync(OrganizationId organization, Guid account, ChannelAccountState state)
        => _stores!.Accounts.SetChannelAccountStateAsync(organization, account, state, "test");

    private async Task<ChannelAccountRecord> ReadAsync(OrganizationId organization, Guid account)
        => (await _stores!.Accounts.GetChannelAccountAsync(organization, account).ConfigureAwait(false))!;

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach (object parameter in parameters)
            {
                _ = cmd.Parameters.AddWithValue(parameter);
            }

            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private Task AgeAsync(Guid account, int? stampMinutesAgo, int updatedMinutesAgo)
        => this.ExecuteAsync(
            """
            UPDATE omni_channel_account
            SET served_at = CASE WHEN $2 < 0 THEN NULL ELSE now() - make_interval(mins => $2) END,
                updated_at = now() - make_interval(mins => $3)
            WHERE id = $1
            """,
            account,
            stampMinutesAgo ?? -1,
            updatedMinutesAgo);

    private async Task<bool> IsStampedAsync(Guid account)
        => (bool)(await this.ScalarAsync("SELECT served_at IS NOT NULL FROM omni_channel_account WHERE id = $1", account).ConfigureAwait(false))!;

    private async Task<TimeSpan> AgeOfAsync(DateTimeOffset moment)
        => (TimeSpan)(await this.ScalarAsync("SELECT now() - $1", moment).ConfigureAwait(false))!;

    private async Task<object?> ScalarAsync(string sql, object parameter)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = cmd.Parameters.AddWithValue(parameter);
            return await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        }
    }
}
