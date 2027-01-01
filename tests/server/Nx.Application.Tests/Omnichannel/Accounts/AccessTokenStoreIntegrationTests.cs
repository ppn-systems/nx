// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel.Accounts;
using Nx.Infrastructure.Security;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Accounts;

/// <summary>Access-token connect/disconnect against real PostgreSQL as the runtime role: encryption at rest, registry, RLS, audit.</summary>
[Trait("Category", "Integration")]
public sealed class AccessTokenStoreIntegrationTests : IAsyncLifetime
{
    private const string PageId = "123456789";
    private const string Token = "EAAFAKE.page_token~value-1";
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresAccessTokenAccountStore? _accounts;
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
        _accounts = new PostgresAccessTokenAccountStore(_runtimeDataSource);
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
    public async Task EncryptedStorageRoundTrip()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("fb-round").ConfigureAwait(true);
        using ChaChaPageTokenProtector protector = AccessTokenHarness.CreateProtector(3);
        Guid id = Guid.CreateVersion7();

        AccessTokenAccountChange change = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner, PageId), protector.Protect(organization, id, Token), owner, s_now)
            .ConfigureAwait(true);

        Assert.Equal(AccessTokenAccountChange.Applied, change);
        byte[] blob = (await _stores!.Accounts.GetSessionMaterialAsync(organization, id).ConfigureAwait(true))!;
        Assert.True(protector.TryUnprotect(organization, id, blob, out string? token));
        Assert.Equal(Token, token);
        byte[] raw = (await this.RawMaterialAsync(organization, id).ConfigureAwait(true))!;
        Assert.Equal(blob, raw);
        Assert.Equal(0x01, raw[0]);
        Assert.Equal(29 + Encoding.UTF8.GetByteCount(Token), raw.Length);
        Assert.True(raw.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Token)) < 0);
        ChannelAccountRecord saved = (await _stores!.Accounts.GetChannelAccountAsync(organization, id).ConfigureAwait(true))!;
        Assert.Equal(ChannelAccountState.Active, saved.State);
        Assert.Equal(PageId, saved.ExternalAccountUid);
    }

    [Fact]
    public async Task RegistryRowAndExternalUidAreWrittenByTheTrigger()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("fb-registry").ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();

        _ = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner, PageId), [1, 2, 3], owner, s_now).ConfigureAwait(true);

        Assert.Equal(1, await this.RegistryCountAsync(PageId).ConfigureAwait(true));
        Assert.Equal((short)2, await this.ScalarAsync("SELECT channel_kind FROM omni_channel_account_registry WHERE external_account_uid = $1", PageId).ConfigureAwait(true));
    }

    [Fact]
    public async Task PageAlreadyConnectedByAnotherOrganization_ReturnsConflict_RollsBackRegistryAndAccountRows()
    {
        (OrganizationId organizationA, MemberId ownerA) = await this.SeedOrganizationAsync("fb-conflict-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId ownerB) = await this.SeedOrganizationAsync("fb-conflict-b").ConfigureAwait(true);
        _ = await _accounts!.ConnectAccessTokenAccountAsync(Account(organizationA, Guid.CreateVersion7(), ownerA, PageId), [1, 2, 3], ownerA, s_now).ConfigureAwait(true);
        long registryBefore = await this.RegistryCountAsync(PageId).ConfigureAwait(true);
        Guid idB = Guid.CreateVersion7();

        AccessTokenAccountChange change = await _accounts!.ConnectAccessTokenAccountAsync(Account(organizationB, idB, ownerB, PageId), [9, 9, 9], ownerB, s_now).ConfigureAwait(true);

        Assert.Equal(AccessTokenAccountChange.Conflict, change);
        Assert.Equal(registryBefore, await this.RegistryCountAsync(PageId).ConfigureAwait(true));
        Assert.Empty(await _stores!.Accounts.ListChannelAccountsAsync(organizationB).ConfigureAwait(true));
        Assert.Null(await _stores!.Accounts.GetSessionMaterialAsync(organizationB, idB).ConfigureAwait(true));
        Assert.Equal(0L, await this.ScalarAsync("SELECT count(*) FROM omni_channel_account_registry WHERE channel_account_id = $1", idB).ConfigureAwait(true));
        Assert.Empty(await this.AuditRowsAsync(organizationB).ConfigureAwait(true));
    }

    [Fact]
    public async Task SamePageInSameOrganizationUnderANewId_ReturnsConflict()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("fb-dup").ConfigureAwait(true);
        _ = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, Guid.CreateVersion7(), owner, PageId), [1, 2, 3], owner, s_now).ConfigureAwait(true);

        AccessTokenAccountChange change = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, Guid.CreateVersion7(), owner, PageId), [4, 5, 6], owner, s_now)
            .ConfigureAwait(true);

        Assert.Equal(AccessTokenAccountChange.Conflict, change);
        _ = Assert.Single(await _stores!.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));
        _ = Assert.Single(await this.AuditRowsAsync(organization).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(ChannelKind.ZaloPersonal, ChannelKind.FacebookPage)]
    [InlineData(ChannelKind.FacebookPage, ChannelKind.ZaloPersonal)]
    public async Task Connect_ForOneKind_NeverOverwritesAnAccountOfAnotherKind(ChannelKind existingKind, ChannelKind connectedKind)
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("token-kind").ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = id,
            Kind = existingKind,
            DisplayName = "Existing",
            State = ChannelAccountState.Active,
            CreatedByMemberId = owner,
        }).ConfigureAwait(true);
        await _stores!.Accounts.SaveSessionMaterialAsync(organization, id, [7, 7, 7], "1111", "Existing").ConfigureAwait(true);

        AccessTokenAccountChange change = await _accounts!
            .ConnectAccessTokenAccountAsync(Account(organization, id, owner, PageId) with { Kind = connectedKind }, [1, 2, 3], owner, s_now)
            .ConfigureAwait(true);

        Assert.Equal(AccessTokenAccountChange.NotFound, change);
        ChannelAccountRecord existing = (await _stores!.Accounts.GetChannelAccountAsync(organization, id).ConfigureAwait(true))!;
        Assert.Equal(existingKind, existing.Kind);
        Assert.Equal("Existing", existing.DisplayName);
        Assert.Equal("1111", existing.ExternalAccountUid);
        Assert.Equal(new byte[] { 7, 7, 7 }, await _stores!.Accounts.GetSessionMaterialAsync(organization, id).ConfigureAwait(true));
        Assert.Equal(AccessTokenAccountChange.NotFound, await _accounts!.DisconnectAccessTokenAccountAsync(organization, connectedKind, id, owner, s_now).ConfigureAwait(true));
        Assert.Empty(await this.AuditRowsAsync(organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task OtherOrganizationCannotReadOrDisconnect()
    {
        (OrganizationId organizationA, MemberId ownerA) = await this.SeedOrganizationAsync("fb-iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId ownerB) = await this.SeedOrganizationAsync("fb-iso-b").ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        _ = await _accounts!.ConnectAccessTokenAccountAsync(Account(organizationA, id, ownerA, PageId), [1, 2, 3], ownerA, s_now).ConfigureAwait(true);

        Assert.Null(await _stores!.Accounts.GetSessionMaterialAsync(organizationB, id).ConfigureAwait(true));
        Assert.Equal(AccessTokenAccountChange.NotFound, await _accounts!.DisconnectAccessTokenAccountAsync(organizationB, ChannelKind.FacebookPage, id, ownerB, s_now).ConfigureAwait(true));
        Assert.Equal(ChannelAccountState.Active, (await _stores!.Accounts.GetChannelAccountAsync(organizationA, id).ConfigureAwait(true))!.State);
        Assert.NotNull(await _stores!.Accounts.GetSessionMaterialAsync(organizationA, id).ConfigureAwait(true));
    }

    [Fact]
    public async Task DisconnectWipesMaterialSetsDisabledDisconnectedAndKeepsUid()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("fb-disc").ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        _ = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner, PageId), [1, 2, 3], owner, s_now).ConfigureAwait(true);

        AccessTokenAccountChange change = await _accounts!.DisconnectAccessTokenAccountAsync(organization, ChannelKind.FacebookPage, id, owner, s_now.AddMinutes(1)).ConfigureAwait(true);

        Assert.Equal(AccessTokenAccountChange.Applied, change);
        Assert.Null(await this.RawMaterialAsync(organization, id).ConfigureAwait(true));
        Assert.Equal((short)5, await this.ScalarAsync("SELECT state FROM omni_channel_account WHERE id = $1", id).ConfigureAwait(true));
        Assert.Equal("disconnected", await this.ScalarAsync("SELECT state_reason FROM omni_channel_account WHERE id = $1", id).ConfigureAwait(true));
        Assert.Equal(PageId, await this.ScalarAsync("SELECT external_account_uid FROM omni_channel_account WHERE id = $1", id).ConfigureAwait(true));
        Assert.Equal(1, await this.RegistryCountAsync(PageId).ConfigureAwait(true));
    }

    [Fact]
    public async Task DisconnectTwice_SecondIsUnchangedAndWritesNoAudit()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("fb-twice").ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        _ = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner, PageId), [1, 2, 3], owner, s_now).ConfigureAwait(true);
        Assert.Equal(AccessTokenAccountChange.Applied, await _accounts!.DisconnectAccessTokenAccountAsync(organization, ChannelKind.FacebookPage, id, owner, s_now).ConfigureAwait(true));

        Assert.Equal(AccessTokenAccountChange.Unchanged, await _accounts!.DisconnectAccessTokenAccountAsync(organization, ChannelKind.FacebookPage, id, owner, s_now).ConfigureAwait(true));

        Assert.Equal(1, (await this.AuditRowsAsync(organization).ConfigureAwait(true)).Count(static r => r.Action == (short)AuditAction.ChannelAccountDisconnected));
        Assert.Equal(AccessTokenAccountChange.NotFound, await _accounts!.DisconnectAccessTokenAccountAsync(organization, ChannelKind.FacebookPage, Guid.CreateVersion7(), owner, s_now).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReconnectSamePage_ReusesAccountSetsActiveAndStoresNewBlob()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("fb-recon").ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        _ = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner, PageId), [1, 2, 3], owner, s_now).ConfigureAwait(true);
        _ = await _accounts!.DisconnectAccessTokenAccountAsync(organization, ChannelKind.FacebookPage, id, owner, s_now).ConfigureAwait(true);

        AccessTokenAccountChange change = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner, PageId) with { DisplayName = "Renamed" }, [4, 5, 6], owner, s_now.AddMinutes(2))
            .ConfigureAwait(true);

        Assert.Equal(AccessTokenAccountChange.Applied, change);
        ChannelAccountRecord account = Assert.Single(await _stores!.Accounts.ListChannelAccountsAsync(organization).ConfigureAwait(true));
        Assert.Equal(id, account.Id);
        Assert.Equal(ChannelAccountState.Active, account.State);
        Assert.Equal(string.Empty, account.StateReason);
        Assert.Equal("Renamed", account.DisplayName);
        Assert.Equal(new byte[] { 4, 5, 6 }, await _stores!.Accounts.GetSessionMaterialAsync(organization, id).ConfigureAwait(true));
        Assert.Equal(1, await this.RegistryCountAsync(PageId).ConfigureAwait(true));
    }

    [Fact]
    public async Task AuditRows_Are19And20WithTargetKindChannelAccountAndDetailWithoutSecrets()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("fb-audit").ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        _ = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner, PageId), [1, 2, 3], owner, s_now).ConfigureAwait(true);
        _ = await _accounts!.DisconnectAccessTokenAccountAsync(organization, ChannelKind.FacebookPage, id, owner, s_now.AddMinutes(1)).ConfigureAwait(true);

        IReadOnlyList<AuditRow> rows = await this.AuditRowsAsync(organization).ConfigureAwait(true);

        Assert.Equal(2, rows.Count);
        Assert.Equal((short)AuditAction.ChannelAccountConnected, rows[0].Action);
        Assert.Equal((short)AuditAction.ChannelAccountDisconnected, rows[1].Action);
        Assert.All(rows, r =>
        {
            Assert.Equal((short)AuditTargetKind.ChannelAccount, r.TargetKind);
            Assert.Equal(id, r.TargetId);
            Assert.Equal(owner.Value, r.ActorMemberId);

            // detail_json is jsonb: PostgreSQL re-serializes it with a space after the colon.
            Assert.Equal($"{{\"channelAccountId\": \"{id:D}\"}}", r.DetailJson);
            Assert.DoesNotContain(PageId, r.DetailJson, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ConnectWithReplacesExistingToken_WritesTokenUpdatedAudit()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("fb-token-update").ConfigureAwait(true);
        Guid id = Guid.CreateVersion7();
        _ = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner, PageId), [1, 2, 3], owner, s_now).ConfigureAwait(true);

        AccessTokenAccountChange change = await _accounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner, PageId), [4, 5, 6], owner, s_now.AddMinutes(1), replacesExistingToken: true)
            .ConfigureAwait(true);

        Assert.Equal(AccessTokenAccountChange.Applied, change);
        IReadOnlyList<AuditRow> rows = await this.AuditRowsAsync(organization).ConfigureAwait(true);
        Assert.Equal(2, rows.Count);
        Assert.Equal((short)AuditAction.ChannelAccountConnected, rows[0].Action);
        Assert.Equal((short)AuditAction.ChannelAccountTokenUpdated, rows[1].Action);
        Assert.Equal(id, rows[1].TargetId);
        Assert.Equal($"{{\"channelAccountId\": \"{id:D}\"}}", rows[1].DetailJson);
    }

    private static ChannelAccountRecord Account(OrganizationId organization, Guid id, MemberId creator, string pageId)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Shop Page",
            ExternalAccountUid = pageId,
            State = ChannelAccountState.Active,
            CreatedByMemberId = creator,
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

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        await _identity.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);
        Guid ownerRole = roles.Single(r => r.Slug == SystemRoleCatalog.OwnerSlug).Id.Value;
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
            [new MemberRoleAssignment(new RoleId(ownerRole), null)],
            AuditLogEntry.Create(organization, null, AuditAction.MemberProvisioned, s_now, targetMemberId: owner)).ConfigureAwait(false);
        return (organization, owner);
    }

    private async Task<byte[]?> RawMaterialAsync(OrganizationId organization, Guid id)
    {
        object? value = await this.ScalarAsync("SELECT session_material_encrypted FROM omni_channel_account WHERE organization_id = $1 AND id = $2", organization.Value, id).ConfigureAwait(false);
        return value as byte[];
    }

    private async Task<long> RegistryCountAsync(string pageId)
        => (long)(await this.ScalarAsync("SELECT count(*) FROM omni_channel_account_registry WHERE external_account_uid = $1", pageId).ConfigureAwait(false))!;

    private async Task<object?> ScalarAsync(string sql, params object[] parameters)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach (object p in parameters)
            {
                _ = cmd.Parameters.AddWithValue(p);
            }

            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return value is DBNull ? null : value;
        }
    }

    private async Task<IReadOnlyList<AuditRow>> AuditRowsAsync(OrganizationId organization)
    {
        List<AuditRow> rows = [];
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                "SELECT action, target_kind, target_id, actor_member_id, detail_json::text FROM audit_log WHERE organization_id = $1 AND action IN (19, 20, 22) ORDER BY id;",
                conn);
            _ = cmd.Parameters.AddWithValue(organization.Value);
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    rows.Add(new AuditRow(reader.GetInt16(0), reader.GetInt16(1), reader.GetGuid(2), reader.GetGuid(3), reader.GetString(4)));
                }
            }
        }

        return rows;
    }

    private sealed record AuditRow(short Action, short TargetKind, Guid TargetId, Guid ActorMemberId, string DetailJson);
}
