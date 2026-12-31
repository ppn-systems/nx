// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Connector.Messenger.Outbound;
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

namespace Nx.Connector.Messenger.Tests.Outbound;

/// <summary>The connector resolver reads and decrypts a token written by the Host-side store, through PostgreSQL as the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class MessengerPageTokenResolverIntegrationTests : IAsyncLifetime
{
    private const string Token = "EAAFAKE.integration_token~1";
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresChannelAccountStore? _accounts;
    private PostgresAccessTokenAccountStore? _tokenAccounts;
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
        _accounts = new PostgresChannelAccountStore(_runtimeDataSource);
        _tokenAccounts = new PostgresAccessTokenAccountStore(_runtimeDataSource);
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
    public async Task StoredToken_IsReadAndDecryptedByTheConnectorResolver()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("fb-resolve").ConfigureAwait(true);
        using ChaChaPageTokenProtector protector = Protector();
        Guid id = Guid.CreateVersion7();
        _ = await _tokenAccounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner), protector.Protect(organization, id, Token), owner, s_now).ConfigureAwait(true);
        MessengerPageTokenResolver resolver = new(_accounts!, protector, NullLogger.Instance);

        PageTokenLookup result = await resolver.ResolveAsync(organization, id, default).ConfigureAwait(true);

        Assert.Equal(Token, result.Token);
        Assert.Null(result.FailureReason);
    }

    [Fact]
    public async Task AfterDisconnect_NoTokenRemains_IsPageTokenMissing()
    {
        (OrganizationId organization, MemberId owner) = await this.SeedOrganizationAsync("fb-resolve-off").ConfigureAwait(true);
        using ChaChaPageTokenProtector protector = Protector();
        Guid id = Guid.CreateVersion7();
        _ = await _tokenAccounts!.ConnectAccessTokenAccountAsync(Account(organization, id, owner), protector.Protect(organization, id, Token), owner, s_now).ConfigureAwait(true);
        _ = await _tokenAccounts!.DisconnectAccessTokenAccountAsync(organization, ChannelKind.FacebookPage, id, owner, s_now).ConfigureAwait(true);
        MessengerPageTokenResolver resolver = new(_accounts!, protector, NullLogger.Instance);

        PageTokenLookup missing = await resolver.ResolveAsync(organization, id, default).ConfigureAwait(true);

        Assert.Null(missing.Token);
        Assert.Equal("page_token_missing", missing.FailureReason);
        Assert.Equal((short)ChannelAccountState.Disabled, (short)(await _accounts!.GetChannelAccountAsync(organization, id).ConfigureAwait(true))!.State);
    }

    [Fact]
    public async Task OtherOrganization_CannotResolveTheToken()
    {
        (OrganizationId organizationA, MemberId ownerA) = await this.SeedOrganizationAsync("fb-resolve-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedOrganizationAsync("fb-resolve-b").ConfigureAwait(true);
        using ChaChaPageTokenProtector protector = Protector();
        Guid id = Guid.CreateVersion7();
        _ = await _tokenAccounts!.ConnectAccessTokenAccountAsync(Account(organizationA, id, ownerA), protector.Protect(organizationA, id, Token), ownerA, s_now).ConfigureAwait(true);
        MessengerPageTokenResolver resolver = new(_accounts!, protector, NullLogger.Instance);

        PageTokenLookup result = await resolver.ResolveAsync(organizationB, id, default).ConfigureAwait(true);

        Assert.Null(result.Token);
        Assert.Equal("page_token_missing", result.FailureReason);
    }

    private static ChaChaPageTokenProtector Protector()
    {
        byte[] key = new byte[32];
        for (int i = 0; i < key.Length; i++)
        {
            key[i] = (byte)(i + 11);
        }

        Assert.True(ChaChaPageTokenProtector.TryCreate(Convert.ToBase64String(key), out ChaChaPageTokenProtector? protector));
        return protector!;
    }

    private static ChannelAccountRecord Account(OrganizationId organization, Guid id, MemberId creator)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Shop Page",
            ExternalAccountUid = "999000111",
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
}
