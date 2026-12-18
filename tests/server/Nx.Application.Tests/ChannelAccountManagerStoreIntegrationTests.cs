// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Channel account manager appointment against real PostgreSQL: foreign key, audit, NOTIFY and member-disable trigger.</summary>
[Trait("Category", "Integration")]
public sealed class ChannelAccountManagerStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresIdentityStores? _identity;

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
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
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
    public async Task SetChannelAccountManager_ActiveMemberOfSameOrganization_PersistsAndWritesSetAudit()
    {
        (OrganizationId org, MemberId owner, Guid account) = await this.SeedAsync("mgr-set").ConfigureAwait(true);
        MemberId manager = await this.AddMemberAsync(org, "m1@x.vn").ConfigureAwait(true);

        ChannelAccountManagerChange change = await _stores!.Accounts
            .SetChannelAccountManagerAsync(org, account, manager, owner, s_now)
            .ConfigureAwait(true);

        Assert.Equal(ChannelAccountManagerChange.Applied, change);
        Assert.Equal(manager, (await _stores.Accounts.GetChannelAccountAsync(org, account).ConfigureAwait(true))!.ManagerMemberId);
        AuditRow row = Assert.Single(await this.AuditRowsAsync(org).ConfigureAwait(true));
        Assert.Equal((short)AuditAction.ChannelAccountManagerSet, row.Action);
        Assert.Equal((short)AuditTargetKind.ChannelAccount, row.TargetKind);
        Assert.Equal(account, row.TargetId);
        Assert.Equal(manager.Value, row.TargetMemberId);
        Assert.Equal(owner.Value, row.ActorMemberId);
        Assert.Equal($"{{\"channelAccountId\": \"{account:D}\"}}", row.DetailJson);
    }

    [Fact]
    public async Task SetChannelAccountManager_Replace_WritesOneSetAuditForTheNewManager()
    {
        (OrganizationId org, MemberId owner, Guid account) = await this.SeedAsync("mgr-replace").ConfigureAwait(true);
        MemberId first = await this.AddMemberAsync(org, "first@x.vn").ConfigureAwait(true);
        MemberId second = await this.AddMemberAsync(org, "second@x.vn").ConfigureAwait(true);
        _ = await _stores!.Accounts.SetChannelAccountManagerAsync(org, account, first, owner, s_now).ConfigureAwait(true);

        ChannelAccountManagerChange change = await _stores.Accounts
            .SetChannelAccountManagerAsync(org, account, second, owner, s_now.AddMinutes(1))
            .ConfigureAwait(true);

        Assert.Equal(ChannelAccountManagerChange.Applied, change);
        Assert.Equal(second, (await _stores.Accounts.GetChannelAccountAsync(org, account).ConfigureAwait(true))!.ManagerMemberId);
        IReadOnlyList<AuditRow> rows = await this.AuditRowsAsync(org).ConfigureAwait(true);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, static r => Assert.Equal((short)AuditAction.ChannelAccountManagerSet, r.Action));
        _ = Assert.Single(rows, r => r.TargetMemberId == second.Value);
    }

    [Fact]
    public async Task SetChannelAccountManager_Clear_WritesClearedAuditWithPreviousManagerAsTarget()
    {
        (OrganizationId org, MemberId owner, Guid account) = await this.SeedAsync("mgr-clear").ConfigureAwait(true);
        MemberId manager = await this.AddMemberAsync(org, "m1@x.vn").ConfigureAwait(true);
        _ = await _stores!.Accounts.SetChannelAccountManagerAsync(org, account, manager, owner, s_now).ConfigureAwait(true);

        ChannelAccountManagerChange change = await _stores.Accounts
            .SetChannelAccountManagerAsync(org, account, null, owner, s_now.AddMinutes(1))
            .ConfigureAwait(true);

        Assert.Equal(ChannelAccountManagerChange.Applied, change);
        Assert.Null((await _stores.Accounts.GetChannelAccountAsync(org, account).ConfigureAwait(true))!.ManagerMemberId);
        AuditRow cleared = Assert.Single(await this.AuditRowsAsync(org).ConfigureAwait(true), static r => r.Action == (short)AuditAction.ChannelAccountManagerCleared);
        Assert.Equal(manager.Value, cleared.TargetMemberId);
        Assert.Equal(account, cleared.TargetId);
    }

    [Fact]
    public async Task SetChannelAccountManager_SameManager_ReturnsUnchangedAndWritesNoAudit()
    {
        (OrganizationId org, MemberId owner, Guid account) = await this.SeedAsync("mgr-same").ConfigureAwait(true);
        MemberId manager = await this.AddMemberAsync(org, "m1@x.vn").ConfigureAwait(true);
        _ = await _stores!.Accounts.SetChannelAccountManagerAsync(org, account, manager, owner, s_now).ConfigureAwait(true);

        ChannelAccountManagerChange again = await _stores.Accounts.SetChannelAccountManagerAsync(org, account, manager, owner, s_now).ConfigureAwait(true);
        ChannelAccountManagerChange clearNone = await _stores.Accounts.SetChannelAccountManagerAsync(org, Guid.CreateVersion7(), null, owner, s_now).ConfigureAwait(true);

        Assert.Equal(ChannelAccountManagerChange.Unchanged, again);
        Assert.Equal(ChannelAccountManagerChange.NotFound, clearNone);
        _ = Assert.Single(await this.AuditRowsAsync(org).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetChannelAccountManager_MemberOfAnotherOrganization_ReturnsNotFoundAndKeepsColumn()
    {
        (OrganizationId orgA, MemberId ownerA, Guid account) = await this.SeedAsync("mgr-fk-a").ConfigureAwait(true);
        (OrganizationId orgB, MemberId ownerB, _) = await this.SeedAsync("mgr-fk-b").ConfigureAwait(true);

        ChannelAccountManagerChange change = await _stores!.Accounts
            .SetChannelAccountManagerAsync(orgA, account, ownerB, ownerA, s_now)
            .ConfigureAwait(true);

        Assert.Equal(ChannelAccountManagerChange.NotFound, change);
        Assert.Null((await _stores.Accounts.GetChannelAccountAsync(orgA, account).ConfigureAwait(true))!.ManagerMemberId);
        Assert.Empty(await this.AuditRowsAsync(orgA).ConfigureAwait(true));
        Assert.Empty(await this.AuditRowsAsync(orgB).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetChannelAccountManager_AccountOfAnotherOrganization_ReturnsNotFoundAndChangesNothing()
    {
        (OrganizationId orgA, MemberId ownerA, Guid accountA) = await this.SeedAsync("mgr-iso-a").ConfigureAwait(true);
        (OrganizationId orgB, MemberId ownerB, _) = await this.SeedAsync("mgr-iso-b").ConfigureAwait(true);
        MemberId managerA = await this.AddMemberAsync(orgA, "ma@x.vn").ConfigureAwait(true);
        _ = await _stores!.Accounts.SetChannelAccountManagerAsync(orgA, accountA, managerA, ownerA, s_now).ConfigureAwait(true);

        ChannelAccountManagerChange change = await _stores.Accounts
            .SetChannelAccountManagerAsync(orgB, accountA, ownerB, ownerB, s_now)
            .ConfigureAwait(true);

        Assert.Equal(ChannelAccountManagerChange.NotFound, change);
        Assert.Equal(managerA, (await _stores.Accounts.GetChannelAccountAsync(orgA, accountA).ConfigureAwait(true))!.ManagerMemberId);
        Assert.Empty(await this.AuditRowsAsync(orgB).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertChannelAccount_ReUpsertAfterRelogin_KeepsManager()
    {
        (OrganizationId org, MemberId owner, Guid account) = await this.SeedAsync("mgr-upsert").ConfigureAwait(true);
        MemberId manager = await this.AddMemberAsync(org, "m1@x.vn").ConfigureAwait(true);
        _ = await _stores!.Accounts.SetChannelAccountManagerAsync(org, account, manager, owner, s_now).ConfigureAwait(true);

        ChannelAccountRecord saved = await _stores.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Renamed",
            State = ChannelAccountState.Active,
            CreatedByMemberId = owner,
        }).ConfigureAwait(true);

        Assert.Equal("Renamed", saved.DisplayName);
        Assert.Equal(manager, saved.ManagerMemberId);
    }

    [Fact]
    public async Task SaveSessionMaterial_KeepsManager()
    {
        (OrganizationId org, MemberId owner, Guid account) = await this.SeedAsync("mgr-material").ConfigureAwait(true);
        MemberId manager = await this.AddMemberAsync(org, "m1@x.vn").ConfigureAwait(true);
        _ = await _stores!.Accounts.SetChannelAccountManagerAsync(org, account, manager, owner, s_now).ConfigureAwait(true);

        await _stores.Accounts.SaveSessionMaterialAsync(org, account, [1, 2, 3], "uid-1", "Shop").ConfigureAwait(true);

        Assert.Equal(manager, (await _stores.Accounts.GetChannelAccountAsync(org, account).ConfigureAwait(true))!.ManagerMemberId);
    }

    [Fact]
    public async Task ListChannelAccounts_ReturnsManagerMemberId()
    {
        (OrganizationId org, MemberId owner, Guid account) = await this.SeedAsync("mgr-list").ConfigureAwait(true);
        MemberId manager = await this.AddMemberAsync(org, "m1@x.vn").ConfigureAwait(true);
        _ = await _stores!.Accounts.SetChannelAccountManagerAsync(org, account, manager, owner, s_now).ConfigureAwait(true);

        IReadOnlyList<ChannelAccountRecord> accounts = await _stores.Accounts.ListChannelAccountsAsync(org).ConfigureAwait(true);

        Assert.Equal(manager, Assert.Single(accounts).ManagerMemberId);
    }

    [Fact]
    public async Task SetChannelAccountManager_Applied_NotifiesAccountChannelWithIdsOnly()
    {
        (OrganizationId org, MemberId owner, Guid account) = await this.SeedAsync("mgr-notify").ConfigureAwait(true);
        MemberId manager = await this.AddMemberAsync(org, "m1@x.vn").ConfigureAwait(true);

        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            List<string> received = [];
            listener.Notification += (_, e) =>
            {
                lock (received)
                {
                    received.Add($"{e.Channel}|{e.Payload}");
                }
            };
            using (NpgsqlCommand listen = new("LISTEN nx_omni_account;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            _ = await _stores!.Accounts.SetChannelAccountManagerAsync(org, account, manager, owner, s_now).ConfigureAwait(true);

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            while (true)
            {
                lock (received)
                {
                    if (received.Count >= 1)
                    {
                        break;
                    }
                }

                await listener.WaitAsync(timeout.Token).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            lock (received)
            {
                Assert.Equal($"nx_omni_account|{org.Value}:{account}", received[0]);
            }
        }
    }

    [Fact]
    public async Task DisableMember_ClearsOnlyThatMembersManagerAssignmentsInTheSameOrganization()
    {
        (OrganizationId orgA, MemberId ownerA, Guid accountOne) = await this.SeedAsync("mgr-dis-a").ConfigureAwait(true);
        (OrganizationId orgB, MemberId ownerB, Guid accountB) = await this.SeedAsync("mgr-dis-b").ConfigureAwait(true);
        Guid accountTwo = await this.AddAccountAsync(orgA).ConfigureAwait(true);
        Guid accountThree = await this.AddAccountAsync(orgA).ConfigureAwait(true);
        MemberId disabled = await this.AddMemberAsync(orgA, "gone@x.vn").ConfigureAwait(true);
        MemberId other = await this.AddMemberAsync(orgA, "stays@x.vn").ConfigureAwait(true);
        _ = await _stores!.Accounts.SetChannelAccountManagerAsync(orgA, accountOne, disabled, ownerA, s_now).ConfigureAwait(true);
        _ = await _stores.Accounts.SetChannelAccountManagerAsync(orgA, accountTwo, disabled, ownerA, s_now).ConfigureAwait(true);
        _ = await _stores.Accounts.SetChannelAccountManagerAsync(orgA, accountThree, other, ownerA, s_now).ConfigureAwait(true);
        _ = await _stores.Accounts.SetChannelAccountManagerAsync(orgB, accountB, ownerB, ownerB, s_now).ConfigureAwait(true);

        MemberMutationOutcome outcome = await _identity!.Administration.DisableMemberAsync(
            orgA,
            disabled,
            SessionRevokeReason.AccountDisabled,
            s_now,
            AuditLogEntry.Create(orgA, ownerA, AuditAction.MemberDisabled, s_now, targetMemberId: disabled)).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Applied, outcome.Status);
        Assert.Null((await _stores.Accounts.GetChannelAccountAsync(orgA, accountOne).ConfigureAwait(true))!.ManagerMemberId);
        Assert.Null((await _stores.Accounts.GetChannelAccountAsync(orgA, accountTwo).ConfigureAwait(true))!.ManagerMemberId);
        Assert.Equal(other, (await _stores.Accounts.GetChannelAccountAsync(orgA, accountThree).ConfigureAwait(true))!.ManagerMemberId);
        Assert.Equal(ownerB, (await _stores.Accounts.GetChannelAccountAsync(orgB, accountB).ConfigureAwait(true))!.ManagerMemberId);
    }

    [Fact]
    public async Task EnableMember_AfterDisable_DoesNotRestoreManager()
    {
        (OrganizationId org, MemberId owner, Guid account) = await this.SeedAsync("mgr-enable").ConfigureAwait(true);
        MemberId manager = await this.AddMemberAsync(org, "m1@x.vn").ConfigureAwait(true);
        _ = await _stores!.Accounts.SetChannelAccountManagerAsync(org, account, manager, owner, s_now).ConfigureAwait(true);
        _ = await _identity!.Administration.DisableMemberAsync(
            org,
            manager,
            SessionRevokeReason.AccountDisabled,
            s_now,
            AuditLogEntry.Create(org, owner, AuditAction.MemberDisabled, s_now, targetMemberId: manager)).ConfigureAwait(true);

        MemberMutationOutcome enabled = await _identity.Administration.EnableMemberAsync(
            org,
            manager,
            AuditLogEntry.Create(org, owner, AuditAction.MemberEnabled, s_now, targetMemberId: manager)).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Applied, enabled.Status);
        Assert.Null((await _stores.Accounts.GetChannelAccountAsync(org, account).ConfigureAwait(true))!.ManagerMemberId);
        _ = Assert.Single(await this.AuditRowsAsync(org).ConfigureAwait(true));
    }

    private async Task<(OrganizationId Org, MemberId Owner, Guid AccountId)> SeedAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        MemberId owner = MemberId.NewVersion7();
        await _identity!.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = org,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(org, s_now);
        await _identity.Roles.EnsureSystemRolesSeededAsync(org, roles).ConfigureAwait(false);
        Guid ownerRole = roles.Single(r => r.Slug == SystemRoleCatalog.OwnerSlug).Id.Value;
        await this.CreateMemberAsync(org, owner, $"{slug}-owner@x.vn", [new MemberRoleAssignment(new RoleId(ownerRole), null)]).ConfigureAwait(false);

        Guid account = await this.AddAccountAsync(org).ConfigureAwait(false);
        return (org, owner, account);
    }

    private async Task<Guid> AddAccountAsync(OrganizationId org)
    {
        Guid id = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = id,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return id;
    }

    private async Task<MemberId> AddMemberAsync(OrganizationId org, string email)
    {
        MemberId id = MemberId.NewVersion7();
        await this.CreateMemberAsync(org, id, email, []).ConfigureAwait(false);
        return id;
    }

    private Task CreateMemberAsync(OrganizationId org, MemberId id, string email, IReadOnlyList<MemberRoleAssignment> assignments)
        => _identity!.Credentials.CreateProvisionedMemberAsync(
            org,
            new MemberRecord
            {
                OrganizationId = org,
                Id = id,
                DisplayName = "Member",
                EmailNormalized = email,
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            assignments,
            AuditLogEntry.Create(org, null, AuditAction.MemberProvisioned, s_now, targetMemberId: id));

    private async Task<IReadOnlyList<AuditRow>> AuditRowsAsync(OrganizationId org)
    {
        List<AuditRow> rows = [];
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                "SELECT action, target_kind, target_id, target_member_id, actor_member_id, detail_json::text FROM audit_log WHERE organization_id = $1 AND action IN (17, 18) ORDER BY id;",
                conn);
            _ = cmd.Parameters.AddWithValue(org.Value);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    rows.Add(new AuditRow(
                        reader.GetInt16(0),
                        reader.GetInt16(1),
                        await ReadGuidAsync(reader, 2).ConfigureAwait(false),
                        await ReadGuidAsync(reader, 3).ConfigureAwait(false),
                        await ReadGuidAsync(reader, 4).ConfigureAwait(false),
                        await reader.IsDBNullAsync(5).ConfigureAwait(false) ? null : reader.GetString(5)));
                }
            }
        }

        return rows;
    }

    private static async Task<Guid?> ReadGuidAsync(NpgsqlDataReader reader, int ordinal)
        => await reader.IsDBNullAsync(ordinal).ConfigureAwait(false) ? null : reader.GetGuid(ordinal);

    private sealed record AuditRow(short Action, short TargetKind, Guid? TargetId, Guid? TargetMemberId, Guid? ActorMemberId, string? DetailJson);
}
