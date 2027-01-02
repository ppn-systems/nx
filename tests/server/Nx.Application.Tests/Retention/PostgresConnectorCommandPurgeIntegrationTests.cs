// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Friends;
using Nx.Application.Retention;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;
using Nx.Domain.Retention;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Persistence.Omnichannel.Friends;
using Nx.Infrastructure.Persistence.Retention;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Retention;

/// <summary>The purge of expired connector commands against PostgreSQL.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresConnectorCommandPurgeIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_cutoff = s_now.AddHours(-24);

    private readonly PostgresTestDatabase _postgres = new();
    private readonly FakeTimeProvider _time = new(s_now);

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnStr);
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

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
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
    public async Task Pass_DeletesCommandsOfEveryStateExpiredMoreThanADayAgo_AndKeepsTheYounger()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("states").ConfigureAwait(true);
        List<Guid> kept = [];
        foreach (ConnectorCommandState state in Enum.GetValues<ConnectorCommandState>())
        {
            _ = await this.SeedCommandAsync(organization, state, s_cutoff.AddSeconds(-1)).ConfigureAwait(true);
            kept.Add(await this.SeedCommandAsync(organization, state, s_cutoff).ConfigureAwait(true));
            kept.Add(await this.SeedCommandAsync(organization, state, s_cutoff.AddSeconds(1)).ConfigureAwait(true));
        }

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(Enum.GetValues<ConnectorCommandState>().Length, result.ConnectorCommandsDeleted);
        Assert.Equal(kept.Order(), await this.CommandIdsAsync(organization).ConfigureAwait(true));
    }

    // The superuser connection bypasses row-level security, so only the predicates of the statement separate the organizations.
    [Fact]
    public async Task Purge_LeavesTheRowsOfAnotherOrganization_ByItsOwnPredicates()
    {
        OrganizationId organizationA = await this.SeedOrganizationAsync("x-a").ConfigureAwait(true);
        OrganizationId organizationB = await this.SeedOrganizationAsync("x-b").ConfigureAwait(true);
        Guid shared = Guid.CreateVersion7();
        Guid olderOfB = await this.SeedCommandAsync(organizationB, ConnectorCommandState.Succeeded, s_cutoff.AddDays(-2)).ConfigureAwait(true);
        _ = await this.SeedCommandAsync(organizationB, ConnectorCommandState.Succeeded, s_cutoff.AddDays(-1), shared).ConfigureAwait(true);
        _ = await this.SeedCommandAsync(organizationA, ConnectorCommandState.Succeeded, s_cutoff.AddHours(-1), shared).ConfigureAwait(true);

        int deleted = await new PostgresRetentionStore(_admin!)
            .PurgeConnectorCommandsAsync(organizationA, s_cutoff, 1).ConfigureAwait(true);

        Assert.Equal(1, deleted);
        Assert.Empty(await this.CommandIdsAsync(organizationA).ConfigureAwait(true));
        Assert.Equal(new[] { olderOfB, shared }.Order(), await this.CommandIdsAsync(organizationB).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_OfAnOrganizationUnderLegalHold_DeletesNothing()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("hold").ConfigureAwait(true);
        Guid old = await this.SeedCommandAsync(organization, ConnectorCommandState.Succeeded, s_cutoff.AddDays(-30)).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE organization SET legal_hold = true WHERE id = '{organization.Value}';").ConfigureAwait(true);

        RetentionPassResult result = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);

        Assert.Equal(0, result.StepsFailed);
        Assert.Equal(0, result.ConnectorCommandsDeleted);
        Assert.Equal([old], await this.CommandIdsAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task Purge_TakesTheOldestUpToItsLimit_AndSkipsALockedRowWithoutWaiting()
    {
        OrganizationId organization = await this.SeedOrganizationAsync("batch").ConfigureAwait(true);
        // Seeded youngest first, so that the order of deletion is that of expires_at and not of the rows.
        Guid youngest = await this.SeedCommandAsync(organization, ConnectorCommandState.Succeeded, s_cutoff.AddHours(-1)).ConfigureAwait(true);
        _ = await this.SeedCommandAsync(organization, ConnectorCommandState.Failed, s_cutoff.AddHours(-2)).ConfigureAwait(true);
        _ = await this.SeedCommandAsync(organization, ConnectorCommandState.Expired, s_cutoff.AddHours(-3)).ConfigureAwait(true);
        Guid locked = await this.SeedCommandAsync(organization, ConnectorCommandState.Running, s_cutoff.AddHours(-4)).ConfigureAwait(true);
        PostgresRetentionStore store = new(_runtime!);

        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                using (NpgsqlCommand hold = new($"SELECT id FROM omni_connector_command WHERE id = '{locked}' FOR UPDATE;", holder, transaction))
                {
                    _ = await hold.ExecuteScalarAsync().ConfigureAwait(true);
                }

                int deleted = await store.PurgeConnectorCommandsAsync(organization, s_cutoff, 2)
                    .WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

                Assert.Equal(2, deleted);
                Assert.Equal(new[] { locked, youngest }.Order(), await this.CommandIdsAsync(organization).ConfigureAwait(true));
                await transaction.RollbackAsync().ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task FinishedPhoneLookup_ShowsItsNameBeforeThePurge_AndAnswersWithoutOneAfter()
    {
        const string Name = "Invented Person";
        OrganizationId organization = await this.SeedOrganizationAsync("lookup").ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{agent.Value}', 'Agent', 1, 1);
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id)
            VALUES ('{organization.Value}', '{account}', {(short)ChannelKind.ZaloPersonal}, 'Shop', {(short)ChannelAccountState.Active}, '{agent.Value}');
            """).ConfigureAwait(true);
        Guid request = await this.SeedCommandAsync(
            organization, ConnectorCommandState.Succeeded, s_cutoff.AddSeconds(-1), result: $"{{\"displayName\":\"{Name}\"}}").ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            INSERT INTO omni_channel_friend_request (organization_id, id, channel_account_id, kind, status, requested_by_member_id, created_at, updated_at)
            VALUES ('{organization.Value}', '{request}', '{account}', 1, {(short)ChannelFriendRequestStatus.Found}, '{agent.Value}', '{Iso(s_cutoff)}', '{Iso(s_cutoff)}');
            """).ConfigureAwait(true);
        ChannelFriendRequestService friends = await this.FriendsAsync(organization, agent).ConfigureAwait(true);
        RequestContext context = new()
        {
            OrganizationId = organization,
            MemberId = agent,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "agent",
                    DisplayName = "Agent",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [Permissions.OmnichannelFriendRequestSend],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

        ChannelFriendRequestOutcome before = await friends.GetOutcomeAsync(context, request).ConfigureAwait(true);
        _ = await this.Service().PurgeOrganizationAsync(organization, default).ConfigureAwait(true);
        ChannelFriendRequestOutcome after = await friends.GetOutcomeAsync(context, request).ConfigureAwait(true);

        Assert.Equal((OpStatus.Ok, ChannelFriendRequestStatus.Found, Name), (before.Status, before.RequestStatus, before.DisplayName));
        Assert.Equal((OpStatus.Ok, ChannelFriendRequestStatus.Found, string.Empty), (after.Status, after.RequestStatus, after.DisplayName));
        Assert.Empty(await this.CommandIdsAsync(organization).ConfigureAwait(true));
    }

    private static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss+00", CultureInfo.InvariantCulture);

    private RetentionPurgeService Service()
        => new(
            new PostgresRetentionStore(_runtime!),
            new PostgresStorageObjectDeletionQueue(_runtime!),
            new FakeStoredObjectClient(),
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
            _time,
            RetentionFailureLogger.Instance);

    // The requests and the commands are read from PostgreSQL; the doubles only answer whether the caller is an active member.
    private async Task<ChannelFriendRequestService> FriendsAsync(OrganizationId organization, MemberId agent)
    {
        InMemoryIdentityStore identity = new();
        InMemoryOmnichannelStore store = new();
        await identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = agent,
                DisplayName = "Agent",
                EmailNormalized = "agent@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                CreatedAt = s_now,
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = agent,
                TargetMemberId = agent,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_now,
            }).ConfigureAwait(false);
        return new ChannelFriendRequestService(
            store,
            new PostgresChannelFriendRequestStore(_runtime!),
            new PostgresConnectorCommandStore(_runtime!, _time),
            identity,
            new CallerAccessGuard(identity, store),
            new ChannelFriendRequestSettings(true, 30),
            new PostgresChannelFriendInviteStore(_runtime!),
            _time,
            NullLogger.Instance);
    }

    private async Task<OrganizationId> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync($"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);").ConfigureAwait(false);
        return organization;
    }

    private async Task<Guid> SeedCommandAsync(
        OrganizationId organization,
        ConnectorCommandState state,
        DateTimeOffset expiresAt,
        Guid? id = null,
        string result = "{}")
    {
        Guid command = id ?? Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO omni_connector_command (organization_id, id, channel_kind, kind, state, requested_by_member_id, result, created_at, updated_at, expires_at)
            VALUES ('{organization.Value}', '{command}', {(short)ChannelKind.ZaloPersonal}, {(short)ConnectorCommandKind.FindUserByPhone}, {(short)state}, '{Guid.CreateVersion7()}', '{result}', '{Iso(expiresAt)}', '{Iso(expiresAt)}', '{Iso(expiresAt)}');
            """).ConfigureAwait(false);
        return command;
    }

    private async Task<IEnumerable<Guid>> CommandIdsAsync(OrganizationId organization)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new($"SELECT array_agg(id) FROM omni_connector_command WHERE organization_id = '{organization.Value}';", conn);
            return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is Guid[] ids ? ids.Order().ToArray() : [];
        }
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
