// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

[Trait("Category", "Integration")]
public sealed class PostgresGroupParticipantStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;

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
    public async Task Lists_DistinctLatestNames_ForAGroupOnly()
    {
        Seed seed = await this.SeedAsync("gp-list").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: true, "g").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 1, "uid-1", "Lan", "a").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 2, "uid-2", "Minh", "b").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 3, "uid-1", "Lan Anh", "c").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 4, "uid-self", null, "own echo").ConfigureAwait(true);

        IReadOnlyList<GroupParticipant> rows = await this.Store().ListAsync(seed.Organization, group, 10).ConfigureAwait(true);

        Assert.Equal(["uid-1", "uid-2"], [.. rows.Select(static r => r.ProviderUserId)]);
        Assert.Equal("Lan Anh", rows[0].DisplayName);
    }

    [Fact]
    public async Task DirectConversation_ReturnsNothing()
    {
        Seed seed = await this.SeedAsync("gp-direct").ConfigureAwait(true);
        Guid direct = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: false, "d").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, direct, 1, "uid-1", "Lan", "a").ConfigureAwait(true);

        Assert.Empty(await this.Store().ListAsync(seed.Organization, direct, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task OtherOrganization_ReturnsNothing()
    {
        Seed a = await this.SeedAsync("gp-iso-a").ConfigureAwait(true);
        Seed b = await this.SeedAsync("gp-iso-b").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(a.Organization, a.Account, a.Contact, isGroup: true, "g").ConfigureAwait(true);
        await this.AddMessageAsync(a.Organization, group, 1, "uid-1", "Lan", "a").ConfigureAwait(true);

        // A forced row level security session of organization B sees nothing of organization A's group.
        Assert.Empty(await this.Store().ListAsync(b.Organization, group, 10).ConfigureAwait(true));
        _ = Assert.Single(await this.Store().ListAsync(a.Organization, group, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task AnonymiseBatch_RemovesTheSenderFromTheList()
    {
        Seed seed = await this.SeedAsync("gp-erase").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: true, "g").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 1, "uid-1", "Lan", "a").ConfigureAwait(true);
        await this.AddMessageAsync(seed.Organization, group, 2, "uid-2", "Minh", "b").ConfigureAwait(true);

        _ = await seed.Stores.DataSubjects.Erasure.AnonymiseGroupSenderBatchAsync(seed.Organization, seed.Account, "uid-1", "erased-sender:abc", 100).ConfigureAwait(true);

        IReadOnlyList<GroupParticipant> rows = await this.Store().ListAsync(seed.Organization, group, 10).ConfigureAwait(true);
        Assert.Equal("uid-2", Assert.Single(rows).ProviderUserId);
    }

    [Fact]
    public async Task Limit_IsHonoured()
    {
        Seed seed = await this.SeedAsync("gp-limit").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed.Organization, seed.Account, seed.Contact, isGroup: true, "g").ConfigureAwait(true);
        for (int i = 1; i <= 5; i++)
        {
            await this.AddMessageAsync(seed.Organization, group, i, "uid-" + i, "Người " + i, "m").ConfigureAwait(true);
        }

        Assert.Equal(3, (await this.Store().ListAsync(seed.Organization, group, 3).ConfigureAwait(true)).Count);
        _ = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => this.Store().ListAsync(seed.Organization, group, 0)).ConfigureAwait(true);
    }

    private PostgresGroupParticipantStore Store() => new(_runtimeDataSource!);

    private async Task<Seed> SeedAsync(string slug)
    {
        PostgresIdentityStores store = new(_runtimeDataSource!);
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        await store.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);
        await store.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{slug}@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [new MemberRoleAssignment(roles[2].Id, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(s_now),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_now,
            }).ConfigureAwait(false);

        Guid account = await this.AddAccountAsync(organization, member).ConfigureAwait(false);
        Guid contact = Guid.CreateVersion7();
        await this.ExecAsync("INSERT INTO omni_contact (organization_id, id, display_name) VALUES (@o, @c, 'Placeholder')", ("o", organization.Value), ("c", contact)).ConfigureAwait(false);
        return new Seed(store, organization, member, account, contact);
    }

    private async Task<Guid> AddAccountAsync(OrganizationId organization, MemberId member)
    {
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES (@o, @a, 1, 'Zalo', 2, @m)",
            ("o", organization.Value),
            ("a", account),
            ("m", member.Value)).ConfigureAwait(false);
        return account;
    }

    private async Task<Guid> AddConversationAsync(OrganizationId organization, Guid account, Guid contact, bool isGroup, string thread)
    {
        Guid conversation = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind) VALUES (@o, @v, @a, @c, @t, 1, @k)",
            ("o", organization.Value),
            ("v", conversation),
            ("a", account),
            ("c", contact),
            ("t", thread),
            ("k", (short)(isGroup ? 1 : 0))).ConfigureAwait(false);
        return conversation;
    }

    private Task AddMessageAsync(OrganizationId organization, Guid conversation, long seq, string providerUserId, string? displayName, string body)
        => this.ExecAsync(
            "INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, delivery_state, created_at, sender_provider_user_id, sender_display_name) VALUES (@o, @v, @s, @i, 1, @b, 2, now() + (@s || ' seconds')::interval, @p, @n)",
            ("o", organization.Value),
            ("v", conversation),
            ("s", seq),
            ("i", Guid.CreateVersion7()),
            ("b", body),
            ("p", providerUserId),
            ("n", (object?)displayName ?? DBNull.Value));

    private async Task ExecAsync(string sql, params (string Name, object Value)[] args)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            foreach ((string name, object value) in args)
            {
                _ = cmd.Parameters.AddWithValue(name, value);
            }

            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed record Seed(PostgresIdentityStores Stores, OrganizationId Organization, MemberId Member, Guid Account, Guid Contact);
}
