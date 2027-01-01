// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

[Trait("Category", "Integration")]
public sealed class ConversationMarkerInboxReadIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresConversationStore? _conversations;
    private PostgresInboxStore? _inbox;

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
            MaxPoolSize = 32,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _conversations = new PostgresConversationStore(_runtimeDataSource);
        _inbox = new PostgresInboxStore(_runtimeDataSource);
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
    public async Task ListConversationsForMember_ReturnsMarkerStateForManyConversations_InOneCall()
    {
        Tenant tenant = await this.SeedOrganizationAsync("many").ConfigureAwait(true);
        List<Guid> ids = [];
        for (int i = 0; i < 50; i++)
        {
            ids.Add(await this.SeedConversationAsync(tenant).ConfigureAwait(true));
        }

        for (int i = 0; i < 50; i += 3)
        {
            await this.SetMarkerAsync(tenant, ids[i], pinned: true, mutedUntil: null, manualUnread: false).ConfigureAwait(true);
        }

        await this.SetMarkerAsync(tenant, ids[1], pinned: false, mutedUntil: "'9999-12-31 00:00:00+00'", manualUnread: false).ConfigureAwait(true);
        await this.SetMarkerAsync(tenant, ids[2], pinned: false, mutedUntil: "now() + interval '1 hour'", manualUnread: false).ConfigureAwait(true);
        await this.SetMarkerAsync(tenant, ids[4], pinned: false, mutedUntil: null, manualUnread: true).ConfigureAwait(true);

        IReadOnlyList<ConversationSummary> rows = await _conversations!.ListConversationsForMemberAsync(tenant.Id, tenant.Member, 100).ConfigureAwait(true);

        Assert.Equal(50, rows.Count);
        Dictionary<Guid, ConversationMarkerState> byId = rows.ToDictionary(static r => r.Conversation.Id, static r => r.Marker);
        for (int i = 0; i < 50; i++)
        {
            ConversationMarkerState state = byId[ids[i]];
            Assert.Equal(i % 3 == 0, state.Pinned);
        }

        Assert.Equal(-1L, byId[ids[1]].MutedUntilUnixMs);
        Assert.True(byId[ids[2]].MutedUntilUnixMs > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Assert.True(byId[ids[4]].ManualUnread);
        ConversationMarkerState none = byId[ids[5]];
        Assert.False(none.Pinned);
        Assert.Null(none.MutedUntil);
        Assert.False(none.ManualUnread);
    }

    [Fact]
    public async Task GetConversationSummary_ReturnsMarkers()
    {
        Tenant tenant = await this.SeedOrganizationAsync("get").ConfigureAwait(true);
        Guid id = await this.SeedConversationAsync(tenant).ConfigureAwait(true);
        await this.SetMarkerAsync(tenant, id, pinned: true, mutedUntil: "'9999-12-31 00:00:00+00'", manualUnread: true).ConfigureAwait(true);

        ConversationSummary? summary = await _conversations!.GetConversationSummaryAsync(tenant.Id, tenant.Member, id).ConfigureAwait(true);

        Assert.NotNull(summary);
        Assert.True(summary.Marker.Pinned);
        Assert.Equal(-1L, summary.Marker.MutedUntilUnixMs);
        Assert.True(summary.Marker.ManualUnread);
    }

    [Fact]
    public async Task GetRows_ReturnsMarkers_ForTheEventPath()
    {
        Tenant tenant = await this.SeedOrganizationAsync("rows").ConfigureAwait(true);
        Guid pinned = await this.SeedConversationAsync(tenant).ConfigureAwait(true);
        Guid plain = await this.SeedConversationAsync(tenant).ConfigureAwait(true);
        await this.SetMarkerAsync(tenant, pinned, pinned: true, mutedUntil: null, manualUnread: false).ConfigureAwait(true);

        IReadOnlyList<ConversationSummary> rows = await _inbox!.ListConversationSummariesAsync(tenant.Id, MemberId.Empty, [pinned, plain]).ConfigureAwait(true);

        Assert.Equal(2, rows.Count);
        Assert.True(rows.Single(r => r.Conversation.Id == pinned).Marker.Pinned);
        Assert.False(rows.Single(r => r.Conversation.Id == plain).Marker.Pinned);
    }

    [Fact]
    public async Task MarkerState_IsNotVisibleAcrossOrganizations()
    {
        Tenant a = await this.SeedOrganizationAsync("alpha").ConfigureAwait(true);
        Tenant b = await this.SeedOrganizationAsync("beta").ConfigureAwait(true);
        Guid inA = await this.SeedConversationAsync(a).ConfigureAwait(true);
        Guid inB = await this.SeedConversationAsync(b).ConfigureAwait(true);
        await this.SetMarkerAsync(a, inA, pinned: true, mutedUntil: "'9999-12-31 00:00:00+00'", manualUnread: true).ConfigureAwait(true);

        IReadOnlyList<ConversationSummary> listB = await _conversations!.ListConversationsForMemberAsync(b.Id, b.Member, 100).ConfigureAwait(true);
        ConversationSummary only = Assert.Single(listB);
        Assert.Equal(inB, only.Conversation.Id);
        Assert.False(only.Marker.Pinned);
        Assert.Null(only.Marker.MutedUntil);
        Assert.Null(await _conversations.GetConversationSummaryAsync(b.Id, b.Member, inA).ConfigureAwait(true));
        Assert.Empty(await _inbox!.ListConversationSummariesAsync(b.Id, MemberId.Empty, [inA]).ConfigureAwait(true));
    }

    [Fact]
    public async Task ExpiredMute_IsReturnedAsAPastTime_NotZero()
    {
        Tenant tenant = await this.SeedOrganizationAsync("expired").ConfigureAwait(true);
        Guid id = await this.SeedConversationAsync(tenant).ConfigureAwait(true);
        await this.SetMarkerAsync(tenant, id, pinned: false, mutedUntil: "now() - interval '1 hour'", manualUnread: false).ConfigureAwait(true);

        ConversationSummary? summary = await _conversations!.GetConversationSummaryAsync(tenant.Id, tenant.Member, id).ConfigureAwait(true);

        Assert.NotNull(summary);
        Assert.NotEqual(0L, summary.Marker.MutedUntilUnixMs);
        Assert.NotEqual(-1L, summary.Marker.MutedUntilUnixMs);
        Assert.True(summary.Marker.MutedUntilUnixMs < DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    private async Task<Tenant> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{member.Value}', 'Member', 1, 1);
            INSERT INTO omni_channel_account (organization_id, id, channel_kind, display_name, external_account_uid, state, created_by_member_id)
                VALUES ('{organization.Value}', '{account}', 1, 'Zalo', 'uid-{account:N}', 2, '{member.Value}');
            """).ConfigureAwait(false);
        return new Tenant(organization, member, account);
    }

    private async Task<Guid> SeedConversationAsync(Tenant tenant)
    {
        Guid contact = Guid.CreateVersion7();
        Guid conversation = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO omni_contact (organization_id, id, display_name) VALUES ('{tenant.Id.Value}', '{contact}', 'Khách');
            INSERT INTO omni_conversation (organization_id, id, channel_account_id, contact_id, provider_thread_id, state)
                VALUES ('{tenant.Id.Value}', '{conversation}', '{tenant.Account}', '{contact}', 'thread-{conversation:N}', 1);
            """).ConfigureAwait(false);
        return conversation;
    }

    // mutedUntil is a SQL expression (constant text from this test, never user input) or null.
    private Task SetMarkerAsync(Tenant tenant, Guid conversation, bool pinned, string? mutedUntil, bool manualUnread)
        => this.ExecAsync(
            $"""
            INSERT INTO omni_conversation_marker (organization_id, conversation_id, pinned, muted_until, manual_unread)
            VALUES ('{tenant.Id.Value}', '{conversation}', {(pinned ? "true" : "false")}, {mutedUntil ?? "NULL"}, {(manualUnread ? "true" : "false")})
            ON CONFLICT (organization_id, conversation_id) DO UPDATE
            SET pinned = EXCLUDED.pinned, muted_until = COALESCE(EXCLUDED.muted_until, omni_conversation_marker.muted_until), manual_unread = EXCLUDED.manual_unread;
            """);

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed record Tenant(OrganizationId Id, MemberId Member, Guid Account);
}
