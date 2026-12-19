// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Connector.Messenger.Outbound;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Security;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Connector.Messenger.Tests;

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
    private PostgresFacebookPageAccountStore? _pages;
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
        _pages = new PostgresFacebookPageAccountStore(_runtimeDataSource);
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
        (OrganizationId org, MemberId owner) = await this.SeedOrgAsync("fb-resolve").ConfigureAwait(true);
        using ChaChaPageTokenProtector protector = Protector();
        Guid id = Guid.CreateVersion7();
        _ = await _pages!.ConnectFacebookPageAsync(Account(org, id, owner), protector.Protect(org, id, Token), owner, s_now).ConfigureAwait(true);
        MessengerPageTokenResolver resolver = new(_accounts!, TestData.Options(), protector, NullLogger.Instance);

        PageTokenLookup result = await resolver.ResolveAsync(org, id, "999000111", default).ConfigureAwait(true);

        Assert.Equal(Token, result.Token);
        Assert.Null(result.FailureReason);
    }

    [Fact]
    public async Task AfterDisconnect_NoTokenRemains_AndEnvironmentFallbackApplies()
    {
        (OrganizationId org, MemberId owner) = await this.SeedOrgAsync("fb-resolve-off").ConfigureAwait(true);
        using ChaChaPageTokenProtector protector = Protector();
        Guid id = Guid.CreateVersion7();
        _ = await _pages!.ConnectFacebookPageAsync(Account(org, id, owner), protector.Protect(org, id, Token), owner, s_now).ConfigureAwait(true);
        _ = await _pages!.DisconnectFacebookPageAsync(org, id, owner, s_now).ConfigureAwait(true);
        MessengerPageTokenResolver resolver = new(_accounts!, TestData.Options(), protector, NullLogger.Instance);

        PageTokenLookup missing = await resolver.ResolveAsync(org, id, "999000111", default).ConfigureAwait(true);

        Assert.Null(missing.Token);
        Assert.Equal("page_token_missing", missing.FailureReason);
        Assert.Equal((short)ChannelAccountState.Disabled, (short)(await _accounts!.GetChannelAccountAsync(org, id).ConfigureAwait(true))!.State);
    }

    [Fact]
    public async Task OtherOrganization_CannotResolveTheToken()
    {
        (OrganizationId orgA, MemberId ownerA) = await this.SeedOrgAsync("fb-resolve-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedOrgAsync("fb-resolve-b").ConfigureAwait(true);
        using ChaChaPageTokenProtector protector = Protector();
        Guid id = Guid.CreateVersion7();
        _ = await _pages!.ConnectFacebookPageAsync(Account(orgA, id, ownerA), protector.Protect(orgA, id, Token), ownerA, s_now).ConfigureAwait(true);
        MessengerPageTokenResolver resolver = new(_accounts!, TestData.Options(), protector, NullLogger.Instance);

        PageTokenLookup result = await resolver.ResolveAsync(orgB, id, "999000111", default).ConfigureAwait(true);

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

    private static ChannelAccountRecord Account(OrganizationId org, Guid id, MemberId creator)
        => new()
        {
            OrganizationId = org,
            Id = id,
            Kind = ChannelKind.FacebookPage,
            DisplayName = "Shop Page",
            ExternalAccountUid = "999000111",
            State = ChannelAccountState.Active,
            CreatedByMemberId = creator,
        };

    private async Task<(OrganizationId Org, MemberId Owner)> SeedOrgAsync(string slug)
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
        await _identity.Credentials.CreateProvisionedMemberAsync(
            org,
            new MemberRecord
            {
                OrganizationId = org,
                Id = owner,
                DisplayName = "Owner",
                EmailNormalized = $"{slug}-owner@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [new MemberRoleAssignment(new RoleId(ownerRole), null)],
            AuditLogEntry.Create(org, null, AuditAction.MemberProvisioned, s_now, targetMemberId: owner)).ConfigureAwait(false);
        return (org, owner);
    }
}
