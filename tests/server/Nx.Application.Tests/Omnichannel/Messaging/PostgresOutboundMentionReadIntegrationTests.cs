// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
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
using Nx.Domain.Omnichannel.Messaging;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

/// <summary>The connector reads the mentions of a send job through the job id, in ordinal order, and only inside its own organization.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresOutboundMentionReadIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;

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
    public async Task GetOutboundMentions_ReturnsTheStoredSpansInOrdinalOrder()
    {
        Seed seed = await this.SeedAsync("omr-order").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed, isGroup: true).ConfigureAwait(true);
        await this.AddInboundAsync(seed.Organization, group, 1, "uid-1", "Lan").ConfigureAwait(true);
        PostgresOutboundMessageStore store = new(_runtimeDataSource!, TimeProvider.System);
        PostgresOutboundJobStore jobs = new(_runtimeDataSource!);
        List<ChannelMention> mentions = [new ChannelMention("uid-2", 5, 4), new ChannelMention("uid-1", 0, 4)];

        AppendOutboundResult? sent = await store.AppendOutboundMessageAsync(seed.Organization, group, Guid.CreateVersion7(), seed.Member, "@Lan @Nam hi", null, null, false, mentions).ConfigureAwait(true);

        IReadOnlyList<ChannelMention> read = await jobs.GetOutboundMentionsAsync(seed.Organization, sent!.Value.JobId!.Value, default).ConfigureAwait(true);

        Assert.Equal(mentions, read);
    }

    [Fact]
    public async Task GetOutboundMentions_OfAJobWithoutMentions_IsEmpty()
    {
        Seed seed = await this.SeedAsync("omr-none").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(seed, isGroup: true).ConfigureAwait(true);
        PostgresOutboundMessageStore store = new(_runtimeDataSource!, TimeProvider.System);
        PostgresOutboundJobStore jobs = new(_runtimeDataSource!);

        AppendOutboundResult? sent = await store.AppendOutboundMessageAsync(seed.Organization, group, Guid.CreateVersion7(), seed.Member, "hi", null, null, false, []).ConfigureAwait(true);

        IReadOnlyList<ChannelMention> read = await jobs.GetOutboundMentionsAsync(seed.Organization, sent!.Value.JobId!.Value, default).ConfigureAwait(true);

        Assert.Empty(read);
    }

    [Fact]
    public async Task GetOutboundMentions_FromAnotherOrganization_IsEmpty()
    {
        Seed a = await this.SeedAsync("omr-iso-a").ConfigureAwait(true);
        Seed b = await this.SeedAsync("omr-iso-b").ConfigureAwait(true);
        Guid group = await this.AddConversationAsync(a, isGroup: true).ConfigureAwait(true);
        await this.AddInboundAsync(a.Organization, group, 1, "uid-1", "Lan").ConfigureAwait(true);
        PostgresOutboundMessageStore store = new(_runtimeDataSource!, TimeProvider.System);
        PostgresOutboundJobStore jobs = new(_runtimeDataSource!);
        AppendOutboundResult? sent = await store.AppendOutboundMessageAsync(a.Organization, group, Guid.CreateVersion7(), a.Member, "@Lan hi", null, null, false, [new ChannelMention("uid-1", 0, 4)]).ConfigureAwait(true);

        IReadOnlyList<ChannelMention> own = await jobs.GetOutboundMentionsAsync(a.Organization, sent!.Value.JobId!.Value, default).ConfigureAwait(true);
        IReadOnlyList<ChannelMention> foreign = await jobs.GetOutboundMentionsAsync(b.Organization, sent.Value.JobId!.Value, default).ConfigureAwait(true);

        _ = Assert.Single(own);
        Assert.Empty(foreign);
    }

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

        Guid account = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, state, created_by_member_id) VALUES (@o, @a, 1, 'Zalo', 2, @m)",
            ("o", organization.Value),
            ("a", account),
            ("m", member.Value)).ConfigureAwait(false);
        Guid contact = Guid.CreateVersion7();
        await this.ExecAsync("INSERT INTO omni_contact (organization_id, id, display_name) VALUES (@o, @c, 'Placeholder')", ("o", organization.Value), ("c", contact)).ConfigureAwait(false);
        return new Seed(store, organization, member, account, contact);
    }

    private async Task<Guid> AddConversationAsync(Seed seed, bool isGroup)
    {
        Guid conversation = Guid.CreateVersion7();
        await this.ExecAsync(
            "INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state, kind) VALUES (@o, @v, @a, @c, @t, 1, @k)",
            ("o", seed.Organization.Value),
            ("v", conversation),
            ("a", seed.Account),
            ("c", seed.Contact),
            ("t", "thread-" + conversation.ToString("N")),
            ("k", (short)(isGroup ? 1 : 0))).ConfigureAwait(false);
        return conversation;
    }

    private async Task AddInboundAsync(OrganizationId organization, Guid conversation, long seq, string providerUserId, string displayName)
    {
        await this.ExecAsync(
            "INSERT INTO omni_message (organization_id, conversation_id, seq, id, direction, body, delivery_state, created_at, sender_provider_user_id, sender_display_name) VALUES (@o, @v, @s, @i, 1, 'hi', 2, now() + (@s || ' seconds')::interval, @p, @n)",
            ("o", organization.Value),
            ("v", conversation),
            ("s", seq),
            ("i", Guid.CreateVersion7()),
            ("p", providerUserId),
            ("n", displayName)).ConfigureAwait(false);

        // The conversation row counts the messages; the next appended message takes last_seq + 1.
        await this.ExecAsync(
            "UPDATE omni_conversation SET last_seq = GREATEST(last_seq, @s) WHERE organization_id = @o AND id = @v",
            ("o", organization.Value),
            ("v", conversation),
            ("s", seq)).ConfigureAwait(false);
    }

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
