// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Omnichannel;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity.Members;

/// <summary>Real PostgreSQL behavior of the batched member status read and the pool member id union.</summary>
[Trait("Category", "Integration")]
public sealed class MemberDirectoryBatchIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresIdentityStores? _identity;
    private PostgresMemberDirectory? _directory;
    private PostgresOmnichannelTestStores? _omni;
    private PostgresRoutingSettingsStore? _routing;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);

        NpgsqlConnection conn = await _adminDataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                        CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                    END IF;
                END
                $$;
                """,
                conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _identity = new PostgresIdentityStores(_runtimeDataSource);
        _directory = new PostgresMemberDirectory(_runtimeDataSource);
        _omni = new PostgresOmnichannelTestStores(_runtimeDataSource);
        _routing = new PostgresRoutingSettingsStore(_runtimeDataSource);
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
    public async Task GetMemberStatuses_ReturnsActiveAndDisabled_OmitsUnknownAndOtherOrganizationIds()
    {
        (OrganizationId organizationA, MemberId ownerA) = await this.SeedOrganizationAsync("batch-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId ownerB) = await this.SeedOrganizationAsync("batch-b").ConfigureAwait(true);
        MemberId active = await this.AddMemberAsync(organizationA, "active-a@x.vn").ConfigureAwait(true);
        MemberId disabled = await this.AddMemberAsync(organizationA, "disabled-a@x.vn").ConfigureAwait(true);
        MemberMutationOutcome outcome = await _identity!.Administration.DisableMemberAsync(
            organizationA,
            disabled,
            SessionRevokeReason.AccountDisabled,
            s_now,
            AuditLogEntry.Create(organizationA, ownerA, AuditAction.MemberDisabled, s_now, targetMemberId: disabled)).ConfigureAwait(true);
        Assert.Equal(MemberMutationStatus.Applied, outcome.Status);
        MemberId unknown = MemberId.NewVersion7();

        IReadOnlyDictionary<MemberId, MemberStatus> statuses = await _directory!
            .GetMemberStatusesAsync(organizationA, [active, disabled, unknown, ownerB], default)
            .ConfigureAwait(true);

        Assert.Equal(2, statuses.Count);
        Assert.Equal(MemberStatus.Active, statuses[active]);
        Assert.Equal(MemberStatus.Disabled, statuses[disabled]);
        Assert.False(statuses.ContainsKey(unknown));
        Assert.False(statuses.ContainsKey(ownerB));
        Assert.NotEqual(organizationA, organizationB);
    }

    [Fact]
    public async Task GetMemberStatuses_EmptyList_ReturnsEmpty()
    {
        (OrganizationId organization, _) = await this.SeedOrganizationAsync("batch-empty").ConfigureAwait(true);

        IReadOnlyDictionary<MemberId, MemberStatus> statuses = await _directory!.GetMemberStatusesAsync(organization, [], default).ConfigureAwait(true);

        Assert.Empty(statuses);
    }

    [Fact]
    public async Task ListPoolMemberIds_UnionAcrossAccounts_Distinct_Ascending_OtherOrganizationExcluded()
    {
        (OrganizationId organizationA, MemberId ownerA) = await this.SeedOrganizationAsync("pool-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId ownerB) = await this.SeedOrganizationAsync("pool-b").ConfigureAwait(true);
        MemberId m1 = await this.AddMemberAsync(organizationA, "m1@x.vn").ConfigureAwait(true);
        MemberId m2 = await this.AddMemberAsync(organizationA, "m2@x.vn").ConfigureAwait(true);
        Guid accountA1 = await this.AddAccountAsync(organizationA, ownerA).ConfigureAwait(true);
        Guid accountA2 = await this.AddAccountAsync(organizationA, ownerA).ConfigureAwait(true);
        Guid accountA3 = await this.AddAccountAsync(organizationA, ownerA).ConfigureAwait(true);
        Guid accountB = await this.AddAccountAsync(organizationB, ownerB).ConfigureAwait(true);
        await this.SavePoolAsync(organizationA, accountA1, ownerA, m1, m2).ConfigureAwait(true);
        await this.SavePoolAsync(organizationA, accountA2, m2).ConfigureAwait(true);
        await this.SavePoolAsync(organizationB, accountB, ownerB).ConfigureAwait(true);

        IReadOnlyList<Guid> union = await _routing!.ListPoolMemberIdsAsync(organizationA, [accountA1, accountA2, accountA3], default).ConfigureAwait(true);
        IReadOnlyList<Guid> foreign = await _routing.ListPoolMemberIdsAsync(organizationA, [accountB], default).ConfigureAwait(true);

        Guid[] expected = [.. new[] { ownerA.Value, m1.Value, m2.Value }.Distinct().OrderBy(static g => g)];
        Assert.Equal(expected, union);
        Assert.Empty(foreign);
    }

    [Fact]
    public async Task ListPoolMemberIds_EmptyAccountList_ReturnsEmpty()
    {
        (OrganizationId organization, _) = await this.SeedOrganizationAsync("pool-empty").ConfigureAwait(true);

        IReadOnlyList<Guid> ids = await _routing!.ListPoolMemberIdsAsync(organization, [], default).ConfigureAwait(true);

        Assert.Empty(ids);
    }

    private async Task<(OrganizationId Organization, MemberId Owner)> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await _identity!.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug + "-" + organization.Value.ToString("N"),
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);
        await _identity.Roles.EnsureSystemRolesSeededAsync(organization, SystemRoleCatalog.CreateSystemRoles(organization, s_now)).ConfigureAwait(false);
        MemberId owner = await this.AddMemberAsync(organization, slug + "-owner@x.vn", SystemRoleCatalog.OwnerSlug).ConfigureAwait(false);
        return (organization, owner);
    }

    private async Task<MemberId> AddMemberAsync(OrganizationId organization, string email, string? roleSlug = null)
    {
        MemberId id = MemberId.NewVersion7();
        List<MemberRoleAssignment> assignments = [];
        if (roleSlug is not null)
        {
            IReadOnlyList<OrganizationRoleDefinition> roles = await _identity!.Roles.ListOrganizationRolesAsync(organization).ConfigureAwait(false);
            assignments.Add(new MemberRoleAssignment(roles.Single(r => r.Slug == roleSlug).Id, null));
        }

        await _identity!.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = id,
                DisplayName = "Member",
                EmailNormalized = email,
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            assignments,
            AuditLogEntry.Create(organization, null, AuditAction.MemberProvisioned, s_now, targetMemberId: id)).ConfigureAwait(false);
        return id;
    }

    private async Task<Guid> AddAccountAsync(OrganizationId organization, MemberId createdBy)
    {
        Guid accountId = Guid.CreateVersion7();
        _ = await _omni!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = createdBy,
        }).ConfigureAwait(false);
        return accountId;
    }

    private async Task SavePoolAsync(OrganizationId organization, Guid account, params MemberId[] members)
    {
        List<RoutingAgent> pool = [];
        for (int i = 0; i < members.Length; i++)
        {
            pool.Add(new RoutingAgent(members[i].Value, 1, i));
        }

        RoutingSettings? saved = await _routing!.SaveSettingsAsync(
            organization,
            new RoutingSettings { ChannelAccountId = account, Mode = RoutingMode.RoundRobin },
            pool,
            resetCycle: true,
            members[0]).ConfigureAwait(false);
        Assert.NotNull(saved);
    }
}
