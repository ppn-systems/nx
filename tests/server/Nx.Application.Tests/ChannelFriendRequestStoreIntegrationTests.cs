// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class ChannelFriendRequestStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresChannelFriendRequestStore? _store;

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
            MaxPoolSize = 64,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _store = new PostgresChannelFriendRequestStore(_runtimeDataSource);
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
    public async Task TryReserve_ConcurrentRequests_NeverExceedTheCap()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("cap").ConfigureAwait(true);

        ChannelFriendReservation[] results = await Task
            .WhenAll(Enumerable.Range(0, 32).Select(_ => _store!.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Lookup), 30, s_now)))
            .ConfigureAwait(true);

        Assert.Equal(30, results.Count(static r => r == ChannelFriendReservation.Reserved));
        Assert.Equal(2, results.Count(static r => r == ChannelFriendReservation.DailyCapReached));
        Assert.Equal(30L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_channel_friend_request WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task TryReserve_SameContactTwice_SecondIsCooldownActive()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("cool").ConfigureAwait(true);

        Assert.Equal(ChannelFriendReservation.Reserved, await _store!.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1"), 30, s_now).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.CooldownActive, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1"), 30, s_now.AddHours(23)).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-2"), 30, s_now.AddHours(23)).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(Row(organization, member, account, ChannelFriendRequestKind.Send, "uid-1"), 30, s_now.AddHours(25)).ConfigureAwait(true));
    }

    [Fact]
    public async Task TryReserve_UnknownAccount_IsAccountNotFound()
    {
        (OrganizationId organization, MemberId member, _) = await this.SeedAsync("unk").ConfigureAwait(true);

        Assert.Equal(
            ChannelFriendReservation.AccountNotFound,
            await _store!.TryReserveAsync(Row(organization, member, Guid.NewGuid(), ChannelFriendRequestKind.Lookup), 30, s_now).ConfigureAwait(true));
    }

    [Fact]
    public async Task TryReserve_OtherOrganization_CannotSeeOrCountRows()
    {
        (OrganizationId a, MemberId memberA, Guid accountA) = await this.SeedAsync("alpha").ConfigureAwait(true);
        (OrganizationId b, MemberId memberB, Guid accountB) = await this.SeedAsync("beta").ConfigureAwait(true);
        ChannelFriendRequestRecord rowA = Row(a, memberA, accountA, ChannelFriendRequestKind.Lookup);
        Assert.Equal(ChannelFriendReservation.Reserved, await _store!.TryReserveAsync(rowA, 1, s_now).ConfigureAwait(true));

        Assert.NotNull(await _store.GetAsync(a, rowA.Id).ConfigureAwait(true));
        Assert.Null(await _store.GetAsync(b, rowA.Id).ConfigureAwait(true));
        Assert.Equal(ChannelFriendReservation.Reserved, await _store.TryReserveAsync(Row(b, memberB, accountB, ChannelFriendRequestKind.Lookup), 1, s_now).ConfigureAwait(true));

        // Account of another organization is unknown.
        Assert.Equal(ChannelFriendReservation.AccountNotFound, await _store.TryReserveAsync(Row(b, memberB, accountA, ChannelFriendRequestKind.Lookup), 30, s_now).ConfigureAwait(true));
        Assert.False(await _store.SetOutcomeAsync(b, rowA.Id, ChannelFriendRequestStatus.Failed, null, "x", s_now).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetOutcome_OnlyMovesAPendingRow()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("out").ConfigureAwait(true);
        ChannelFriendRequestRecord row = Row(organization, member, account, ChannelFriendRequestKind.Lookup);
        _ = await _store!.TryReserveAsync(row, 30, s_now).ConfigureAwait(true);

        Assert.True(await _store.SetOutcomeAsync(organization, row.Id, ChannelFriendRequestStatus.Found, "uid-9", null, s_now.AddSeconds(1)).ConfigureAwait(true));
        Assert.False(await _store.SetOutcomeAsync(organization, row.Id, ChannelFriendRequestStatus.Failed, null, "late", s_now.AddSeconds(2)).ConfigureAwait(true));

        ChannelFriendRequestRecord? stored = await _store.GetAsync(organization, row.Id).ConfigureAwait(true);
        Assert.Equal(ChannelFriendRequestStatus.Found, stored!.Status);
        Assert.Equal("uid-9", stored.ProviderUserId);
        Assert.Null(stored.ErrorCode);
    }

    [Fact]
    public async Task GetBlockStreak_CountsOnlyBlockedRowsInWindow()
    {
        (OrganizationId organization, MemberId member, Guid account) = await this.SeedAsync("blk").ConfigureAwait(true);
        foreach ((ChannelFriendRequestStatus status, TimeSpan age) in new (ChannelFriendRequestStatus, TimeSpan)[]
        {
            (ChannelFriendRequestStatus.Blocked, TimeSpan.FromHours(1)),
            (ChannelFriendRequestStatus.Blocked, TimeSpan.FromMinutes(5)),
            (ChannelFriendRequestStatus.Blocked, TimeSpan.FromHours(30)),
            (ChannelFriendRequestStatus.Failed, TimeSpan.FromMinutes(1)),
        })
        {
            await this.ExecAsync(
                $"INSERT INTO omni_channel_friend_request (organization_id, id, channel_account_id, kind, status, requested_by_member_id, created_at, updated_at) VALUES ('{organization.Value}', '{Guid.NewGuid()}', '{account}', 2, {(int)status}, '{member.Value}', '{s_now - age:O}', '{s_now - age:O}');").ConfigureAwait(true);
        }

        ChannelFriendBlockStreak streak = await _store!.GetBlockStreakAsync(organization, account, s_now - TimeSpan.FromHours(24)).ConfigureAwait(true);

        Assert.Equal(2, streak.Count);
        Assert.Equal(s_now - TimeSpan.FromMinutes(5), streak.LastBlockedAt);
    }

    private static ChannelFriendRequestRecord Row(OrganizationId organization, MemberId member, Guid account, ChannelFriendRequestKind kind, string? providerUserId = null)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = account,
            Kind = kind,
            Status = ChannelFriendRequestStatus.Pending,
            ProviderUserId = providerUserId,
            RequestedByMemberId = member,
            CreatedAt = s_now,
            UpdatedAt = s_now,
        };

    private async Task<(OrganizationId Organization, MemberId Member, Guid Account)> SeedAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{member.Value}', 'Member', 1, 1);
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES ('{organization.Value}', '{account}', 1, 'Zalo', 2, '{member.Value}');
            """).ConfigureAwait(false);
        return (organization, member, account);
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
            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)value!;
        }
    }
}
